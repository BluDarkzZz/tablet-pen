# Tablet Pen

Tablet Pen turns an Android stylus tablet into a pen display for Windows. The tablet mirrors one selected monitor and sends pressure, hover and tilt to the PC as Windows Ink input. Use a USB data cable for automatic reconnect, or pair over USB to draw over encrypted Wi-Fi.

**Version 0.2.2 is an experimental preview.** USB trusts processes with access to its loopback endpoints. Use a trusted tablet and PC. WinTab-only apps cannot receive this Windows Ink pen. Displayed FPS depends on the GPU, decoder, content and panel. [Security and trust boundaries](SECURITY.md)

[Download Tablet Pen 0.2.2](https://github.com/BluDarkzZz/tablet-pen/releases/tag/v0.2.2) · [Windows x64 ZIP including the APK](https://github.com/BluDarkzZz/tablet-pen/releases/download/v0.2.2/TabletPen-0.2.2-windows-x64-review.zip) · [Android APK](https://github.com/BluDarkzZz/tablet-pen/releases/download/v0.2.2/TabletPen-0.2.2-review.apk)

| Windows pressure editor with sample input | Android tools on the connection screen |
|---|---|
| ![Windows pressure editor with the Firm curve](docs/images/windows-pen.png) | ![Tablet connection screen and drawing tools](docs/images/tablet-tools.png) |

## Features

- Mirror the whole monitor, fill the tablet with a centered crop, or draw into a selected monitor region. Input follows the same rectangle as the video.
- Select resolution, frame-rate target, quality and codec. Auto prefers hardware HEVC and can fall back to H.264.
- Adjust the three-point pressure curve, use Clip Studio Paint shortcuts and two-finger gestures, and inspect pressure at each stage of a stroke.
- Tap the hand on the tablet or open **Touch and keys** on Windows. Select **Touch** to tap and drag while using the pen, **Gestures** for two fingers alongside the pen in drawing apps, or **Pen only** to ignore fingers on the mirror. The tablet stores your choice. Update both apps for simultaneous input.
- Switch automatically between USB and paired Wi-Fi. Pen and video use separate mutually authenticated TLS connections on Wi-Fi.

## Development checks

| Configuration | Observed during development |
|---|---|
| 0.2.2 on an Android emulator | 24 mixed pen and finger event tests with a simulated connection, touch preference after restart, wide and compact editor layouts |
| 0.2.2 on Windows 11 | Overlapping pen and finger input on a test canvas, starting with either tool, with pressure, movement and separate releases |
| 0.2.1 on an Android emulator and Windows 11 | In-place update from 0.2.0, direct touch, pen-only mode and repeated USB launches across USB tunnels, relayed TLS and return to USB |
| 0.2.0 on an Android emulator and Windows 11 | In-place update from 0.1.0, shortcut events, two-finger input, pen and video over USB tunnels and relayed TLS, then USB again |
| Earlier builds on Windows 11 x64 and a physical Android stylus tablet with a 2800 × 1840 display | Monitor mirroring, pen mapping and USB reconnect |
| Krita with Windows Ink; Clip Studio Paint with TabletPC | Hover and pressure checks on USB; pressure drawing in Clip Studio Paint over Wi-Fi |
| USB, hardware HEVC, 1080p Fit, High, 120 FPS target | About 60 displayed FPS and 54 ms estimated capture-to-presentation with the glass toolbar open. All ten scripted pen targets landed on the expected Windows pixel. |

## Requirements

Use a Windows 11 x64 PC, an Android 8.0 or later tablet (API 26+) with a supported stylus, and a USB data cable. The minimum Android version is the build target. Enable USB debugging on the tablet. Windows setup can fetch its own USB support from Google on first use. An existing ADB installation also works. Wi-Fi needs an initial USB pairing and a reachable IPv4 LAN. [Platform-Tools](https://developer.android.com/tools/releases/platform-tools)

## Quick start

1. Quit any older Tablet Pen instance from the Windows tray. Extract the Windows ZIP and open **TabletPen.exe**. The setup guide downloads and verifies missing USB tools and FFmpeg for your Windows account. If prompted, read Google’s license and select **Accept and download**.
2. Unlock the tablet, enable **Developer options → USB debugging**, connect the cable, and approve the PC's RSA fingerprint. On Windows select a monitor and **Use connected USB tablet**. The companion installs its APK and opens the tablet app. **Advanced → Choose ADB** also accepts an existing installation.
3. Open a blank canvas on that monitor. Select **Windows Ink** in Krita or **TabletPC** in Clip Studio Paint and try a light stroke. To draw wirelessly, first select **Pair Wi-Fi over USB**. In **Device → Auto**, unplug to use Wi-Fi and reconnect the cable to return to USB. Use **USB only** to wait for the cable after a drop or **Wi-Fi only** to stay wireless while charging.

## How it works

```text
Android tablet        USB data cable / adb reverse        Windows companion
Stylus samples   ───────── TCP 39871 ───────────────────▶ Windows Ink
Video decoder    ◀──────── TCP 39872 ──────────────────── Monitor capture + FFmpeg
```

On Wi-Fi the PC initiates both TLS connections back to the paired tablet, on TCP 39971 and 39972. [Wire protocol](PROTOCOL.md)

## Build from source

Install .NET SDK **10.0.404** for Windows x64, Temurin JDK **17.0.17+10**, Android SDK Platform **36** (tested revision 2) and Build-Tools **35.0.0**. Add dotnet to PATH, set JAVA_HOME to the JDK directory and ANDROID_HOME to the SDK directory. The wrapper downloads and verifies Gradle **8.13**. The project pins Android Gradle Plugin **8.13.2** and Kotlin **2.3.20**. [Tool downloads and inventory](DEPENDENCIES.md)

Open PowerShell in the checkout root. The development build runs regression tests, fetches FFmpeg and produces `dist/windows/TabletPen.exe` with its companion files and `dist/TabletPen-debug.apk`.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\build.ps1
```

To prepare local review files, run the following. It tests both Android variants, builds the self-contained Windows companion, signs a **non-debuggable** APK with the local Android debug identity and writes the standalone APK, Windows ZIP and SHA256SUMS.txt into a new folder under `dist/review`. The same APK is inside the ZIP. Use the same signing identity for in-place Android upgrades. The preview uses the same local development signing identity as v0.1.0. Keep that keystore private.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\build.ps1 -ReleaseReview
```

Individual platform commands from the checkout root:

```powershell
dotnet run --project tests/PenChecks -c Release
dotnet publish windows/TabletPen -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o dist/windows
.\android\gradlew.bat -p android :app:testDebugUnitTest :app:testReleaseUnitTest :app:assembleDebug :app:assembleRelease
```

The ordinary release variant is unsigned. Review signing is opt-in.

## Troubleshooting

| Symptom | What to check |
|---|---|
| Tablet missing or unauthorized | Unlock the tablet, check the data cable, approve the RSA prompt, then check `adb devices -l` locally. It includes the serial. |
| Pen works, monitor is blank | Verify the selected monitor and open **Device → Setup guide**. The ZIP also includes `Setup-VideoTools.ps1` for manual FFmpeg setup. |
| Pressure feels flat or peaks early | Check the app's input mode and brush dynamics. Compare raw, mapped and received pressure in Pen Inspector. |
| Wi-Fi keeps waiting | Check LAN reachability. Reconnect USB if the tablet’s network address changed. The companion refreshes the address of the paired tablet. |
| APK upgrade reports a signer mismatch | Keep the current installation and use its original signing identity. Uninstalling can erase settings and pairing. |

[Drawing, calibration and troubleshooting guide](docs/DRAWING-GUIDE.md)

## Roadmap

Authenticate USB pen and video peers while preserving plug-and-play, verify installed-app signers and upgrades, and broaden coverage across tablets and GPU encoders.


## License and credits

Tablet Pen is licensed under the MIT + No Capture License (MITNC-1.1).

This is a source-available license and is not OSI-approved open-source software.

The license permits use, modification, redistribution and commercial use,
subject to its exclusions and conditions.

See [LICENSE](LICENSE) for the complete terms.

SPDX-License-Identifier: LicenseRef-MITNC-1.1

Third-party components retain their respective licenses.
See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

Tablet Pen is independent and is not affiliated with Microsoft,
Google, Krita, CELSYS or tablet manufacturers.
 [Copyright](COPYRIGHT) · [License](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md) · [Changelog](CHANGELOG.md)
