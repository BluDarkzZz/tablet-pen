# Architectural Decisions

Records decisions made during the 1.0 rebirth, with rationale and rejected
alternatives. New decisions are appended with date and gate. Owner approval
is required before merging to `main`, pushing, tagging, or publishing.

## 2026-12-26 — Greenfield Rust-first, preserve v0.2.2 as reference

- **Decision:** Build 1.0 from scratch as a Rust-first native multi-platform
  ecosystem; keep `7c59d56` / `c682e67` as functional specification and
  performance baseline only.
- **Rationale:** Legacy WinForms/C# + Kotlin architecture cannot deliver
  GPU-resident capture/encode, genuine Liquid Glass, or multi-client parity.
- **Rejected:** Incremental v0.3 evolution; shared cross-platform UI framework.

## 2026-12-26 — Single Rust engine crate, no micro-crates

- **Decision:** `crates/engine` holds protocol, transport, session, discovery,
  pairing, capability negotiation, streaming, buffers, adaptive quality, input,
  coordinates, pressure, recovery, config, telemetry, and FFI.
- **Rationale:** Avoid premature generalization; one crate keeps the protocol
  contract and bindings in one reviewable unit.
- **Rejected:** Workspace with many small crates before real consumers exist.

## 2026-12-26 — Legacy wire compatibility optional

- **Decision:** New protocol from first principles; TPEN/TVID compatibility
  only if low-cost.
- **Rationale:** Preserving legacy bytes would constrain codec/input design.
- **Rejected:** Mandatory dual-stack protocol.

## 2026-12-26 — Windows host: native Rust/C++, no WinForms, no mandatory FFmpeg

- **Decision:** Evaluate WinUI 3 / Windows App SDK vs WPF; GPU pipeline
  capture → GPU texture → GPU processing → hardware encoding → transport.
  FFmpeg only if technically advantageous.
- **Rationale:** WinForms cannot deliver premium native UX or GPU-resident
  pipeline; FFmpeg is not an inherited requirement.
- **Rejected:** Keep WinForms; FFmpeg as default encoder backend.

## 2026-12-26 — Clients optimized independently

- **Decision:** Android (MediaCodec/Surface, Compose vs Views vs hybrid,
  AGSL/OpenGL ES/Vulkan) and iPadOS (SwiftUI/UIKit, VideoToolbox, native
  Liquid Glass, Metal) are separate native implementations over the shared
  engine.
- **Rationale:** Each platform has distinct GPU, codec, and glass APIs.
- **Rejected:** Porting Android shaders to iPadOS; shared UI framework.

## 2026-12-26 — USB and virtual display gated on validation

- **Decision:** Android Open Accessory preferred eventually, ADB fallback until
  validated; wireless iPadOS first. Virtual display via IddCx only if
  legitimate signing/distribution is available; never require Secure Boot or
  signature-enforcement bypass.
- **Rationale:** Unvalidated transports/drivers must not block the primary
  working product.
- **Rejected:** Advertising unsupported USB/virtual-display methods.

## 2026-12-26 — Security: no custom crypto, no disabled TLS validation

- **Decision:** Explicit pairing, authenticated encrypted sessions, platform
  credential storage, replay protection, revocation, rate limiting, bounded
  validated messages. Prefer established Rust libraries (rustls, quinn) after
  Gate A investigation.
- **Rationale:** Local-only, no mandatory internet; security is a release gate.
- **Rejected:** Custom cryptography; disabled certificate validation.

## 2026-12-28 — Transport: QUIC via quinn primary, TCP+TLS (rustls) fallback

- **Decision:** Use QUIC via quinn as the primary transport for both control/input
  and media, multiplexed as separate QUIC streams over one connection, with
  TCP+TLS via rustls documented as a swap-in fallback behind an internal
  transport trait. Do not use raw UDP as a standalone transport.
