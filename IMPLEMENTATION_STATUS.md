# Implementation Status

Updated: 2026-12-28. Gate A (Foundations) in progress — investigation complete, decisions recorded, implementation starting.

## State

- Worktree: `feature/tablet-pen-rebirth` at `c682e67` (clean except new rebirth docs). Legacy `main` at `7c59d56` (v0.2.2) preserved.
- Target: 1.0.0; development begins at `1.0.0-alpha.1`. No release claims until Gates B–F validate on hardware.
- Toolchain verified: Rust/Cargo 1.100.1. `cargo check` passes for `crates/engine`. Linking/`cargo test` CANNOT run locally: no Visual Studio/MSVC linker is installed (only the Git `link.exe` stub). .NET SDKs are 8.0.425 / 9.0.318 only (legacy build needs 10.0.404 — not required for Rust work).

## Done

- `PROJECT_SPEC.md` — product, architecture, gates, working rules.
- `DECISIONS.md` — decisions recorded from four specialist investigations (Rust engine/protocol, Windows GPU capture, Android native pipeline, network security/Apple).
- `BENCHMARKS.md`, `NEXT_TASKS.md` — baseline targets and prioritized Gate tasks.
- Rust workspace: root `Cargo.toml`, `crates/engine`, `rust-toolchain.toml` (channel 1.100.1).
- Engine modules + unit tests, all pure-std and `cargo check`-verified:
  - `protocol.rs` — framing/validation (18-byte header, magic, capability-gated media records).
  - `input.rs` — pen/touch coalescing, pressure curve, release-all.
  - `coords.rs` — physical-pixel mapping, fit/fill letterboxing.
  - `config.rs` — legacy preference parsing.
  - `telemetry.rs` — median/P95/P99, unique ratio.
  - `session.rs` — session lifecycle state machine (Idle/Connecting/Connected/Paused/Closed).
  - `discovery.rs` — discovered peer registry (USB/Wi-Fi serial + address).
  - `pairing.rs` — pairing state + pinned peer identity references.
  - `recovery.rs` — backoff/max-attempt recovery policy + state.
  - `adaptive.rs` — quality presets (Auto/UltraLowLatency/Drawing/MaxQuality/Productivity/BatterySaver) + streaming targets.
  - `ffi.rs` — C ABI stub boundary (tpen_version/create/destroy/submit_media_chunk).
- Fixed two compile bugs: `PenEvent` missing `Copy`; `protocol.rs` decode read a 3-byte length instead of 4 bytes.
- Cleaned root `Cargo.toml` (removed unused redundant `workspace.package` edition/license fields).
- `.gitignore` — added `/target/` (no generated output in source control).

Decisions finalized (recorded in `DECISIONS.md`, transport not yet implemented locally):
  - Transport: QUIC via quinn primary, TCP+TLS via rustls fallback behind an internal transport trait; raw UDP rejected. Crate set tokio 1.55, rustls 0.23, quinn 0.11, bytes 1.12, tracing 0.1 (MIT/Apache-permissive, GPL-3.0-compatible).
  - Windows capture: DXGI Desktop Duplication primary (WGC rejected — consent UI/yellow border); AMF first encoder backend (AMD RX 9060 XT); FFmpeg avoided as hard dependency.
  - Android: MediaCodec async → SurfaceView direct Surface output, low-latency param, `OnFrameRenderedListener`; UI as sibling Views/Compose above SurfaceView; AGSL for UI-chrome optics only; live backdrop sampling of video Surface not feasible via SurfaceView+AGSL.
  - Security: pairing over trusted USB first, P-256 identities in platform keystores (DPAPI/Keystore/Keychain), mutual TLS + pinning, no plaintext fallback, no TLS resumption, USB app sessions authenticated; Apple Pencil USB-C no pressure, capability-gated.
  - iPadOS: GitHub Actions macOS runners (xcode-27/macos-26), unsigned/simulator builds, device builds need signing (no paid Developer Program assumed).

## Local toolchain constraint

- No MSVC linker / Windows SDK → dependencies with build scripts (tokio, rustls, quinn, …) cannot be compiled locally; `cargo check` validates pure-std code only. Dependency additions were reverted after `cargo check` failed on build-script linking (rust-lld still needs MSVC `.lib` files).
- Transport crate integration (quinn QUIC + rustls TCP+TLS behind a trait) is deferred to CI / a machine with the MSVC build-tools workload.

## Blocked / unvalidated

- Virtual-display driver signing/distribution (IddCx).
- ADB-free Android USB (Open Accessory) and iPadOS wired connectivity.
- iPad model unknown; Apple Pencil USB-C provides no pressure.
- No local Mac; iPadOS builds via GitHub Actions macOS runners only.
- Local .NET 10.0.404 not installed (legacy build only).
- No MSVC linker / Visual Studio: transport deps cannot be compiled locally; `cargo test`/linking via CI.

## Next task

Create WIP commit on `feature/tablet-pen-rebirth` for Gate A module stubs; then transport implementation in CI → Gate A `cargo test` gate → Gate B vertical slice (Windows → Android).