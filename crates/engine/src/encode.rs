//! Hardware video encode for Gate B vertical slice.
//!
//! Pure-std surface (the `Encoder` trait, error/event types, stub backend)
//! compiles under default features without the MSVC linker. The AMF encoder
//! backend is a skeleton behind `#[cfg(all(feature = "encode", windows))]`; it
//! is exercised by CI on windows-latest via
//! `cargo check --features encode`. Real AMF SDK calls are intentionally not
//! wired yet — GPU texture sharing and real AMF integration are left for
//! later slices. FFmpeg is avoided as a hard dependency per PROJECT_SPEC.

use std::task::{Context, Poll};

// ---------------------------------------------------------------------------
// Error / Event
// ---------------------------------------------------------------------------

/// Error returned by the encode layer. Never contains secrets.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum EncoderError {
    NotInitialized,
    UnsupportedProfile,
    NotConfigured,
    EncodeFailed,
    NotEncoding,
}

/// Event produced by an encode session.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum EncoderEvent {
    Configured,
    /// A bitstream unit became available. `bytes` is the encoded payload size.
    Encoded {
        bytes: usize,
        is_keyframe: bool,
        timestamp_ms: u64,
    },
    Stopped,
    Error(EncoderError),
}

// ---------------------------------------------------------------------------
// Encoder trait (pure-std)
// ---------------------------------------------------------------------------

/// Internal encode trait. Platform bindings and the engine interact through
/// this trait; the concrete backend (AMF) is selected at startup. Pure-std:
/// compiles under default features.
pub trait Encoder: Send + Sync {
    /// Configure the encoder with source/destination dimensions, framerate
    /// and target bitrate. Returns an error if already encoding.
    fn configure(
        &mut self,
        src_width: u32,
        src_height: u32,
        dst_width: u32,
        dst_height: u32,
        fps: u32,
        bitrate_bps: u32,
    ) -> Result<(), EncoderError>;

    /// Start encoding. Returns an error if not configured or already encoding.
    fn start(&mut self) -> Result<(), EncoderError>;

    /// Stop encoding. Safe to call when not encoding.
    fn stop(&mut self) -> Result<(), EncoderError>;

    /// Submit a raw frame for encoding. Returns bytes accepted or an error.
    fn encode_frame(
        &mut self,
        width: u32,
        height: u32,
        timestamp_ms: u64,
    ) -> Result<u32, EncoderError>;

    /// Poll for the next encoded event. Returns `None` while idle.
    fn poll_event(
        &mut self,
        cx: &mut Context<'_>,
    ) -> Poll<Option<Result<EncoderEvent, EncoderError>>>;

    /// Whether an encode session is active.
    fn is_encoding(&self) -> bool;
}

// ---------------------------------------------------------------------------
// Stub backend (always available, pure-std)
// ---------------------------------------------------------------------------

/// Stub encoder used when the `encode` feature is disabled (or on
/// non-Windows). Every operation returns `UnsupportedProfile`/`NotConfigured`
/// as appropriate. Keeps the rest of the engine compilable and testable
/// without the MSVC linker / Windows SDK / AMF headers.
pub struct StubEncoder;

impl StubEncoder {
    pub fn new() -> Self {
        StubEncoder
    }
}

impl Encoder for StubEncoder {
    fn configure(
        &mut self,
        _src_width: u32,
        _src_height: u32,
        _dst_width: u32,
        _dst_height: u32,
        _fps: u32,
        _bitrate_bps: u32,
    ) -> Result<(), EncoderError> {
        Err(EncoderError::UnsupportedProfile)
    }

    fn start(&mut self) -> Result<(), EncoderError> {
        Err(EncoderError::NotConfigured)
    }

    fn stop(&mut self) -> Result<(), EncoderError> {
        Err(EncoderError::NotEncoding)
    }

    fn encode_frame(
        &mut self,
        _width: u32,
        _height: u32,
        _timestamp_ms: u64,
    ) -> Result<u32, EncoderError> {
        Err(EncoderError::NotConfigured)
    }

    fn poll_event(
        &mut self,
        _cx: &mut Context<'_>,
    ) -> Poll<Option<Result<EncoderEvent, EncoderError>>> {
        Poll::Pending
    }

    fn is_encoding(&self) -> bool {
        false
    }
}

