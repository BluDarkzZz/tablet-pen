//! Tablet Pen shared engine: protocol, input, coordinates, config, telemetry.
//! Single-crate Rust core; native hosts bind via stable FFI later.
pub mod adaptive;
pub mod capture;
pub mod config;
pub mod coords;
pub mod decode;
pub mod discovery;
pub mod encode;
pub mod ffi;
pub mod input;
pub mod input_injector;
pub mod pairing;
pub mod protocol;
pub mod recovery;
pub mod session;
pub mod streaming;
pub mod telemetry;
pub mod transport;
