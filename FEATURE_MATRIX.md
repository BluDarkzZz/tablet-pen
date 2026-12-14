# Tablet Pen feature matrix

This is a preservation checklist for **v0.2.2 / 7c59d56**. Each row describes an existing behavior and an observable check for a future implementation. It does not authorize starting a rewrite. Rows describe current code unless marked as a limitation. Acceptance checks are instructions for testing, not claims that every device passed. See [BASELINE.md](BASELINE.md) for actual coverage, [HANDOFF.md](HANDOFF.md) for open reports and [ARCHITECTURE.md](ARCHITECTURE.md) for implementation details.

## Distribution and onboarding

| ID | Existing behavior | Check for parity |
| --- | --- | --- |
| S01 | Self-contained Windows 11 x64 companion in a portable ZIP, Android 8+ APK standalone and inside ZIP | Extract on a clean PC without a development SDK. Launch the app and compare the two APK hashes. Keep metadata, notices and helper files together. |
| S02 | Setup guide explains USB data cable, unlocking, developer options, debugging authorization and initial pressure test | Begin without pairing. Follow setup through the Android RSA prompt to the inspector on a blank canvas. |
| S03 | Consent-based managed installation of Google USB tools and FFmpeg, license link, progress, checksums and reuse | Decline, retry, reject a corrupt archive, complete setup, then restart with the tools already present. No separate manual ADB install should be needed. |
| S04 | Existing ADB chooser, SDK/PATH discovery, adjacent or managed video tools and manual video helper | Pick a working ADB path, restart and reconnect. Exercise missing-tool recovery without losing preferences. |
| S05 | Enroll the selected physical USB tablet and remember the monitor | A different device or unauthorized tablet cannot silently take over an enrolled session. Verify re-enrollment handles the old pairing. |
| S06 | Companion installs/updates its APK from bundled metadata, preserves newer or equal installed versions | Upgrade a same-signer earlier preview. Retain settings. A mismatched signer must leave the installation intact and report the failure. |
| S07 | Single-instance desktop, ordinary-user launch, explicit elevated relaunch for privilege mismatches | A second launch shows the existing window. Check standard privilege operation first. An elevation action is deliberate. |
| S08 | Start at Windows sign-in, hide to tray, tray double-click and menu | Verify Connect, Pause/Resume pen, Settings, Pen Inspector and Quit. Recheck sign-in after moving the extraction folder. |
| S09 | Command-line launch, setup, initial mirror hint, alignment/inspector and shutdown entry points | Confirm [documented switches](ARCHITECTURE.md#processes-ui-and-lifecycle) and scripts can address an existing instance without creating a second worker. |

## Connections and recovery

| ID | Existing behavior | Check for parity |
| --- | --- | --- |
| C01 | Distinct low-latency pen/control and video sockets for the same monitor | Verify both USB reverse mappings and both stream statuses. Isolate a failed video path. A pen-ready message alone must not be mistaken for a usable image. |
| C02 | Enrolled serial plus per-attachment ADB transport identity and automatic activity launch | Reconnect with a new transport ID. Recover both ports, the correct tablet, monitor and stored profile without manual shell commands. |
| C03 | Healthy-stream guard, repeated discovery observations and duplicate-launch suppression | Repeat `preferUsb` on a working session and simulate a short discovery miss. Avoid a persistent socket restart or unnecessary Wi-Fi transition. |
| C04 | Tunnel repair, app recovery and limited ADB rediscovery | Remove one mapping, then test stopping the app and removing both tunnels. Verify repair, fresh pen and actual decoder frames without repeated launch loops. |
| C05 | Auto favors healthy USB, uses paired Wi-Fi after sustained loss and returns to validated USB | Physically unplug during a stroke, lift, draw wirelessly, then reconnect. Both channels must move back. Check no stuck stroke, keys, fingers, duplicate worker or replay. |
| C06 | USB only and Wi-Fi only modes persist | With USB only, cable loss waits for USB. With Wi-Fi only, plugging in for charge keeps drawing wireless. Reject a wireless-only choice without pairing. |
| C07 | USB enrollment exchanges Wi-Fi identities and address, supports re-pair, refreshes a changed LAN address over USB | Connect the intended device, pair over USB, switch LAN address and reconnect USB. Check subsequent Wi-Fi reachability. |
| C08 | Mutually authenticated, pinned TLS on both Wi-Fi channels with distinct channel tags | Confirm both outbound PC connections and actual drawing/decode. Reject missing, wrong, expired or unpaired identities and incorrect channel tags. No plaintext fallback on the LAN. |
| C09 | Windows per-user protected identity, Android Keystore, forget controls on both devices | Forget the pairing on both sides. Old identities must no longer provide a working pair. USB remains available. |
| C10 | Full connection pause/resume, separate input pause, manual start/stop listening when unenrolled | Verify connection pause persists and suppresses reconnect. Pen pause releases injected state while the mirror stays live. Resume requires fresh contacts. |
| C11 | Foreground tablet lifecycle, keep-awake while ready, stale view invalidation and shutdown cleanup | Background the activity, change monitor, stop the worker or quit the tray during input. Check releases, closure and clean restart. |
| C12 | Recovery states on both devices | Exercise waiting, authorization, missing USB tools, missing monitor, connecting, waiting for mirror, pairing error, live USB/Wi-Fi, input paused and connection paused. Check setup, Developer options, retry, choose monitor, pair again and resume actions where applicable. |

## Mirror, mapping and streaming

| ID | Existing behavior | Check for parity |
| --- | --- | --- |
| V01 | Select one attached Windows monitor, live monitor inventory, physical pixel bounds and crop preview | Use a secondary screen with negative origin and different DPI. Disconnect/reconnect it. Do not silently draw at stale coordinates. |
| V02 | Fit shows the entire monitor with aspect-preserving padding | Map four outermost image pixels and center. Letterbox areas must not become extra desktop. |
| V03 | Fill uses a centered monitor crop matching the tablet view | Confirm hidden desktop edges remain unreachable and no stretching occurs. Check portrait and landscape. |
| V04 | Region uses monitor-local left, top, width and height with bounds validation | Select a nonzero offset, test edges and center, reject an out-of-bounds rectangle. Physical offset validation remains open. |
| V05 | Auto, Native, 720p, 1080p, 1440p, 4K and Custom size choices | Check preset bounding boxes, orientation, custom 2–8192 dimensions, decoder alignment and actual stream size. A preset need not fill both dimensions. |
| V06 | Saved view wins over initial Auto or 720p host hint. Both ends edit framing and profile | Edit on one side and observe confirmed state on the other. Restart with the saved choice. Check compatibility with older nine-field profiles. |
| V07 | 30/60/90/120 FPS targets with monitor, display mode, decoder and encoder checks | Probe unsupported combinations. Keep Apply disabled on failure and distinguish actual visible cadence from the requested rate. |
| V08 | Auto prefers compatible hardware HEVC, explicit H.265 or H.264, hardware encoder probing and AVC software fallback | Test explicit modes and Auto with HEVC unavailable. Confirm the negotiated encoder, decoder and actual codec. Check recovery from a failed profile. |
| V09 | Economy, Standard and High quality with size/rate/codec-dependent bitrate | Check target bitrate, quality persistence and readable text, thin lines, grayscale and colors at different settings. |
| V10 | Windows cursor capture, GPU crop/scale and low-delay video, Android MediaCodec to SurfaceView | Use a moving pattern with the pointer visible. Verify upright rotation, decoder startup and recovery on surface recreation. |
| V11 | Configuration, fresh keyframe and new nonzero view ID before mapped input | Switch streams while drawing. Suppress stale packets and contacts until the new image renders and pad dimensions match. |
| V12 | Independent pen path, bounded video frames, stale/drop recovery at a fresh keyframe | Exercise transient delay, missing reference and decoder stall. Avoid decoding dependent frames against the wrong reference or injecting into a stale view. |
| V13 | Sustained Wi-Fi delay can step down the transmitted bitrate. USB retries the selected profile | Induce backlog on an authorized test network. Verify saved quality, FPS, framing and codec survive and reconnect restores the requested profile. |
| V14 | Cross-device probe/apply, stale-edit rejection, request IDs, timeouts and confirmed state | Race a PC edit with a tablet editor or view change. Reject stale base values. A rejected probe or unrendered draft must not be reported as saved. |
| V15 | Negotiated older wire versions, optional settings and capabilities | Test supported legacy fixtures. Hide unavailable controls, reject malformed frames and never infer direct touch from a version number alone. |

## Stylus and pressure

| ID | Existing behavior | Check for parity |
| --- | --- | --- |
| P01 | Real Android stylus and eraser classification, hover enter/move/exit, historical samples and unbuffered dispatch | Check hover without contact, very light strokes, fast curves, lift and leaving range. Keep historical events in timestamp order. |
| P02 | Synthetic Windows Ink PT_PEN injection with down/move/up, last position on lift and fresh-down recovery | Check a blank Krita Windows Ink canvas and CSP TabletPC canvas. A move after cancellation must not begin a new stroke. |
| P03 | Pressure from the device's advertised range, finite clamping and 0–1024 Windows scale | Compare raw, normalized, mapped and delivered pressure. Exercise missing ranges and near-maximum rounding. |
| P04 | Signed X/Y tilt from Android inclination and orientation. Independent availability flags | Lean right and toward the bottom. Check the expected positive component and absent-axis behavior. Do not substitute azimuth for axial rotation. |
| P05 | Primary/secondary stylus buttons, barrel projection, eraser inversion and hover | Check button changes while hovering and drawing. Switch between tip and eraser. Both buttons are represented on the wire and share a Windows barrel flag. |
| P06 | Soft 42/68/86, Linear 25/50/75 and Firm 14/32/58 at 25/50/75% input | Verify corresponding output, fixed endpoints 0 and 100%, piecewise linear interpolation and correct preset selection. |
| P07 | Custom monotone curve on PC and tablet, Windows graph and Android local pen test area with raw/output preview | Try neighboring limits. Cancel a draft, then apply and verify all three stored values after restarting and reconnecting. Preview strokes must stay out of the drawing app. |
| P08 | Bounded writer batches, idle heartbeat, timeout and local Windows injection recovery | Test queue pressure, broken or partial records and abrupt disconnect. Do not replay old down/up boundaries. Windows pointer rejection should allow a fresh stroke. |
| P09 | Matching normalized coordinates for pen and touch across image changes | Repeat edges and center in all three framing modes with the toolbar open and folded. Check beneath visible controls with a stylus. |

## Fingers and drawing shortcuts

| ID | Existing behavior | Check for parity |
| --- | --- | --- |
| T01 | Hand control on the tablet and **Touch and keys** on Windows select the canvas policy | Change in either direction, reconnect and restart. Legacy `canvasGestures` preferences migrate logically. The receiving peer must support the selected mode. |
| T02 | **Touch** sends one or two native Windows fingers, including outside drawing apps | Tap controls, drag, scroll and pinch. Verify focus changes, single press and release, and second-finger transitions. Apps decide which touch gestures to honor. |
| T03 | **Gestures** ignores single fingers and uses two contacts over foreground Krita/CSP | Enable native app gestures and try pan, zoom and rotate. Start over the wrong process or change focus. No unrelated window should receive a drawing gesture. |
| T04 | **Pen only** blocks mirrored finger input and retains local finger controls | Tap and drag the desktop with a finger. Verify no contact reaches Windows, then open the tablet rail and draw with the pen. |
| T05 | Independent simultaneous pen plus fingers in Touch and Gestures | With updated peers, test pen-first and finger-first, fingers during hover, moves, pressure and separate release/cancel. The stylus never consumes a finger slot. |
| T06 | Stable two-slot tracking, independent finger lifts, repeated-move suppression and cancellation | Exercise 1 → 3 → 2 → 3 → 1 → 0 masks, swapped Android pointer order, excess contacts, out-of-bounds and shared interruption. No phantom contacts. |
| T07 | Foreground-aware, fixed shortcut profiles with feedback for unsupported apps | Switch between CSP, Krita and another app. Check the rail labels, enabled buttons and release of owned keys on focus loss. |
| T08 | Undo, Redo, Brush, Eraser and brush sizing | Undo sends Ctrl+Z. Redo sends Ctrl+Shift+Z in Krita or Ctrl+Y in CSP. Check B and E. Verify Unicode `[` and `]` size changes on an AltGr layout. |
| T09 | CSP-specific Pen, Pick color and Select | Check P, I and M in CSP. Keep these actions out of the Krita and unsupported-app profiles. |
| T10 | Space, Ctrl, Shift and Alt, momentary Hold or toggle Latch | Use a finger modifier while drawing. Verify unlock, collapse, focus change, pause and disconnect cleanup without lifting a physically held key. |
| T11 | Floating palette with hand button, expanded two-column tools, More/Back, scrolling, drag position, left/right side and idle fold | Move and reopen the palette. Check persistence of side and vertical position, PC side/latch edits, idle folding and held-modifier behavior. Stylus input passes through the rail. |
| T12 | Quick access to Mirror, Pressure, Wi-Fi, Stats, Side and Hold/Latch | Verify access when no drawing app has focus, disabled states when a feature is unavailable, and that dismissing editors leaves the canvas aligned. |

## Presentation, diagnostics and support

| ID | Existing behavior | Check for parity |
| --- | --- | --- |
| D01 | Windows Device, Display, Video, Pen, Touch and keys, and Advanced pages | Check navigation, scrolling, monitor preview, staged settings, validation feedback and disabled actions while offline. |
| D02 | Coordinated artwork, icon, translucent panels, animated controls, Windows system theme and contrast handling | Check compact and wide layouts, multiple DPI scales, light/dark and high contrast. Important controls remain legible when effects are unavailable. |
| D03 | Fullscreen Android connection card, local overlay, compact/wide pressure and mirror editors | Rotate and resize, include cutouts and safe insets, test blur-disabled devices and bright/dark canvases. No continuous video readback for glass. |
| D04 | Live connection, pairing and separate pen/video readiness, device model, framing, active codec, size, target bitrate, target and decoder FPS | Compare the Windows dashboard, tray text and Android Stats with the active session. Confirm labels distinguish target and actual measurements. |
| D05 | Windows live pen data and pressure meter, tablet stats toggle | Observe contact, coordinates, pressure, tilt, buttons and timing where supplied. Confirm stats visibility persists. |
| D06 | Alignment test window with moving pattern, crosshairs, color chips, small text and logged pointer coordinates | Open on the selected monitor. Compare intended pixels to actual WM_POINTERDOWN locations and close safely. |
| D07 | Pen Inspector test canvas, variable-width stroke, marker at first received 1024 and per-stage statistics | Compare Android raw, after curve, injected and received values. Check last contact, peak, full-scale indication, first full time, stroke counts and duration. Clear and repeat. |
| D08 | Inspector wire comparison, raw axis metadata, Windows pointer history and separate diagnostic ZIP | Verify tracing can start and stop, matched sample bytes and `summary.txt` / `pen-trace.txt` output on a synthetic drawing. Review before sharing. |
| D09 | Rolling connection log and Advanced diagnostic export | Confirm `connection.log` and `profile.json` capture the relevant device, transport and profile state. Redact identifiers and stroke data. |
| D10 | Regression tests, calibrated live checks, release checksums, documented trust model, license assets and reproducible source builds | Use [AGENTS.md](AGENTS.md) and [test inventory](BASELINE.md#test-inventory). Keep upgrade and compatibility tests across both apps. |

## Limits to carry into any comparison

- The supported interaction is one selected mirrored monitor, one stylus and up to two simultaneous fingers. WinTab-only programs, a virtual second monitor and unrestricted multi-device input are outside current coverage.
- Direct touch can operate the desktop. Pen only is a user preference. USB has no independent peer authentication, and ADB debugging remains necessary for the current cable workflow. Preserve disclosure of these boundaries until the implementation changes.
- The hardware and receiving app can suppress finger events near a pen. A high requested frame rate, HEVC support or two established sockets cannot by themselves establish smooth drawing. Keep unresolved hardware cases visible in the test report.
