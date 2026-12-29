# Implementation Status

Updated: 2026-12-29. Gate A (Foundations) code complete — investigation, decisions, pure-std engine modules, CI workflow. Gate B vertical slice exists only as trait + stub + platform-skeleton pairs behind feature gates: **not real Gate B functionality, unverified on real hardware.**

## State

- Worktree: `feature/tablet-pen-rebirth` at `87a7d02`, 8 commits ahead of `main`/`7c59d56` (v0.2.2), **not pushed**. Working tree clean. Legacy `main` at `7c59d56` preserved; v0.3 unstarted and unapproved.
- Branch contents (chronological): `c682e67` handover docs; `f40aa61` Gate A module stubs + recovery docs; `3fd3eed` Rust CI workflow; `58ab622` transport + streaming + FFI boundary; `1597f46` capture (DXGI skeleton); `fbc505b` encode (AMF skeleton); `6ad8b49` decode (MediaCodec skeleton); `87a7d02` decode cfg fix + stylus input injection slice.
- Target: 1.0.0; development begins at `1.0.0-alpha.1`. No release claims until Gates B–F validate on hardware.
- Toolchain verified: Rust/Cargo 1.100.1 (`rust-toolchain.toml`). **Verified just now:** `cargo check` passes locally with default (pure-std) features. `cargo test` **cannot link locally**: no Visual Studio/MSVC linker or Windows SDK — only the Git `link.exe` stub — so dependency build scripts (tokio, rustls, quinn) cannot compile. CI has **not run yet**: the branch is not pushed. .NET SDKs are 8.0.425 / 9.0.318 only (legacy build needs 10.0.404 — not required for Rust work).

## Done

- `PROJECT_SPEC.md`, `DECISIONS.md`, `BENCHMARKS.md`, `NEXT_TASKS.md` — product spec, decisions, baseline targets, prioritized Gate tasks.
- Rust workspace: root `Cargo.toml` (`crates/engine` member), `crates/engine`, `rust-toolchain.toml` (channel 1.100.1), `.gitignore` (`/target/` — no generated output in source control).
- Engine modules + unit tests, pure-std and `cargo check`-verified with default features:
  - `protocol.rs` — 18-byte big-endian framing, magic, strict length validation, capability-gated media records, stable record-kind enum.
  - `input.rs` — pen/touch coalescing, pressure curve, release-all.
  - `coords.rs` — physical-pixel mapping, signed monitor origins, fit/fill letterboxing.
  - `config.rs` — legacy preference parsing.
  - `telemetry.rs` — median/P95/P99, unique ratio.
  - `session.rs` — session lifecycle state machine (Idle/Connecting/Connected/Paused/Closed).
  - `discovery.rs` — discovered peer registry (USB/Wi-Fi serial + address).
  - `pairing.rs` — pairing state + pinned peer identity references.
  - `recovery.rs` — backoff/max-attempt recovery policy + state.
  - `adaptive.rs` — quality presets + streaming targets.
  - `streaming.rs` — `EncodedFrame`, `FrameBuffer` reorder buffer with keyframe gating, `MediaPipeline` + `Stats` telemetry.
  - `ffi.rs` — C ABI stub boundary: opaque handles, `OnceLock`-protected handle registry + ID allocator, panic-safe `catch_unwind` exports; `tpen_version`, create/destroy, and through `87a7d02` `tpen_capture_*` (create/destroy/start/stop/poll/is_capturing), `tpen_encoder_*` (create/destroy/configure/start/stop/encode_frame/poll/is_encoding), `tpen_decoder_*` (create/destroy/configure/start/stop/submit_frame/poll/is_decoding), `tpen_input_injector_*` (create/destroy/inject_pen/is_active) handle lifecycle/poll/status exports. `tpen_inject_pen_event` remains a stub.
- Fixed two compile bugs (`PenEvent` missing `Copy`; protocol length read 3 bytes instead of 4). Fixed decode cfg (`target_os = "android"`, not `android`). Cleaned root `Cargo.toml`.
- `.github/workflows/rust.yml`: Gate A job (ubuntu-latest + windows-latest: `cargo check`, `cargo test`, `cargo fmt --check` on default features) and `transport-integration` job (windows-latest, needs gate-a) running **both** `cargo check --features "transport capture encode decode input"` **and** `cargo test --features "transport capture encode decode input"`. Verified present in the file; no workflow fix needed. CI has not run (branch not pushed).

## Gate B backends — stubs / unverified skeletons (NOT real Gate B)

Each backend is a trait, a `Stub*` implementation, a platform skeleton behind a feature gate, a `create_*()` factory, and unit tests that exercise the stub only. No real platform calls exist yet: no DXGI COM, no AMF SDK, no quinn/rustls sessions, no JNI/MediaCodec/NDK, no Win32 synthetic-pointer injection.

| Backend | Trait + stub | Skeleton | Feature gate | Platform |
| --- | --- | --- | --- | --- |
| transport | `Transport` + `StubTransport` | `QuicTransport` (quinn), `TlsTransport` (rustls+tokio) | `transport` | Windows (CI) |
| capture | `Capture` + `StubCapture` | `DxgiCapture` (DXGI Desktop Duplication) | `capture` | Windows |
| encode | `Encoder` + `StubEncoder` | `AmfEncoder` | `encode` | Windows (AMD AMF first) |
| decode | `Decoder` + `StubDecoder` | `MediaCodecDecoder` | `decode` | Android |
| input_injector | `InputInjector` + `StubInputInjector` | Windows user32 injection | `input` | Windows |

Decisions finalized (recorded in `DECISIONS.md`, transport not implemented locally):
- QUIC via quinn primary, TCP+TLS via rustls fallback behind an internal trait; no raw UDP.
- DXGI Desktop Duplication primary capture (WGC rejected — consent UI/yellow border); AMF first encoder; FFmpeg avoided as hard dependency.
- Android MediaCodec async decoder → SurfaceView direct Surface output; AGSL for UI-chrome optics only; live backdrop sampling of the video Surface not feasible via SurfaceView+AGSL.
- P-256 identities in platform keystores (DPAPI Windows / Android Keystore), mutual TLS + pinning, no custom crypto, no disabled TLS validation, no TLS resumption.

## Local toolchain constraint

- No MSVC linker / Windows SDK → `cargo test` and `cargo check --features "transport capture encode decode input"` cannot link locally. Verified locally: `cargo check` (default features) only.
- Transport crate integration (quinn QUIC + rustls TCP+TLS) is deferred to CI on windows-latest / a machine with the MSVC build-tools workload.

## Blocked / unvalidated

- Virtual-display driver signing/distribution (IddCx); never require Secure Boot or signature-enforcement bypass.
- ADB-free Android USB (Open Accessory) until validated; wireless iPadOS first.
- iPadOS: no local Mac; GitHub Actions macOS runners only; device builds need signing.
- Gate B backends unvalidated on real hardware: no DXGI/AMF on the Radeon RX 9060 XT, no Android MediaCodec decode, no physical stylus tablet.

## Next task

1. MSVC/CI verification: owner approval to push `feature/tablet-pen-rebirth`; confirm `cargo check` **and** `cargo test --features "transport capture encode decode input"` pass on windows-latest via `.github/workflows/rust.yml` (`cargo test` has not run locally or in CI yet).
2. Then real Gate B: Windows DXGI capture → GPU texture → AMF encode → authenticated transport → Android MediaCodec decode → SurfaceView; stylus input back to Windows. Measure capture-to-presentation latency and genuine FPS per `BASELINE.md`. Do not add more stubs.
