//! Device discovery: discovered peer descriptors and transport hints.
//! Pure-std; the actual ADB/mDNS/DNS-SD calls live in platform bindings.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum TransportType {
    Usb,
    Wifi,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct DiscoveredDevice {
    /// Enrolled USB serial (USB) or stable peer identifier (Wi-Fi).
    pub serial: String,
    pub transport: TransportType,
    /// Wi-Fi IPv4 address when known; None for USB-only discoveries.
    pub address: Option<String>,
    pub name: Option<String>,
}

/// In-memory discovery registry. Kept small and bounded; platform bindings
/// push discoveries in as they arrive.
#[derive(Debug, Clone, Default)]
pub struct Discovery {
    pub devices: Vec<DiscoveredDevice>,
}

impl Discovery {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn add(&mut self, dev: DiscoveredDevice) {
        // Replace an existing entry with the same serial+transport so the
        // registry stays bounded and reflects the latest observation.
        if let Some(pos) = self
            .devices
            .iter()
            .position(|d| d.serial == dev.serial && d.transport == dev.transport)
        {
            self.devices[pos] = dev;
        } else {
            self.devices.push(dev);
        }
    }

    pub fn find_by_serial(&self, serial: &str) -> Option<&DiscoveredDevice> {
        self.devices.iter().find(|d| d.serial == serial)
    }

    pub fn usb_devices(&self) -> impl Iterator<Item = &DiscoveredDevice> {
        self.devices
            .iter()
            .filter(move |d| d.transport == TransportType::Usb)
    }

    pub fn wifi_devices(&self) -> impl Iterator<Item = &DiscoveredDevice> {
        self.devices
            .iter()
            .filter(move |d| d.transport == TransportType::Wifi)
    }

    pub fn clear(&mut self) {
        self.devices.clear();
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn add_replaces_same_serial_transport() {
        let mut d = Discovery::new();
        d.add(DiscoveredDevice {
            serial: "S1".into(),
            transport: TransportType::Usb,
            address: None,
            name: None,
        });
        d.add(DiscoveredDevice {
            serial: "S1".into(),
            transport: TransportType::Usb,
            address: None,
            name: Some("tablet".into()),
        });
        assert_eq!(d.devices.len(), 1);
        assert_eq!(
            d.find_by_serial("S1").unwrap().name.as_deref(),
            Some("tablet")
        );
    }

    #[test]
    fn usb_and_wifi_same_serial_coexist() {
        let mut d = Discovery::new();
        d.add(DiscoveredDevice {
            serial: "S1".into(),
            transport: TransportType::Usb,
            address: None,
            name: None,
        });
        d.add(DiscoveredDevice {
            serial: "S1".into(),
            transport: TransportType::Wifi,
            address: Some("10.0.0.5".into()),
            name: None,
        });
        assert_eq!(d.usb_devices().count(), 1);
        assert_eq!(d.wifi_devices().count(), 1);
    }

    #[test]
    fn find_missing_serial_is_none() {
        let d = Discovery::new();
        assert!(d.find_by_serial("nope").is_none());
    }
}
