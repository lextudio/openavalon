# WebView2 in OpenAvalon

An open-source counterpart of the WebView2 API over the web view of the system; no browser engine is shipped. The
namespaces are Microsoft's (`Microsoft.Web.WebView2.Core`, `.Wpf`, `.WinForms`), so code written for WebView2 compiles
unchanged. A project with `OpenAvalon.Sdk` needs no other package:

```xml
<wv2:WebView2 xmlns:wv2="clr-namespace:Microsoft.Web.WebView2.Wpf;assembly=OpenAvalon.Web.WebView2.Wpf" Source="https://example.com/" />
```

| Assembly | Package | What |
|---|---|---|
| `OpenAvalon.Web.WebView2.Core` | `OpenAvalon.Runtime` | `CoreWebView2` and its environment, controller and settings; no UI framework |
| `OpenAvalon.Web.WebView2.Wpf` | `OpenAvalon.Wpf` | the WPF control; `WebBrowserOnCore` puts WPF's `WebBrowser` on the same engine |
| `OpenAvalon.Web.WebView2.WinForms` | `OpenAvalon.WinForms` | the Windows Forms control; `WebBrowserOnCore` for its `WebBrowser` |

| Platform | Engine | State |
|---|---|---|
| macOS | WKWebView | works |
| iOS | WKWebView | works on the simulator; no device yet |
| Android | the system's WebView | works on the emulator; no device yet |
| Windows | the WebView2 runtime | not written: use Microsoft's packages in the Windows build |
| Linux | WebKitGTK or WPE WebKit | not written |
| Browser | | no |

On Windows reference `Microsoft.Web.WebView2`. A desktop project with that package compiles against Microsoft's assemblies,
and the SDK leaves OpenAvalon's out of the references, because both declare the same types; so one build of a project
uses one of the two on every system. Whether Microsoft's controls work inside OpenAvalon's windows has not been checked.

Without a backend `CoreWebView2Environment.CreateAsync` throws `PlatformNotSupportedException`, unless the application
registers its own (`WebViewBackends.Register`, `IWebViewBackend`). The web view lies above everything the framework draws
in the window, so a popup cannot cover it. Its containers clip it, as they clip a child window on Windows.

## WKWebView (macOS and iOS)

Works on macOS, checked by `tests/WebView2/MacProbe`. `samples/WebView2Hello` checks the WPF control on macOS and on the iOS
simulator (navigation, scripts, messages, dialogs, history, errors, clipping, hiding).

- `Navigate`, `NavigateWithWebResourceRequest` (method, headers, body), `NavigateToString`, `Reload`, `Stop`, `GoBack`, `GoForward`, `Source`, `DocumentTitle`, `CanGoBack`,
  `CanGoForward`.
- `NavigationStarting` (cancellable; a server redirect raises it again with the same id and `IsRedirected`),
  `SourceChanged`, `ContentLoading`, `HistoryChanged`, `DocumentTitleChanged`, `NavigationCompleted` with the HTTP
  status and a `CoreWebView2WebErrorStatus` mapped from the system's error.
- `ExecuteScriptAsync`: the result as JSON; `null` for no value, a value JSON cannot hold, and a script that throws.
- `AddScriptToExecuteOnDocumentCreatedAsync`, `RemoveScriptToExecuteOnDocumentCreated`.
- `window.chrome.webview.postMessage` and its `message` event, `WebMessageReceived`, `PostWebMessageAsJson`,
  `PostWebMessageAsString`.
- `ScriptDialogOpening` while `AreDefaultScriptDialogsEnabled` is off (no deferral: the handlers answer before they
  return), `NewWindowRequested` for a link with a target (`Handled`; there is no `NewWindow` to set).
- Settings: `IsScriptEnabled` (the page's scripts; the host's still run), `IsWebMessageEnabled`, `UserAgent`,
  `AreDevToolsEnabled` (macOS 13.3 or later), `IsZoomControlEnabled`, `AreDefaultScriptDialogsEnabled`.
