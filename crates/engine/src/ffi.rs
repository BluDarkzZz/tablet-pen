//! Stable C ABI boundary between the Rust engine and native platform clients.
//! These are stubs: real exports are implemented as platform bindings (JNI for
//! Android, C ABI/static lib for Windows, XCFramework for iPadOS) mature.
//! All exported functions return a TpenError and never unwind across FFI.

#[repr(C)]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum TpenError {
    Ok = 0,
    InvalidArgument = 1,
    NotInitialized = 2,
    TransportFailed = 3,
    AuthFailed = 4,
}

#[repr(C)]
#[derive(Debug, Clone, Copy)]
pub struct TpenConfig {
    pub width: u32,
    pub height: u32,
    pub fps: u32,
    pub bitrate_bps: u32,
}

impl Default for TpenConfig {
    fn default() -> Self {
        TpenConfig { width: 1280, height: 720, fps: 60, bitrate_bps: 6_000_000 }
    }
}

/// Return the engine protocol version string (UTF-8, NUL-terminated).
/// The returned pointer is valid for the lifetime of the process.
#[no_mangle]
pub extern "C" fn tpen_version() -> *const u8 {
    b"tablet-pen-engine 1.0.0-alpha.1\0".as_ptr()
}

/// Create a new engine session handle. Returns an opaque pointer or null on
/// failure. The caller owns the handle and must call tpen_destroy.
#[no_mangle]
pub extern "C" fn tpen_create() -> *mut std::ffi::c_void {
    std::ptr::null_mut() // stub: no session manager wired yet
}

/// Destroy an engine session handle previously returned by tpen_create.
/// Safe to call with null.
#[no_mangle]
pub extern "C" fn tpen_destroy(_handle: *mut std::ffi::c_void) {
    // stub: no state to release yet
}

/// Submit an encoded media chunk to the transport. Stub: returns
/// NotInitialized until the media pipeline is wired.
#[no_mangle]
pub extern "C" fn tpen_submit_media_chunk(
    _handle: *mut std::ffi::c_void,
    _payload: *const u8,
    _len: u32,
) -> TpenError {
    TpenError::NotInitialized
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
    fn create_returns_null_stub() {
        assert!(tpen_create().is_null());
    }

    #[test]
    fn submit_media_returns_not_initialized() {
        assert_eq!(tpen_submit_media_chunk(std::ptr::null_mut(), std::ptr::null(), 0), TpenError::NotInitialized);
    }
}
