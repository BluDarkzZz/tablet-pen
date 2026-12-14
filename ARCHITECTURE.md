# Tablet Pen 0.2.2 architecture

This describes commit `7c59d56`. Follow [AGENTS.md](AGENTS.md) for build commands and [PROTOCOL.md](PROTOCOL.md) for field offsets. All Windows filenames below are relative to [windows/TabletPen/](windows/TabletPen). Kotlin files are in [android/app/src/main/java/dev/tabletusb/pen/](android/app/src/main/java/dev/tabletusb/pen). There is no cloud relay, desktop service, virtual monitor or custom kernel driver.

## System map

```text
Windows user session                                      Android foreground activity

Program → MainWindow (WinForms + tray)                    PenActivity
            ├─ UsbAutomation → adb  ── USB setup ───────→   ├─ package install / launch
            ├─ WifiPair ────────────── enrollment ──────→   ├─ WifiPairingProvider
            └─ stdin / stdout                               ├─ connection panel, rail, editors
               TabletPen worker                            │
                 PenServer        ←── TPEN ─────────────   PenLink ← PenPad + CanvasFingers
                 │  └─ focus and capability bytes ─────→     │
                 ├─ PenSession → NativePen → Windows Ink     │
                 ├─ CanvasTouch → Windows touch              │
                 └─ DrawingKeys → SendInput                  │
                        ↕ shared MirrorState                 ↕ displayed view ID
 monitor → FFmpeg → VideoServer   ─── TVID ─────────────→   VideoLink → MediaCodec → SurfaceView
                        ↕         ←── probes, state ────     ↕
                  StudioSession   ─── settings ─────────→   PenActivity + preferences
```

Arrows describe application data. The TCP initiator changes with the transport. One worker owns the chosen monitor, the transport and both sockets. Pen reads are synchronous on a dedicated path. Capture and video run independently, sharing the current viewport. A live socket alone is insufficient for drawing on a mapped v4 view.

## Processes, UI and lifecycle

| Owner | Files and responsibilities |
| --- | --- |
| Windows entry | [Program.cs](windows/TabletPen/Program.cs), `app.manifest` and `TabletPen.csproj`. Per-user single instance with registered window messages, PerMonitorV2, x64 struct layouts. Normal desktop user by default. Elevation is explicit and changes the trust boundary. |
| Desktop shell | `MainWindow.cs` plus partials `StudioShell.cs`, `StudioSession.cs` and `UsbAutomation.cs`. Tray, display enumeration, connection state, setup, draft vs live settings, diagnostics, worker supervision and display changes. `StudioText.resx` contains shared copy. Minimize/close can leave the tray running. Quit it before replacing the binary. |
| Presentation | `StudioGlass.cs`, `GlassPanel.cs`, `StudioFields.cs`, `StudioReadouts.cs` and `TabletArt.cs` draw controls, artwork, previews and graphs. DWM effects depend on Windows support and high contrast. `AlignmentTest.cs` and `PenInspector.cs` supply separate test surfaces. |
| Android entry | [AndroidManifest.xml](android/app/src/main/AndroidManifest.xml) declares INTERNET, ACCESS_NETWORK_STATE, no backup, an exported `singleTop` launcher handling configuration changes, and the DUMP-protected pairing provider. `PenActivity.kt` owns the awake fullscreen window, Surface lifecycle, layout, transport and settings. |
| Android interaction | `PenPad.kt` receives pointer events over the image. `DrawingToolbar.kt` and `TouchSheet.kt` handle fingers on local controls. `ConnectionPanel.kt` gives setup and recovery actions. `MirrorEditor.kt`, `PressureEditor.kt` and `EditorSheet.kt` manage adaptive editors. `StudioArt.kt`, `Glass.kt` and [resources](android/app/src/main/res) contain artwork, glass and labels. Filtered copies of static art and a contrasting live overlay avoid copying the active SurfaceView. |

Host command-line entry points include `--tray`, `--monitor <device>`, `--setup-usb <serial>`, `--pair-wifi`, `--inspect-pen`, `--alignment-test`, `--close-alignment-test`, `--initial-mirror 720p` or `auto`, and `--exit`. Some change the running instance or persisted settings.

