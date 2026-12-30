//! Stable C ABI boundary between the Rust engine and native platform clients.
//!
//! Gate B: exports the transport connect/send/receive surface, the media
//! pipeline (submit captured frame / pull next frame for decode), and the
//! stylus-input injection callback. Platform bindings (JNI on Android, C ABI
//! on Windows, XCFramework on iPadOS) drive these exports.
//!
//! All exported functions return a `TpenError` and never unwind across FFI.
//! Stubs return `NotInitialized` until the platform binding wires real state.
//!
//! The tokio-based async connect/disconnect/poll paths are behind
//! `#[cfg(feature = "transport")]` because tokio (and its build-script deps)
//! need the MSVC linker, which is unavailable locally. Under default features
//! those calls return `TransportFailed`.

use crate::capture::{create_capture, Capture, CaptureError, CaptureEvent};
use crate::decode::{create_decoder, Decoder, DecoderError, DecoderEvent};
use crate::discovery::TransportType;
use crate::encode::{create_encoder, Encoder, EncoderError, EncoderEvent};
use crate::input_injector::{create_input_injector, InputInjector, InputInjectorError};
use crate::streaming::{EncodedFrame, MediaPipeline};
use crate::telemetry::Stats;
use crate::transport::{create_transport, PeerAddr, Transport, TransportError, TransportEvent};
use std::collections::HashMap;
use std::ffi::CStr;
use std::os::raw::{c_char, c_int, c_void};
use std::ptr;
use std::sync::{Mutex, OnceLock};
use std::task::{Context, Poll};

// ---------------------------------------------------------------------------
// Error
// ---------------------------------------------------------------------------

#[repr(C)]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum TpenError {
    Ok = 0,
    InvalidArgument = 1,
    NotInitialized = 2,
    TransportFailed = 3,
    AuthFailed = 4,
}

impl From<TransportError> for TpenError {
    fn from(e: TransportError) -> Self {
        match e {
            TransportError::AuthFailed | TransportError::CertificateMismatch => {
                TpenError::AuthFailed
            }
            TransportError::NotConnected | TransportError::ConnectionRefused => {
                TpenError::TransportFailed
            }
            _ => TpenError::TransportFailed,
        }
    }
}

impl From<CaptureError> for TpenError {
    fn from(e: CaptureError) -> Self {
        match e {
            CaptureError::NotInitialized => TpenError::NotInitialized,
            CaptureError::Unavailable => TpenError::TransportFailed,
            CaptureError::DuplicationFailed | CaptureError::FrameTimeout => {
                TpenError::TransportFailed
            }
            CaptureError::NotCapturing => TpenError::TransportFailed,
        }
    }
}

impl From<EncoderError> for TpenError {
    fn from(e: EncoderError) -> Self {
        match e {
            EncoderError::NotInitialized => TpenError::NotInitialized,
            EncoderError::UnsupportedProfile => TpenError::TransportFailed,
            EncoderError::NotConfigured | EncoderError::EncodeFailed => TpenError::TransportFailed,
            EncoderError::NotEncoding => TpenError::TransportFailed,
        }
    }
}

impl From<DecoderError> for TpenError {
    fn from(e: DecoderError) -> Self {
        match e {
            DecoderError::NotInitialized => TpenError::NotInitialized,
            DecoderError::UnsupportedProfile => TpenError::TransportFailed,
            DecoderError::NotConfigured | DecoderError::DecodeFailed => TpenError::TransportFailed,
            DecoderError::NotDecoding => TpenError::TransportFailed,
        }
    }
}

impl From<InputInjectorError> for TpenError {
    fn from(e: InputInjectorError) -> Self {
        match e {
            InputInjectorError::NotInitialized => TpenError::NotInitialized,
            InputInjectorError::UnsupportedProfile => TpenError::TransportFailed,
            InputInjectorError::InjectionFailed => TpenError::TransportFailed,
            InputInjectorError::NotActive => TpenError::TransportFailed,
        }
    }
}

// ---------------------------------------------------------------------------
// Config
// ---------------------------------------------------------------------------

#[repr(C)]
#[derive(Debug, Clone, Copy)]
pub struct TpenConfig {
    pub width: u32,
    pub height: u32,
    pub fps: u32,
    pub bitrate_bps: u32,
    /// Transport mode: 0 = Auto, 1 = USB only, 2 = Wi-Fi only.
    pub transport_mode: c_int,
    /// Encoded frame width (source crop width), may differ from display width.
    pub encoded_width: u32,
    /// Encoded frame height (source crop height), may differ from display height.
    pub encoded_height: u32,
}

impl Default for TpenConfig {
    fn default() -> Self {
        TpenConfig {
            width: 1280,
            height: 720,
            fps: 60,
            bitrate_bps: 6_000_000,
            transport_mode: 0,
            encoded_width: 1280,
            encoded_height: 720,
        }
    }
}

// ---------------------------------------------------------------------------
// Handle registry (type-erased, enum-based so downcasting is safe)
// ---------------------------------------------------------------------------

pub type SessionHandle = *mut c_void;
pub type TransportHandle = *mut c_void;
pub type PipelineHandle = *mut c_void;
pub type CaptureHandle = *mut c_void;
pub type DecoderHandle = *mut c_void;
pub type EncoderHandle = *mut c_void;
pub type InputInjectorHandle = *mut c_void;