- Controller: `Bounds`, `IsVisible`, `ZoomFactor`, `ParentWindow` (settable), `Close`.
- Focus on macOS: `MoveFocus` (`Next` and `Previous` give the focus to the first and the last element of the page, as
  Tab and Shift+Tab do), `GotFocus` and `LostFocus` (the window's first responder is observed), and
  `MoveFocusRequested` when the user tabs out of the page (two views beside the web view in the key view loop take the
  focus there; without a handler that sets `Handled` the focus goes round the page). While the web view has the focus,
  the parent view also hears every key release and change of the modifiers, so that a host that tracks the keys does
  not keep one down that went down in its view and came up in the page. Checked by `tests/WebView2/WinFormsProbe`.
- Beyond Microsoft's API (`OpenAvalon.Web.WebView2.Core.CoreWebView2Extensions`): `ExecuteScript`, which returns when
  the script has run, `GetParentSize`, and for hosts whose controls have no native views `SetClip` (the web view is
  drawn and takes input only inside a part of its parent, as a child window is clipped by its containers on Windows)
  and `ReleaseFocus` (the keyboard goes back to the parent view).

Differences from WebView2:

- `ExecuteScriptAsync` does not keep the order of an object's members: WebKit hands over an unordered dictionary.
- A move inside one document (a fragment, the History API, a step in the history that stays in the document) raises
  `SourceChanged` and `HistoryChanged`; `NavigationStarting` and `NavigationCompleted` come only when WebKit asks its
  host about the move.
- A document shown from the page cache (`GoBack`) completes with HTTP status 0.
- `alert`, `confirm` and `prompt` show a plain system dialog on macOS (WKWebView leaves them to its host); on iOS they
  return at once, as with `AreDefaultScriptDialogsEnabled` off.
- `IsScriptEnabled` applies from the next navigation.
- Messages and document scripts reach the top document only, not frames.
- A new window that no handler takes opens in the system's browser when the user clicked an http or https link;
  WebView2 opens a window of its own.

Not there yet: focus events on iOS, `AreDefaultContextMenusEnabled`, `window.open`, downloads, request interception, cookies, host objects, permissions.

## Android WebView

The backend is source that the SDK compiles into an Android head (`OpenAvalon.WebView2.Android.cs`), because the Core
assembly is not built against the Android SDK. It shares the calls between page and application with the `WebBrowser`
control. `samples/WebView2Hello` checks it (Android WebView 133, API 36): navigation with its events and redirections,
history, scripts, scripts before those of the page, messages both ways, script dialogs, POST, user agent, errors and
HTTP status, moves inside the document, hiding and clipping.

Differences from WebView2:

- `NavigateWithWebResourceRequest` takes GET with headers, and POST only as a form without headers of its own; others
  throw `NotSupportedException`, because Android's WebView cannot send them.
- With `IsScriptEnabled` off, the host's scripts do not run either.
- `ExecuteScript` (the call that waits) runs the script with `eval`, which a page can forbid in its content security
  policy; it then returns `null`. `ExecuteScriptAsync` has no such limit.
- Android reports the HTTP status only of a request that failed, so a page that loaded has 200.
- `ZoomFactor` sets the CSS zoom of the document.
- `UserDataFolder`, the environment's options, `AreDevToolsEnabled` and `AreDefaultContextMenusEnabled` have no effect. The
  pages of an application built for debugging can be inspected, as Android decides.
- `NewWindowRequested` is raised for a link with a target. Without a handler a link the user tapped opens in the system's
  browser.
- `MoveFocusRequested` is not raised.
- Scripts added with `AddScriptToExecuteOnDocumentCreatedAsync` run in frames too, as in WebView2, but messages reach only
  the top document. A WebView older than its document-start feature runs them when the page starts, which can be late.
- Plain `http` addresses need `UsesCleartextTraffic` in the application's manifest, and the network needs the
  `INTERNET` permission.
- When the system ends the process of the page, the web view is closed.

Not there yet: downloads, request interception, cookies, host objects, permissions.
