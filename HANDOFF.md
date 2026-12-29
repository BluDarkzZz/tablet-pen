# Tablet Pen development handover

**Snapshot taken 2026-12-14.** Tablet Pen **0.2.2** is an experimental public preview for Windows x64 and Android stylus tablets. This handover covers documentation only. **v0.3 has not started.** No replacement design or migration plan has been approved here.

Start with [AGENTS.md](AGENTS.md) for build and test commands. [ARCHITECTURE.md](ARCHITECTURE.md) traces the runtime, [FEATURE_MATRIX.md](FEATURE_MATRIX.md) lists behavior to retain, and [BASELINE.md](BASELINE.md) separates historical measurements from current regression checks. [README.md](README.md) covers installation. [PROTOCOL.md](PROTOCOL.md) covers the wire formats. See [known discrepancies](#known-discrepancies) before relying on older text.

## Source of truth and transfer

| Item | At inspection |
| --- | --- |
| Published source | [BluDarkzZz/tablet-pen](https://github.com/BluDarkzZz/tablet-pen), tag [v0.2.2](https://github.com/BluDarkzZz/tablet-pen/releases/tag/v0.2.2), commit `7c59d56d2316af7b7435a9a2951133b11b005693` |
| Existing branches | `main`, `feature/liquid-glass-redesign` and `feature/performance-engine` all pointed to `7c59d56`. Both feature branches had zero unique commits. Local tracking ref `origin/main` matched. |
| Worktrees and changes | One ordinary checkout, initially on `main`. No staged, unstaged or untracked non-ignored files, stashes, submodules or additional worktrees. No separate implementation waiting to be merged. |
| Handover | New local branch `codex/development-handover` from `7c59d56`. Only the five root handover documents are added here. Existing heads and tags are unchanged. This branch has not been pushed. |
| Local-only material | Ignored `.build/` contains private toolchains, identity material, temporary previews, QA harnesses and historical measurements. `dist/` contains generated packages. Android Gradle/Kotlin and app build directories, Windows and PenChecks `bin/obj` are generated. These are excluded from the handover commit. |

**Same computer.** Open the existing checkout on `codex/development-handover`. Check `git status --short --branch`, `git worktree list` and `git log -1 --oneline`. Run `git diff --stat v0.2.2..HEAD` to see the documentation delta. A checkout of public `main` alone misses this handover.

**Different computer.** Use a Git bundle of the branches and tags. If a bundle was provided, start with the clone command on the destination. Otherwise use the first two lines on the source machine and pass the resulting file to the owner. Substitute the actual bundle path.

```powershell
git bundle create ../TabletPen-handover.bundle --branches --tags
git bundle verify ../TabletPen-handover.bundle
git clone --branch codex/development-handover ../TabletPen-handover.bundle TabletPen-handover
git -C TabletPen-handover branch -a
git -C TabletPen-handover diff --stat v0.2.2..HEAD
```

A bundle clone's `origin` is the bundle file. Other heads appear under `remotes/origin/`. Use the GitHub URL above for reference if configuring a remote later. Git carries tracked source and history only. Reinstall the toolchain from [AGENTS.md](AGENTS.md). Keep the build cache, registry, chat, ADB identity and credentials private. Establish a new pairing on the new host if needed. Check signing continuity with the owner before producing updates.

## Release state

Early private version names through **0.5.9** precede public **0.1.0**. Use commit IDs and Android version codes for ordering.

| Tag | Commit | Android code | Main change |
| --- | --- | ---: | --- |
| v0.1.0 | `801ad82` | 15 | Initial public source snapshot with USB, Wi-Fi, pen, mirror, profiles, inspector and dual-device settings |
| v0.2.0 | `8a245c3` | 16 | CSP tools, two-finger gestures, handoff stabilization, managed runtime setup |
| v0.2.1 | `d3a47dc` | 17 | Direct touch, Pen only, explicit transport modes, duplicate-launch protection and video recovery |
| v0.2.2 | `7c59d56` | 18 | Independent simultaneous pen and touch, glass UI and adaptive editors on both ends |

The [0.2.2 release](https://github.com/BluDarkzZz/tablet-pen/releases/tag/v0.2.2) contains an APK, self-contained Windows x64 ZIP including the same APK, and `SHA256SUMS.txt`. The [main CI run](https://github.com/BluDarkzZz/tablet-pen/actions/runs/49271127815) and [tag CI run](https://github.com/BluDarkzZz/tablet-pen/actions/runs/49271815119) passed at release. Anonymous download verification was recorded then. These SHA-256 values identify those specific binaries.

```text
2a4ef4c98ffc36066bcfb0ea0914a3661c629630470796b926d74a916a723404  TabletPen-0.2.2-review.apk
8b116a31a97c9197552db22abff3dd8af322e3e06a15b51d5e197eb0f270a9de  TabletPen-0.2.2-windows-x64-review.zip
```

The local 0.2.2 APK and ZIP were re-hashed during handover. Both matched the values above, including the copy at `android/app-release.apk` inside the ZIP. Android Build-Tools `apksigner verify --print-certs` also verified the local 0.2.1 and 0.2.2 APKs. The shared **public signer certificate SHA-256** is `977bef74f263bab5ab5f522467b87b496db4f84423c82fc2102438f12807f766`. The fingerprint is useful for comparison and cannot sign a build.

- Android `dev.tabletusb.pen` is non-debuggable in the review release and uses a **development signing certificate** shared with earlier previews. Windows is unsigned. A fresh debug keystore will normally have another certificate. Compare the signer fingerprint against a trusted released APK before planning an in-place upgrade. A mismatched signer can block upgrades and uninstalling erases preferences and pairing.
- Keep the ZIP contents together. Automatic installation reads adjacent Android metadata. The PC checks installed version code and uses `install -r` for upgrades. There is no independent installed-signer pin in the companion. Android enforces update signatures.
- GPL-3.0-only applies to original code. Keep corresponding source, [notices](THIRD_PARTY_NOTICES.md), [copyright](COPYRIGHT), runtime licenses and build instructions aligned for any future distribution. Platform-Tools and FFmpeg are retrieved separately. The release workflow is manual.

## Product behavior and prior decisions

- **Primary use** is drawing into Krita with Windows Ink and Clip Studio Paint (CSP) with **TabletPC** selected. This is a mirrored selected desktop with synthetic Windows pointer input. There is no extended monitor driver or WinTab provider. Check application input modes before diagnosing pressure loss.
- **Last requested physical-tablet profile** was **1080p, Fit, 120 FPS target, High, Auto preferring hardware HEVC, Firm**. Preserve a user's current settings during tests. New installs start with Auto resolution, Fit, 60, Standard, Auto codec, Linear and Gestures unless saved values, legacy preferences or the host's initial 720p hint apply. The upgrade test used Touch and Firm. No global switch to those defaults was requested.
- **Plug-and-play** means the tray can resume an enrolled tablet after reconnect and sign-in. The owner wanted no separate manual ADB install. Setup can download the tools. USB debugging, authorization, a data cable and a usable Windows device driver remain prerequisites. Both links must work after reconnect.
- **Wireless** was added to draw in CSP away from the cable. Enrollment happens over authorized USB. Pen and video use separate mutually authenticated connections over a reachable Wi-Fi LAN. On earlier hardware the owner drew wirelessly and returned to USB automatically. A cable used just for charging can stay in Wi-Fi only mode.
- **Pressure** rose early at the Android source in the original investigation. Linear rounded one near-maximum sample to 1024. Firm reduced midrange output and none of eleven sampled Firm strokes reached 1024. It still maps full input to full output. Check the brush curve as well. The Soft control values survived a physical disconnect. See [stroke data](BASELINE.md#pressure-and-shortcuts).
- **Shortcuts** must follow foreground-app bindings. The Krita brush-size problem on an AltGr layout was resolved by sending Unicode bracket down/up pairs. The actual brush changed size in Krita.
- **Touch** allows one or two Windows contacts, including outside drawing apps. Gestures needs two fingers in the active drawing app. Pen only ignores canvas fingers and leaves the toolbar usable. Update both apps for independent pen and finger lifetimes. Tablet firmware, Windows and application palm rejection can still suppress contacts.
- **Visual intent** is a cohesive translucent, glass-like native interface with original artwork, compact controls and a legible pressure response. Keep latency and open-rail alignment under test. The design avoids reading the mirrored video back for glass rendering. [Windows example](docs/images/windows-pen.png) and [tablet example](docs/images/tablet-tools.png) show the preview UI.

## Unresolved issues and what to collect

| Priority | Evidence and current status | Next diagnostic check when authorized |
| --- | --- | --- |
| High | A tester with a **Xiaomi Pad Mini and Focus Pen Pro** reported disconnects even on cable, delayed touch and possible Wi-Fi instability. Switching between transports was a hypothesis. No matching failure log established which channel failed. | Start in USB only on a clean canvas at 1080p60, then try the preferred 120 target. Record the time of loss and whether pen, mirror, both, or only displayed status changed. Compare Wi-Fi only and Auto separately. Correlate discovery, transport ID changes, both tunnels, worker exits and frame recovery. |
| High | Earlier duplicate `singleTop` launches and brief ADB discovery loss could reset a healthy drawing session. Guards shipped in 0.2.1. The specific Xiaomi report remains open. | Repeat same-session launches, remove one tunnel, then physically unplug mid-stroke. Check for one worker, release of all contacts and successful re-entry on both links. One status badge is insufficient evidence. |
| High | 0.2.2 mixed input passed emulator and Windows canvas tests. Simultaneous real pen and fingers in CSP on the reported tablet have not been confirmed. | Test both start orders, hover, independent lifts, cancellation and touch disable. If a finger disappears compare Android event delivery, queue timing, Windows pointer history and CSP touch policy. |
| Medium | Physical 720p Fit and Fill mapping passed. The older automation stopped before verifying a nonzero Region offset. Windows scripted geometry passed separately. | Run a manual offset crop with known coordinates, corners and center, with the toolbar open and folded. Repeat after rotation or monitor change. Check script selectors against current UI first. |
| Medium | Historical 120 target produced roughly 60 visible FPS in several samples. Latest hardware latency, sustained Wi-Fi performance and touch-to-display delay are unknown. | Repeat [controlled runs](BASELINE.md) on the release being evaluated. Separate encoder, decode, display and input measurements. |
| Trust and distribution | USB loopback peers are unauthenticated. Enrollment trusts authorized ADB shells. Installed-app signer verification, a long-term signing plan and broader GPU/tablet coverage remain open. | Review [SECURITY.md](SECURITY.md). Preserve the existing user's ability to upgrade. Keep the companion at ordinary privileges. |

For disconnects collect **Advanced → Export diagnostics** promptly. This contains the current UI log and device/profile snapshot. The rolling file is `%LOCALAPPDATA%\TabletUSB\connection.log` with a `.previous` file. For pressure use **Pen Inspector** on its own blank test canvas and its separate ZIP. These archives can reveal identifiers, precise strokes and timings. Redact locally before sharing. A pressure trace alone cannot identify an ADB outage.

## Known discrepancies

- [DEPENDENCIES.md](DEPENDENCIES.md) has an older release-candidate version reference. Use the current [Android](android/app/build.gradle.kts) and [Windows](windows/TabletPen/TabletPen.csproj) manifests. Some labels in [the drawing guide](docs/DRAWING-GUIDE.md) and older UI scripts vary by connection state and release.
- [PROTOCOL.md](PROTOCOL.md) describes a 100 ms reset. In the 0.2.2 [writer](android/app/src/main/java/dev/tabletusb/pen/PenLink.kt), a batch older than 100 ms containing only hover or pen moves can be skipped. A batch older than 250 ms or a full queue resets the connection. The older USB handshake description also predates current handoff debounce.
- No hidden implementation branch contains the next version. Some release QA relied on ignored emulator and preview harnesses. The checked-in test commands reproduce only the coverage described in [BASELINE.md](BASELINE.md). A local handover rerun passed PenChecks, Windows x64 self-contained publish and both Android test and assembly variants. The compiler warned about deprecated `setDecorFitsSystemWindows` in `PenActivity.kt`. No new physical session, signing for distribution, upload or release was performed for this handover.

## Current state of local work (2026-12-29)

The `feature/tablet-pen-rebirth` worktree sits at `87a7d02`, 8 commits ahead of `main`/`7c59d56`, and is **not pushed**. It contains a greenfield Rust engine crate (`crates/engine`, `tablet-pen-engine` 1.0.0-alpha.1, GPL-3.0-only) with a stable C ABI, plus `.github/workflows/rust.yml` (Gate A + transport integration). It is **exploration only**, not v0.3:

- **Gate A** (pure-std modules, protocol framing, CI workflow) is complete in code, but `cargo test` has **not run anywhere**: this machine has no MSVC linker/Windows SDK, so gated `cargo check` and `cargo test` cannot link locally; CI is configured but the branch has not pushed. `cargo check` passes locally with default (pure-std) features.
- **Gate B vertical slice** (transport, DXGI capture, AMF encode, MediaCodec decode, stylus input injection, FFI handle exports `tpen_capture_*`, `tpen_encoder_*`, `tpen_decoder_*`, `tpen_input_injector_*`) is present as **trait + stub + platform-skeleton pairs behind feature gates — not real Gate B functionality**. No DXGI COM calls, AMF SDK calls, quinn/rustls sessions, JNI/MediaCodec calls, or Win32 injection calls exist yet; unit tests exercise the stubs only.
- `.github/workflows/rust.yml` already runs **both** `cargo check` and `cargo test --features "transport capture encode decode input"` on windows-latest after Gate A; no workflow change is needed there.
- Owner approval is required before pushing, tagging, merging to `main`, tagging a release, or publishing (AGENTS.md/CONTRIBUTING.md). v0.3 remains unstarted until the owner requests it; this branch changes nothing about the v0.2.2 product. See `IMPLEMENTATION_STATUS.md` and `NEXT_TASKS.md` for live state; decisions are recorded in `DECISIONS.md`.
