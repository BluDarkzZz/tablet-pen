# Next Tasks

Prioritized. Gate order is authoritative; blocked optional subsystems do not
block the primary product.

## Gate A — Foundations (now)

1. Collect the four specialist investigations (engine/protocol, Windows GPU,
   Android native, security/Apple) and record findings in `DECISIONS.md`.
2. Create Rust workspace: root `Cargo.toml`, `crates/engine`, `rust-toolchain.toml`.
3. Engine modules + unit tests: protocol framing/validation, input/pressure,
   coordinates (physical pixels, signed origins, rotation, crop/letterbox),
   config persistence, telemetry (median/P95/P99).
4. Decide: transport, Windows capture API, encoder backends, Android
   presentation, Windows presentation, protocol byte layout.
5. Build/test infrastructure: `cargo test` gate; CI for Rust (GitHub Actions).
6. Update `HANDOFF.md` status section; Git checkpoint.

## Gate B — Vertical slice

1. Windows capture → GPU texture → hardware encode → authenticated transport.
2. Android hardware decode → Surface presentation; stylus input → Windows.
3. Measure capture-to-presentation latency, genuine FPS, unique frames
   (per `BASELINE.md` methodology).

## Gate C — iPadOS

1. Shared-architecture validation: VideoToolbox, SwiftUI/UIKit, native
   Liquid Glass; wireless first; no fabricated pressure.

## Gate D — Professional engineering

1. Modes: region, window, virtual display (if signed), graphics-tablet mode.
2. Recovery, USB (Open Accessory once validated), adaptive quality, sleep/resume.

## Gate E — Premium native experiences

1. Windows redesign (WinUI 3 / WPF decision), Android floating palette +
   genuine Liquid Glass, iPadOS Liquid Glass.

## Gate F — Independent validation

1. Hardware, security, upgrade/distribution validation; version/certificate
   continuity; then only owner-approved release.
