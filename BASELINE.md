# Tablet Pen measurement baseline

**Evidence frozen on 2026-12-14.** The most useful physical speed measurements predate the public 0.2.2 release. They are historical comparison points for this hardware. The later emulator and Windows input checks establish functional coverage only. No new tablet, Clip Studio Paint or benchmark run was performed during handover.

## How to read the numbers

- **Target FPS** is the requested capture/display rate. **Decoder FPS** in the comparison scripts is rendered callback count divided by sampled decoder time. **Visible FPS** comes from distinct Android SurfaceFlinger presentation timestamps for the video layer. The status overlay reports a decoder rate and approximate capture-to-surface time. A 120 target or 90 decoder FPS does not establish 90 visible frames per second.
- **Host** spans the Windows capture timestamp to host send. **Link** spans send to receipt after mapping three clock probes using the lowest round trip. **Decode** covers receipt through decoder output release toward the Surface. **Surface** is their sum. Timing resolution and clock alignment can produce small negative link estimates. Negative transit time has no physical meaning.
- **Present** averages the layer's actual minus requested presentation times. **Display** estimates capture to presentation by adding the mean Surface and Present values. These windows are aggregated separately. This excludes stylus collection, input transport, the drawing application's rendering before capture and physical panel response. No pen-to-photon result is available.
- **Dropped** is the stream counter for stale frames and observed sequence gaps. It cannot account for every skipped capture, compositor replacement or missed display refresh. Zero recorded drops can coexist with much lower visible FPS.
- **Read to injection** starts in the Windows worker after reading a pen record and ends after processing its synthetic input. It excludes tablet event delivery, queueing, socket transit, application drawing and display. Do not combine it with the mirror estimate to claim an end-to-end number.

## Historical physical comparison

Earlier private development builds, Windows 11 x64, selected 1920 × 1080 monitor, Radeon graphics, physical Android stylus tablet with a 2800 × 1840 display, USB data connection and a moving calibration pattern. The tablet reported a MediaTek AVC decoder. The specific Xiaomi tester's device has no comparable recorded run. Exact OS builds, driver versions, power policy, thermal state and private build hashes were not preserved with these aggregates. No controlled comparison against current 0.2.2 exists.

### Codec measurements

Phase 5C used 1920 × 1080, Fit, High and a 120 FPS target. These are the paired decoder windows in the local `phase5c-1080p120.json` record. All elapsed stage times below are milliseconds.

| Codec | Rendered | Seconds | Decoder FPS | Host | Link | Decode | Surface | Dropped |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| AVC / H.264 | 2,413 | 28.13 | 85.8 | 15.0 | 0.4 | 14.2 | 29.6 | 0 |
| HEVC / H.265 | 2,415 | 28.07 | 86.0 | 15.0 | −0.6 | 16.4 | 30.8 | 0 |

Both pattern checks recorded RGB error 1, line contrast 221 and 321 text pixels. These are calibration image checks only. The stream counters cannot establish subjective drawing quality, compression quality across content or bandwidth savings.

**Separate presentation samples** used the same requested profile. Keep these windows distinct from the paired runs above.

| Codec | Decoder FPS | Visible FPS | Surface ms | Present ms | Estimated display ms | Observed refresh Hz |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| AVC | 86.4 | 56.9 | unavailable | unavailable | ~50 | 60 |
| HEVC | 87.0 | 59.6 | 30.9 | 22.8 | 53.7 | 120 / 60 / 75 |

The HEVC display record (`phase5c-1080p120-hevc-display.json`) contained 1,923 rendered frames over 22.09 s, 14.8 ms host, approximately 0 ms link, 16.1 ms decode and zero recorded drops. The AVC presentation figures were retained in the earlier development report only. Do not manufacture an AVC compositor delay by subtracting the other run's surface time. The different refresh behavior and short samples limit codec conclusions. The owner chose Auto with hardware HEVC preferred.

### Glass toolbar