enum HandleEntry {
    Session(()),
    Transport(Box<dyn Transport>),
    Pipeline(Box<MediaPipeline>),
    Capture(Box<dyn Capture>),
    Decoder(Box<dyn Decoder>),
    Encoder(Box<dyn Encoder>),
    InputInjector(Box<dyn InputInjector>),
}

static HANDLES: OnceLock<Mutex<HashMap<u64, HandleEntry>>> = OnceLock::new();

fn handles() -> &'static Mutex<HashMap<u64, HandleEntry>> {
    HANDLES.get_or_init(|| Mutex::new(HashMap::new()))
}

fn register_handle(entry: HandleEntry) -> u64 {
    let id = {
        let mut next = next_id().lock().unwrap();
        let id = *next;
        *next += 1;
        id
    };
    handles().lock().unwrap().insert(id, entry);
    id
}

fn remove_handle(id: u64) {
    handles().lock().unwrap().remove(&id);
}

static NEXT_ID: OnceLock<Mutex<u64>> = OnceLock::new();

fn next_id() -> &'static Mutex<u64> {
    NEXT_ID.get_or_init(|| Mutex::new(1))
}

fn with_handle_mut<F, R>(id: u64, f: F) -> Option<R>
where
    F: FnOnce(&mut HandleEntry) -> R,
{
    handles().lock().unwrap().get_mut(&id).map(f)
}

// ---------------------------------------------------------------------------
// Version
// ---------------------------------------------------------------------------

/// Return the engine protocol version string (UTF-8, NUL-terminated).
/// The returned pointer is valid for the lifetime of the process.
#[no_mangle]
pub extern "C" fn tpen_version() -> *const u8 {
    b"tablet-pen-engine 1.0.0-alpha.1\0".as_ptr()
}

// ---------------------------------------------------------------------------
// Session
// ---------------------------------------------------------------------------

/// Create a new engine session handle. Returns an opaque pointer or null on
/// failure. The caller owns the handle and must call tpen_destroy.
#[no_mangle]
pub extern "C" fn tpen_create() -> *mut c_void {
    match std::panic::catch_unwind(|| {
        let id = register_handle(HandleEntry::Session(()));
        id as *mut c_void
    }) {
        Ok(ptr) => ptr,
        Err(_) => ptr::null_mut(),
    }
}

/// Destroy an engine session handle previously returned by tpen_create.
/// Safe to call with null.
#[no_mangle]
pub extern "C" fn tpen_destroy(handle: *mut c_void) {
    let _ = std::panic::catch_unwind(|| {
        if !handle.is_null() {
            remove_handle(handle as u64);
        }
    });
}

// ---------------------------------------------------------------------------
// Transport
// ---------------------------------------------------------------------------

/// Peer address for transport connection. Serial + transport type identify
/// the peer; `address` is the Wi-Fi IPv4 socket address (IP:port) when
/// known, or null when USB-only.
#[repr(C)]
pub struct TpenPeerAddr {
    pub serial: *const c_char,
    pub serial_len: u32,
    pub transport_type: c_int, // 0 = USB, 1 = Wi-Fi
    pub address: *const c_char,
    pub address_len: u32,
}

/// Create a transport handle. Returns null on failure.
#[no_mangle]
pub extern "C" fn tpen_transport_create() -> TransportHandle {
    match std::panic::catch_unwind(|| match create_transport() {
        Ok(t) => register_handle(HandleEntry::Transport(t)) as *mut c_void,
        Err(_) => ptr::null_mut(),
    }) {
        Ok(p) => p,
        Err(_) => ptr::null_mut(),
    }
}

/// Destroy a transport handle.
#[no_mangle]
pub extern "C" fn tpen_transport_destroy(handle: TransportHandle) {
    let _ = std::panic::catch_unwind(|| {
        if !handle.is_null() {
            remove_handle(handle as u64);
        }
    });
}

/// Connect the transport to a peer. Returns TpenError::Ok on success.
#[no_mangle]
pub extern "C" fn tpen_transport_connect(
    handle: TransportHandle,
    peer: *const TpenPeerAddr,
) -> TpenError {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() || peer.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        let p = unsafe { &*peer };
        let serial = unsafe { CStr::from_ptr(p.serial) }
            .to_string_lossy()
            .into_owned();
        let transport_type = if p.transport_type == 1 {
            TransportType::Wifi
        } else {
            TransportType::Usb
        };
        let address = if p.address.is_null() || p.address_len == 0 {
            None
        } else {
            let addr_str = unsafe { CStr::from_ptr(p.address) }
                .to_string_lossy()
                .into_owned();
            addr_str.parse().ok()
        };
        let peer_addr = PeerAddr {
            serial,
            transport: transport_type,
            address,
        };

        #[cfg(feature = "transport")]
        {
            with_handle_mut(handle as u64, |entry| match entry {
                HandleEntry::Transport(transport) => {
                    let rt = match tokio::runtime::Runtime::new() {
                        Ok(rt) => rt,
                        Err(_) => return Err(TpenError::TransportFailed),
                    };
                    rt.block_on(transport.connect(peer_addr))
                        .map_err(Into::into)
                }
                _ => Err(TpenError::NotInitialized),
            })
            .unwrap_or(Err(TpenError::NotInitialized))
        }
        #[cfg(not(feature = "transport"))]
        {
            let _ = (handle, peer_addr);
            Err(TpenError::TransportFailed) // tokio not linked locally
        }
    });
    match r {
        Ok(Ok(())) => TpenError::Ok,
        Ok(Err(e)) => e,
        Err(_) => TpenError::TransportFailed,
    }
}

