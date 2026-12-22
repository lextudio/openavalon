# WebView2: tests and acceptance probes

`src/OpenAvalon.Web.WebView2.Core`, `.Wpf` and `.WinForms` came from `lextudio/WebView2Core` at `3b0d994`, with these.

- `CoreTests`: the API over a fake engine. `dotnet test tests/WebView2/CoreTests`.
- `MacProbe`: WKWebView in a window (macOS), against a web server on the same machine. It is shown for the permissions only. The
  checks of cookies, permissions, downloads, objects of the host and new windows are those of `WindowsProbe` (`Features.cs`).
- `WindowsProbe`: the WebView2 runtime in a plain window (Windows), also with `dotnet publish -r win-x64 -p:PublishAot=true`.
- `WpfProbe`: the WebView2 control and WPF's `WebBrowser` on the same engine, in a real window.
- `WinFormsProbe`: the same for Windows Forms, with Tab, Shift+Tab and clicks through the system's event queue (it is the
  active application for a moment).
- `CompareApi.cs`: compares the public API with Microsoft's assemblies, for `doc/webview2-api.md`.

The probes print a line for each check, and their exit code is the number of failures. `MacProbe` and `WindowsProbe` reference the
project; the other two build with `OpenAvalon.Sdk` from the local feed (`src/OpenAvalon.Packages`). `WPFPROBE_HOLD=<seconds>` and
`WINFORMSPROBE_HOLD=<seconds>` keep the window open after the checks. On the phones, `samples/WebView2Hello` checks itself.

`-p:ProbeDevFlow=true` adds the DevFlow agent to `WpfProbe` (then `WPFPROBE_DEVFLOW=<port>` starts it). DevFlow's packages
need a published OpenAvalon, so this works only with a published `OpenAvalon.Sdk` version in the project, not with `preview.0`.