Phase 5D on USB with 1080p Fit, High, 120 FPS target, Auto using hardware HEVC, Firm (14/32/58), same moving pattern. Rows below preserve the order in `phase5d-glass-comparison.json`. The detector used complete decoder windows inside each sampling interval.

| Toolbar | Sample ms | Decoder FPS | Visible FPS | Surface ms | Present ms | Display ms | Refresh Hz | Dropped |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- | ---: |
| Collapsed | 18,061 | 90.0 | 68.5 | 32.2 | 22.0 | 54.2 | 120 / 60 | 0 |
| Open | 16,045 | 90.0 | 59.8 | 31.8 | 22.4 | 54.2 | 120 / 60 | 0 |
| Open | 16,031 | 90.0 | 59.5 | 31.3 | 22.6 | 53.9 | 120 / 60 | 0 |
| Collapsed | 14,043 | 79.9 | 54.0 | 33.1 | 22.6 | 55.7 | 120 / 60 / 90 / 75 | 8 |

The open toolbar samples were near 60 visible FPS and 54 ms estimated display latency. No clear incremental latency was visible in two samples per state. Adaptive panel refresh, mixed sample durations and the final slower run prevent a firm causal conclusion. Neither state sustained 120 visible FPS. The later 0.2.2 UI needs its own measurement. FPS shown in staged UI previews, including the 96 FPS example, was simulated.

## Alignment and Windows input

| Test | Conditions and result |
| --- | --- |
| Windows live geometry, older `mirror-live.log` | H.264 AMF, 60 target. Fit 1280 × 720, Fill 1186 × 720, offset Region 960 × 720. Each decoded image had five crosshairs and four outermost corners. All **27/27** WM_POINTERDOWN positions were exact. |
| Physical tablet, Phase 5B | 720p AVC, 60 target, 2800 × 1700 usable area, 1920 × 1080 monitor. **9/9 Fit** and **9/9 Fill** scripted stylus taps exact. A UI lookup failed before the offset Region targets. Selecting a full-size default Region is insufficient coverage. |
| Physical tablet, Phase 5D | **10/10** scripted taps exact with the rail open, including center, outermost corners and a point beneath Undo. These are mapping tests, not a measure of human digitizer accuracy. |
| Windows worker timing | The scripted Windows mirror session ended with a **1.93 ms session maximum** read-to-injection. Its final individual examples included 0.01 and 0.10 ms. The original engineering objective was under 10 ms for this local step. No distribution for sustained real pen or finger use was recorded. |

Physical 720p coordinate examples from `phase5b-tablet-check.log` give expected behavior for the particular display dimensions above. The center can differ by one pixel between Fit and Fill because of crop bounds and rounding.

| View | Encoded | Tablet top left → desktop | Tablet center → desktop | Tablet bottom right → desktop |
| --- | --- | --- | --- | --- |
| Fit | 1280 × 720 | (0,62) → (0,0) | (1400,850) → (960,540) | (2799,1636) → (1919,1079) |
| Fill | 1186 × 720 | (0,0) → (70,0) | (1400,850) → (959,540) | (2799,1699) → (1848,1079) |

## Pressure and shortcuts

November 2026 Pen Inspector sessions used a physical stylus and the Windows inspector canvas. Compare each stage on its own clock. The operator drew the strokes by hand with no controlled force or speed. The values below refer to pressure **received by the Windows canvas**.

| Curve | Full-scale strokes | Highest received | First at that peak from down | Duration of that stroke | Fraction |
| --- | ---: | ---: | ---: | ---: | ---: |
| Linear (25/50/75) | 1 of 5 | 1024 | 508 ms | 1,509 ms | 34% |
| Firm (14/32/58) | 0 of 11 | 1023 | 244 ms | 1,809 ms | 13% |