- **Rationale:** QUIC gives native stream multiplexing — reliable streams for
  pen/control/input and unreliable/datagram streams for media — so a lost video
  frame never head-of-line-blocks an input packet. Built-in TLS 1.3 supports
  mutual authentication and pinned identities. QUIC connection migration helps
  the USB↔Wi-Fi failover/return requirement (FEATURE_MATRIX C05) without
  tearing down both sockets. Control traffic is small, so in-stream HOL on the
  reliable control stream is minimal.
- **Risk & mitigation:** quinn is pre-1.0 (v0.11.x). Pin an exact minor version
  (e.g., `quinn = "0.11"`), abstract the transport behind an internal trait so
  TCP+TLS can be swapped in, and treat quinn upgrades as deliberate gate-review
  items.
- **Rejected:** TCP+TLS-only as the primary transport (cross-stream HOL blocking
  would couple pen input to video frame loss); raw UDP standalone (would require
  inventing reliability+encryption, violating "no custom cryptography").

## 2026-12-28 — Security design: pairing, credential storage, replay/rate limits

- **Decision:** Pairing over trusted USB first (enrolled serial + transport ID).
  Each side generates a P-256 identity stored in its platform keystore; exchange
  and pin leaf certificates (Windows pins tablet fingerprint + address + serial
  + DPAPI-protected client identity; Android pins PC cert). Two outbound
  mutually-authenticated TLS connections (pen, video), distinct channel tags,
  8-byte hello echo, no plaintext fallback, no TLS resumption. USB application
  sessions are authenticated (legacy unauthenticated loopback sockets fixed in
  1.0). App-layer: per-session nonces/sequence/timestamps for replay protection,
  rate limiting on handshakes, bounded max payload with strict framing.
- **Credential storage:** Windows = DPAPI `CryptProtectData` (per-user,
  same-computer, MAC integrity, `CRYPTOPROTECT_UI_FORBIDDEN`); Android =
  Android Keystore (non-exportable, optional TEE/StrongBox, key-use
  authorizations, attestation); Apple = Keychain Services/`SecKey` + optional
  Secure Enclave (non-extractable), protection classes, ACL with user presence.
- **Rationale:** Security is a release gate; no custom cryptography, no disabled
  TLS validation; platform credential storage per PROJECT_SPEC.md §15.
- **Rejected:** Custom cryptography; disabled certificate validation; treating
  ADB/USB loopback access as application-level authentication.

## 2026-12-28 — Windows capture: DXGI Desktop Duplication; encoder AMF first; FFmpeg avoided

- **Decision:** Use IDXGIOutputDuplication (DXGI Desktop Duplication) as the
  primary Windows capture API, not Windows.Graphics.Capture (WGC). Use a
  single `VideoEncoder` trait in `crates/engine` with per-vendor backends
  (`AmfEncoder`, `NvencEncoder`, `OneVplEncoder/Qsv`, `MediaFoundationEncoder`,
  plus optional isolated `SoftwareFallback` libx264 behind a feature flag).
  Target AMD AMF first on the dev machine's Radeon RX 9060 XT. Do not make
  FFmpeg a hard dependency; avoid it entirely unless a software fallback is
  proven necessary and isolated behind a feature flag.
- **Rationale:** WGC requires a user-facing `GraphicsCapturePicker` and draws a
  mandatory yellow notification border — unacceptable for an unattended
  background companion. DXGI Desktop Duplication needs no consent UI/border,
  returns a GPU-resident `ID3D11Texture2D` (BGRA) per `AcquireNextFrame` so
  frames stay in GPU memory for processing/encoding, and natively provides
  cursor, dirty rects, move rects, signed negative-origin multi-monitor output,
  per-output rotation, and QPC-compatible frame timing. AMF supports AVC/HEVC/AV1
  with D3D11 texture input (no CPU download), covers RDNA 4 / RX 9000, and its
  standard low-delay config (no B-frames, CBR low-latency rate control, minimal
  lookahead, immediate IDR on request, short GOP) maps to the <35 ms
  capture-to-presentation goal. Fallback order: AMF → NVENC → oneVPL/QSV →
  Media Foundation → optional libx264 last resort.
