# Tablet Pen 1.0 — Project Specification

**Status:** Greenfield rebirth. Version **1.0.0** is the final target; development
begins at `1.0.0-alpha.1`. Beta/RC advancement requires actual functionality,
stability, performance, security, and hardware validation — not calendar dates.

**Historical reference:** v0.2.2 (`7c59d56`) and the `c682e67` handover commit
remain the functional specification and performance baseline (`FEATURE_MATRIX.md`,
`BASELINE.md`). The new implementation must preserve their *behavior*, not their
architecture. Legacy `PROTOCOL.md` (TPEN/TVID) is reference only; legacy wire
compatibility is **optional**.

## 1. Product

Tablet Pen pairs a native drawing display with a Windows host. One monitor is
mirrored (or a selected region/window) to a stylus tablet; pen, finger contacts,
and a small set of drawing shortcuts return to the host. The 1.0 product is a
native multi-platform pen-display ecosystem:

- **Host:** Windows 11 x64 primary (Windows 10 where reasonable). Host
  boundaries designed so macOS/Linux hosts can be added later, without
  speculative implementations.
- **Clients:** Android and iPadOS, independently optimized native
  implementations. No shared cross-platform UI framework.
- **Modes:** full mirroring, selected region, window capture where supported,
  independent extended virtual display, graphics-tablet mode without video,
  touch-based desktop interaction.
- **Input:** accurate pen pressure, tilt, hover, eraser, simultaneous
  pen/finger input, palm rejection, high-refresh streaming.
- **Local only:** no mandatory internet, cloud accounts, subscriptions, paid
  runtime services, or undisclosed telemetry.

## 2. Architecture

Rust shared engine for: protocol, transport, session, discovery, pairing,
capability negotiation, streaming, buffers, adaptive quality, input,
coordinates, pressure, recovery, config, telemetry, and FFI. One crate
(`crates/engine`) — no micro-crates, no premature generalization.

Native interoperability via a stable C ABI and, where useful, UniFFI; Android
via JNI/NDK, Apple via Swift static libraries / XCFramework; native GPU
handles instead of repeated per-frame serialization or video copies.

Platform presentation is native:

- **Windows host:** native Rust or C++; replace WinForms. Evaluate WinUI 3 /
  Windows App SDK vs WPF by visual quality, integration, startup, memory,
  accessibility, packaging, maintainability. GPU pipeline:
  capture → GPU texture → GPU processing → hardware encoding → transport,
  avoiding CPU/GPU round-trips. Handle monitor, rotation, DPI, resize,
  device loss, sleep/resume.
- **Android:** native MediaCodec, Surface-based output, codec-aware recovery.
  Evaluate Jetpack Compose vs Views vs hybrid; AGSL / OpenGL ES / Vulkan /
  custom GPU composition for streaming plus optical rendering. Genuine Liquid
  Glass: live backdrop sampling, SDF geometry, refraction, dispersion,
  highlights, deformation.
- **iPadOS:** SwiftUI/UIKit, VideoToolbox, native Liquid Glass APIs, Metal
  where appropriate. Do not port Android shaders. No pressure fabrication for
  USB-C Apple Pencil.

## 3. Streaming and codecs

- Hardware encoders: AMD AMF, NVIDIA NVENC, Intel Quick Sync / oneVPL,
  Media Foundation. H.264/HEVC; AV1 only when encode/decode and latency
  support it. Low-delay, low-latency rate control.
- Genuine 30/60/90/120/144 FPS only where the full pipeline supports it.
  Distinguish source/capture/encode/receive/decode/presentation rates and
  unique frames. Decoder-submission is not presentation.
- New protocol from first principles: separate reliable control/input from
  media; capability/version negotiation; strict validation, bounded messages,
  big-endian field sizes, reserved bytes, stable enum values, old-peer
  support. Never enable a record type from version number alone when it has
  its own capability signal.

## 4. Security and transport

- Explicit pairing, authenticated encrypted sessions, platform credential
  storage, replay protection, revocation, rate limiting, bounded/validated
  messages. No custom cryptography. No disabled TLS validation. No
  public-internet exposure by default.
- USB: Android Open Accessory preferred eventually; ADB fallback until the
  replacement is validated. Wireless iPadOS first. Do not advertise
  unsupported methods.
- Virtual display via IddCx / indirect display driver only if legitimate
  signing/distribution is available; otherwise state the limitation and do
  not require Secure Boot / signature-enforcement bypass.

## 5. Performance targets (aspirational, not guaranteed)

- Genuine sustained 120 FPS on capable hardware.
- Capture-to-presentation below 35 ms under favorable conditions; pursue
  15–25 ms where practical. Legacy baseline: ~60 visible FPS at a 120
  target, ~54 ms estimated capture-to-presentation.
- Instrumentation: capture/encode/transport/decode/presentation latency,
  FPS, unique frames, drops, pacing, input latency, CPU/GPU/memory;
  median/P95/P99. Follow `BASELINE.md` methodology for any performance claim.

## 6. Gates

| Gate | Scope |
| --- | --- |
| A Foundations | Rust workspace, shared contracts, concrete library/API selections, build/test infrastructure, protocol design. |
| B Vertical slice | Windows capture → hardware encoding → authenticated transport → Android hardware decoding → visible display, stylus input returning to Windows. Measure latency/FPS. |
| C iPadOS | Shared-architecture validation on iPadOS. |
| D Professional engineering | Modes, recovery, USB, virtual display (if signed), polish of engineering. |
| E Premium native experiences | Windows redesign, Android floating palette / Liquid Glass, iPadOS Liquid Glass. |
| F Independent validation | Hardware, security, upgrade/distribution validation before any release claim. |

Blocked optional subsystems (virtual-display signing, ADB-free USB, WinTab,
advanced codecs) must not prevent the primary working product.

## 7. Working rules

- Work in `feature/tablet-pen-rebirth`; preserve history, stable releases,
  previous branches, and uncommitted user work. Get owner approval before
  deleting branches, rewriting history, merging to `main`, pushing, tagging,
  or publishing.
- Before editing, list files to touch and write a short plan; edit one file
  at a time; verify build/test results after each change.
- Git checkpoints after every meaningful milestone. No secrets, signing
  keys, or sensitive diagnostics committed.
- Original changes follow GPL-3.0-only; verify third-party licensing before
  incorporation.
- Record behavior changed, what ran, on which hardware, and what remains
  untested. Keep user instructions, protocol, and handover evidence accurate.

See `IMPLEMENTATION_STATUS.md`, `NEXT_TASKS.md`, `DECISIONS.md`, and
`BENCHMARKS.md` for live state.
