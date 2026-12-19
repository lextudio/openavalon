# LeXtudio.Web.WebView2.Core

An open-source counterpart of `Microsoft.Web.WebView2.Core` for every platform, not only Windows. It keeps
Microsoft's namespace and type names (`Microsoft.Web.WebView2.Core.CoreWebView2`, ...), so code written for WebView2
compiles against it, and it puts the platform's own web view behind them: no browser engine is shipped.

| Platform | Engine | State |
|---|---|---|
| Windows | WebView2 runtime (Edge) | planned |
| macOS | WKWebView | works: navigation, scripts, web messages, settings (see `docs/coverage.md`) |
| iOS | WKWebView | same code as macOS, not run yet |
| Android | android.webkit.WebView | planned |
| Linux | WPE WebKit or WebKitGTK | planned |

The library has no dependency on a UI framework. A host (LibreWPF, LibreWinForms, or any other) gives it the native
view to put the web view in and gets a `CoreWebView2Controller` back.

## State

The API surface for navigation, scripts and web messages, the backend contract (`IWebViewBackend`), and the WKWebView
backend. On a platform without a backend `CoreWebView2Environment.CreateAsync` throws `PlatformNotSupportedException`
unless a host registers one (`WebViewBackends.Register`).

```csharp
CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync();
CoreWebView2Controller controller = await environment.CreateCoreWebView2ControllerAsync(parentView); // an NSView or NSWindow
controller.Bounds = new Rectangle(0, 0, 800, 600);   // in the parent's coordinates, from its top left
controller.CoreWebView2.WebMessageReceived += (s, e) => Handle(e.WebMessageAsJson);
controller.CoreWebView2.Navigate("https://example.com/");
```

Tests: `dotnet test tests/LeXtudio.Web.WebView2.Core.Tests` (a fake engine), and on macOS
`dotnet run --project samples/MacProbe`, which drives WKWebView in a window that is never shown against a web server
on the same machine and prints one line per check.

## Differences from Microsoft's assembly

- Members an engine cannot offer throw `NotSupportedException` and are listed in `docs/coverage.md` as they are added.
- `ExecuteScriptAsync` returns the result as JSON on every engine, as WebView2 does.

## Licence

MIT. The API follows the public documentation of the WebView2 SDK, which Microsoft publishes under a BSD-3-Clause
licence; the WebView2 runtime itself is Microsoft's and is not part of this project.