- **Monitor/rotation/DPI/resize/device-loss/sleep-resume handling:** enumerate
  DXGI outputs per monitor using signed `DesktopCoordinates`; re-enumerate on
  `WM_DISPLAYCHANGE`/arrival-removal; invalidate stale view IDs; apply explicit
  GPU rotation per monitor; set per-monitor DPI awareness and re-query bounds on
  DPI change; on `DXGI_ERROR_ACCESS_LOST`/`DXGI_ERROR_DEVICE_REMOVED` tear down
  duplication + encoder, wait, re-create `IDXGIOutputDuplication`, re-probe
  encoder config, emit fresh nonzero view ID + keyframe before re-mapping input.
  Never reuse stale frames after device loss.
- **Rejected:** WGC as primary capture API (consent UI, yellow border,
  WinRT/CoreWindow-interop heaviness in pure Rust, WGC-based FFmpeg `gfxcapture`
  is capped 60 FPS, BGRA-only, EOF on source loss); FFmpeg as hard dependency
  (not an inherited architectural requirement; reintroduces CPU/GPU round-trips
  via `hwdownload,format=`).

## 2026-12-28 — Rust crate set and protocol byte layout

- **Decision:** Engine dependencies: `tokio` 1.55.x (MIT), `rustls` 0.23.x
  (Apache-2.0 OR ISC OR MIT), `quinn` 0.11.x (MIT OR Apache-2.0), `bytes` 1.12.x
  (MIT), `tracing` 0.1.x (MIT). Pin exact minor versions; avoid rustls 0.24-dev
  and quinn 0.12+ until stable. All are permissive-licensed and compatible with
  the GPL-3.0-only engine.
- **Protocol byte layout (big-endian throughout):**
  ```
  Offset  Size  Field
  0       2     Magic bytes 0x54 0x50 ("TP") — frame resynchronization
  2       2     Protocol version (u16) — current = 1
  4       1     Record kind (u8; stable enum 0–7)
  5       1     Flags (u8)
  6       2     Reserved (u16, must be 0, validated on decode)
  8       4     Sequence number (u32)
  12      4     Payload length (u32)
  16      N     Payload
  ```
  Total fixed overhead: `MAGIC_LEN` (2) + `HEADER_LEN` (14) = 16 bytes.
  Rules: magic bytes `0x54 0x50` at bytes 0–1 for frame resynchronization
  (the version field alone is not a sync marker); stable record-kind enum
  (Hello=0, Capability=1, Input=2, MediaHeader=3, MediaChunk=4, Control=5,
  Heartbeat=6, Close=7) — never renumber; reserved bytes zero on send,
  validated/ignored on receive; payload bounds `MAX_CONTROL_PAYLOAD = 4096`
  for non-media kinds, MediaChunk exempt; length must exactly match remaining
  bytes (strict validation); MediaHeader/MediaChunk only enabled when both
  peers negotiate the video capability via the Capability record — **never
  enable a record type from protocol version alone** (each optional record
  type needs its own capability signal); unknown record kinds rejected on decode.
- **Rationale:** Matches the existing `crates/engine/src/protocol.rs` draft
  (big-endian fields, stable enum values, length validation, payload bounds)
  and PROJECT_SPEC §3 / legacy PROTOCOL.md rule carried into 1.0. All five
  crates are MIT/Apache-permissive with full Windows/Android/macOS/iOS support.

## 2026-12-28 — Android presentation and Liquid Glass

