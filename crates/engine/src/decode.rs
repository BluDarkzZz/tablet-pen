//! Hardware video decode for Gate B vertical slice.
//!
//! Pure-std surface (the `Decoder` trait, error/event types, stub backend)
//! compiles under default features without the MSVC linker. The MediaCodec
//! decoder backend is a skeleton behind `#[cfg(all(feature = "decode",
//! android))]` targeting Android per DECISIONS.md; it is exercised by CI on
//! Android. Real JNI / NDK / MediaCodec calls are intentionally not wired yet
//! — Surface presentation and real MediaCodec integration are left for later
//! slices.

use std::task::{Context, Poll};

// ---------------------------------------------------------------------------
// Error / Event
// ---------------------------------------------------------------------------

/// Error returned by the decode layer. Never contains secrets.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum DecoderError {
    NotInitialized,
    UnsupportedProfile,
    NotConfigured,
    DecodeFailed,
    NotDecoding,
}

/// Event produced by a decode session.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum DecoderEvent {
    Configured,
    /// A decoded frame became available. `width`/`height` are the frame
    /// dimensions in pixels; `timestamp_ms` is the presentation timestamp.
    Decoded {
        width: u32,
        height: u32,
        timestamp_ms: u64,
    },
    Stopped,
    Error(DecoderError),
}

// ---------------------------------------------------------------------------
// Decoder trait (pure-std)
// ---------------------------------------------------------------------------

/// Internal decode trait. Platform bindings and the engine interact through
/// this trait; the concrete backend (MediaCodec) is selected at startup.
/// Pure-std: compiles under default features.
pub trait Decoder: Send + Sync {
    /// Configure the decoder with source dimensions, target surface
    /// dimensions, codec profile and frame rate. Returns an error if already
    /// decoding.
    fn configure(
        &mut self,
        src_width: u32,
        src_height: u32,
        dst_width: u32,
        dst_height: u32,
        codec: u32,
        fps: u32,
    ) -> Result<(), DecoderError>;

    /// Start decoding. Returns an error if not configured or already decoding.
    fn start(&mut self) -> Result<(), DecoderError>;

    /// Stop decoding. Safe to call when not decoding.
    fn stop(&mut self) -> Result<(), DecoderError>;

    /// Submit an encoded frame for decoding. Returns bytes consumed or an error.
    fn submit_frame(
        &mut self,
        width: u32,
        height: u32,
        timestamp_ms: u64,
    ) -> Result<u32, DecoderError>;

    /// Poll for the next decoded event. Returns `None` while idle.
    fn poll_event(
        &mut self,
        cx: &mut Context<'_>,
    ) -> Poll<Option<Result<DecoderEvent, DecoderError>>>;

    /// Whether a decode session is active.
    fn is_decoding(&self) -> bool;
}

// ---------------------------------------------------------------------------
// Stub backend (always available, pure-std)
// ---------------------------------------------------------------------------

/// Stub decoder used when the `decode` feature is disabled (or on
/// non-Android). Every operation returns `UnsupportedProfile`/`NotConfigured`
/// as appropriate. Keeps the rest of the engine compilable and testable
/// without the NDK / MediaCodec headers.
pub struct StubDecoder;

impl StubDecoder {
    pub fn new() -> Self {
        StubDecoder
    }
}

impl Decoder for StubDecoder {
    fn configure(
        &mut self,
        _src_width: u32,
        _src_height: u32,
        _dst_width: u32,
        _dst_height: u32,
        _codec: u32,
        _fps: u32,
    ) -> Result<(), DecoderError> {
        Err(DecoderError::UnsupportedProfile)
    }

    fn start(&mut self) -> Result<(), DecoderError> {
        Err(DecoderError::NotConfigured)
    }

    fn stop(&mut self) -> Result<(), DecoderError> {
        Err(DecoderError::NotDecoding)
    }

    fn submit_frame(
        &mut self,
        _width: u32,
        _height: u32,
        _timestamp_ms: u64,
    ) -> Result<u32, DecoderError> {
        Err(DecoderError::NotConfigured)
    }

    fn poll_event(
        &mut self,
        _cx: &mut Context<'_>,
    ) -> Poll<Option<Result<DecoderEvent, DecoderError>>> {
        Poll::Pending
    }

    fn is_decoding(&self) -> bool {
        false
    }
}

