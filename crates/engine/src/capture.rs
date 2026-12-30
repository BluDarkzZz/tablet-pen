//! Screen capture for Gate B vertical slice.
//!
//! Pure-std surface (the `Capture` trait, error/event types, stub backend)
//! compiles under default features without the MSVC linker. The DXGI Desktop
//! Duplication backend behind `#[cfg(all(feature = "capture", windows))]`
//! wires real COM calls:
//!
//! * `CreateDXGIFactory1` → enumerate adapters → enumerate outputs → select the
//!   first output attached to the desktop
//! * `D3D11CreateDevice` on a hardware adapter with `BGRA_SUPPORT`
//! * `IDXGIOutput1::DuplicateOutput` → `IDXGIOutputDuplication`
//! * `AcquireNextFrame` with a zero timeout (poll-friendly); frame dimensions
//!   come from the output descriptor captured at `start`, timestamp from
//!   `SystemTime`
//! * Guaranteed `ReleaseFrame` via `ReleaseFrameGuard`, even if the frame is
//!   panicked while being processed
//! * `DXGI_ERROR_WAIT_TIMEOUT` → no new frame yet (`Poll::Pending`)
//! * `DXGI_ERROR_ACCESS_LOST` → tear down and re-initialize the duplication chain
//!
//! CI exercises this on windows-latest via `cargo check --features capture`. The
//! backend emits `FrameCaptured` events only; consuming the frame pixels (GPU
//! handle or CPU readback) is left to the AMF encode slice.

use std::task::{Context, Poll};

#[cfg(all(feature = "capture", windows))]
use std::time::{SystemTime, UNIX_EPOCH};

// ---------------------------------------------------------------------------
// Error / Event
// ---------------------------------------------------------------------------

/// Error returned by the capture layer. Never contains secrets.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum CaptureError {
    NotInitialized,
    Unavailable,
    DuplicationFailed,
    FrameTimeout,
    NotCapturing,
}

/// Event produced by a capture session.
#[derive(Debug, Clone, PartialEq)]
pub enum CaptureEvent {
    Started,
    Stopped,
    /// A frame became available. `timestamp_ms` is the capture timestamp.
    FrameCaptured {
        width: u32,
        height: u32,
        timestamp_ms: u64,
    },
    Error(CaptureError),
}

// ---------------------------------------------------------------------------
// Capture trait (pure-std)
// ---------------------------------------------------------------------------

/// Internal capture trait. Platform bindings and the engine interact through
/// this trait; the concrete backend (DXGI Desktop Duplication) is selected at
/// startup. Pure-std: compiles under default features.
pub trait Capture: Send + Sync {
    /// Start capturing the primary monitor. Returns an error if already
    /// capturing or the backend is unavailable.
    fn start(&mut self) -> Result<(), CaptureError>;

    /// Stop capturing. Safe to call when not capturing.
    fn stop(&mut self) -> Result<(), CaptureError>;

    /// Poll for the next capture event. Returns `None` while idle.
    fn poll_event(
        &mut self,
        cx: &mut Context<'_>,
    ) -> Poll<Option<Result<CaptureEvent, CaptureError>>>;

    /// Whether a capture session is active.
    fn is_capturing(&self) -> bool;
}

// ---------------------------------------------------------------------------
// Stub backend (always available, pure-std)
// ---------------------------------------------------------------------------

/// Stub capture used when the `capture` feature is disabled (or on
/// non-Windows). Every operation returns `Unavailable`. Keeps the rest of the
/// engine compilable and testable without the MSVC linker / Windows SDK.
pub struct StubCapture;

impl StubCapture {
    pub fn new() -> Self {
        StubCapture
    }
}

impl Capture for StubCapture {
    fn start(&mut self) -> Result<(), CaptureError> {
        Err(CaptureError::Unavailable)
    }

    fn stop(&mut self) -> Result<(), CaptureError> {
        Err(CaptureError::Unavailable)
    }

    fn poll_event(
        &mut self,
        _cx: &mut Context<'_>,
    ) -> Poll<Option<Result<CaptureEvent, CaptureError>>> {
        Poll::Pending
    }

    fn is_capturing(&self) -> bool {
        false
    }
}

// ---------------------------------------------------------------------------
// DXGI Desktop Duplication backend (feature-gated, Windows only)
// ---------------------------------------------------------------------------

#[cfg(all(feature = "capture", windows))]
use windows::Win32::Foundation::HMODULE;
#[cfg(all(feature = "capture", windows))]
use windows::Win32::Graphics::Direct3D::{D3D_DRIVER_TYPE_HARDWARE, D3D_FEATURE_LEVEL_11_0};
#[cfg(all(feature = "capture", windows))]
use windows::Win32::Graphics::Direct3D11::{
    D3D11CreateDevice, ID3D11Device, ID3D11DeviceContext, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
    D3D11_SDK_VERSION,
};
#[cfg(all(feature = "capture", windows))]
use windows::Win32::Graphics::Dxgi::{
    CreateDXGIFactory1, IDXGIAdapter, IDXGIFactory1, IDXGIOutput, IDXGIOutput1,
    IDXGIOutputDuplication, IDXGIResource, DXGI_ERROR_ACCESS_LOST, DXGI_ERROR_NOT_FOUND,
    DXGI_ERROR_WAIT_TIMEOUT, DXGI_OUTDUPL_FRAME_INFO, DXGI_OUTPUT_DESC,
};

