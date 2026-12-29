//! Stylus input injection back to Windows for Gate B vertical slice.
//!
//! Pure-std surface (the `InputInjector` trait, error/types, stub backend)
//! compiles under default features without the MSVC linker. The Windows
//! skeleton (user32 InjectSyntheticPointerInput) is behind
//! `#[cfg(all(feature = "input", windows))]`; real Win32 pointer/injection
//! calls are left for a later slice. Minimal overlap with the existing pen
//! stub in ffi.rs (tpen_inject_pen_event) and input.rs (PenEvent semantics):
//! this module owns the injection backend abstraction, not the event model.

use std::os::raw::c_int;

// ---------------------------------------------------------------------------
// Error / Event
// ---------------------------------------------------------------------------

/// Error returned by the input injection layer. Never contains secrets.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum InputInjectorError {
    NotInitialized,
    UnsupportedProfile,
    InjectionFailed,
    NotActive,
}

/// Event produced by an input injection session.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum InputInjectorEvent {
    Injected,
    Error(InputInjectorError),
}

// ---------------------------------------------------------------------------
// InputInjector trait (pure-std)
// ---------------------------------------------------------------------------

/// Internal input-injection trait. Platform bindings and the engine interact
/// through this trait; the concrete backend (user32 InjectSyntheticPointerInput
/// on Windows) is selected at startup. Pure-std: compiles under default
/// features.
pub trait InputInjector: Send + Sync {
    /// Inject a synthetic pen/stylus event back into Windows. Returns an
    /// error if not active or the backend is unavailable.
    fn inject_pen(
        &mut self,
        kind: c_int,
        x: i32,
        y: i32,
        pressure: u32,
        tilt_x: u32,
        tilt_y: u32,
        eraser: c_int,
    ) -> Result<(), InputInjectorError>;

    /// Whether an injection session is active.
    fn is_active(&self) -> bool;
}

// ---------------------------------------------------------------------------
// Stub backend (always available, pure-std)
// ---------------------------------------------------------------------------

/// Stub input injector used when the `input` feature is disabled (or on
/// non-Windows). Every operation returns UnsupportedProfile. Keeps the rest
/// of the engine compilable and testable without the Win32 headers.
pub struct StubInputInjector;

impl StubInputInjector {
    pub fn new() -> Self {
        StubInputInjector
    }
}

impl InputInjector for StubInputInjector {
    fn inject_pen(
        &mut self,
        _kind: c_int,
        _x: i32,
        _y: i32,
        _pressure: u32,
        _tilt_x: u32,
        _tilt_y: u32,
        _eraser: c_int,
    ) -> Result<(), InputInjectorError> {
        Err(InputInjectorError::UnsupportedProfile)
    }

    fn is_active(&self) -> bool {
        false
    }
}

// ---------------------------------------------------------------------------
// Windows input injector skeleton (feature-gated, Windows only)
// ---------------------------------------------------------------------------

/// Windows input injector backend skeleton.
///
/// Real user32 InjectSyntheticPointerInput calls are not wired yet. The
/// struct holds placeholder state and the trait methods return stub results
/// so the module compiles and the FFI layer can be exercised on windows-latest
/// CI.
#[cfg(all(feature = "input", windows))]
pub struct WindowsInputInjector {
    active: bool,
}

#[cfg(all(feature = "input", windows))]
impl WindowsInputInjector {
    pub fn new() -> Self {
        Self { active: false }
    }
}

#[cfg(all(feature = "input", windows))]
impl InputInjector for WindowsInputInjector {
    fn inject_pen(
        &mut self,
        _kind: c_int,
        _x: i32,
        _y: i32,
        _pressure: u32,
        _tilt_x: u32,
        _tilt_y: u32,
        _eraser: c_int,
    ) -> Result<(), InputInjectorError> {
        // TODO: Call user32 InjectSyntheticPointerInput with a
        // POINTER_PEN_INFO / POINTER_TYPE_PEN structure.
        if !self.active {
            return Err(InputInjectorError::NotActive);
        }
        Ok(())
    }

    fn is_active(&self) -> bool {
        self.active
    }
}

// ---------------------------------------------------------------------------
// Factory
// ---------------------------------------------------------------------------

#[cfg(all(feature = "input", windows))]
mod windows {
    use super::*;

    pub fn create_input_injector() -> Box<dyn InputInjector> {
        Box::new(WindowsInputInjector::new())
    }
}

#[cfg(all(feature = "input", windows))]
pub use windows::create_input_injector;

/// Create the input-injector backend. Defaults to the Windows skeleton on
/// Windows when the `input` feature is enabled; otherwise the stub.
#[cfg(not(all(feature = "input", windows)))]
pub fn create_input_injector() -> Box<dyn InputInjector> {
    Box::new(StubInputInjector::new())
}

// ---------------------------------------------------------------------------
// Tests
// ---------------------------------------------------------------------------

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn stub_input_injector_rejects_when_feature_disabled() {
        // Under default (no-input) features this is the only compiled path.
        let mut i = StubInputInjector::new();
        assert!(!i.is_active());
        assert_eq!(
            i.inject_pen(0, 100, 200, 512, 0, 0, 0),
            Err(InputInjectorError::UnsupportedProfile)
        );
    }
}