/// Send a payload on the given logical stream (0=control/input, 1=video,
/// 2+=media datagrams on QUIC). Returns bytes accepted.
#[no_mangle]
pub extern "C" fn tpen_transport_send(
    handle: TransportHandle,
    stream: c_int,
    payload: *const u8,
    len: u32,
) -> u32 {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() || (payload.is_null() && len > 0) {
            return 0;
        }
        let data = unsafe { std::slice::from_raw_parts(payload, len as usize) }.to_vec();
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Transport(transport) => {
                #[cfg(feature = "transport")]
                {
                    let rt = match tokio::runtime::Runtime::new() {
                        Ok(rt) => rt,
                        Err(_) => return 0,
                    };
                    rt.block_on(transport.send(stream as u8, data)).unwrap_or(0)
                }
                #[cfg(not(feature = "transport"))]
                {
                    let _ = (transport, stream, data);
                    0
                }
            }
            _ => 0,
        })
        .unwrap_or(0)
    });
    match r {
        Ok(n) => n,
        Err(_) => 0,
    }
}

/// Poll for the next transport event. Writes the event kind into `out_kind`
/// and, for DataReceived, copies up to `out_cap` bytes into `out_buf`,
/// returning the actual byte count. Returns 0 when no event is pending,
/// -1 on error.
#[no_mangle]
pub extern "C" fn tpen_transport_poll(
    handle: TransportHandle,
    out_kind: *mut c_int,
    out_buf: *mut u8,
    out_cap: u32,
) -> i32 {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() || out_kind.is_null() {
            return -1;
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Transport(transport) => {
                // No-op waker: poll_event only needs a Context to return
                // Pending/Ready.
                let waker = noop_waker();
                let mut cx = Context::from_waker(&waker);
                match transport.poll_event(&mut cx) {
                    Poll::Ready(Some(Ok(event))) => {
                        unsafe {
                            *out_kind = match event {
                                TransportEvent::Connected(_) => 1,
                                TransportEvent::Disconnected(_) => 2,
                                TransportEvent::DataReceived(_) => 3,
                                TransportEvent::Error(_) => 4,
                            } as c_int;
                        }
                        if let TransportEvent::DataReceived(payload) = event {
                            let n = payload.len().min(out_cap as usize);
                            unsafe {
                                ptr::copy_nonoverlapping(payload.as_ptr(), out_buf, n);
                            }
                            return n as i32;
                        }
                        0
                    }
                    Poll::Ready(Some(Err(_))) => {
                        unsafe {
                            *out_kind = 4;
                        }
                        -1
                    }
                    Poll::Ready(None) | Poll::Pending => 0,
                }
            }
            _ => 0,
        })
        .unwrap_or(0)
    });
    match r {
        Ok(n) => n,
        Err(_) => -1,
    }
}

/// Disconnect the transport gracefully.
#[no_mangle]
pub extern "C" fn tpen_transport_disconnect(handle: TransportHandle) -> TpenError {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }

        #[cfg(feature = "transport")]
        {
            with_handle_mut(handle as u64, |entry| match entry {
                HandleEntry::Transport(transport) => {
                    let rt = match tokio::runtime::Runtime::new() {
                        Ok(rt) => rt,
                        Err(_) => return Err(TpenError::TransportFailed),
                    };
                    rt.block_on(transport.disconnect()).map_err(Into::into)
                }
                _ => Err(TpenError::NotInitialized),
            })
            .unwrap_or(Err(TpenError::NotInitialized))
        }
        #[cfg(not(feature = "transport"))]
        {
            let _ = handle;
            Err(TpenError::TransportFailed)
        }
    });
    match r {
        Ok(Ok(())) => TpenError::Ok,
        Ok(Err(e)) => e,
        Err(_) => TpenError::TransportFailed,
    }
}

// ---------------------------------------------------------------------------
// Screen capture
// ---------------------------------------------------------------------------

/// Create a capture handle. Returns null on failure.
#[no_mangle]
pub extern "C" fn tpen_capture_create() -> CaptureHandle {
    match std::panic::catch_unwind(|| {
        let c = create_capture();
        register_handle(HandleEntry::Capture(c)) as *mut c_void
    }) {
        Ok(p) => p,
        Err(_) => ptr::null_mut(),
    }
}

/// Destroy a capture handle. Safe to call with null.
#[no_mangle]
pub extern "C" fn tpen_capture_destroy(handle: CaptureHandle) {
    let _ = std::panic::catch_unwind(|| {
        if !handle.is_null() {
            remove_handle(handle as u64);
        }
    });
}

/// Start capturing the primary monitor. Returns TpenError::Ok on success.
#[no_mangle]
pub extern "C" fn tpen_capture_start(handle: CaptureHandle) -> TpenError {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Capture(capture) => capture.start().map_err(Into::into),
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(e) => match e {
            Ok(()) => TpenError::Ok,
            Err(e2) => e2,
        },
        Err(_) => TpenError::TransportFailed,
    }
}

/// Stop capturing. Safe to call when not capturing.
#[no_mangle]
pub extern "C" fn tpen_capture_stop(handle: CaptureHandle) -> TpenError {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Capture(capture) => capture.stop().map_err(Into::into),
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(e) => match e {
            Ok(()) => TpenError::Ok,
            Err(e2) => e2,
        },
        Err(_) => TpenError::TransportFailed,
    }
}