// ---------------------------------------------------------------------------
// AMF encoder skeleton (feature-gated, Windows only)
// ---------------------------------------------------------------------------

/// AMF H.264/HEVC encoder backend skeleton.
///
/// Real AMF SDK calls are not wired yet. The struct holds placeholder state
/// and the trait methods return stub results so the module compiles and the
/// FFI layer can be exercised on windows-latest CI.
#[cfg(all(feature = "encode", windows))]
pub struct AmfEncoder {
    configured: bool,
    encoding: bool,
    src_width: u32,
    src_height: u32,
    dst_width: u32,
    dst_height: u32,
}

#[cfg(all(feature = "encode", windows))]
impl AmfEncoder {
    pub fn new() -> Self {
        Self {
            configured: false,
            encoding: false,
            src_width: 0,
            src_height: 0,
            dst_width: 0,
            dst_height: 0,
        }
    }
}

#[cfg(all(feature = "encode", windows))]
impl Encoder for AmfEncoder {
    fn configure(
        &mut self,
        src_width: u32,
        src_height: u32,
        dst_width: u32,
        dst_height: u32,
        _fps: u32,
        _bitrate_bps: u32,
    ) -> Result<(), EncoderError> {
        // TODO: Create AMF context, create encoder component, set
        // AMF_VIDEO_ENCODER_USAGE, profile/level, rate control, target
        // bitrate, input/output surface formats.
        self.configured = true;
        self.src_width = src_width;
        self.src_height = src_height;
        self.dst_width = dst_width;
        self.dst_height = dst_height;
        Ok(())
    }

    fn start(&mut self) -> Result<(), EncoderError> {
        // TODO: Allocate input/output surfaces, start AMF session.
        if !self.configured {
            return Err(EncoderError::NotConfigured);
        }
        self.encoding = true;
        Ok(())
    }

    fn stop(&mut self) -> Result<(), EncoderError> {
        // TODO: Drain encoder, release surfaces, stop AMF session.
        if !self.encoding {
            return Err(EncoderError::NotEncoding);
        }
        self.encoding = false;
        Ok(())
    }

    fn encode_frame(
        &mut self,
        _width: u32,
        _height: u32,
        _timestamp_ms: u64,
    ) -> Result<u32, EncoderError> {
        // TODO: Map GPU texture to AMF surface, submit for encode.
        if !self.encoding {
            return Err(EncoderError::NotEncoding);
        }
        Ok(0)
    }

    fn poll_event(
        &mut self,
        _cx: &mut Context<'_>,
    ) -> Poll<Option<Result<EncoderEvent, EncoderError>>> {
        // TODO: Pop completed bitstream from AMF output, emit Encoded.
        Poll::Pending
    }

    fn is_encoding(&self) -> bool {
        self.encoding
    }
}

// ---------------------------------------------------------------------------
// Factory
// ---------------------------------------------------------------------------

#[cfg(all(feature = "encode", windows))]
mod amf {
    use super::*;

    pub fn create_encoder() -> Box<dyn Encoder> {
        Box::new(AmfEncoder::new())
    }
}

#[cfg(all(feature = "encode", windows))]
pub use amf::create_encoder;

/// Create the encoder backend. Defaults to AMF on Windows when the `encode`
/// feature is enabled; otherwise the stub.
#[cfg(not(all(feature = "encode", windows)))]
pub fn create_encoder() -> Box<dyn Encoder> {
    Box::new(StubEncoder::new())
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
    fn stub_encoder_rejects_when_feature_disabled() {
        // Under default (no-encode) features this is the only compiled path.
        let mut e = StubEncoder::new();
        assert!(!e.is_encoding());
        assert_eq!(
            e.configure(1920, 1080, 1920, 1080, 60, 6_000_000),
            Err(EncoderError::UnsupportedProfile)
        );
        assert_eq!(e.start(), Err(EncoderError::NotConfigured));
        assert_eq!(e.stop(), Err(EncoderError::NotEncoding));
    }

    #[test]
    fn stub_encoder_poll_pending() {
        let mut e = StubEncoder::new();
        let waker = noop_waker();
        let mut cx = Context::from_waker(&waker);
        assert_eq!(e.poll_event(&mut cx), Poll::Pending);
    }
}