The UI launches the same executable with `--input-worker <monitor>` or `--wifi-worker <monitor>`. Parent stdin commands include `INSPECT ON/OFF`, `PAUSE ON/OFF` and `STUDIO <json>`. Worker output includes `STAT`, `TRACE`, `STUDIO`, `PEN OFF` and human-readable status. Parsing and wording are coupled in places. Check both ends before changing status text. Closing stdin signals cancellation even on GUI loss. Stop waits up to 3 s and defers a replacement if the old process is still exiting. Monitor changes invalidate old bounds. Pen pause advances a worker epoch and releases injected state while video can continue. Connection pause stops the session.

Android activity pause releases input immediately. With both USB links healthy, socket disposal waits 250 ms for a possible `singleTop` pause/new-intent/resume sequence. A redundant `preferUsb` intent leaves a healthy USB pair intact. A real stop closes both links. Surface loss and view changes invalidate drawing. The activity uses generation and revision checks for stale callbacks. A transient panel refresh change alone need not restart a modern stream.

## Transport selection and setup

| Path | TCP connection direction | Boundaries |
| --- | --- | --- |
| USB | Android connects to `127.0.0.1:39871` for pen and `:39872` for video. ADB reverse maps each device port to the matching Windows IPv4 loopback listener. | Authorized debugging host, enrolled serial and current transport ID. No application authentication or TLS on these local sockets. Other processes able to reach either endpoint share trust. |
| Wi-Fi | Windows connects outbound to the tablet's Wi-Fi IPv4 address, TCP 39971 for pen and 39972 for video. | Two separately authenticated TLS sessions. The tablet listens while the foreground activity is seeking a paired host. Needs direct LAN reachability. |

1. **Install support.** [SupportPackage.cs](windows/TabletPen/SupportPackage.cs) pins exact archive sizes and SHA-256 for Google Platform-Tools 37.0.3 and Gyan FFmpeg 8.1.2 Essentials. Setup downloads with consent under `%LOCALAPPDATA%\TabletUSB\tools`. `UsbAdb.Find` considers the chosen executable, managed copy, SDK environment roots, the local Android SDK and PATH. FFmpeg prefers the expected folder beside the app, then the managed copy. [Setup-VideoTools.ps1](Setup-VideoTools.ps1) supplies the manual path.
2. **Enroll.** [UsbAdb.cs](windows/TabletPen/UsbAdb.cs) identifies the USB device with `-d` and uses the returned serial for future matches. Target commands use `-t` and the current transport ID. `EnsureApp` reads adjacent `android/output-metadata.json` and compares the installed version code. An equal or newer app is kept. Older or missing apps are installed with replacement allowed. Restore the two reverse mappings, make the worker available and launch `dev.tabletusb.pen/.PenActivity` with `preferUsb`.
3. **Observe.** [UsbAutomation.cs](windows/TabletPen/UsbAutomation.cs) polls about every 1.5 s with overlapping polls suppressed. [UsbHandoff.cs](windows/TabletPen/UsbHandoff.cs) treats pen online plus video ready and a status less than 5 s old as streaming. A transient empty device list should not tear it down. Handoffs require repeated matching observations at least 2 s apart. These are decision thresholds, not measured reconnect times.
4. **Recover.** Inactive sessions recheck tunnels on a roughly 6 s schedule and repair missing entries without gratuitous relaunches. A missing-device path checks Windows physical presence via Configuration Manager after 8 s. An empty ADB server can be restarted once per outage if Windows still sees the enrolled hardware. While attached, the paired address can be refreshed about every 30 s. Check ADB presence, tunnel state, actual worker state and last rendered view separately.
5. **Select.** Auto favors a viable cable, can wait for paired Wi-Fi after sustained USB loss, and validates both tunnels and the target before retiring working Wi-Fi. USB only waits for the cable. Wi-Fi only stays wireless while charging. Android tries USB first and alternates bounded wireless accepts while paired. Each channel retries independently. An interruption requires new input boundaries.