/// Poll for the next capture event. Writes the event kind into `out_kind`;
/// for FrameCaptured, writes width (u32 LE) and height (u32 LE) into `out_buf`
/// when `out_cap >= 8`, returning the byte count. Returns 0 when no event is
/// pending, -1 on error.
#[no_mangle]
pub extern "C" fn tpen_capture_poll(
    handle: CaptureHandle,
    out_kind: *mut c_int,
    out_buf: *mut u8,
    out_cap: u32,
) -> i32 {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() || out_kind.is_null() {
            return -1;
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Capture(capture) => {
                let waker = noop_waker();
                let mut cx = Context::from_waker(&waker);
                match capture.poll_event(&mut cx) {
                    Poll::Ready(Some(Ok(event))) => {
                        unsafe {
                            *out_kind = match event {
                                CaptureEvent::Started => 1,
                                CaptureEvent::Stopped => 2,
                                CaptureEvent::FrameCaptured { .. } => 3,
                                CaptureEvent::Error(_) => 4,
                            } as c_int;
                        }
                        if let CaptureEvent::FrameCaptured { width, height, .. } = event {
                            if out_cap as usize >= 8 {
                                unsafe {
                                    let wbytes = width.to_le_bytes();
                                    ptr::copy_nonoverlapping(wbytes.as_ptr(), out_buf, 4);
                                    let hbytes = height.to_le_bytes();
                                    ptr::copy_nonoverlapping(hbytes.as_ptr(), out_buf.add(4), 4);
                                }
                                return 8;
                            }
                        }
                        0
                    }
                    Poll::Ready(Some(Err(_))) => {
                        unsafe {
                            *out_kind = 4;
                        }
                        -1
                    }
                    Poll::Ready(None) | Poll::Pending => 0,
                }
            }
            _ => 0,
        })
        .unwrap_or(0)
    });
    match r {
        Ok(n) => n,
        Err(_) => -1,
    }
}

/// Whether a capture session is active. Returns 1 if capturing, 0 otherwise.
#[no_mangle]
pub extern "C" fn tpen_capture_is_capturing(handle: CaptureHandle) -> c_int {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Capture(capture) => {
                if capture.is_capturing() {
                    Ok(1)
                } else {
                    Ok(0)
                }
            }
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(n) => n.unwrap_or(0),
        Err(_) => 0,
    }
}

// ---------------------------------------------------------------------------
// Hardware encode
// ---------------------------------------------------------------------------

/// Create an encoder handle. Returns null on failure.
#[no_mangle]
pub extern "C" fn tpen_encoder_create() -> EncoderHandle {
    match std::panic::catch_unwind(|| {
        let e = create_encoder();
        register_handle(HandleEntry::Encoder(e)) as *mut c_void
    }) {
        Ok(p) => p,
        Err(_) => ptr::null_mut(),
    }
}

/// Destroy an encoder handle. Safe to call with null.
#[no_mangle]
pub extern "C" fn tpen_encoder_destroy(handle: EncoderHandle) {
    let _ = std::panic::catch_unwind(|| {
        if !handle.is_null() {
            remove_handle(handle as u64);
        }
    });
}

/// Configure the encoder with source/destination dimensions, framerate and
/// bitrate. Returns TpenError::Ok on success.
#[no_mangle]
pub extern "C" fn tpen_encoder_configure(
    handle: EncoderHandle,
    src_width: u32,
    src_height: u32,
    dst_width: u32,
    dst_height: u32,
    fps: u32,
    bitrate_bps: u32,
) -> TpenError {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Encoder(encoder) => encoder
                .configure(
                    src_width,
                    src_height,
                    dst_width,
                    dst_height,
                    fps,
                    bitrate_bps,
                )
                .map_err(Into::into),
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(e) => match e {
            Ok(()) => TpenError::Ok,
            Err(e2) => e2,
        },
        Err(_) => TpenError::TransportFailed,
    }
}

/// Start encoding. Returns TpenError::Ok on success.
#[no_mangle]
pub extern "C" fn tpen_encoder_start(handle: EncoderHandle) -> TpenError {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Encoder(encoder) => encoder.start().map_err(Into::into),
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(e) => match e {
            Ok(()) => TpenError::Ok,
            Err(e2) => e2,
        },
        Err(_) => TpenError::TransportFailed,
    }
}

/// Stop encoding. Safe to call when not encoding.
#[no_mangle]
pub extern "C" fn tpen_encoder_stop(handle: EncoderHandle) -> TpenError {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Encoder(encoder) => encoder.stop().map_err(Into::into),
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(e) => match e {
            Ok(()) => TpenError::Ok,
            Err(e2) => e2,
        },
        Err(_) => TpenError::TransportFailed,
    }
}

/// Submit a raw frame for encoding. Returns bytes accepted, or 0 if not
/// encoding.
#[no_mangle]
pub extern "C" fn tpen_encoder_encode_frame(
    handle: EncoderHandle,
    width: u32,
    height: u32,
    timestamp_ms: u64,
) -> u32 {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Ok(0);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Encoder(encoder) => encoder.encode_frame(width, height, timestamp_ms),
            _ => Err(EncoderError::NotInitialized),
        })
        .unwrap_or(Err(EncoderError::NotInitialized))
    });
    match r {
        Ok(e) => match e {
            Ok(n) => n,
            Err(_) => 0,
        },
        Err(_) => 0,
    }
}

