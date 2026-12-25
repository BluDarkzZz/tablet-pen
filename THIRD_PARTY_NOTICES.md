
# Third-party notices

Tablet Pen's original code is licensed under MITNC-1.1.
Third-party components retain their respective licenses and terms.

The Android APK carries the application license, copyright statement
and JetBrains notice in its assets. The Windows ZIP includes runtime
licenses and third-party notices under `notices/`.


| Component | Version | Use and terms |
|---|---|---|
| Microsoft.NETCore.App.Runtime.win-x64 | 10.0.15 in the verified publish | Bundled .NET runtime, MIT with additional component terms. [License](notices/dotnet-runtime-LICENSE.txt) · [Third-party notices](notices/dotnet-runtime-third-party.txt) |
| Microsoft.WindowsDesktop.App.Runtime.win-x64 | 10.0.15 | Bundled WinForms runtime, MIT. [License](notices/windows-desktop-LICENSE.txt) |
| Kotlin stdlib and JetBrains annotations | 2.3.20 and 13.0 | Android runtime dependencies, Apache-2.0. [Kotlin license](https://github.com/JetBrains/kotlin/blob/v2.3.20/license/LICENSE.txt) · [Annotations POM](https://repo.maven.apache.org/maven2/org/jetbrains/annotations/13.0/annotations-13.0.pom) |
| Gradle distribution and wrapper | 8.13 | Wrapper in source, Apache-2.0 with distribution component notices. [License](notices/gradle-LICENSE.txt) · [Notice](notices/gradle-NOTICE.txt) |
| Android Gradle Plugin and Kotlin Android plugin | 8.13.2 and 2.3.20 | Apache-2.0 build tools. [Resolved artifacts, versions, licenses and scopes](notices/android-build-components.md) |
| JUnit and Hamcrest Core | 4.13.2 and 1.3 | Test-only, EPL-1.0 and BSD-3-Clause. [JUnit POM](https://repo.maven.apache.org/maven2/junit/junit/4.13.2/junit-4.13.2.pom) · [Hamcrest POM](https://repo.maven.apache.org/maven2/org/hamcrest/hamcrest-core/1.3/hamcrest-core-1.3.pom) |
| .NET SDK, ILLink.Tasks and ASP.NET runtime pack resolved by the SDK | 10.0.404 SDK; 10.0.15 packs | Build/publish tools. The Windows SDK distribution has Microsoft .NET Library terms and third-party notices. The SDK-resolved packages carry MIT and applicable component notices. [SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) |
| Temurin OpenJDK | 17.0.17+10 | Build tool. GPL-2.0 with the Classpath Exception on applicable components and additional module notices. [Temurin release](https://github.com/adoptium/temurin17-binaries/releases/tag/jdk-17.0.17%2B10) |
| Android SDK Platform, Build-Tools and ADB | API 36 rev 2; Build-Tools 35.0.0; Platform-Tools 37.0.1 in device checks and 37.0.3 in the build SDK | Build SDK installed separately. The companion can download ADB directly from Google during setup and keeps the archive’s NOTICE.txt beside adb.exe. Google's SDK distribution terms and applicable component licenses apply. [SDK terms](https://developer.android.com/studio/terms) |
| FFmpeg Gyan essentials for Windows x64 | 8.1.2, upstream revision 38b88335f9 | User download. This static distribution enables GPL code and version 3. The upstream archive supplies its license, configuration and library version information. [Binary provider](https://github.com/GyanD/codexffmpeg/releases/tag/8.1.2) · [FFmpeg legal guidance](https://ffmpeg.org/legal.html) |
| Windows APIs, GPU drivers, Android MediaCodec and Keystore, system fonts | OS/device supplied | Used through platform interfaces. Each OS or vendor supplies its own components under its terms. |

The companion and optional installer script download FFmpeg directly from its provider. Redistributing the downloaded FFmpeg binaries requires providing access to the complete matching corresponding source, including applicable library sources, patches, build scripts and notices. The upstream FFmpeg commit identifies only part of that source. When distributing the Tablet Pen binaries, provide access to their exact matching application source and build scripts. [GPLv3 §6](https://www.gnu.org/licenses/gpl-3.0.html#section6)

[Toolchain inventory](DEPENDENCIES.md) · [Resolved Android build inventory](notices/android-build-components.md)
