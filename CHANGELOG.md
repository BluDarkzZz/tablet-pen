# Changelog

## 0.2.2 — 2026-12-14

- Refresh both apps with matching artwork, glass panels, animated controls and a new pen icon. Android keeps the mirrored video out of the glass rendering path.
- See the pressure response on Windows and edit it on the tablet. The pressure and mirror editors adapt to wide and compact layouts. Pen Inspector now highlights peak pressure and when it was reached.
- Keep pen and finger contacts independent in Touch and Gestures modes. Pen only still disables fingers on the mirror. Update both apps. Windows, tablet palm rejection and drawing app settings can limit simultaneous input.

## 0.2.1 — 2026-12-13

- Add direct Windows touch, two-finger drawing gestures and a pen-only mode. Choose a mode on the tablet or PC. Process finger input without waiting for the next Android frame and combine redundant queued moves.
- Preserve active USB sessions across repeated launch commands and temporary device discovery errors. Choose Auto, USB only or Wi-Fi only to control handoffs.
- Recover from short video stalls at a keyframe. Reduce the Wi-Fi stream bitrate after sustained delay without changing the saved profile.
- Refresh Windows settings and the floating tablet controls with rounded glass surfaces. Android settings sheets use system blur where available.

## 0.2.0 — 2026-12-12

- Add a two-column touch toolbar and a Clip Studio Paint layout with Pen, Pick color, Select and the CSP Redo binding. Two fingers control the canvas in drawing apps with native touch gestures enabled.
- Confirm a sustained cable change before switching between USB and Wi-Fi, or lock the session to Wi-Fi while charging. Recover from short video delays at a fresh keyframe and refresh the paired tablet’s address over USB.
- Download and verify USB support and FFmpeg from the Windows setup guide. Refresh the light and dark desktop controls and tablet toolbar.

## 0.1.0 — Preview

First public-release candidate, following private development builds through 0.5.9. Android version code 15 preserves upgrade ordering for installations signed with the same key.

- Mirror a selected Windows monitor over USB or paired, mutually authenticated Wi-Fi. USB reconnect restores the pen and video sessions.
- Use Windows Ink pressure, tilt and hover with Krita and Clip Studio Paint. Adjust pressure curves and inspect each stage of a stroke in Pen Inspector.
- Choose Fit, Fill or Region, a resolution, frame-rate target and quality. Auto prefers hardware HEVC when both ends support it.
- Open drawing shortcuts on the tablet while keeping pen coordinates aligned beneath the toolbar.
- Prepare a non-debuggable Android review APK and a self-contained Windows x64 companion ZIP. The ZIP includes a checksum-verifying installer for FFmpeg.