/// Poll for the next encode event. Writes the event kind into `out_kind`;
/// for Encoded, writes bytes (u32 LE), is_keyframe (u32 LE) and timestamp_ms
/// (u64 LE) into `out_buf` when `out_cap >= 16`, returning the byte count.
/// Returns 0 when no event is pending, -1 on error.
#[no_mangle]
pub extern "C" fn tpen_encoder_poll(
    handle: EncoderHandle,
    out_kind: *mut c_int,
    out_buf: *mut u8,
    out_cap: u32,
) -> i32 {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() || out_kind.is_null() {
            return -1;
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Encoder(encoder) => {
                let waker = noop_waker();
                let mut cx = Context::from_waker(&waker);
                match encoder.poll_event(&mut cx) {
                    Poll::Ready(Some(Ok(event))) => {
                        unsafe {
                            *out_kind = match event {
                                EncoderEvent::Configured => 1,
                                EncoderEvent::Encoded { .. } => 2,
                                EncoderEvent::Stopped => 3,
                                EncoderEvent::Error(_) => 4,
                            } as c_int;
                        }
                        if let EncoderEvent::Encoded {
                            bytes,
                            is_keyframe,
                            timestamp_ms,
                        } = event
                        {
                            if out_cap as usize >= 16 {
                                unsafe {
                                    let bbytes = (bytes as u32).to_le_bytes();
                                    ptr::copy_nonoverlapping(bbytes.as_ptr(), out_buf, 4);
                                    let kbytes =
                                        if is_keyframe { 1u32 } else { 0u32 }.to_le_bytes();
                                    ptr::copy_nonoverlapping(kbytes.as_ptr(), out_buf.add(4), 4);
                                    let tbytes = timestamp_ms.to_le_bytes();
                                    ptr::copy_nonoverlapping(tbytes.as_ptr(), out_buf.add(8), 8);
                                }
                                return 16;
                            }
                        }
                        0
                    }
                    Poll::Ready(Some(Err(_))) => {
                        unsafe {
                            *out_kind = 4;
                        }
                        -1
                    }
                    Poll::Ready(None) | Poll::Pending => 0,
                }
            }
            _ => 0,
        })
        .unwrap_or(0)
    });
    match r {
        Ok(n) => n,
        Err(_) => -1,
    }
}

/// Whether an encode session is active. Returns 1 if encoding, 0 otherwise.
#[no_mangle]
pub extern "C" fn tpen_encoder_is_encoding(handle: EncoderHandle) -> c_int {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Encoder(encoder) => {
                if encoder.is_encoding() {
                    Ok(1)
                } else {
                    Ok(0)
                }
            }
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(n) => n.unwrap_or(0),
        Err(_) => 0,
    }
}

// ---------------------------------------------------------------------------
// Hardware decode
// ---------------------------------------------------------------------------

/// Create a decoder handle. Returns null on failure.
#[no_mangle]
pub extern "C" fn tpen_decoder_create() -> DecoderHandle {
    match std::panic::catch_unwind(|| {
        let d = create_decoder();
        register_handle(HandleEntry::Decoder(d)) as *mut c_void
    }) {
        Ok(p) => p,
        Err(_) => ptr::null_mut(),
    }
}

/// Destroy a decoder handle. Safe to call with null.
#[no_mangle]
pub extern "C" fn tpen_decoder_destroy(handle: DecoderHandle) {
    let _ = std::panic::catch_unwind(|| {
        if !handle.is_null() {
            remove_handle(handle as u64);
        }
    });
}

/// Configure the decoder with source/destination dimensions, codec and
/// framerate. Returns TpenError::Ok on success.
#[no_mangle]
pub extern "C" fn tpen_decoder_configure(
    handle: DecoderHandle,
    src_width: u32,
    src_height: u32,
    dst_width: u32,
    dst_height: u32,
    codec: u32,
    fps: u32,
) -> TpenError {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Decoder(decoder) => decoder
                .configure(src_width, src_height, dst_width, dst_height, codec, fps)
                .map_err(Into::into),
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(e) => match e {
            Ok(()) => TpenError::Ok,
            Err(e2) => e2,
        },
        Err(_) => TpenError::TransportFailed,
    }
}

/// Start decoding. Returns TpenError::Ok on success.
#[no_mangle]
pub extern "C" fn tpen_decoder_start(handle: DecoderHandle) -> TpenError {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Decoder(decoder) => decoder.start().map_err(Into::into),
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(e) => match e {
            Ok(()) => TpenError::Ok,
            Err(e2) => e2,
        },
        Err(_) => TpenError::TransportFailed,
    }
}

/// Stop decoding. Safe to call when not decoding.
#[no_mangle]
pub extern "C" fn tpen_decoder_stop(handle: DecoderHandle) -> TpenError {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Decoder(decoder) => decoder.stop().map_err(Into::into),
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(e) => match e {
            Ok(()) => TpenError::Ok,
            Err(e2) => e2,
        },
        Err(_) => TpenError::TransportFailed,
    }
}

/// Submit an encoded frame for decoding. Returns bytes consumed, or 0 if not
/// decoding.
#[no_mangle]
pub extern "C" fn tpen_decoder_submit_frame(
    handle: DecoderHandle,
    width: u32,
    height: u32,
    timestamp_ms: u64,
) -> u32 {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Ok(0);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Decoder(decoder) => decoder.submit_frame(width, height, timestamp_ms),
            _ => Err(DecoderError::NotInitialized),
        })
        .unwrap_or(Err(DecoderError::NotInitialized))
    });
    match r {
        Ok(e) => match e {
            Ok(n) => n,
            Err(_) => 0,
        },
        Err(_) => 0,
    }
}

