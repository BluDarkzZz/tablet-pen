# Tablet display protocols

## Wi-Fi transport v1

Pairing takes place over the enrolled USB ADB transport. The PC verifies that the serial returned by the physical USB selector matches the enrolled device. It generates a P-256 client certificate and calls the tablet's shell-only enrollment provider, passing the public certificate. The provider verifies the caller UID and DUMP permission. A separately authorized wireless-debugging shell has the same UID. The tablet generates a P-256 signing key in Android Keystore, stores the exact trusted PC certificate, and returns its Wi-Fi IPv4 address and public certificate. Windows stores the tablet's SHA-256 certificate fingerprint, address, serial and a current-user DPAPI-protected client identity in one registry value. Re-pairing installs a new PC identity. Each private key stays on the device that created it.

Windows makes two **outbound** connections to the paired tablet, TCP 39971 for pen and TCP 39972 for video. The tablet binds to its Wi-Fi IPv4 address while its drawing activity is active and looking for the paired PC. Each connection requires TLS 1.2 or 1.3, a matching unexpired leaf certificate at both ends and proof of private-key possession. The companion disables TLS resumption. After authentication, Windows sends eight bytes `54 57 46 49 00 01 00 CC` and Android echoes them. CC is 01 for pen and 02 for video. A mismatched version, tag or channel closes the connection. The TPEN or TVID exchange then runs inside TLS in its original direction. Current clients use TPEN v4 and prefer TVID v4. Trust, input and capture start separately on each authenticated channel.

The tray runs one input worker for the selected monitor. When the enrolled USB device returns, the Wi-Fi worker receives shutdown and releases its session before the USB worker starts. Android retries local USB first and alternates with bounded Wi-Fi accepts while paired. Losing a link discards queued samples and requires a fresh pen-down. Existing USB clients continue to use their original loopback ports.

## USB pen

The Windows input helper accepts one connection at a time on IPv4 loopback port **39871**. Android connects to the same address and port through an ADB reverse tunnel. Both ends set TCP_NODELAY. USB debugging authorization establishes trust in the PC. The socket has no application-level authentication. Other processes with access to either loopback endpoint share that trust, including when the companion runs elevated.

## Handshake

The tray companion enrolls the sole USB device with ADB's USB selector and remembers its serial. On attachment it matches that serial in the device list, scopes device commands to the current transport ID, checks the Android app version, establishes both reverse mappings and launches the activity. A missing or unauthorized device releases the Windows worker. A changed transport or missing tunnel triggers setup again.

The current Android app sends eight bytes in hexadecimal, `54 50 45 4E 00 04 00 40`. The first four spell TPEN in ASCII. Two unsigned big-endian 16-bit integers give the version and record size. Windows accepts v1 and v2 with 32-byte records and v3/v4 with 64-byte records. Windows creates the synthetic pen and echoes the exact hello. Unknown combinations close the connection. With v1, pen records and heartbeats are the entire stream. From v2 onward, Windows also sends a status byte after its echo and whenever shortcut eligibility changes (0 = unavailable, 1 = Krita or Clip Studio Paint foreground). From v3 the independent control bytes 2 and 3 enable and disable Android hex diagnostics. A new connection starts with diagnostics off.

## Records

TCP is a byte stream. Read exactly the negotiated record size and preserve order across reads. Multi-byte numbers are big-endian. Floats are IEEE 754 binary32. Reserved bits must be zero. All versions share the first 32 bytes.

| Offset | Bytes | Field | Encoding |
|---:|---:|---|---|
| 0 | 1 | Kind | 0 heartbeat, 1 hover, 2 down, 3 contact move, 4 up, 5 leave range, 6 cancel |
| 1 | 1 | Flags | Bit 0 eraser tool, bit 1 primary stylus button, bit 2 secondary stylus button, bit 3 pressure available, bit 4 tilt and orientation available. A clear eraser bit denotes a regular stylus on pen records. |
| 2 | 2 | Reserved | Zero |
| 4 | 8 | Sample time | Nonnegative signed Android uptime milliseconds, including the original time of each historical sample |
| 12 | 4 | X | 0 left, 1 right |
| 16 | 4 | Y | 0 top, 1 bottom |
| 20 | 4 | Pressure | 0–1, normalized using the advertised range, then mapped by the saved tablet curve. Linear is the default. |
| 24 | 4 | Tilt | 0 perpendicular through π/2 flat, in radians |
| 28 | 4 | Orientation | Android's screen-relative tip direction, in radians from −π through +π |

A heartbeat fills one record with zeros. A cancel can use zero for every field after its kind. Android sends historical samples oldest first, followed by the current sample. Android provides buttons at event granularity, so historical samples in a batch share the event's button bits. Windows applies axis masks only for supported fields. Both Android barrel buttons are distinguishable on the wire and map to the single Windows pen barrel flag.

