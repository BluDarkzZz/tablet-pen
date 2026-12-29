# Next Tasks

Prioritized. Gate order is authoritative; blocked optional subsystems do not block the primary product.

## Gate A — Foundations (done in code; the `cargo test` gate itself is unrun)

1. Four specialist investigations collected and recorded in `DECISIONS.md` (engine/protocol, Windows GPU capture, Android native pipeline, network security).
2. Rust workspace created: root `Cargo.toml`, `crates/engine`, `rust-toolchain.toml` (channel 1.100.1).
3. Engine modules + unit tests: protocol framing/validation, input/pressure, coordinates (physical pixels, signed origins, rotation, crop/letterbox), config persistence, telemetry (median/P95/P99), session lifecycle, discovery, pairing, recovery, adaptive quality, streaming buffers, FFI C ABI boundary.
4. Decisions recorded: transport (QUIC via quinn primary, TCP+TLS via rustls fallback), Windows capture (DXGI Desktop Duplication), encoders (AMF first), Android presentation (MediaCodec async → SurfaceView), protocol byte layout.
5. Build/test infrastructure: `.github/workflows/rust.yml` Gate A job (ubuntu-latest + windows-latest: `cargo check`, `cargo test`, `cargo fmt --check` on default features) and windows-latest `transport-integration` job (needs gate-a) running `cargo check --features "transport capture encode decode input"` **and** `cargo test --features "transport capture encode decode input"`. The workflow needs **no change** — both check and test are already present for the combined features.
   - **Unrun:** `cargo test` cannot link locally (no MSVC linker/Windows SDK; only the Git `link.exe` stub); CI has not run because `feature/tablet-pen-rebirth` is not pushed. Push requires owner approval (AGENTS.md).
6. `HANDOFF.md` status section updated; git checkpoint on `feature/tablet-pen-rebirth` — docs only. Do not push, tag, merge, or release without owner approval.

## Gate B — Vertical slice (next)

1. MSVC/CI verification: get `cargo check` and `cargo test --features "transport capture encode decode input"` green on windows-latest CI.
2. Replace stubs with real functionality: Windows DXGI Desktop Duplication capture → GPU-resident texture → AMF hardware encode → authenticated QUIC transport → Android MediaCodec async decode → SurfaceView direct Surface output; stylus input back to Windows via user32 synthetic pointer input.
3. Measure capture-to-presentation latency, genuine FPS, unique frames per `BASELINE.md` methodology.

## Gate C — iPadOS

1. Shared-architecture validation: VideoToolbox, SwiftUI/UIKit, native Liquid Glass; wireless first; no fabricated pressure.

## Gate D — Professional engineering

1. Modes: region, window, virtual display (if signed), graphics-tablet mode.
2. Recovery, USB (Open Accessory once validated), adaptive quality, sleep/resume.

## Gate E — Premium native experiences

1. Windows redesign (WinUI 3 / WPF decision), Android floating palette + genuine Liquid Glass, iPadOS Liquid Glass.

## Gate F — Independent validation

1. Hardware, security, upgrade/distribution validation; version/certificate continuity; then only owner-approved release.
