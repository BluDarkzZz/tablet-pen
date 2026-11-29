# Contributing

Start with a small change and describe the user-visible behavior or bug it addresses. Use a branch, keep unrelated edits separate and identify the Windows and Android configurations you tested. For protocol changes, update PROTOCOL.md and cover compatibility, disconnect and reconnect.

From the checkout root on Windows, run `dotnet run --project tests/PenChecks -c Release` and `.\android\gradlew.bat -p android :app:testDebugUnitTest :app:testReleaseUnitTest`. For capture or drawing changes, describe any connected-device checks you ran. Use a blank canvas for images and diagnostic examples.

Submit original work that you can license under GPL-3.0-only. Identify and preserve the license and attribution for any third-party material. Review [security reporting](SECURITY.md) before opening an issue with a security impact.