/// Guard that guarantees `IDXGIOutputDuplication::ReleaseFrame` is called
/// exactly once for an acquired desktop frame, even if processing panics.
#[cfg(all(feature = "capture", windows))]
struct ReleaseFrameGuard<'a>(&'a IDXGIOutputDuplication);

#[cfg(all(feature = "capture", windows))]
impl<'a> Drop for ReleaseFrameGuard<'a> {
    fn drop(&mut self) {
        let _ = self.0.ReleaseFrame();
    }
}

/// DXGI Desktop Duplication capture backend.
///
/// Holds the full duplication chain (factory, adapter, output, D3D11 device,
/// duplication object) and releases it on `stop` or when access is lost.
#[cfg(all(feature = "capture", windows))]
pub struct DxgiCapture {
    capturing: bool,
    width: u32,
    height: u32,
    factory: Option<IDXGIFactory1>,
    adapter: Option<IDXGIAdapter>,
    output: Option<IDXGIOutput>,
    device: Option<ID3D11Device>,
    duplication: Option<IDXGIOutputDuplication>,
}

#[cfg(all(feature = "capture", windows))]
impl DxgiCapture {
    pub fn new() -> Self {
        Self {
            capturing: false,
            width: 0,
            height: 0,
            factory: None,
            adapter: None,
            output: None,
            device: None,
            duplication: None,
        }
    }

    /// Build the full duplication chain: DXGI factory, the first adapter with
    /// an output attached to the desktop, a D3D11 device, and the output
    /// duplication object. Leaves `self` untouched on failure.
    fn initialize(&mut self) -> Result<(), CaptureError> {
        let factory =
            CreateDXGIFactory1::<IDXGIFactory1>().map_err(|_| CaptureError::DuplicationFailed)?;

        let mut adapter: Option<IDXGIAdapter> = None;
        for index in 0u32.. {
            match factory.EnumAdapters(index) {
                Ok(candidate) => adapter = Some(candidate),
                Err(error) if error.code() == DXGI_ERROR_NOT_FOUND => break,
                Err(_) => return Err(CaptureError::DuplicationFailed),
            }
        }
        let adapter = adapter.ok_or(CaptureError::DuplicationFailed)?;

        let mut output: Option<IDXGIOutput> = None;
        let mut dimensions = (0u32, 0u32);
        for index in 0u32.. {
            match adapter.EnumOutputs(index) {
                Ok(candidate) => match candidate.GetDesc() {
                    Ok(desc) if desc.AttachedToDesktop.as_bool() => {
                        output = Some(candidate);
                        dimensions = (
                            (desc.DesktopCoordinates.right - desc.DesktopCoordinates.left) as u32,
                            (desc.DesktopCoordinates.bottom - desc.DesktopCoordinates.top) as u32,
                        );
                        break;
                    }
                    Ok(_) => continue,
                    Err(_) => continue,
                },
                Err(error) if error.code() == DXGI_ERROR_NOT_FOUND => break,
                Err(_) => return Err(CaptureError::DuplicationFailed),
            }
        }
        let output = output.ok_or(CaptureError::DuplicationFailed)?;

        let mut device: Option<ID3D11Device> = None;
        let mut context: Option<ID3D11DeviceContext> = None;
        D3D11CreateDevice(
            None,
            D3D_DRIVER_TYPE_HARDWARE,
            HMODULE(core::ptr::null_mut()),
            D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            &[D3D_FEATURE_LEVEL_11_0],
            D3D11_SDK_VERSION,
            Some(&mut device),
            None,
            Some(&mut context),
        )
        .map_err(|_| CaptureError::DuplicationFailed)?;
        // The immediate context isn't needed by duplication itself; only the
        // device (which the duplication object references) must stay alive.
        drop(context);
        let device = device.ok_or(CaptureError::DuplicationFailed)?;

        let output1 = output
            .cast::<IDXGIOutput1>()
            .map_err(|_| CaptureError::DuplicationFailed)?;
        let duplication = output1
            .DuplicateOutput(device.clone())
            .map_err(|_| CaptureError::DuplicationFailed)?;

        self.factory = Some(factory);
        self.adapter = Some(adapter);
        self.output = Some(output);
        self.device = Some(device);
        self.duplication = Some(duplication);
        self.capturing = true;
        self.width = dimensions.0;
        self.height = dimensions.1;
        Ok(())
    }
}

