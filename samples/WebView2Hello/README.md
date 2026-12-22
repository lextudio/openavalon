# WebView2Hello: the WebView2 control on the desktop, iOS and Android

One OpenAvalon project whose window shows a page in Microsoft's `WebView2` API for WPF. The page and the application send
each other messages. The web view of the system draws the page: the WebView2 runtime on Windows, WKWebView on macOS and iOS,
the Android WebView on Android. OpenAvalon has no backend for Linux yet; there the window shows the message of the exception. See
[doc/webview2.md](../../doc/webview2.md).

```bash
dotnet run -f net10.0-desktop
dotnet build -f net10.0-ios        # simulator; net10.0-ios26.0 in TargetFrameworks for an Xcode older than 27.3
dotnet build -f net10.0-android
```

With `WEBVIEW2HELLO_CHECK=1` the application goes through `Checks.cs` first and prints a line for each check
(`WEBVIEW2HELLO PASS ...`); the desktop then ends with the number of failures as its exit code. On the simulator set
`SIMCTL_CHILD_WEBVIEW2HELLO_CHECK=1` for `xcrun simctl launch --console-pty`, on Android
`adb shell setprop debug.mono.env WEBVIEW2HELLO_CHECK=1` before the start, and read `adb logcat`.

Checked on 2026-12-21 without a failure: 44 checks on the Android emulator (API 36, arm64), 42 on macOS 27.3 arm64, 41 on the iOS
simulator (iPhone 17) with iOS 26.5, and 41 with iOS 27.2 before the check of a link in a new window was added. The numbers differ
because the systems do: see the table in doc/webview2.md. macOS reports a page as hidden while its window is covered or the
screen is locked; the checks of hiding and permissions are then skipped. Windows 11 x64 (WebView2 runtime 159) passed the first
30 checks, with the sources of the controls compiled against the preview.193 packages.
