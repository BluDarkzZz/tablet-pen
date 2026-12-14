# Working on Tablet Pen

Tablet Pen pairs a native Android drawing surface with a Windows x64 companion. One monitor is mirrored to the tablet. Windows receives pen, optional finger contacts and a small set of drawing shortcuts. A change on one side can break the other silently.

## Start a session

1. Read [HANDOFF.md](HANDOFF.md) for the current scope and open issues. Treat v0.3 as unstarted until the owner requests it. Use [FEATURE_MATRIX.md](FEATURE_MATRIX.md) to identify the affected workflows, [ARCHITECTURE.md](ARCHITECTURE.md) to trace them and [BASELINE.md](BASELINE.md) to compare evidence.
2. From the checkout root, inspect `git status --short --branch`, `git branch -vv`, `git worktree list`, `git stash list`, `git diff` and `git diff --cached`. Check the actual HEAD and the build manifests. A local handover branch can be ahead of the public source.
3. Work on a focused branch. Prefer `codex/<topic>` for new agent branches. Preserve other work and stage paths explicitly. Get the owner's approval before deleting branches, rewriting history, merging to `main`, pushing, tagging a release or publishing downloads. A previous release approval does not authorize another one.
4. Follow [CONTRIBUTING.md](CONTRIBUTING.md) and [SECURITY.md](SECURITY.md). Never clean the whole workspace to fix a build. Ignored directories may hold the only local signing identity, ADB credentials and unpublished measurements.

## Reproduce the toolchain

Use Windows 11 x64 for the complete workflow. Run PowerShell from the repo root. The Android build can run alone on Linux. See [global.json](global.json), [Android plugin versions](android/build.gradle.kts), [app configuration](android/app/build.gradle.kts), [wrapper](android/gradle/wrapper/gradle-wrapper.properties), [dependency inventory](DEPENDENCIES.md) and [CI](.github/workflows/build.yml).

| Tool | Expected setup |
| --- | --- |
| .NET | x64 SDK **10.0.404** on PATH. SDK roll-forward is disabled. Target `net10.0-windows`, WinForms, x64. |
| Java | Temurin **17.0.17+10**, `JAVA_HOME` at the JDK root. |
| Android | `ANDROID_HOME` at the SDK root. Install `platforms;android-36` (tested rev 2) and `build-tools;35.0.0`. Compile and target 36, min 26. |
| Build | Use the tracked Gradle **8.13** wrapper and its distribution checksum. AGP **8.13.2**, Kotlin **2.3.20**, JVM 17, JUnit **4.13.2**. Allow the first dependency restore. |

[build.ps1](build.ps1) also recognizes local `.build\dotnet`, `.build\jdk\jdk-17.0.17+10` and `.build\android-sdk`. Those directories are optional and ignored. For manual commands in that environment, put the private dotnet directory on PATH, set `DOTNET_CLI_HOME` to `.build\dotnet-home`, and point `JAVA_HOME`, `ANDROID_HOME`, `ANDROID_USER_HOME` and `GRADLE_USER_HOME` to the absolute JDK, SDK, `.build\android-user` and `.build\gradle-user` paths respectively. Check the active Android user home before signing anything.

### Routine checks and compilation

```powershell
dotnet --version
dotnet run --project tests/PenChecks -c Release
dotnet publish windows/TabletPen -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o dist/windows
.\android\gradlew.bat -p android :app:testDebugUnitTest :app:testReleaseUnitTest :app:assembleDebug :app:assembleRelease
```

On Linux, run `cd android` and `./gradlew --no-daemon :app:testDebugUnitTest :app:testReleaseUnitTest :app:assembleDebug :app:assembleRelease`. Ordinary release assembly is unsigned. Inspect XML under `android/app/build/test-results` and APKs under `android/app/build/outputs/apk`. A standalone `dotnet publish` only builds the host. It does not assemble a complete install folder.