/// Poll for the next decode event. Writes the event kind into `out_kind`;
/// for Decoded, writes width (u32 LE), height (u32 LE) and timestamp_ms (u64
/// LE) into `out_buf` when `out_cap >= 16`, returning the byte count.
/// Returns 0 when no event is pending, -1 on error.
#[no_mangle]
pub extern "C" fn tpen_decoder_poll(
    handle: DecoderHandle,
    out_kind: *mut c_int,
    out_buf: *mut u8,
    out_cap: u32,
) -> i32 {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() || out_kind.is_null() {
            return -1;
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Decoder(decoder) => {
                let waker = noop_waker();
                let mut cx = Context::from_waker(&waker);
                match decoder.poll_event(&mut cx) {
                    Poll::Ready(Some(Ok(event))) => {
                        unsafe {
                            *out_kind = match event {
                                DecoderEvent::Configured => 1,
                                DecoderEvent::Decoded { .. } => 2,
                                DecoderEvent::Stopped => 3,
                                DecoderEvent::Error(_) => 4,
                            } as c_int;
                        }
                        if let DecoderEvent::Decoded {
                            width,
                            height,
                            timestamp_ms,
                        } = event
                        {
                            if out_cap as usize >= 16 {
                                unsafe {
                                    let wbytes = width.to_le_bytes();
                                    ptr::copy_nonoverlapping(wbytes.as_ptr(), out_buf, 4);
                                    let hbytes = height.to_le_bytes();
                                    ptr::copy_nonoverlapping(hbytes.as_ptr(), out_buf.add(4), 4);
                                    let tbytes = timestamp_ms.to_le_bytes();
                                    ptr::copy_nonoverlapping(tbytes.as_ptr(), out_buf.add(8), 8);
                                }
                                return 16;
                            }
                        }
                        0
                    }
                    Poll::Ready(Some(Err(_))) => {
                        unsafe {
                            *out_kind = 4;
                        }
                        -1
                    }
                    Poll::Ready(None) | Poll::Pending => 0,
                }
            }
            _ => 0,
        })
        .unwrap_or(0)
    });
    match r {
        Ok(n) => n,
        Err(_) => -1,
    }
}

/// Whether a decode session is active. Returns 1 if decoding, 0 otherwise.
#[no_mangle]
pub extern "C" fn tpen_decoder_is_decoding(handle: DecoderHandle) -> c_int {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Decoder(decoder) => {
                if decoder.is_decoding() {
                    Ok(1)
                } else {
                    Ok(0)
                }
            }
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(n) => n.unwrap_or(0),
        Err(_) => 0,
    }
}

// ---------------------------------------------------------------------------
// Stylus input injection back to Windows
// ---------------------------------------------------------------------------

/// Create an input-injector handle. Returns null on failure.
#[no_mangle]
pub extern "C" fn tpen_input_injector_create() -> InputInjectorHandle {
    match std::panic::catch_unwind(|| {
        let i = create_input_injector();
        register_handle(HandleEntry::InputInjector(i)) as *mut c_void
    }) {
        Ok(p) => p,
        Err(_) => ptr::null_mut(),
    }
}

/// Destroy an input-injector handle. Safe to call with null.
#[no_mangle]
pub extern "C" fn tpen_input_injector_destroy(handle: InputInjectorHandle) {
    let _ = std::panic::catch_unwind(|| {
        if !handle.is_null() {
            remove_handle(handle as u64);
        }
    });
}

/// Inject a synthetic pen/stylus event back into Windows. Returns
/// TpenError::Ok on success.
#[no_mangle]
pub extern "C" fn tpen_input_injector_inject_pen(
    handle: InputInjectorHandle,
    kind: c_int,
    x: i32,
    y: i32,
    pressure: u32,
    tilt_x: u32,
    tilt_y: u32,
    eraser: c_int,
) -> TpenError {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::InputInjector(injector) => injector
                .inject_pen(kind, x, y, pressure, tilt_x, tilt_y, eraser)
                .map_err(Into::into),
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(e) => match e {
            Ok(()) => TpenError::Ok,
            Err(e2) => e2,
        },
        Err(_) => TpenError::TransportFailed,
    }
}

/// Whether an input-injection session is active. Returns 1 if active,
/// 0 otherwise.
#[no_mangle]
pub extern "C" fn tpen_input_injector_is_active(handle: InputInjectorHandle) -> c_int {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return Err(TpenError::InvalidArgument);
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::InputInjector(injector) => {
                if injector.is_active() {
                    Ok(1)
                } else {
                    Ok(0)
                }
            }
            _ => Err(TpenError::NotInitialized),
        })
        .unwrap_or(Err(TpenError::NotInitialized))
    });
    match r {
        Ok(n) => n.unwrap_or(0),
        Err(_) => 0,
    }
}

// ---------------------------------------------------------------------------
// Media pipeline
// ---------------------------------------------------------------------------

/// Create a media pipeline handle.
#[no_mangle]
pub extern "C" fn tpen_pipeline_create() -> PipelineHandle {
    match std::panic::catch_unwind(|| {
        let p = MediaPipeline::new(Stats::default());
        register_handle(HandleEntry::Pipeline(Box::new(p))) as *mut c_void
    }) {
        Ok(p) => p,
        Err(_) => ptr::null_mut(),
    }
}