#[cfg(all(feature = "capture", windows))]
impl Capture for DxgiCapture {
    fn start(&mut self) -> Result<(), CaptureError> {
        if self.capturing {
            return Err(CaptureError::DuplicationFailed);
        }
        self.initialize()
    }

    fn stop(&mut self) -> Result<(), CaptureError> {
        // Release duplication before the device and output it depends on.
        self.duplication = None;
        self.device = None;
        self.output = None;
        self.adapter = None;
        self.factory = None;
        self.capturing = false;
        self.width = 0;
        self.height = 0;
        Ok(())
    }

    fn poll_event(
        &mut self,
        _cx: &mut Context<'_>,
    ) -> Poll<Option<Result<CaptureEvent, CaptureError>>> {
        if !self.capturing {
            return Poll::Pending;
        }
        let Some(duplication) = self.duplication.as_ref() else {
            return Poll::Ready(Some(Err(CaptureError::NotInitialized)));
        };

        let mut frame_info = DXGI_OUTDUPL_FRAME_INFO::default();
        let mut desktop_resource: Option<IDXGIResource> = None;
        match duplication.AcquireNextFrame(0, &mut frame_info, &mut desktop_resource) {
            Ok(()) => {
                // Release the desktop texture before releasing the frame.
                drop(desktop_resource);
                // Guarantee ReleaseFrame even if the consumer panics.
                let _guard = ReleaseFrameGuard(duplication);
                let timestamp_ms = SystemTime::now()
                    .duration_since(UNIX_EPOCH)
                    .map(|duration| duration.as_millis() as u64)
                    .unwrap_or(0);
                Poll::Ready(Some(Ok(CaptureEvent::FrameCaptured {
                    width: self.width,
                    height: self.height,
                    timestamp_ms,
                })))
            }
            Err(error) if error.code() == DXGI_ERROR_WAIT_TIMEOUT => Poll::Pending,
            Err(error) if error.code() == DXGI_ERROR_ACCESS_LOST => {
                // The output disappeared (unplug, mode change): end the shared
                // borrow, tear down, and rebuild the duplication chain.
                drop(duplication);
                let _ = self.stop();
                if self.initialize().is_ok() {
                    Poll::Pending
                } else {
                    Poll::Ready(Some(Err(CaptureError::DuplicationFailed)))
                }
            }
            Err(_) => Poll::Ready(Some(Err(CaptureError::DuplicationFailed))),
        }
    }

    fn is_capturing(&self) -> bool {
        self.capturing
    }
}

// ---------------------------------------------------------------------------
// Factory
// ---------------------------------------------------------------------------

#[cfg(all(feature = "capture", windows))]
mod dxgi {
    use super::*;

    pub fn create_capture() -> Box<dyn Capture> {
        Box::new(DxgiCapture::new())
    }
}

#[cfg(all(feature = "capture", windows))]
pub use dxgi::create_capture;

/// Create the capture backend. Defaults to DXGI Desktop Duplication on
/// Windows when the `capture` feature is enabled; otherwise the stub.
#[cfg(not(all(feature = "capture", windows)))]
pub fn create_capture() -> Box<dyn Capture> {
    Box::new(StubCapture::new())
}

// ---------------------------------------------------------------------------
// Tests
// ---------------------------------------------------------------------------

#[cfg(test)]
mod tests {
    use super::*;

    /// No-op waker for polling without waking.
    fn noop_waker() -> std::task::Waker {
        unsafe fn noop_clone(_: *const ()) -> std::task::RawWaker {
            std::task::RawWaker::new(std::ptr::null(), &VTABLE)
        }
        unsafe fn noop_wake(_: *const ()) {}
        unsafe fn noop_drop(_: *const ()) {}
        const VTABLE: std::task::RawWakerVTable =
            std::task::RawWakerVTable::new(noop_clone, noop_wake, noop_wake, noop_drop);
        unsafe { std::task::Waker::from_raw(std::task::RawWaker::new(std::ptr::null(), &VTABLE)) }
    }

    #[test]
    fn stub_capture_rejects_when_feature_disabled() {
        // Under default (no-capture) features this is the only compiled path.
        let mut c = StubCapture::new();
        assert!(!c.is_capturing());
        assert_eq!(c.start(), Err(CaptureError::Unavailable));
        assert_eq!(c.stop(), Err(CaptureError::Unavailable));
    }

    #[test]
    fn stub_capture_poll_pending() {
        let mut c = StubCapture::new();
        let waker = noop_waker();
        let mut cx = Context::from_waker(&waker);
        assert_eq!(c.poll_event(&mut cx), Poll::Pending);
    }

    #[cfg(all(feature = "capture", windows))]
    mod dxgi_backend {
        use super::*;

        /// `DxgiCapture` is stored behind `HandleEntry::Capture(Box<dyn Capture>)`
        /// in the FFI layer, so it must be `Send + Sync`.
        #[test]
        fn dxgi_capture_is_send_and_sync() {
            fn assert_send_sync<T: Send + Sync>() {}
            assert_send_sync::<DxgiCapture>();
        }
    }
}