### Paired development build and review packages

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\build.ps1
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\build.ps1 -ReleaseReview
```

Choose the first command for local device development. It runs PenChecks, publishes Windows, sets up FFmpeg, tests and assembles Android debug, and stages `dist\windows\TabletPen.exe` with its Android companion and `dist\TabletPen-debug.apk`. Quit a running tray instance before replacing its files. Use the full Android test command above for release coverage.

Use the second command only for a local release review. It runs both Android test variants, stages a fresh Windows folder and opts into `-PtabletPenReviewSigning=true`. The release APK is non-debuggable and signed with the local Android **development** identity. The script checks signing, APK metadata and product versions and produces `dist\review\<version>-<run>\` with APK, ZIP containing the same APK, and `SHA256SUMS.txt`. It does not publish anything. Runtime tools are separate downloads. CI compiles and tests, without signing or publishing a review package.

## Design and code conventions

- Retain native WinForms and Android View conventions in maintenance work. Match the surrounding file's formatting. Keep UI updates on the UI thread, blocking I/O and MediaCodec work off it, and the pen writer independent of video. Avoid continuous glass animations or video readback on the drawing path.
- Treat [PROTOCOL.md](PROTOCOL.md) as the byte-level contract. When changing it, update both implementations, fixtures, compatibility negotiation and the spec together. Preserve big-endian field sizes, reserved bytes, stable enum values, strict validation and support for old peers. Never enable a record type from version number alone when it has its own capability signal.
- Preserve independent pen and touch lifetimes. Release only synthetic keys owned by the session. On shared interruption release everything and invalidate the view. Never replay stale contacts or a stale settings reply against a new image. Keep direct touch distinct from foreground-restricted gestures and shortcuts.
- Keep coordinates in physical pixels. Test signed monitor origins, insets, orientation changes, visible crop, letterboxing and inclusive last pixels. Verify after first render, including with the rail open.
- Preserve persisted preference names, enum names, legacy parsing and upgrade behavior. Keep USB discovery bound to the enrolled device. Never bypass TLS pinning, archive validation or download consent to work around setup trouble.
- Keep the tracked wrapper JAR, its executable Unix launcher, LF text and CRLF Windows launchers per [.gitattributes](.gitattributes). No generated output in source control. Original changes follow GPL-3.0-only. Carry forward third-party notices, attribution and licensing assets.

## Test according to risk

Run the ordinary Windows checks and both Android unit variants for code changes. Build both affected apps before handoff. Report skipped checks and the exact reason. For documentation, verify commands against source and CI, check links and review the staged diff.

| Area | Additional verification |
| --- | --- |
| Wire, input, geometry | Add malformed, compatibility, cancel, previous-view and reconnect cases. [PenChecks](tests/PenChecks/PenChecks.csproj) links production source explicitly. Include any newly required files. Android host tests live in [the JVM test package](android/app/src/test/java/dev/tabletusb/pen). They do not drive real MotionEvents or a GPU. |
| Pen, touch, toolbar | Test both start orders, independent lifts and cancels, fingers during hover, physical modifiers, app focus, pause and disconnect mid-stroke. Check Touch, Gestures and Pen only on a blank canvas in Krita with Windows Ink and Clip Studio Paint with TabletPC. Verify the selected pen still reports pressure. |
| USB, Wi-Fi, setup | Exercise new enrollment, denied permission, duplicate launch, transient ADB loss, actual unplug, both tunnels, USB-only and Wi-Fi-only policy, failover and return. Verify both pen and video, negative pairing cases, retained preferences and cleanup. |
| Video or UI | Check Fit, Fill, an offset Region and portrait on a second monitor. Try both codecs and unsupported profiles. Test narrow and wide layouts, disabled states, contrast, scaling, rail side, status visibility and pressure editing. Follow the [benchmark procedure](BASELINE.md) for performance claims. |
| Upgrade or distribution | Verify version and certificate continuity, APK contents and identical ZIP copy, checksums, license files, clean extraction, first run and in-place update without clearing app data. |

Live checks control the desktop or an enrolled tablet. Confirm the intended test device and scope, use an empty canvas on a non-sensitive display, note the starting profile and restore it afterward. Some scripts require PowerShell 7, a running paired build, debug-only `run-as`, a specific English control label or interactive cable handling. Read the script before running it. See [the test inventory](BASELINE.md#test-inventory).

## Before committing or releasing

- Check `git status --short --untracked-files=all`, `git diff --cached --stat`, `git diff --cached` and `git diff --cached --check`. Inspect new and binary files separately. Exclude SDKs, keys, local configs, logs, APKs, ZIPs, private screenshots, IPs, serials, registry dumps and pen traces. Never force-add an ignored tree. Use synthetic examples.
- Record the behavior changed, what ran, on which hardware, and what remains untested. Keep user instructions, protocol and handover evidence accurate. If releasing, match Android `versionName` and Windows `Version`, increase `versionCode`, update release references and check [notices](THIRD_PARTY_NOTICES.md) and [licenses](LICENSE).
- A fresh account may generate a different debug certificate. Compare `apksigner verify --print-certs` on the candidate and previous trusted APK. Stop distribution on mismatch and arrange signing with the owner outside Git. Never uninstall someone's app to get past an upgrade error.