/// Destroy a media pipeline handle.
#[no_mangle]
pub extern "C" fn tpen_pipeline_destroy(handle: PipelineHandle) {
    let _ = std::panic::catch_unwind(|| {
        if !handle.is_null() {
            remove_handle(handle as u64);
        }
    });
}

/// Host side: submit a newly encoded frame to the send pipeline. Returns 1 if
/// accepted, 0 if rejected (duplicate/overflow).
#[no_mangle]
pub extern "C" fn tpen_submit_captured_frame(
    handle: PipelineHandle,
    nal_type: u8,
    is_keyframe: c_int,
    timestamp_ms: u64,
    payload: *const u8,
    len: u32,
) -> c_int {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() || (payload.is_null() && len > 0) {
            return 0;
        }
        let data = unsafe { std::slice::from_raw_parts(payload, len as usize) }.to_vec();
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Pipeline(pipeline) => {
                let frame = EncodedFrame {
                    sequence: 0,
                    timestamp_ms,
                    payload: data,
                    nal_type,
                    is_keyframe: is_keyframe != 0,
                };
                if pipeline.submit_captured_frame(frame) {
                    1
                } else {
                    0
                }
            }
            _ => 0,
        })
        .unwrap_or(0)
    });
    match r {
        Ok(n) => n,
        Err(_) => 0,
    }
}

/// Host side: pop the next frame to send over transport. Returns payload byte
/// count, or 0 when no frame is ready.
#[no_mangle]
pub extern "C" fn tpen_next_frame_for_send(
    handle: PipelineHandle,
    out_nal_type: *mut u8,
    out_is_keyframe: *mut c_int,
    out_timestamp_ms: *mut u64,
    out_payload: *mut u8,
    out_cap: u32,
    out_sequence: *mut u64,
) -> u32 {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return 0;
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Pipeline(pipeline) => match pipeline.next_frame_for_send() {
                Some((frame, _)) => unsafe {
                    if !out_nal_type.is_null() {
                        *out_nal_type = frame.nal_type;
                    }
                    if !out_is_keyframe.is_null() {
                        *out_is_keyframe = if frame.is_keyframe { 1 } else { 0 };
                    }
                    if !out_timestamp_ms.is_null() {
                        *out_timestamp_ms = frame.timestamp_ms;
                    }
                    if !out_sequence.is_null() {
                        *out_sequence = frame.sequence;
                    }
                    let n = frame.payload.len().min(out_cap as usize);
                    ptr::copy_nonoverlapping(frame.payload.as_ptr(), out_payload, n);
                    n as u32
                },
                None => 0,
            },
            _ => 0,
        })
        .unwrap_or(0)
    });
    match r {
        Ok(n) => n,
        Err(_) => 0,
    }
}

/// Client side: submit a frame received from the transport to the recv pipeline.
/// Returns 1 if accepted, 0 if rejected.
#[no_mangle]
pub extern "C" fn tpen_submit_received_frame(
    handle: PipelineHandle,
    nal_type: u8,
    is_keyframe: c_int,
    timestamp_ms: u64,
    payload: *const u8,
    len: u32,
) -> c_int {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() || (payload.is_null() && len > 0) {
            return 0;
        }
        let data = unsafe { std::slice::from_raw_parts(payload, len as usize) }.to_vec();
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Pipeline(pipeline) => {
                let frame = EncodedFrame {
                    sequence: 0,
                    timestamp_ms,
                    payload: data,
                    nal_type,
                    is_keyframe: is_keyframe != 0,
                };
                if pipeline.submit_received_frame(frame) {
                    1
                } else {
                    0
                }
            }
            _ => 0,
        })
        .unwrap_or(0)
    });
    match r {
        Ok(n) => n,
        Err(_) => 0,
    }
}

/// Client side: pop the next frame to hand to the decoder.
#[no_mangle]
pub extern "C" fn tpen_next_frame_for_decode(
    handle: PipelineHandle,
    out_nal_type: *mut u8,
    out_is_keyframe: *mut c_int,
    out_timestamp_ms: *mut u64,
    out_payload: *mut u8,
    out_cap: u32,
    out_sequence: *mut u64,
) -> u32 {
    let r = std::panic::catch_unwind(|| {
        if handle.is_null() {
            return 0;
        }
        with_handle_mut(handle as u64, |entry| match entry {
            HandleEntry::Pipeline(pipeline) => match pipeline.next_frame_for_decode() {
                Some((frame, _)) => unsafe {
                    if !out_nal_type.is_null() {
                        *out_nal_type = frame.nal_type;
                    }
                    if !out_is_keyframe.is_null() {
                        *out_is_keyframe = if frame.is_keyframe { 1 } else { 0 };
                    }
                    if !out_timestamp_ms.is_null() {
                        *out_timestamp_ms = frame.timestamp_ms;
                    }
                    if !out_sequence.is_null() {
                        *out_sequence = frame.sequence;
                    }
                    let n = frame.payload.len().min(out_cap as usize);
                    ptr::copy_nonoverlapping(frame.payload.as_ptr(), out_payload, n);
                    n as u32
                },
                None => 0,
            },
            _ => 0,
        })
        .unwrap_or(0)
    });
    match r {
        Ok(n) => n,
        Err(_) => 0,
    }
}

// ---------------------------------------------------------------------------
// Stylus input (input back to Windows)
// ---------------------------------------------------------------------------

