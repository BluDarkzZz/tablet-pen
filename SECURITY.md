# Security

Tablet Pen gives a connected device the ability to see a selected monitor and inject desktop-wide Windows pen input. Drawing shortcuts additionally synthesize a fixed set of keys when Krita or Clip Studio Paint is in the foreground. A two-finger gesture can send Windows touch contacts to the foreground drawing app, including its controls. Turn it off in **More → Gestures** on the tablet. Use trusted devices and cables, approve the intended ADB host on the tablet, and run the companion as a standard Windows user.

## Connection boundaries

- USB drawing uses Windows IPv4 loopback TCP ports 39871 and 39872 through ADB reverse. The USB application sockets currently have no peer authentication. Other processes with access to either loopback endpoint share its privileges. This matters particularly on shared PCs or with an elevated companion.
- Wi-Fi enrollment uses the connected USB tablet in the Windows workflow. Android permits the privileged ADB shell or root to call the enrollment provider. Treat any authorized wireless-debugging host as trusted too. Drawing uses mutually authenticated TLS on the tablet’s Wi-Fi address, TCP 39971 and 39972. The Windows companion initiates both connections.
- The Windows identity is protected for the current user with DPAPI. Android uses Android Keystore. Forget the pairing on both devices when retiring a device or changing who may use it.

The setup guide downloads any missing tools from Google and the FFmpeg binary provider after user confirmation. It verifies the pinned archive size and SHA-256 before installation under `%LOCALAPPDATA%\TabletUSB\tools`.

## Report a vulnerability privately

On GitHub, open **Security → Advisories → Report a vulnerability** when private reporting is enabled. If that control is unavailable, contact the maintainer privately through the contact method listed on their GitHub profile. For a private review copy, contact the person who supplied it directly. Keep vulnerability details and attachments out of public issues. Include the affected version, transport, impact and a minimal description that uses a blank test canvas. [GitHub private reporting](https://docs.github.com/en/code-security/security-advisories/working-with-repository-security-advisories/privately-reporting-a-security-vulnerability)

## Diagnostics

Advanced exports a connection log and a display/device profile. Pen Inspector exports timestamps, coordinates, pressure and raw pen events that can reveal stroke shapes. Inspect each archive locally and redact identifiers before sharing. Keep registry exports, signing keys and ADB credentials private.
