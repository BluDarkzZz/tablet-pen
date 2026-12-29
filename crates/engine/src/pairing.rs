//! Pairing state and stored identity references.
//! Pure-std; keystore/crypto integration (DPAPI, Android Keystore, Keychain)
//! lives in platform bindings. This module only models pairing state and the
//! references persisted across sessions.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum PairingState {
    Unpaired,
    Paired,
    Forgotten,
}

/// A pinned peer identity as returned during enrollment. The certificate
/// fingerprint is the SHA-256 of the peer's leaf certificate.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct PeerIdentity {
    pub serial: String,
    pub cert_fingerprint_sha256: [u8; 32],
    /// Wi-Fi IPv4 address learned during enrollment; refreshed over USB.
    pub address: Option<String>,
}

#[derive(Debug, Clone)]
pub struct Pairing {
    pub state: PairingState,
    pub peer: Option<PeerIdentity>,
    /// Whether a local identity has been generated and stored in the platform
    /// keystore for this peer.
    pub local_identity_stored: bool,
}

impl Pairing {
    pub fn new() -> Self {
        Pairing {
            state: PairingState::Unpaired,
            peer: None,
            local_identity_stored: false,
        }
    }

    pub fn is_paired(&self) -> bool {
        self.state == PairingState::Paired && self.peer.is_some()
    }

    /// Record a successful enrollment: bind the peer certificate fingerprint
    /// and address, mark the local identity as stored.
    pub fn record_enrollment(&mut self, peer: PeerIdentity, local_identity_stored: bool) {
        self.peer = Some(peer);
        self.local_identity_stored = local_identity_stored;
        self.state = PairingState::Paired;
    }

    /// Forget the pairing: clear peer identity and local identity flag.
    /// USB remains available as an unauthenticated fallback per legacy
    /// behavior until both sides re-enroll.
    pub fn forget(&mut self) {
        self.peer = None;
        self.local_identity_stored = false;
        self.state = PairingState::Forgotten;
    }

    /// Refresh the peer's Wi-Fi address (learned over USB after a LAN change).
    pub fn refresh_address(&mut self, address: String) {
        if let Some(peer) = self.peer.as_mut() {
            peer.address = Some(address);
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn enrollment_marks_paired() {
        let mut p = Pairing::new();
        assert!(!p.is_paired());
        p.record_enrollment(
            PeerIdentity {
                serial: "S1".into(),
                cert_fingerprint_sha256: [42; 32],
                address: Some("10.0.0.5".into()),
            },
            true,
        );
        assert!(p.is_paired());
        assert_eq!(
            p.peer.as_ref().unwrap().address.as_deref(),
            Some("10.0.0.5")
        );
        assert!(p.local_identity_stored);
    }

    #[test]
    fn forget_clears_identity() {
        let mut p = Pairing::new();
        p.record_enrollment(
            PeerIdentity {
                serial: "S1".into(),
                cert_fingerprint_sha256: [1; 32],
                address: None,
            },
            true,
        );
        p.forget();
        assert!(!p.is_paired());
        assert_eq!(p.state, PairingState::Forgotten);
        assert!(!p.local_identity_stored);
    }

    #[test]
    fn refresh_address_updates_peer() {
        let mut p = Pairing::new();
        p.record_enrollment(
            PeerIdentity {
                serial: "S1".into(),
                cert_fingerprint_sha256: [1; 32],
                address: None,
            },
            true,
        );
        p.refresh_address("10.0.0.9".into());
        assert_eq!(
            p.peer.as_ref().unwrap().address.as_deref(),
            Some("10.0.0.9")
        );
    }
}