pub type TpenInputCallback = unsafe extern "C" fn(
    kind: c_int,
    x: i32,
    y: i32,
    pressure: f32,
    tilt_x: f32,
    tilt_y: f32,
    eraser: c_int,
);

static INPUT_CALLBACK: OnceLock<Mutex<Option<TpenInputCallback>>> = OnceLock::new();

fn input_callback() -> &'static Mutex<Option<TpenInputCallback>> {
    INPUT_CALLBACK.get_or_init(|| Mutex::new(None))
}

/// Register a callback for incoming pen/touch input events.
#[no_mangle]
pub extern "C" fn tpen_register_input_callback(cb: TpenInputCallback) {
    let _ = std::panic::catch_unwind(|| {
        *input_callback().lock().unwrap() = Some(cb);
    });
}

/// Deliver a pen/touch input event to the registered callback. Called by the
/// platform binding when it receives input records from the transport.
#[no_mangle]
pub extern "C" fn tpen_deliver_input_event(
    kind: c_int,
    x: i32,
    y: i32,
    pressure: f32,
    tilt_x: f32,
    tilt_y: f32,
    eraser: c_int,
) {
    let cb = input_callback().lock().unwrap();
    if let Some(cb) = *cb {
        let _ = std::panic::catch_unwind(|| unsafe {
            cb(kind, x, y, pressure, tilt_x, tilt_y, eraser);
        });
    }
}

/// Windows-side: inject a synthetic pen event (stylus input back to Windows).
/// The real implementation lives in the Windows platform binding
/// (user32 InjectSyntheticPointerInput). This stub returns Ok so the call
/// chain compiles; the binding replaces the body.
#[no_mangle]
pub extern "C" fn tpen_inject_pen_event(
    kind: c_int,
    x: i32,
    y: i32,
    pressure: u32,
    tilt_x: u32,
    tilt_y: u32,
    eraser: c_int,
) -> TpenError {
    let _ = (kind, x, y, pressure, tilt_x, tilt_y, eraser);
    TpenError::Ok
}

// ---------------------------------------------------------------------------
// Pipeline stats
// ---------------------------------------------------------------------------

#[repr(C)]
pub struct TpenStats {
    pub frames_presented: u64,
    pub frames_unique: u64,
    pub frames_dropped: u64,
    pub median_latency_ms: f64,
    pub p95_latency_ms: f64,
    pub p99_latency_ms: f64,
}

/// Snapshot pipeline stats for the dashboard.
#[no_mangle]
pub extern "C" fn tpen_pipeline_stats(handle: PipelineHandle, out: *mut TpenStats) -> TpenError {
    if handle.is_null() || out.is_null() {
        return TpenError::InvalidArgument;
    }
    let r = with_handle_mut(handle as u64, |entry| match entry {
        HandleEntry::Pipeline(pipeline) => {
            let s = pipeline.stats();
            unsafe {
                *out = TpenStats {
                    frames_presented: s.frames_presented,
                    frames_unique: s.frames_unique,
                    frames_dropped: s.frames_dropped,
                    median_latency_ms: s.median().unwrap_or(0.0),
                    p95_latency_ms: s.p95().unwrap_or(0.0),
                    p99_latency_ms: s.p99().unwrap_or(0.0),
                }
            }
            TpenError::Ok
        }
        _ => TpenError::NotInitialized,
    });
    match r {
        Some(e) => e,
        None => TpenError::NotInitialized,
    }
}

// ---------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------

/// A no-op `Waker` for contexts where we only need to poll without waking.
fn noop_waker() -> std::task::Waker {
    unsafe fn noop_clone(_: *const ()) -> std::task::RawWaker {
        std::task::RawWaker::new(ptr::null(), &VTABLE)
    }
    unsafe fn noop_wake(_: *const ()) {}
    unsafe fn noop_drop(_: *const ()) {}
    const VTABLE: std::task::RawWakerVTable =
        std::task::RawWakerVTable::new(noop_clone, noop_wake, noop_wake, noop_drop);
    unsafe { std::task::Waker::from_raw(std::task::RawWaker::new(ptr::null(), &VTABLE)) }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn version_is_nul_terminated() {
        let bytes = unsafe { std::slice::from_raw_parts(tpen_version(), 32) };
        assert!(bytes.iter().any(|&b| b == 0));
    }

    #[test]
    fn create_returns_non_null_stub() {
        assert!(!tpen_create().is_null());
    }

    #[test]
    fn transport_create_returns_handle() {
        let h = tpen_transport_create();
        assert!(!h.is_null());
        tpen_transport_destroy(h);
    }

    #[test]
    fn pipeline_create_destroy() {
        let h = tpen_pipeline_create();
        assert!(!h.is_null());
        tpen_pipeline_destroy(h);
    }

    #[test]
    fn peer_addr_usb_vs_wifi() {
        let usb = PeerAddr {
            serial: "S1".into(),
            transport: TransportType::Usb,
            address: None,
        };
        let wifi = PeerAddr {
            serial: "S1".into(),
            transport: TransportType::Wifi,
            address: Some("10.0.0.5:39971".parse().unwrap()),
        };
        assert_ne!(usb.transport, wifi.transport);
        assert!(wifi.address.is_some());
    }

    #[test]
    fn transport_error_into_tpen_error() {
        let e: TpenError = TransportError::AuthFailed.into();
        assert_eq!(e, TpenError::AuthFailed);
        let e: TpenError = TransportError::NotConnected.into();
        assert_eq!(e, TpenError::TransportFailed);
    }
}