- The strongest Linear stroke had reached 95% on Android by 212 ms and 99% by 316 ms. Normalized 0.99951 rounded to 1024. The rise already existed at the tablet. CSP brush settings can further influence visible width.
- The strongest Firm stroke had a similar raw peak near 99.95%. **244 ms is time to 1023.** No Firm stroke in this sample reached 1024. The final four peaks were 907, 895, 774 and 846. Firm can still reach 1024 at full input.
- A separate Soft test verified 42/68/86 at 25/50/75% after ADB reconnect, app restart and a physical five-second unplug/reconnect. Curve endpoints remain 0% and 100%.
- Krita Size + changed 40 → 41 px and Size − changed 41 → 38 px. The brush was restored to 40 px. The application controls its own steps. Recheck with a non-US keyboard and unmodified app shortcuts.

## Connection and release evidence

- Earlier physical checks confirmed hover, pressure, safe release on mid-stroke unplug and automatic mirror/pen recovery in Krita. CSP used TabletPC and received pressure over USB. The owner drew over Wi-Fi and reconnected USB. On November 25 the USB pen-ready message was followed by a 1080p mirror message **420 ms later**. This measures the gap between two notices. The cable insertion timestamp is unknown.
- A separate forced ADB interruption with the cable seated exercised both wireless TLS 1.3 channels, 1080p decode, rejection of missing and unpaired certificates and return to USB. A later 720p Wi-Fi alignment attempt saw repeated keyframe recovery. There is no controlled Wi-Fi FPS, throughput, reconnect percentile or long-session stability baseline.
- **0.2.0 and 0.2.1** release checks included emulator upgrades, shortcut/touch paths, USB tunnels, relayed TLS and return to USB. Repeated launch checks were added after the duplicate-intent issue. Emulated transport does not reproduce cable, radio or manufacturer power behavior.
- **0.2.2 Android** used an API 37 emulator and an in-memory transport for 24/24 mixed-input cases. Two paths (CanvasFingers and PenPad) × two modes (Direct and Gestures) × six scenarios (pen first, finger first, hover, cancelled pen, separate pen cancel, separate touch cancel). The upgrade from 0.2.1 to code 18 retained Touch and Firm. Adaptive editor layouts were exercised. The local mixed-event harness used copies of production classes under ignored `.build/qa-mixed`. These 24 scenarios are not part of the checked-in JVM suite.
- **0.2.2 Windows** tested real synthetic pen and touch devices on a guarded canvas with either tool first, pressure and movement, independent releases and two-contact transitions. Preview checks covered light/dark and compact/wide layouts with sample state. No 0.2.2 physical Xiaomi or simultaneous CSP result exists.
- **Handover rerun** on source `7c59d56` with only documentation in progress. Windows PenChecks passed and self-contained x64 publish succeeded to a separate ignored output. Offline Android test and assembly tasks were forced to rerun. Debug and release each passed 12 tests (7 canvas control, 1 inspector wire, 1 geometry, 3 curve), zero skipped, errors or failures. Both APK variants assembled. The SDK warned about `setDecorFitsSystemWindows`. No live test, new review signing or release was needed.

## Bottlenecks and interpretation

| Observation | What to isolate in a future comparison |
| --- | --- |
| Roughly 15 ms host and 14–16 ms decode in paired runs | Measure capture, conversion, encode and decode separately. The current timed FFmpeg path includes GPU crop/resize, memory download and color conversion. Its cost has not been isolated. Check for AVC software fallback. |
| About 22–23 ms compositor delay and refresh changes | Log active refresh throughout. Compare rendered callbacks to unique presentation timestamps. A MediaTek callback could echo a supplied timestamp, producing misleading near-zero timing. Use decoder output release for Surface and SurfaceFlinger for presentation. |
| 120 target exceeds observed throughput | A 120 Hz interval is 8.33 ms. Pipeline stages overlap. Measure actual cadence and frame age independently. Avoid equating an average stage duration to the inverse of delivered FPS. |
| Wi-Fi delay and recovery | For timed 1080p120 High the host formula yields **37.32 Mb/s HEVC** and **52.25 Mb/s AVC** before overhead. These are configured targets. Measure actual link usage, keyframe gaps, repeated quality reductions, stalls and thermal changes. |
| Delayed finger response | Inspect whether the tablet delivered the contact, queue age, mask changes, Windows pointer delivery and app gesture recognition. Distinguish delayed input from delayed visual feedback. Inspector tracing adds traffic and changes motion coalescing. |

