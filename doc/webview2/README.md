# LeXtudio.Web.WebView2.Core

An open-source counterpart of `Microsoft.Web.WebView2.Core` for every platform, not only Windows. It keeps
Microsoft's namespace and type names (`Microsoft.Web.WebView2.Core.CoreWebView2`, ...), so code written for WebView2
compiles against it, and it puts the platform's own web view behind them: no browser engine is shipped.

| Platform | Engine | State |
|---|---|---|
| Windows | WebView2 runtime (Edge) | planned |
| macOS, iOS | WKWebView | planned (to be moved here from LibreWPF) |
| Android | android.webkit.WebView | planned |
| Linux | WPE WebKit or WebKitGTK | planned |

The library has no dependency on a UI framework. A host (LibreWPF, LibreWinForms, or any other) gives it the native
view to put the web view in and gets a `CoreWebView2Controller` back.

## State

The API surface for navigation, scripts and web messages, and the backend contract (`IWebViewBackend`). No platform
backend yet: `CoreWebView2Environment.CreateAsync` throws `PlatformNotSupportedException` unless a backend factory is
registered, which is what the tests do.

## Differences from Microsoft's assembly

- Members an engine cannot offer throw `NotSupportedException` and are listed in `docs/coverage.md` as they are added.
- `ExecuteScriptAsync` returns the result as JSON on every engine, as WebView2 does.

## Licence

MIT. The API follows the public documentation of the WebView2 SDK, which Microsoft publishes under a BSD-3-Clause
licence; the WebView2 runtime itself is Microsoft's and is not part of this project.