### Android source fields in v3

| Offset | Bytes | Field |
|---:|---:|---|
| 32, 36, 40 | 4 each | Raw AXIS_PRESSURE, advertised minimum and maximum, all float32. The raw observation can exceed the advertised range. |
| 44 | 4 | Android event buttonState, int32 |
| 48, 49 | 1 each | Android tool type (2 stylus, 4 eraser), historical flag (0 current, 1 historical) |
| 50–52 | 1 each | Saved output percentages at 25%, 50%, 75% input |
| 53 | 1 | Available axes, bit 0 tilt and bit 1 orientation |
| 54 | 2 | v3 reserved, zero. v4 unsigned video view ID. |
| 56, 60 | 4 each | Original Android tilt and orientation in radians, float32 |

With diagnostics enabled the Android writer follows each sample of kinds 1–6 with a separate kind-8 header (remaining 63 bytes zero) and 128 ASCII hex characters spelling the preceding 64 bytes. Windows consumes the whole diagnostic record even if the inspector closes during a batch. It compares the Android dump with the hex of the bytes it decoded. A v3 shortcut or heartbeat has zero extension bytes. The v3 protocol runs identically inside the paired TLS pen stream.

The inspector records every attempted synthetic PT_PEN injection during a trace, including retries. Each entry gives the Win32 return value and the last error retrieved immediately on failure. A successful call is logged with error 0. The canvas queries GetPointerPenInfo and reads coalesced update history in chronological order. Source and injection timing use Android sample time. The canvas uses its own Windows pointer timestamps. First-full times from these clocks describe the stroke and do not measure transport latency. The Windows-assigned receiver pointer ID may differ from the stable synthetic input ID. [Windows pen history](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getpointerpeninfohistory)

## Drawing shortcuts (v2 and newer)

A drawing command occupies one record of the negotiated size in the same ordered queue as pen samples. Byte 0 is 7, byte 1 is the control ID and byte 2 is the operation. All remaining bytes must be zero. IDs 1–6 accept only tap (0). In order they mean Undo, Redo, Brush, Eraser, smaller brush and larger brush. IDs 7–10 accept only down (1) and up (2), for Space, Ctrl, Shift and Alt respectively. A malformed record ends the session. A v1 client sending kind 7 also ends its session.

Windows checks the foreground app on every shortcut and periodically while receiving pen records or idle heartbeats. Leaving a supported drawing app or switching between Krita and Clip Studio Paint releases the session's held keys. EOF, timeout and helper shutdown run the same cleanup. Android clears highlights on focus or session loss. Releases and taps share pen ordering. Keys and incomplete strokes expire with their session. The tablet maps each pressure sample, including history, by interpolating its saved output values at 0%, 25%, 50%, 75% and 100% input. The preview uses the same mapping.

## Position and tilt

Phase 2 gives the SurfaceView and pen view identical centered bounds with the source monitor's aspect ratio. X and Y cover the picture rectangle. A stroke leaving that rectangle is canceled. For a monitor with left edge L and width W, the physical desktop X is `L + round(x × (W − 1))`. The same calculation uses top and height for Y. Subtract the signed virtual desktop origin before passing the point to the injection API. This maps both endpoints onto actual monitor pixels, including displays above or left of the primary display. [Microsoft injection coordinate contract](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-injectsyntheticpointerinput)

