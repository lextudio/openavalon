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

The library has no dependency on a UI framework. A host (OpenAvalon's WPF or Windows Forms, or any other) gives it the native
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

## The WPF control

`src/LeXtudio.Web.WebView2.Wpf` is the counterpart of `Microsoft.Web.WebView2.Wpf.dll` for OpenAvalon's WPF: the `WebView2`
control (`Source`, `CoreWebView2`, `EnsureCoreWebView2Async`, the navigation events, `ExecuteScriptAsync`, zoom and
history), and `WebBrowserOnCore.Register()`, which puts WPF's own `WebBrowser` control on the same engine. It builds
with `OpenAvalon.Sdk` (the version `global.json` pins) against the OpenAvalon packages on lextudio's GitHub Packages
(see `NuGet.config` for the credential); OpenAvalon's windows tell an element the native view they draw into and what
its containers leave to be seen of it (`IPortableNativeViewHost.TryGetNativeChildPlacement`). Both controls behave as the
child window they would be on Windows: their containers clip the web view (a scrolled `ScrollViewer`, `ClipToBounds`,
the layout clip of a panel), and it is hidden when they hide all of it. `samples/WpfProbe` checks both controls in a
real window, including a `ScrollViewer` scrolled so that the control lies partly and then wholly outside its viewport,
through AppKit hit tests.

To look inside the probe while it runs, start it with `WPFPROBE_DEVFLOW=<port>` (the DevFlow agent: the visual tree at
`/api/v1/ui/tree`, and the actions `probe.state`, `probe.navigate` and `probe.script`) and `WPFPROBE_HOLD=<seconds>`,
which keeps the window open after the checks.

## The Windows Forms control

`src/LeXtudio.Web.WebView2.WinForms` is the counterpart of `Microsoft.Web.WebView2.WinForms.dll` for OpenAvalon's
Windows Forms: the `WebView2` control with the same members as the WPF one. `WebBrowserOnCore.Register()` puts Windows Forms' own
`WebBrowser` control on the same engine, with `HtmlDocument`, `HtmlElement` and `window.external`; what that control
can and cannot do is listed in LibreWinForms' `docs/web-browser.md` (OpenAvalon's Windows Forms hosts no ActiveX control,
on any system). Both controls behave as the child window they would be on Windows: their containers clip the web view, the
Tab order of the form runs through the page, and a click into the page gives the control the focus.

It builds with `OpenAvalon.Sdk` like the WPF assembly and uses OpenAvalon's native views and browsers
(`LibreWinForms.Platform.LibreNativeViews` and `LibreWebBrowsers`). `samples/WinFormsProbe` checks both controls in a
real form (`WINFORMSPROBE_HOLD` as above; DevFlow has no Windows Forms agent for OpenAvalon yet, so
`WINFORMSPROBE_DEVFLOW` starts none and the probe's actions wait for one),
including Tab, Shift+Tab and clicks sent through the event queue of the system and what a click inside and outside a
clipping container reaches. These checks make the probe the active application for a moment.

The probes and the controls target `net10.0`; run them on a .NET 10 runtime.

## Differences from Microsoft's assembly

- Members an engine cannot offer throw `NotSupportedException` and are listed in `docs/coverage.md` as they are added.
- `ExecuteScriptAsync` returns the result as JSON on every engine, as WebView2 does.

## Licence

MIT. The API follows the public documentation of the WebView2 SDK, which Microsoft publishes under a BSD-3-Clause
licence; the WebView2 runtime itself is Microsoft's and is not part of this project.