// ---------------------------------------------------------------------------
// MediaCodec decoder skeleton (feature-gated, Android only)
// ---------------------------------------------------------------------------

/// MediaCodec decoder backend skeleton.
///
/// Real JNI / NDK / MediaCodec calls are not wired yet. The struct holds
/// placeholder state and the trait methods return stub results so the module
/// compiles and the FFI layer can be exercised on Android CI.
#[cfg(all(feature = "decode", target_os = "android"))]
pub struct MediaCodecDecoder {
    configured: bool,
    decoding: bool,
    src_width: u32,
    src_height: u32,
    dst_width: u32,
    dst_height: u32,
}

#[cfg(all(feature = "decode", target_os = "android"))]
impl MediaCodecDecoder {
    pub fn new() -> Self {
        Self {
            configured: false,
            decoding: false,
            src_width: 0,
            src_height: 0,
            dst_width: 0,
            dst_height: 0,
        }
    }
}

#[cfg(all(feature = "decode", target_os = "android"))]
impl Decoder for MediaCodecDecoder {
    fn configure(
        &mut self,
        src_width: u32,
        src_height: u32,
        dst_width: u32,
        dst_height: u32,
        _codec: u32,
        _fps: u32,
    ) -> Result<(), DecoderError> {
        // TODO: Create MediaCodec, configure with mime type, profile/level,
        // color format, input/output surfaces.
        self.configured = true;
        self.src_width = src_width;
        self.src_height = src_height;
        self.dst_width = dst_width;
        self.dst_height = dst_height;
        Ok(())
    }

    fn start(&mut self) -> Result<(), DecoderError> {
        // TODO: Start MediaCodec, signal input/output buffers.
        if !self.configured {
            return Err(DecoderError::NotConfigured);
        }
        self.decoding = true;
        Ok(())
    }

    fn stop(&mut self) -> Result<(), DecoderError> {
        // TODO: Stop MediaCodec, release buffers and surfaces.
        if !self.decoding {
            return Err(DecoderError::NotDecoding);
        }
        self.decoding = false;
        Ok(())
    }

    fn submit_frame(
        &mut self,
        _width: u32,
        _height: u32,
        _timestamp_ms: u64,
    ) -> Result<u32, DecoderError> {
        // TODO: Dequeue input buffer, feed encoded data to MediaCodec.
        if !self.decoding {
            return Err(DecoderError::NotDecoding);
        }
        Ok(0)
    }

    fn poll_event(
        &mut self,
        _cx: &mut Context<'_>,
    ) -> Poll<Option<Result<DecoderEvent, DecoderError>>> {
        // TODO: Dequeue output buffer, render to Surface, emit Decoded.
        Poll::Pending
    }

    fn is_decoding(&self) -> bool {
        self.decoding
    }
}

// ---------------------------------------------------------------------------
// Factory
// ---------------------------------------------------------------------------

#[cfg(all(feature = "decode", target_os = "android"))]
mod mediacodec {
    use super::*;

    pub fn create_decoder() -> Box<dyn Decoder> {
        Box::new(MediaCodecDecoder::new())
    }
}

#[cfg(all(feature = "decode", target_os = "android"))]
pub use mediacodec::create_decoder;

/// Create the decoder backend. Defaults to MediaCodec on Android when the
/// `decode` feature is enabled; otherwise the stub.
#[cfg(not(all(feature = "decode", target_os = "android")))]
pub fn create_decoder() -> Box<dyn Decoder> {
    Box::new(StubDecoder::new())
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
    fn stub_decoder_rejects_when_feature_disabled() {
        // Under default (no-decode) features this is the only compiled path.
        let mut d = StubDecoder::new();
        assert!(!d.is_decoding());
        assert_eq!(
            d.configure(1920, 1080, 1920, 1080, 0, 60),
            Err(DecoderError::UnsupportedProfile)
        );
        assert_eq!(d.start(), Err(DecoderError::NotConfigured));
        assert_eq!(d.stop(), Err(DecoderError::NotDecoding));
    }

    #[test]
    fn stub_decoder_poll_pending() {
        let mut d = StubDecoder::new();
        let waker = noop_waker();
        let mut cx = Context::from_waker(&waker);
        assert_eq!(d.poll_event(&mut cx), Poll::Pending);
    }
}
