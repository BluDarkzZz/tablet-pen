# Drawing and troubleshooting guide

Run project test commands from the checkout root. Connected-device tests require an enrolled development setup. Tests that read app preferences with adb run-as require a debug build.

## Switch codecs and compare latency

Open **Mirror → Video codec** on the tablet. **Auto · prefer HEVC** tries hardware H.265 first and falls back to H.264. Choose **H.265 (HEVC)** or **H.264 (AVC)** to test a specific codec. Move **Video quality** to adjust the target bitrate, then tap **Apply** after the PC verifies the mode. The status overlay shows the active codec and rendered FPS. The last working choice is saved after the tablet renders the new view. If a codec fails verification at a given size or rate, choose Auto or reduce the requested rate.

To compare both codecs on the enrolled USB tablet, unlock it and run the following in PowerShell 7. The benchmark opens the Windows calibration pattern, changes the tablet through its normal controls, and restores the original mirror profile when finished.

```powershell
.\tests\CompareTabletCodecs.ps1 -Resolution 1080p -Fps 120 -Seconds 30
```

The results include FPS from Android's decoder render callbacks and mean latency from the host's capture timestamp to the tablet's decoder surface handoff. When Android exposes the video layer's presentation history, **VisibleFPS** counts distinct compositor presentation timestamps and **PresentDelayMs** measures the additional wait between the requested and actual presentation of those frames. **RefreshHz** reports the display periods observed during the sample. Android may select a lower physical refresh rate than the requested streaming rate. [Android compositor frame timing](https://android.googlesource.com/platform/frameworks/native/+/refs/heads/master/services/surfaceflinger/FrameTracker.cpp)

Host time includes color conversion, encoding and muxing. Link time includes transport buffering and clock-sync uncertainty. Decode time includes the tablet queue and decoder. The drop count covers observed sequence gaps and stale decoder outputs. The calibration image also checks eight RGB patches, one-pixel line contrast and small text. For physical glass-to-glass latency, film the monitor and tablet clocks together with a high-speed camera and compare their readings in the same camera frame.

To check the glass toolbar, connect the enrolled tablet over USB with 1080p Fit, 120 FPS, High and Auto selected. Run `./tests/CheckGlassToolbar.ps1 -SampleSeconds 18` in PowerShell 7. It checks ten pen targets with the toolbar open, including a point beneath Undo, and measures two open and two collapsed runs against the same moving pattern. It closes the pattern and folds the toolbar afterward.

## One-time setup

On Windows, double-click the Tablet Pen tray icon to open Device, Display, Video, Pen, Touch and keys or Advanced. Changes to video and framing are checked against the tablet and the PC before **Apply changes** becomes available. The Device page shows the active codec and measured decoder rate. **Pause pen** releases the stroke and held shortcuts while video continues. **Advanced → Export diagnostics…** saves the current session details locally.

On the tablet, tap the glass **Tools** handle to open the shortcut rail. Drag the handle to move it to the other edge. **More** contains Mirror, Pressure, modifiers, Stats and Wi-Fi. The rail folds after seven seconds of inactivity. Opening it keeps the video and pen bounds fixed. Touch operates the controls and the stylus draws on the picture beneath them.

1. Keep the Windows companion folder together. Quit any older copy from the tray. Open TabletPen.exe in the extracted folder and follow the setup guide for USB and FFmpeg downloads. For a development build, open dist/windows/TabletPen.exe. Both layouts include the runtime and companion APK.
2. On the tablet, tap **Build number** seven times in **Settings → About tablet** (on Samsung, open **Software information** first). Enable **USB debugging**, unlock the tablet, and connect a USB data cable. Approve the RSA prompt for this PC. Android may also ask you to confirm installation.
3. In the companion, choose the monitor containing Krita, leave **Start at Windows sign-in** checked, then click **Use connected USB tablet**. During this first selection, attach just the intended USB Android device. If USB support is missing, the setup guide offers to download and verify it for this Windows account. Read Google’s SDK license and choose **Accept and download**.
4. Expect **Preparing the tablet and USB tunnels**, followed by **USB connected** and a **Mirroring** line. The companion remembers the tablet and display for this Windows account. If the tablet app is missing or older, it installs the included build in place. Both USB tunnels and the Android activity start automatically.

## Everyday use

With Windows signed in, plug in the remembered tablet and unlock it if requested. The selected monitor appears on the tablet. Unplugging releases the USB pen and ends that capture session. A paired tablet can then connect wirelessly. Replugging the cable restores the USB tunnels and opens the tablet app again. A replacement tablet requires **Use connected USB tablet** once.

Closing the Windows window hides it in the notification area. Double-click its icon to see status or change monitors. **Pause connection** suspends both transports until **Resume connection**. An unpaired setup shows **Pause USB**. **Exit** in the tray menu stops the companion for the current session. Uncheck **Start at Windows sign-in** to disable automatic startup.

## Find where pen pressure peaks

1. Choose **Pen Inspector** in the companion window or its tray menu. The canvas opens on the mirrored monitor. On the tablet, start a stroke inside the pale area and move slowly across it from a feather touch to comfortable firm pressure. Lift the pen and read the four rows.
2. **Android raw** shows the stylus reading in the device’s own units and its advertised maximum. **After tablet curve** shows the mapped value on a 0–1 scale. **Injected into Windows** shows successful contact injections. **Received by canvas** shows pressure on actual Windows pen messages delivered to this window. Each row retains its peak and the first time it reached full scale. The orange ring marks that location in the received stroke. **Below max** means the stroke stayed below that stage’s ceiling.
3. If Android raw reaches full scale under light pressure, the earliest observed ceiling is already at the tablet input. If only the curve reaches full scale early, inspect the saved 25%, 50% and 75% control points shown beneath the table. Windows rounds mapped pressure to 0–1024, so a value just under 1 can round to 1024. If the inspector has a gradual ramp and only Clip Studio Paint gives full-width strokes early, use **TabletPC** and compare the brush’s **Brush Size → Dynamics → Pen pressure** response on a blank canvas. [Clip Studio Paint brush dynamics](https://help.clip-studio.com/en-us/manual_en/240_brushes/Customizing_brush_tools.htm)
4. **Export diagnostics…** saves a local ZIP with the retained values, monitor configuration, observed pen capabilities, sender/receiver hex, injection attempts and Windows messages. The trace runs while the inspector is open, includes tablet pen coordinates, and keeps its newest 24,000 log entries. **Clear** starts a clean comparison. Closing the inspector discards the in-memory trace. To repeat over Wi-Fi, wait for the new transport in the inspector and begin a fresh stroke.

If only the canvas row has data, wait for the connection name and start the stroke inside the visible inspector canvas using the tablet. If Android raw is blank on an older APK, reconnect USB to install the bundled update. A pen without a pressure range has no raw pressure reading. The canvas reports the fields Windows supplies. A Windows twist reading of zero can occur even though the Android pen supplies no axial rotation.

From the project directory, open the inspector with `& .\dist\windows\TabletPen.exe --inspect-pen`. Rebuild using `.\build.ps1` after exiting the tray companion. To run the optional Windows end-to-end test, use `& dotnet run --project tests\PenChecks -c Release -- --inspect-live` on an interactive desktop. It draws a known pressure ramp and tests tilt, eraser and barrel input on its own inspector canvas.

## Draw over Wi-Fi in Clip Studio Paint

1. Put the PC and tablet on the same local network and connect the enrolled USB cable. With the tablet on Wi-Fi, click **Pair Wi-Fi over USB** in the Windows companion. Wait for **Wi-Fi paired**. This exchanges public certificates with the enrolled tablet through authorized USB debugging. Android wireless debugging can stay off.
2. Open Clip Studio Paint on the mirrored monitor. Select **File → Preferences → Tablet → TabletPC**. On a blank canvas use a brush with **Pen pressure** enabled for brush size. [Clip Studio tablet preferences](https://help.clip-studio.com/en-us/manual_en/720_preferences/Preferences.htm) · [Brush dynamics](https://help.clip-studio.com/en-us/manual_en/240_brushes/Customizing_brush_tools.htm)
3. Unplug the cable and keep Tablet Pen open. Look for **Wi-Fi · pen ready** on the tablet and a moving mirror. In a later wireless-only session, open Tablet Pen on the tablet and leave the Windows companion running in the tray.
4. Reconnect the USB cable. The companion closes the wireless session, restores the reverse tunnels and switches the tablet to **USB · pen ready**. Lift the tip and start a fresh stroke after a handoff. The pressure curve belongs to the tablet and applies to both transports.

To compare pressure feel, open **Pressure**, select **Linear** or **Firm**, and draw in the test strip. At half input, Soft sends 68%, Linear sends 50%, and Firm sends 32%. **Apply** saves the draft. **Cancel** keeps the previously saved curve. If the Pen readout itself reaches 100% early, the raw input has already reached the tablet's reported maximum.

Use **Forget Wi-Fi tablet** in the Windows tray menu to remove the PC's saved pairing and stop a wireless session. On Android, **Wi-Fi → Forget PC** revokes that PC on the tablet. Either side can pair again over USB.

The integration check `pwsh -File .\tests\CheckWifi.ps1` expects a paired, connected tablet and PowerShell 7 with .NET 9 or later. It briefly stops the tray, checks both wireless channels across the LAN, verifies decoder output on Android and exercises certificate rejection. It then restarts the tray and checks that both USB streams return. Keep the cable connected during this check. To observe a physical handoff with the tray running normally, run `pwsh -File .\tests\CheckWifi.ps1 -Physical` and follow steps 3 and 4.

On Windows ADB backends that leave a disconnected transport absent until the next rescan, `pwsh -File .\tests\CheckWifi.ps1 -HostReconnect` exercises the tray's automatic handoff with the cable seated. It interrupts the enrolled ADB transport while the drawing app stays open, watches both Wi-Fi connections appear, then waits for both local USB streams to return. Backends that restore ADB immediately may require the physical test to observe the wireless interval.

In **Device**, select **Wi-Fi only** to keep a paired session wireless while charging. Open Tablet Pen on the tablet in this mode. Select **USB only** to wait for USB after a cable drop without switching to Wi-Fi. Select **Auto** to restore automatic switching. In automatic mode the companion checks that the cable stays present and both USB tunnels work before leaving Wi-Fi.

## Draw in Krita

Click the canvas on Windows. The tablet enables its drawing shortcuts when Krita or Clip Studio Paint is in the foreground. Tap **Tools** to expand the glass rail. Touch operates the buttons, and the stylus draws through them at the same monitor coordinates.

In Clip Studio Paint, the rail also offers **Pen** (P), **Pick color** (I) and **Select** (M). Redo uses Ctrl+Y. These keys follow the app’s default shortcut bindings. Pan with two fingers, pinch to zoom or twist to rotate the canvas when those gestures are enabled in Clip Studio Paint. Tap the hand beside **Tools** or open **Touch and keys** on Windows. Choose **Touch** to tap and drag anywhere on the mirrored desktop or **Gestures** to use two fingers only in the foreground drawing app. Choose **Pen only** for palm protection. The shortcut rail stays usable in all three modes and the tablet remembers the choice. Direct touch requires both updated apps. [CSP tool shortcuts](https://help.clip-studio.com/en-us/manual_en/780_shortcuts/Tool_Shortcuts.htm) · [CSP touch preferences](https://help.clip-studio.com/en-us/manual_en/750_gestures/Basic_touch_gestures.htm)

| Tablet control | Krita default |
|---|---|
| Undo / Redo | Ctrl+Z / Ctrl+Shift+Z |
| Brush / Eraser | B selects the freehand brush. E toggles eraser mode on the current brush. |
| Size − / Size + | Send the bracket keys `[` and `]` directly. Krita chooses the next smaller or larger size and shows the result in pixels on its toolbar. |
| Space / Ctrl / Shift / Alt | Space and a pen drag pans. With the freehand brush, Ctrl samples color and Shift-drag changes brush size. Alt follows the active tool and canvas input settings. |

**Hold** is the default. Keep a finger on a modifier while drawing with the pen. Tap **Hold** to switch to **Latch**. Tap a modifier once to engage it and again to release it. Engaged buttons turn blue. A tool or undo/redo tap releases active modifiers before sending its shortcut. Opening the editor, switching modes, leaving Krita or losing the connection also releases them. The tablet remembers the mode and starts each new session with all keys up. [Krita brush shortcuts](https://docs.krita.org/en/reference_manual/tools/freehand_brush.html) · [Krita default actions](https://github.com/KDE/krita/blob/master/krita/krita.action)

### Using fingers during a stroke

Update both apps and choose **Touch**. Start a light stroke, tap a control with your other hand, then lift the finger and keep drawing. You can also start a finger drag before putting the pen down. Each input ends independently. Choose **Gestures** to keep two-finger gestures available while ignoring individual taps, or **Pen only** if your palm makes marks.

Tablet Pen can forward only the contacts Android reports. If fingers stop working near the stylus, check the tablet’s palm rejection settings and try the same gesture in a second Windows app. Each drawing app decides which gestures it accepts during an active stroke.

Tap **Pressure** on the tablet. **Linear** starts with a one-to-one response. **Soft** sends more output for a light touch and **Firm** sends less. Drag one of the three graph points, or tap **25%**, **50%**, or **75%** and adjust its slider. The horizontal axis is physical pen pressure and the vertical axis is output to Windows. The endpoints stay fixed and the curve can include a flat section. Draw in the test strip to see how the draft responds. **Apply** saves the curve on this tablet for future connections. **Cancel** discards the draft. **Linear → Apply** restores the original response. Krita's own global and brush curves also affect the mark.

### Try it on a blank canvas

1. Draw a stroke, tap **Undo**, then **Redo**. The same stroke should disappear and return. Try **Size +**, **Size −**, and **Eraser** twice. Check the size readout and eraser toggle in Krita.
2. Hold **Space** and drag the pen to pan. Lift your finger and make a new stroke. In **Latch** mode, tap **Ctrl**, sample a color with the tip, and tap **Ctrl** again.
3. In **Pressure**, select **Soft**. With **50%** selected the editor should show **68%** output. **Firm** should show **32%**. Apply a curve and use a pressure-sensitive brush to compare strokes. Reconnect and reopen the editor to confirm your setting.
4. Latch **Space**, unplug, lift the pen and reconnect. The toolbar should return with Space released and your next stroke should draw.

## Verify plug-and-play

- On a disposable Krita canvas, unplug while the pen is down, then lift the pen. The stroke should end. Reconnect and leave both apps alone. The monitor should reappear, hover should move without marking, and a new light-to-firm stroke should change width.
- Close the Windows window and repeat with the companion in the notification area. After your next Windows sign-in, try connecting with the companion window closed.
- For a developer check, run `pwsh -File .\tests\CheckUsbReconnect.ps1` from the project root with the enrolled tablet active. It interrupts the session, stops this Android package, removes its two tunnels and requests a device-side ADB reconnect. It checks that the companion restores both connections and restarts the app.
- The same test accepts `-Physical` for a guided cable unplug/replug, or `-HostDisconnect` to exercise Windows-side ADB loss. On some Windows USB backends a host-side disconnect leaves the tablet absent from ADB. When Windows still reports the remembered physical USB serial and two successive ADB queries find no attached devices, the companion restarts the empty local ADB server once after an eight-second grace period.
- Connection events are recorded in `%LOCALAPPDATA%\TabletUSB\connection.log`. It rotates at 128 KiB with one prior copy. The log contains session and error messages.

## Verify the mirror

Tap **Mirror** on the tablet toolbar. Choose a resolution and frame rate, wait for the PC encoder check, then tap **Apply**. Auto fits the source to the available tablet area up to native resolution. Native uses the source crop size. The named presets and custom maximum dimensions bound the encoded picture while preserving its shape. For example, a 720p 16:9 view is 1280 × 720 and a 720p 4:3 view is 960 × 720. The dialog shows the exact aligned dimensions. The tablet saves the selection after the decoder renders a frame.

| Picture area | What appears on the tablet |
|---|---|
| Fit | The whole monitor, with bars where the aspect ratios differ. Pen input begins inside the picture. |
| Fill | A centered crop matching the tablet drawing area. The picture extends to the edges of that area. |
| Region | The rectangle specified by Left, Top, Width and Height in physical monitor pixels. The chosen area is fitted to the tablet. |

The resolution controls affect the mirror stream. Windows keeps its desktop resolution. Connect the enrolled USB cable once to install the updated tablet app. Before the update, the PC can already send 720p Fit with `TabletPen.exe --initial-mirror 720p`. This also sets the starting preset for a tablet with no saved mirror choice. Use `--initial-mirror auto` to restore automatic startup sizing.

To run the 720p device check from the project directory, open PowerShell 7 and run `./tests/CheckTabletAlignment.ps1` while the enrolled tablet is unlocked and attached over USB. The check opens the calibration window, selects each picture area in the tablet toolbar, verifies the crosshairs in the decoded tablet image and sends Android stylus taps to them. It checks the physical screen coordinates on Windows, including the four outermost pixels, and finishes in 720p Fit. It also checks the saved Firm curve. Press Esc on the PC to close calibration. These scripted taps exercise the app’s input path. Hovering the physical nib over the targets additionally checks the digitizer itself.

For a PC-only check on an interactive desktop, run `& dotnet run --project tests/PenChecks -c Release -- --mirror-live (Resolve-Path 'dist/windows/ffmpeg*/bin/ffmpeg.exe').Path`. It decodes H.264 and exercises live changes and Windows pen delivery on isolated loopback connections.

1. Click **Alignment test** in the companion. On the tablet, hover over the center and four corner targets. The captured cursor should sit under the tip. Move through a letterbox bar and back. An active stroke ends at the boundary, and a new stroke starts on the next down. Press Esc on the PC to return to Krita.
2. The tablet overlay counts frames reported rendered by MediaCodec. Its latency estimate starts just after desktop acquisition, before scaling and encoding, and ends when Android hands the decoded frame to the SurfaceView. It uses a three-probe clock alignment over USB. Display scanout and pen-to-app latency require separate measurements.
3. To measure glass-to-glass delay, film the PC timer and its tablet mirror together with a high-frame-rate camera. Pause on a frame where both counters are readable and subtract the tablet counter from the PC counter. Repeat across several frames. The timer updates at display cadence. Camera exposure and scanout affect precision.
4. To exercise recovery, temporarily suspend the Android activity by going Home, then reopen it. A new video connection starts with codec configuration and a keyframe. For USB loss, unplug and reconnect, then check hover, alignment and the moving timer once the companion restores the session.
5. For a PC-only capture and decode check, select **Pause USB** and run `pwsh -File .\tests\CheckMirror.ps1` from the project root (PowerShell 7). It opens two sessions, decodes H.264 in memory, requests a new keyframe and releases the worker.

## Confirm real pen input in Krita

1. Move Krita onto the selected monitor. Open **Settings → Configure Krita → Tablet Settings**, select **Windows 8+ Pointer Input (Windows Ink)**, apply the change, and restart Krita. Open **Tablet Tester** on the same settings page. [Krita tablet settings](https://docs.krita.org/en/reference_manual/preferences/tablet_settings.html)
2. Hover the pen. The cursor should follow it and leave the canvas clean. In Tablet Tester, press lightly and then firmly in one stroke. Look for stylus events and changing pressure. In the companion, the Windows contact pressure should change within 0–1024 and return to zero on lift.
3. Open a canvas and select the **Basic-5 Size Opacity** preset or another brush with **Size → Pressure** enabled. Draw a single light-to-firm stroke. Its width should increase as you press. A change in PC coordinates alone proves only positioning.
4. With the pen hovering, move to the four **picture** corners. The cursor should reach the four corners of the selected monitor. Repeat with a secondary display left of the primary and with different Windows scaling if available.
5. Hold the pen tip still and lean the barrel right, then toward the tablet’s bottom. Expect positive Windows X tilt, then positive Y tilt. Check the side button during hover/contact and the eraser end if your pen has one. The companion shows Windows pen flag bits in hex: barrel 1, inverted 2, eraser 4. A physical eraser produces 6 before any barrel button. The drawing app determines each button’s action.
6. Start a stroke, unplug USB while the tip is down, and lift the tip. The stroke should end when the stream closes or its heartbeat expires. Reconnect and wait for the mirror. Hover without marking, then start a new stroke. Repeat once using **Pause USB** while the pen is down. The helper observes the owner pipe closing and cleans up.
7. Check **Read to injection** and **session max** during drawing for the roughly 10 ms target. Report any sustained spikes and the brush symptom. Android transport time, drawing-app processing, and display latency are outside this metric. For a soak test, draw for 30 minutes, try several unplug/replug cycles, and check that helper processes disappear after stopping.

The helper attempts pen-up and out-of-range on normal shutdown, tablet loss, and a crash of the GUI. If the input helper itself is forcibly killed, Windows owns teardown of its native device. To verify that case on your hardware, use a disposable Krita canvas, end the `TabletPen.exe` child with `--input-worker` in its command line, lift the tip, wait for automatic recovery, and confirm that hover leaves no mark.

## Common problems

| Symptom | What to do |
|---|---|
| Shortcuts are dim | Activate the Clip Studio Paint or Krita canvas on Windows and check the pen connection. The pressure editor also works offline. |
| USB works and Wi-Fi keeps waiting | Open Tablet Pen on the tablet. Check both devices are on the same reachable LAN. Guest Wi-Fi or client isolation can block peer connections. If the tablet's IPv4 address changed, choose **Auto** and reconnect USB to refresh the paired address. |
| Wi-Fi authentication fails | Check both devices' date and time. Re-pair over USB after reinstalling the Android app, clearing its data or changing Windows accounts. Check the Windows tray log for the channel that failed. |
| A shortcut performs another action | Check **Settings → Configure Krita → Keyboard Shortcuts** and **Canvas Input Settings**. The tablet uses the default bindings. |
| Curve changes look subtle | Test Soft and Firm at the same force in the local preview. In Krita, use a brush with pressure-controlled size or opacity and check its pressure curve. |
| No serial after `adb devices -l` | Unlock the tablet, check USB debugging, try a known data cable and another USB port. If Device Manager shows an unrecognized Android device, install the tablet vendor's Windows USB driver. [Android USB setup](https://developer.android.com/studio/run/oem-usb) |
| `unauthorized` | Unlock the tablet and accept the RSA prompt. If it never appears, revoke USB debugging authorizations in Developer options, reconnect, and approve your PC again. |
| More than one USB device | During one-time selection, disconnect other USB Android devices. Once enrolled, the companion targets the remembered serial and its current ADB transport. |
| Tablet stays on **Waiting for PC** | Open the tray window, confirm USB is resumed, and read the status and log. Missing tunnels are repaired automatically. |
| Port already in use | Stop any other Tablet Pen listener. Run `Get-NetTCPConnection -LocalPort 39871 -State Listen` to identify the owner. Close the application that owns that listener before retrying. |
| Cursor tracks but pressure looks constant | Check both pressure readouts during contact. If Android stays flat, check the stylus capability and try the manufacturer’s drawing app. If Windows pressure changes, recheck Krita's input mode, restart it, and use a pressure-enabled brush. WinTab-only apps require a different input path. |
| Works in Krita but an administrator app ignores input | Windows privilege isolation (UIPI) can prevent lower-integrity input reaching an elevated app. Prefer running the drawing app normally. If it needs administrator rights, click **Run elevated**, approve the Windows prompt, and allow the elevated companion to reconnect. Use elevated mode only with trusted local processes and a trusted tablet. |
| Pen works but the tablet shows **Mirror waiting** | Open the tray status and confirm the remembered tablet is connected. Open **Device → Setup guide** for missing video support. Running `.\Setup-VideoTools.ps1` manually also installs a local copy. Check the PC log for capture errors. Use an unlocked local Windows desktop. |
| GPU texture or hardware encoder error | The companion probes other input paths and encoders. Look for the subsequent **Mirroring** line. That line names the working encoder. `libx264` uses the CPU. Protected content may appear black. |
| Picture or pen appears on the wrong monitor | Check the monitor selector. After changing the Windows display layout, select an attached target. The companion reconnects automatically. Use **Alignment test** to confirm the four visible picture corners. |
| Tilt, eraser or barrel never appears | Check the Android field names in the companion. Some pens lack an eraser end, and some tablet software consumes button events. The app can forward the capabilities Android exposes. |
| APK installation reports `INSTALL_FAILED_UPDATE_INCOMPATIBLE` | Another APK with the same package name has a different signing key. Use the original signing key to update it. If you choose to remove that app and its data, uninstall **Tablet Pen** in Android Settings and install this APK again. |
| ADB is missing on another PC | Open the companion’s **Setup guide** and select **Accept and download** after reviewing the license. |