### Pairing and identity

[WifiPair.cs](windows/TabletPen/WifiPair.cs) implements PC enrollment, DPAPI identity handling and `DrawingChannel`. [WifiPairing.kt](android/app/src/main/java/dev/tabletusb/pen/WifiPairing.kt) supplies the provider and `DrawingTransport`. Enrollment verifies the selected USB serial, then calls `content://dev.tabletusb.pen.usbpair` via ADB. The provider checks shell/root UID in addition to the manifest permission. A separately authorized wireless debugging shell also has that authority.

Windows generates a P-256 client identity. Android pins the PC certificate, generates a P-256 key in Android Keystore and returns its public certificate and LAN address. Windows pins the SHA-256 fingerprint and protects the client identity with current-user DPAPI. The Android signing key permits the digest modes needed by the TLS provider, including prehashed ECDSA. These keys are distinct from the APK signing certificate and ADB RSA identity.

Both channels require TLS 1.2 or 1.3, matching valid leaf certificates and possession of the corresponding private keys. Windows disables TLS resumption. After authentication Windows sends the eight-byte `TWFI` v1 header with channel 1 or 2 and checks the echo. TPEN and TVID then run in their usual directions. Re-pair over authorized USB on identity mismatch. Forget both sides when retiring a device. See [SECURITY.md](SECURITY.md).

## Pen, touch and shortcuts

[PenLink.kt](android/app/src/main/java/dev/tabletusb/pen/PenLink.kt) writes to [PenServer.cs](windows/TabletPen/PenServer.cs). [Wire.cs](windows/TabletPen/Wire.cs) validates samples. TCP record reads must tolerate fragmentation. Multi-byte fields use big-endian order and floats use binary32.

| TPEN element | Current behavior |
| --- | --- |
| Hello | Android sends `TPEN`, uint16 version 4 and uint16 record size 64. Windows echoes a supported hello. v1/v2 use 32-byte records, v3/v4 use 64. |
| Kinds 0–6 | Heartbeat, hover, down, move, up, leave and cancel. Flags, Android uptime, normalized x/y, mapped pressure, tilt and azimuth. Extended records include raw pressure, range, buttons, tool, history, curve, axes and original angles. v4 carries the view ID at bytes 54–55. |
| Kind 7 | Fixed shortcut ID plus action (tap, press or release) and zero padding. Foreground eligibility is rechecked. |
| Kind 8 | Optional inspector header followed by the writer's ASCII hex copy of a sample. Allows comparison with the received bytes. |
| Kind 9 | Two-finger gesture, begin/move/end/cancel, view ID and two stable normalized x/y pairs. Both contacts must begin over the eligible foreground application. |
| Kind 10 | Direct touch adds a two-bit active mask at byte 20. Begin with slot 1. Move masks 1, 2 or 3 retain at least one previous contact. End/cancel clears both. May change application focus. |
| Reverse control | 0 disables shortcuts, 1 permits legacy drawing shortcuts, 2/3 toggle tracing. `TPK1` heartbeat requests extended profiles (4 CSP, 5 Krita). `TPT1` requests direct touch, acknowledged separately with 6. Old peers can ignore the markers. |

**Sampling.** `PenActivity` enables split motion events on the root FrameLayout so a toolbar finger and a drawing stylus can use different views. The rail declines stylus and eraser input. `PenPad` requests unbuffered dispatch and identifies the stylus/eraser by tool and pointer index. Historical samples retain their Android timestamps and precede the current one. Button state comes from the whole event. Pressure range lookup tries the event source, stylus source and device range. [PressureCurve.kt](android/app/src/main/java/dev/tabletusb/pen/PressureCurve.kt) clamps normalized input and linearly interpolates five knots. Missing axes clear the corresponding masks. `CanvasFingers.kt` recognizes finger IDs separately, including mixed or separate MotionEvents, filters unchanged contacts, and cancels invalid or excessive contacts.