If tilt is t and orientation is a, the shaft components are `X = −sin(a) sin(t)`, `Y = cos(a) sin(t)`, and `Z = cos(t)`. Windows receives `atan2(X, Z)` and `atan2(Y, Z)` in degrees. Leaning the barrel to the right should produce positive tiltX. Leaning it toward the bottom of the tablet should produce positive tiltY. Test those directions with the tablet in its intended drawing orientation. [Android stylus axes](https://developer.android.com/reference/android/view/MotionEvent) · [Windows pen axes](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-pointer_pen_info)

## Contact lifetime and timing

Android tilt orientation is azimuth. The injection supplies X/Y tilt when supported and leaves the axial rotation mask clear. The inspector reports the actual Windows rotation field when Windows marks it present. Switching between eraser and tip exits and re-enters range so Windows can pick up inversion. Inverted hover sets PEN_FLAG_INVERTED, and contact also sets PEN_FLAG_ERASER. [Windows pen fields](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-pointer_pen_info)

- A new session starts outside detection range. Hover emits an in-range update with zero pressure. Down enters range if needed, then starts contact. A fresh down is required after reconnect.
- Move updates the active stroke. Up ends contact at the final pixel and leaves the pen hovering. Leave, cancel, disconnect, and companion shutdown release contact first, then send an out-of-range update. Repeated cleanup is harmless.
- Android sends a heartbeat after 400 ms of idle time. Windows applies a two-second socket read timeout and checks elapsed time on partial records. Framing errors, a silent connection, and end-of-stream terminate the session and dispose its native pen.
- Android sends a batch per input event from a bounded queue on a writer thread. If the queue fills or a queued batch ages beyond 100 ms, the connection is reset. Undelivered stroke fragments expire with that session.
- The PC reports milliseconds from reading a complete record through return from the Windows injection call, and a per-session maximum. This local interval excludes USB transit, time waiting in the socket, and application rendering. The Android and Windows clocks have independent origins.

## Video v4 settings synchronization

TVID v4 adds settings synchronization on the same USB or mutually authenticated Wi-Fi video socket. The hello is `54 56 49 44 00 04 00 00`. Video framing, clock sync, decoder configuration and view IDs follow v3. Android falls back to v3 or v2 with an older host. TPEN remains independent.

In v4 a tablet-to-PC `S` command carries an int32 big-endian byte length and 2–4096 bytes of UTF-8 JSON. A `state` object describes the rendered view, saved profile and curve, rail side, modifier mode, codec, stream dimensions, bitrate, pen status and decoder telemetry. A `reply` associates the result of a command with its integer ID. Host-to-tablet type 7 uses the normal video record header with a UTF-8 JSON payload. Profile probes and changes carry the current view ID and previous profile, curve or toolbar value. The tablet rejects stale edits and probes video changes with its own decoder and the PC encoder. It publishes the confirmed mirror profile once the new view renders. Pause releases the current pen and modifiers on the host while the video session continues.

## Video v3 codec negotiation

TVID v3 has hello `54 56 49 44 00 03 00 00` over USB or the paired TLS socket. The clock probes and four monitor fields follow v2. The host also accepts v1 and v2 clients. A new tablet can retry v2 on a fresh connection to an older host.

P and R append four big-endian int32s to the v2 fields, in order. These carry the codec tag (`48564331` for HEVC or `41564331` for AVC), the quality index (0 Economy, 1 Standard, 2 High), the decoder's maximum FPS for this encoded size, and the screen's maximum supported millihertz at its current pixel dimensions. Field 4 still describes the current refresh. The tablet requests the streaming refresh when applying a mode. Android validates each named decoder locally and sends one candidate at a time. Auto tries hardware HEVC first, followed by AVC. Windows probes a real keyframe using the requested codec, crop, size, rate and bitrate. Successful probes and the active decoder are scoped to the current connection.

Type 3 identifies the selected codec in its last field. AVC type 0 retains the v2 split SPS/PPS layout. HEVC type 0 is the concatenated Annex B VPS, SPS and PPS for Android's `csd-0`. Each v3 type 1 or 2 payload starts with an int64 host send time (Unix milliseconds) and int32 encoder output sequence, both big-endian, followed by an Annex B access unit. Every type 1 includes its parameter sets. The record timestamp is the capture time. Flush and reconfigure on a new view, and resume mapped pen input on the new view's first rendered frame. The TPEN protocol and the TLS pairing are independent of codec selection. [Android codec-specific data](https://developer.android.com/reference/android/media/MediaCodec) · [FFmpeg enhanced FLV framing](https://ffmpeg.org/doxygen/trunk/libavformat_2flvenc_8c_source.html)

## Optional drawing controls on TPEN v4

A tablet can send a 64-byte heartbeat with ASCII `TPK1` at bytes 8–11 and zeros elsewhere. Older companions treat it as an ordinary heartbeat. Only after this request may Windows report focus state 4 (Clip Studio Paint) or 5 (Krita). Legacy states 0 and 1 still work. Extended shortcuts 11–13 are tap-only and select Pen, Eyedropper and Selection in Clip Studio Paint.

After receiving state 4 or 5, Android can send a touch record of type 9. Byte 1 is begin (0), move (1), end (2) or cancel (3). Bytes 2–3 hold the unsigned big-endian view ID. Bytes 4–19 hold two normalized x/y float pairs in stable pointer-ID order. Remaining bytes are zero. End and cancel use the last accepted positions. Windows requires an active drawing app and a matching view. It releases these contacts on focus loss, pause, view changes or disconnect.

Both type 9 and type 10 may interleave with pen records during a stroke. The stylus occupies neither finger slot. Pen down, up, hover, leave and cancel preserve touch contacts. Touch release or cancellation preserves the pen. Android sends both cancellations for a shared interruption. The receiver releases both devices on pause, a viewport change or disconnection. Concurrent input requires updated software on both ends. The record layout and capability negotiation are unchanged.

After TPK1 the tablet can request direct touch with another zero-filled heartbeat containing ASCII `TPT1` at bytes 8–11. Only a peer replying with status byte 6 supports type 10. This status is independent of shortcut focus. Type 10 follows the type 9 layout with byte 20 indicating active contacts. Bit 0 is the first slot and bit 1 the second. Start with mask 1. Moves have mask 1, 2 or 3 and must retain at least one previous contact. End and cancel have mask 0. Bytes 21–63 are zero. A newly set bit presses at the provided coordinates. A cleared bit lifts at the last accepted position. Direct contacts may change application focus. A fresh start and valid viewport are required after a cancellation, pause, view change or disconnection.

The optional TVID state field `touch` is `Touch`, `Gestures` or `Pen only`. An operation `touch` includes the current view, request ID, previous mode in `base` and requested `mode`. A tablet rejects stale edits and requires the pen connection to support type 10 before enabling direct input from the PC.

## Video v2 and pen v4

TVID v2 uses the same local or TLS channel and three clock probes as v1. Its eight-byte hello is `54 56 49 44 00 02 00 00`. After the probes Windows sends four big-endian int32s giving physical monitor width, height, active refresh rate in Hz and initial resolution preference (0 Auto or 720). A saved tablet choice takes precedence.

Android sends one command byte followed by 26 big-endian int32s. P asks the PC to verify an encoder configuration. R requests a live configuration change. The field order is revision, display width, display height, density DPI, refresh in millihertz, rotation, left/top/right/bottom safe insets, usable view width and height, mode (0 Fit, 1 Fill, 2 Region), region left/top/width/height, encoded width and height, FPS, decoder width and height alignment, decoder maximum width and height, hardware decoder flag and low-latency flag. The tablet checks the named AVC decoder's exact size/rate support before sending. Windows verifies the requested mode by encoding a frame and caches the successful encoder for that size/rate in the current connection.

Video records retain the v1 byte type, int64 timestamp and int32 payload length. Types 0–2 still carry AVC parameter sets, IDR and predicted frames. For types 3–6 the timestamp field echoes the request revision. Type 4 confirms a probe with a one-byte payload. Types 5 and 6 carry UTF-8 configuration or probe errors. Type 3 begins a new view and precedes its fresh parameter sets and keyframe. Its payload contains 13 big-endian int32s giving the view ID, monitor width/height, source crop left/top/width/height, encoded width/height, FPS, target bitrate in bits/s, mode and codec tag `41564331` (AVC1).

The new capture path crops upright monitor pixels and uses bicubic GPU resizing before encoding. The adapter may require a transfer to system memory for pixel-format conversion. Width/height alignment can slightly change the encoded aspect ratio. Android sizes the SurfaceView and pen overlay to the source crop's aspect ratio and uses MediaCodec's scale-to-fit path. Android resumes pen input after the new view renders and both overlays have the matching layout. Windows maps v4 pen coordinates to `cropOrigin + round(normalized × (cropSize − 1))` on each axis, then adds the signed monitor origin. Pending, superseded and disconnected views cannot start a new stroke. A change of view releases the preceding contact. [FFmpeg graphics capture](https://ffmpeg.org/ffmpeg-filters.html#gfxcapture) · [Android decoder dimensions and frame rates](https://developer.android.com/reference/android/media/MediaCodecInfo.VideoCapabilities)

## Video v1 on TCP 39872

The video connection uses IPv4 loopback, its own ADB reverse tunnel, and big-endian integers. Android sends `54 56 49 44 00 01 00 00` (TVID, version 1, two reserved zeros). Windows echoes it. Three times, Android writes byte `54` and Windows immediately returns an int64 Unix clock reading in milliseconds. Android uses the midpoint of the lowest-RTT probe to convert host capture timestamps to its monotonic clock.

Windows sends four uint32 values in order: source width, source height, encoded width and encoded height. A sequence of 13-byte record headers follows. Byte 0 is the type, bytes 1–8 are int64 capture time in Unix milliseconds, bytes 9–12 are the uint32 payload length. Each payload immediately follows its header. The maximum payload size is 4 MiB.

| Type | Payload |
|---|---|
| 0 | Decoder configuration. A uint32 SPS block length, Annex B SPS block, then Annex B PPS block. Each NAL starts with 00 00 00 01. Timestamp is zero. |
| 1 | Independently decodable H.264 keyframe access unit, Annex B. |
| 2 | Dependent H.264 access unit, Annex B. |

Windows maps the selected GDI display name to its DXGI adapter/output and timestamps each frame immediately after capture. It reads access units from FFmpeg's FLV pipe at packet boundaries, with zero B-frames, a 30-frame GOP and immediate muxer flushing. A late frame breaks the reference chain. The sender skips dependent pictures until a fresh keyframe and repeats its parameter sets. Short socket write deadlines bound transport backpressure.

Android starts each stream at a keyframe, discards stale startup frames and drains codec output on a separate thread. Excessive live backlog causes it to send byte `4B` (K) or close the connection. The host tears down the old encoder. Reconnecting requests a fresh independently decodable stream and resets the TCP buffers and clock estimate. This recovery runs on the video socket while the pen retains its independent contact state.