- **Decision:** Hardware MediaCodec async decoder → SurfaceView direct Surface
  output (never CPU ByteBuffers), `PARAMETER_KEY_LOW_LATENCY = 1` (API 30+),
  immediate output-buffer release with render timestamps, `OnFrameRenderedListener`
  for actual presentation timing per BASELINE.md. UI (floating palette, rail,
  editors) as lightweight sibling Views/Compose above the SurfaceView in a
  FrameLayout; do not draw into the video surface. Liquid Glass: AGSL
  `RuntimeShader`/`RenderEffect.createRuntimeShaderEffect` for UI-chrome optics
  only; live backdrop sampling of the video SurfaceView is NOT feasible via
  SurfaceView + AGSL (SurfaceView is a separate surface outside the View render
  tree; sampling would require per-frame PixelCopy, which section 30 forbids).
  Defer true video refraction to Gate E pending TextureView/GPU-composition
  investigation. Gate AGSL behind API 33+ with fallbacks given minSdk 26.
- **Rationale:** SurfaceView is the lowest-latency, GPU-resident presentation
  choice and matches legacy `VideoLink`. Sibling Views/Compose composite over
  video via SurfaceFlinger without CPU readback. AGSL per-pixel shaders enable
  glass-like distortion over UI chrome; no native Android "Liquid Glass" API
  exists, so it must be custom-built.
- **Open:** Decoder selection on the Honor Pad V9 (runtime `MediaCodecList`
  probe for hardware HEVC vs AVC, low-latency support, alignment, exact
  size/rate); whether SurfaceView vs TextureView is acceptable once the
  sampling question is resolved; minSdk 26 vs modern glass API gates.

## Open decisions (pending specialist investigations)

- Encoder ABI: Rust FFI boundary to AMF/NVENC/oneVPL/Media Foundation, D3D11
  texture handle export/import across FFI, engine-crate ownership of vendor
  backends without premature micro-crate generalization.
- Protocol magic bytes: confirmed — 2-byte magic `0x54 0x50` ("TP") at bytes
  0–1 for frame resynchronization; `MAGIC_LEN = 2`, `HEADER_LEN = 14`, total
  fixed overhead 16 bytes (see `crates/engine/src/protocol.rs`).
- QUIC connection migration for USB↔Wi-Fi failover (C05): confirm quinn
  migration satisfies "returns to validated USB without dropping in-flight pen
  strokes" or whether the engine needs its own session-recovery layer.
- Mutual auth / pinned certificate shape over QUIC: rustls client certificates
  + pinned trust anchors; enrollment and storage (DPAPI Windows, Keystore
  Android).
- Android: decoder selection on Honor Pad V9; SurfaceView vs TextureView
  tradeoff once sampling is resolved; minSdk 26 vs modern glass API gates.
- iPadOS: exact iPad model unknown; signing/distribution path unresolved;
  runner+Xcode confirmation for iPadOS 26 simulator tests; Apple Pencil model
  for testing + pressure gating.
- Windows presentation: WinUI 3 vs WPF (does not block Gate A).

## 2026-12-29 — Gate B slice is stub/skeleton only; MSVC/CI verification is the next gate

- **Status:** The Gate B vertical slice landed in `crates/engine` as trait + `Stub*` + platform-skeleton pairs behind feature gates (`transport`, `capture`, `encode`, `decode`, `input`), plus FFI handle exports (`tpen_capture_*`, `tpen_encoder_*`, `tpen_decoder_*`, `tpen_input_injector_*`) through commit `87a7d02`. **None of the five backends is real functionality:** no DXGI COM calls, no AMF SDK calls, no quinn/rustls sessions, no JNI/MediaCodec calls, no Win32 synthetic-pointer injection. Unit tests exercise stubs only. This is not Gate B and not a release candidate.
- **Toolchain:** Local machine (Rust 1.100.1) has no MSVC linker / Windows SDK, so `cargo test` and gated `cargo check` cannot link locally. `.github/workflows/rust.yml` already runs both `cargo check` and `cargo test --features "transport capture encode decode input"` on windows-latest (needs Gate A); the branch is not pushed, so CI has not run.
- **Next:** MSVC/CI verification of the stubs, then replace skeletons with real DXGI capture, AMF encode, QUIC/rustls authenticated transport, MediaCodec decode, and user32 input injection. No more stubs are to be added without re-opening Gate B scope. Owner approval required before push/tag/merge/release.
