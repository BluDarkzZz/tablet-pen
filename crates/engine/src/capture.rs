//! Screen capture for Gate B vertical slice.
//!
//! Pure-std surface (the `Capture` trait, error/event types, stub backend)
//! compiles under default features without the MSVC linker. The DXGI Desktop
//! Duplication backend is a skeleton behind `#[cfg(all(feature = "capture",
//! windows))]`; it is exercised by CI on windows-latest via
//! `cargo check --features capture`. Real DXGI COM / Desktop Duplication calls
//! are intentionally not wired yet — GPU/AMF encode and the actual Desktop
//! Duplication integration are left for later slices.

use std::task::{Context, Poll};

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
// DXGI Desktop Duplication skeleton (feature-gated, Windows only)
// ---------------------------------------------------------------------------

/// DXGI Desktop Duplication capture backend skeleton.
///
/// Real COM / desktop-duplication calls are not wired yet. The struct holds
/// placeholder state and the trait methods return stub results so the module
/// compiles and the FFI layer can be exercised on windows-latest CI.
#[cfg(all(feature = "capture", windows))]
pub struct DxgiCapture {
    capturing: bool,
    width: u32,
    height: u32,
}

#[cfg(all(feature = "capture", windows))]
impl DxgiCapture {
    pub fn new() -> Self {
        Self {
            capturing: false,
            width: 0,
            height: 0,
        }
    }
}

#[cfg(all(feature = "capture", windows))]
impl Capture for DxgiCapture {
    fn start(&mut self) -> Result<(), CaptureError> {
        // TODO: Create DXGI factory, enumerate adapters/outputs, create
        // Desktop Duplication, acquire first frame.
        self.capturing = true;
        self.width = 1920;
        self.height = 1080;
        Ok(())
    }

    fn stop(&mut self) -> Result<(), CaptureError> {
        // TODO: Release duplication interface and DXGI resources.
        self.capturing = false;
        Ok(())
    }

    fn poll_event(
        &mut self,
        _cx: &mut Context<'_>,
    ) -> Poll<Option<Result<CaptureEvent, CaptureError>>> {
        // TODO: Call IDXGIOutputDuplication::AcquireNextFrame, map the
        // desktop texture to a GPU texture, emit FrameCaptured.
        Poll::Pending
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
}