## Test inventory

See [AGENTS.md](AGENTS.md) for ordinary CI commands. The remaining tests are **opt-in**. They can inject real input, read the desktop, interrupt sessions, alter profiles and manipulate the enrolled device. Use ordinary privileges and a disposable blank canvas. Keep private material off the selected monitor. Use the normal paired debug build for device scripts. The non-debuggable review APK blocks `run-as` access.

| Entry point from repo root | Scope and side effects |
| --- | --- |
| [PenChecks](tests/PenChecks/Program.cs), no arguments | Protocol, malformed data, signed monitor mapping, pressure, lifecycle, ABI, geometry, inspector fields, USB selection and handoff, keys, touch parsing and certificate checks |
| `dotnet run --project tests/PenChecks -c Release -- --touch-live` | Guarded Windows contact tests including independent pen and finger input |
| Same prefix with `--inspect-live` or `--mirror-live <path-to-ffmpeg.exe>` | Inspector delivery or Windows capture, decode and alignment. Use the expected FFmpeg build. |
| Same prefix with `--setup-download <scratch-directory>` | Downloads both runtime tools, verifies installation and reuse, runs version checks |
| [CheckMirror.ps1](tests/CheckMirror.ps1) | With the companion stopped, exercise local primary-monitor capture and H.264 decoder pipe |
| [CheckUsbReconnect.ps1](tests/CheckUsbReconnect.ps1) | Force-stop app, remove tunnels and test recovery. Options include `-Physical` and `-HostDisconnect`. |
| [CheckWifi.ps1](tests/CheckWifi.ps1) | Paired device, USB observation, stop tray, isolate LAN worker, test bad clients and return to USB. Review `-Physical` and `-HostReconnect` first. |
| [CheckTabletAlignment.ps1](tests/CheckTabletAlignment.ps1) | UI automation, screenshots and synthetic stylus taps. Attempts to finish at 720p Fit and leaves the calibration window open. |
| [CompareTabletCodecs.ps1](tests/CompareTabletCodecs.ps1) | Changes profile, reads preferences, decoder windows and compositor stats and checks calibration imagery. Attempts to restore the initial choice. |
| [CheckGlassToolbar.ps1](tests/CheckGlassToolbar.ps1) | Requires 1080p Fit 120 Auto High and active HEVC. Toggles the toolbar and uses the guarded alignment surface. |

### Repeatable comparison procedure

1. Record commit, build variant, Windows build, GPU/driver, selected monitor dimensions/origin/refresh, Android model/API, decoder, screen size and usable area. Note power/thermal state, orientation, app, stylus, cable or Wi-Fi conditions, profile, actual codec and toolbar state. Avoid recording private identifiers.
2. Use the same blank moving pattern and stable foreground window. Save the user's initial settings. First confirm the proper transport and a fresh matching view. On the development build check current selectors and `run-as` access. Use PowerShell 7. The older scripts depend on English labels and the enrolled device.
3. For a comparable targeted run use `.\tests\CompareTabletCodecs.ps1 -Resolution 1080p -Fps 120 -CodecList AVC,HEVC -Seconds 30` with High selected, then select Auto and confirm HEVC before `.\tests\CheckGlassToolbar.ps1 -SampleSeconds 16`. Only run modes supported by both displays and decoders. Repeat with 60 as a control. Keep USB and Wi-Fi results separate.
4. Exclude startup windows and old sessions. Check view ID, timestamps and codec. Report duration, frame-weighted timings, total rendered/elapsed, unique presentations, refresh changes and drops. Mark missing compositor data unavailable. Use repeated runs and supply percentiles only if actual samples permit them. Record failure paths even when recovery succeeds.
5. Confirm alignment and input separately. Check a real offset Region and both tool orders. Restore the starting profile, touch policy, rail, curve and transport, then confirm both channels. Save only redacted aggregates in Git. Original local JSON, logs and stroke ZIPs are intentionally excluded.