**Latency and boundaries.** A nonblocking writer queue holds 64 batches. With tracing off, only compatible pending single hover records or touch moves with the same view and unchanged mask can replace a queued tail. Over 100 ms the writer can skip batches consisting entirely of pen hover/move. Over 250 ms or on overflow it breaks the connection. Idle heartbeat is 400 ms. Windows uses 2 s I/O timeouts and checks partial reads. Never replay an old queue on a new connection. These implementation thresholds supersede the older timing paragraph in PROTOCOL.md.

**Injection.** `PenSession.cs` drives `NativePen.cs` using user32 synthetic PT_PEN. It enters range before contact, rounds supported pressure to 0–1024, updates the last point on lift and handles inversion by leaving and re-entering range. Both Android barrel buttons map to the Windows barrel bit. Tilt derives from azimuth and inclination via the signed shaft projection described in the protocol. Axial rotation is not inferred. Orphan contact moves cannot create a stroke. Windows errors 87/21 reset the pen locally and require a fresh down. `CanvasTouch.cs` has its own PT_TOUCH device, masks and release logic. Finger lift must leave pen pressure intact and vice versa. Shared pause, view loss and disconnect end both.

**Keys.** `DrawingKeys.cs` checks foreground process names `krita` and `CLIPStudioPaint`. Only fixed chords go through `SendInput`. Brush size uses Unicode bracket press/release pairs for AltGr layouts. Track ownership to avoid releasing physical keys. Focus loss releases owned keys and drawing gestures. Direct touch has different focus rules. Match app privilege levels when investigating rejected input.

**Inspector.** `InspectorData.cs` and `PenInspector.cs` compare raw Android, after-curve, attempted Windows injection and the inspector canvas's actual WM_POINTER history via `GetPointerPenInfoHistory`. Each stage tracks its own last, peak and first full-scale time. The worker and receiver have independent clocks. The inspector cannot see CSP brush-engine output. Its ZIP contains `summary.txt` and `pen-trace.txt`.

## Video, geometry and settings

1. **Handshake.** [VideoLink.kt](android/app/src/main/java/dev/tabletusb/pen/VideoLink.kt) prefers TVID v4, with older v3/v2 paths. [VideoServer.cs](windows/TabletPen/VideoServer.cs) also accepts v1. The echoed eight-byte hello precedes three timing probes. The best round trip maps Unix capture milliseconds onto Android monotonic time. v2+ supplies physical monitor dimensions, refresh and initial resolution hint.
2. **Propose.** `MirrorCapabilities.kt` queries MediaCodecList for named decoders, hardware acceleration, alignment, exact size/rate and low-latency support. The candidate list favors hardware HEVC, then AVC in Auto. A preferred codec restricts offers for the requested mode. Validate target FPS against the monitor and tablet's supported refresh at the current size. Prefer the requested display mode when available.
3. **Validate.** Android sends `P` to probe or `R` to request a stream, followed by 26 int32s in v2 or 30 in v3/v4. Extra fields describe codec, quality, decoder FPS limit and max panel millihertz. `MirrorGeometry.cs` checks the request against the actual selected monitor. Windows tries a real configuration plus IDR with a 4 s probe deadline per candidate and caches successful configurations for this connection.
4. **Capture.** [MonitorCapture.cs](windows/TabletPen/MonitorCapture.cs) maps GDI name to attached DXGI adapter, output, rotation, HMONITOR and refresh. FFmpeg `gfxcapture` uses upright monitor coordinates, captures the cursor and applies crop and bicubic sizing before download. The timed path currently skips the extra `GpuScale` encoder variant and converts downloaded BGRA to limited-range BT.709 NV12 or YUV420P. Legacy paths include `ddagrab`. Vendor order favors NVENC, AMF or QSV for the selected GPU. Only AVC has a `libx264` software encoder fallback.
5. **Encode and transmit.** Low-delay configuration uses no B-frames, roughly half-second GOPs and flushed FLV output. `VideoFlvReader.cs` parses AVC and enhanced HEVC packets and produces Annex B parameter sets and access units. Each record has type byte, int64 timestamp or revision, int32 payload length and bounded payload (4 MiB maximum). Types 0/1/2 are configuration/key/dependent, 3 is a new view, 4 is probe success and 5/6 report errors. Timed frames carry send time and sequence. Repeat parameter sets at keyframes.
6. **Decode and commit.** Android feeds MediaCodec directly to the SurfaceView, requests low latency when supported and tracks output release and first render separately. Each new view starts with fresh configuration. On failure try remaining offers, a previously confirmed choice, Auto or a 720p30 fallback as applicable. Only the current rendered choice is persisted. Never assume the draft, saved preference and running encoder are identical.
7. **Recover.** Windows rejects timed frames older than 150 ms or more than 10 ms in the future and waits for a new keyframe. After startup Android checks incoming age against −15 through 150 ms. Missing references require a fresh IDR. After 2.2 s of sustained backlog USB retries the same profile. Wi-Fi can step the requested quality field down temporarily without replacing the saved choice. Decoder output staleness and stalled-output watchdogs are separate. See [BASELINE.md](BASELINE.md) for metric definitions.

### One geometry for image and input

[MirrorGeometry.kt](android/app/src/main/java/dev/tabletusb/pen/MirrorGeometry.kt) defines Fit as the full desktop, Fill as a centered source crop matching the available tablet area, and Region as a validated monitor-local rectangle. A zero-size default region selects the full monitor. Auto caps by source and view. Native uses source size. Presets and Custom specify bounding boxes. Use aspect-preserving fit then round down to decoder alignment (at least 2). The encoded size may differ from the preset label.

`PenActivity.fit` places the picture and transparent input pad together. `enablePen` waits for the current rendered frame and matching view dimensions. The floating rail overlays them. Pen and fingers normalize inside the pad using `width - 1` and `height - 1`. `MirrorState.Publish` issues a nonzero 16-bit view ID. `VideoViewport.At` offsets the selected monitor by the crop. For each axis, map the normalized coordinate onto the inclusive crop span, add the signed desktop origin, then subtract the virtual desktop origin for injection. Do not use encoded pixel count as the desktop span. Windows drops stale v4 coordinates and still accepts cancellation.

### Control plane and persistence

TVID v4 adds tablet `S` records (length and 2–4096 bytes of UTF-8 JSON) and host type 7 JSON. `StudioSession` consumes `state` and request-correlated `reply`. Profile probe/apply, curve, rail and touch edits carry a current view and expected previous value (`base`). `PenActivity.remote` rejects stale edits, invalid values and conflicting tablet editors. Profile acceptance still needs actual render confirmation. Pen capability status travels separately.

| Location | Stored state |
| --- | --- |
| `HKCU\Software\TabletUSB\TabletPen` via `UsbSettings.cs` | `UsbSerial`, `Monitor`, `Adb`, `WifiPairV1`, `ConnectionMode` (legacy `WifiOnly`), `InitialMirror` and `Paused`. The current-user Run value `TabletUSB Pen Display` points to the executable with `--tray`. Recheck that path after moving the app. |
| Android `drawing` preferences | `pressure` CSV, `touchMode` (legacy `canvasGestures`), `rightRail`, `railHeight`, `latch` and `showStats`. Stored names Direct/Gestures/Off appear as Touch/Gestures/Pen only. |
| Android `mirror` preferences | `choice` CSV stores resolution enum, framing enum, FPS, custom width/height, region x/y/width/height, codec enum and quality enum. Older nine-field profiles read as Auto codec and Standard quality. |
| Android `wifi-pair-v1` | Pinned PC certificate. Private tablet key lives in Android Keystore. |
| Diagnostics | Windows rolls `%LOCALAPPDATA%\TabletUSB\connection.log` at about 128 KiB. Advanced exports the UI log and `profile.json`. Android caches limited `mirror.log` telemetry used by debug scripts. Treat all traces and device profiles as private. |

Build inputs include Windows Desktop .NET, Android SDK, Kotlin standard library and native OS APIs. Runtime FFmpeg and ADB are external executables. Host regression checks link selected source files. See [DEPENDENCIES.md](DEPENDENCIES.md), [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and [build.ps1](build.ps1) for packaging details.
