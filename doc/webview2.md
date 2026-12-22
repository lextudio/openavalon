# WebView2 in OpenAvalon

An open-source counterpart of the WebView2 API over the web view of the system; no browser engine is shipped. The
namespaces are Microsoft's (`Microsoft.Web.WebView2.Core`, `.Wpf`, `.WinForms`), so code written for WebView2 compiles
unchanged as long as it uses the part of the API that is there: [webview2-api.md](webview2-api.md) lists what is and what is not.
A project with `OpenAvalon.Sdk` needs no other package:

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
| Windows | the WebView2 runtime | works (x64); arm64 and a scaled display not run yet |
| Linux | WebKitGTK or WPE WebKit | not written |
| Browser | | no |

Microsoft's `Microsoft.Web.WebView2` package cannot be used with `OpenAvalon.Sdk`: it declares the same types and works on Windows
only. The build fails with `OPENAVALON0001` when a project references it, itself or through another package or project;
`dotnet nuget why <project> Microsoft.Web.WebView2` shows which one brings it.

| Feature | Windows | macOS, iOS | Android |
|---|---|---|---|
| Navigation, scripts, messages, dialogs, settings, zoom, clipping | yes | yes | yes |
| Cookies (`CookieManager`) | yes | yes | those of an address, not all at once |
| Requests (`WebResourceRequested` with `AddWebResourceRequestedFilter`) | yes | no: `PlatformNotSupportedException` | answered, not changed |
| Objects of the host (`AddHostObjectToScript`) | yes | yes | yes |
| `NewWindowRequested` with `NewWindow`, `WindowCloseRequested` | yes | yes | yes |
| `PermissionRequested` | yes | camera, microphone; motion sensors (iOS); the place from version 27 on | camera, microphone, place, MIDI |
| `DownloadStarting` | yes | yes, without pause | yes, without pause |
| `ProcessFailed` | yes | `RenderProcessExited` | `RenderProcessExited` |
| `ZoomFactorChanged` when the user zooms | yes | never: the user's zoom does not change `ZoomFactor` | never, as on macOS |

## Objects of the host

`AddHostObjectToScript("name", value)` gives the pages `chrome.webview.hostObjects.name` (promises) and
`chrome.webview.hostObjects.sync.name`. A page reaches only types with `[ComVisible(true)]` or `[HostObject]`
(`OpenAvalon.Web.WebView2.Core`), also for what the members return, and none of the members of `object`. NativeAOT removes
`[ComVisible]` from an application, so there a type needs `[HostObject]`, and a member to be hidden `[HostObject(false)]`; the
members must also be kept from trimming. Numbers, texts, dates, booleans, arrays and visible objects cross. An object or a function of
the page as an argument, indexers, generic methods and methods that return a `Task` do not.

Windows has them in its engine. On the other systems a script of OpenAvalon stands for them (`WebViewHostObjects`), with the same
rules. There, `hostObjects.options` has no effect, the top document has them and frames do not, and an object that the page got from a
member lives until the page lets go of it or ends. While `hostObjects.sync` waits, the host cannot call the page
(`InvalidOperationException`), as in a script dialog.

Without a backend `CoreWebView2Environment.CreateAsync` throws `PlatformNotSupportedException`, unless the application
registers its own (`WebViewBackends.Register`, `IWebViewBackend`). The web view lies above everything the framework draws
in the window, so a popup cannot cover it. Its containers clip it, as they clip a child window on Windows.

## WKWebView (macOS and iOS)

Works on macOS, checked by `tests/WebView2/MacProbe`. `samples/WebView2Hello` checks the WPF control on macOS and on the iOS
simulator (navigation, scripts, messages, dialogs, history, errors, clipping, hiding, cookies, objects of the host, permissions,
downloads, new windows).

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
  return), `NewWindowRequested` for a link with a target and `window.open`.
- What the table above says about cookies, objects of the host, permissions, downloads and new windows, with deferrals.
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
  WebView2 opens a window of its own. `window.open` counts as not of the user, because the system does not tell.
- `NewWindow`: a script gets the result of `window.open` at once, not after the deferral. When a handler that took a deferral
  sets no window, the script sees it closed.
- WKWebView has no way to see or change http requests, so the filters throw `PlatformNotSupportedException`.
- Cookies belong to the application, not to a `UserDataFolder`.
- `PermissionRequested`: `IsUserInitiated` is always false and `SavesInProfile` has no effect. Left alone, the system asks the user.
  The application needs the usage descriptions of the system (`NSCameraUsageDescription`, ...). A page that is not seen gets no
  answer until it is.
- Downloads need macOS 11.3 or iOS 14.5. Without a handler the file goes to `~/Downloads`, on iOS to the documents of the
  application. `Pause` and `Resume` throw `NotSupportedException`; there is no list of downloads to hide with `Handled`.

Not there yet: focus events on iOS and `AreDefaultContextMenusEnabled`.

## WebView2 runtime (Windows)

The backend calls the COM interfaces of the WebView2 runtime itself: no assembly of Microsoft's package and no
`WebView2Loader.dll` is shipped, and it works with NativeAOT. Windows 11 has the runtime; without it
`CoreWebView2Environment.CreateAsync` throws `PlatformNotSupportedException`. `samples/WebView2Hello` checks the WPF control
(30 checks on 2026-12-21, before those of the later features were added), `tests/WebView2/WindowsProbe` the Core API without a UI framework (41 checks), also as a NativeAOT executable. All that is
listed for WKWebView is there.

- `browserExecutableFolder` takes a fixed version of the runtime. The variables `WEBVIEW2_BROWSER_EXECUTABLE_FOLDER` and
  `WEBVIEW2_USER_DATA_FOLDER` win over the arguments, as with Microsoft's loader.
- The default user data folder is `%LOCALAPPDATA%\OpenAvalon\WebView2\<application>-<hash of its folder>`. Microsoft's is
  beside the executable, which cannot be written under Program Files.
- Windows Forms needs a LibreWinForms that gives out the window (`ILibreNativeViewWindow.NativeViewHost`) on Windows and keeps
  the form active while the page has the keyboard. With an older one the control waits for ever.
- WPF's `WebBrowser` stays the ActiveX control on Windows.

Differences from Microsoft's assemblies:

- Events that need no answer (`SourceChanged`, `ContentLoading`, `NavigationCompleted`, `WebMessageReceived`, ...) are raised
  from the message loop, in their order, after the call of the engine has returned. So a handler may wait for a script
  (`ExecuteScript`), which the engine does not answer while one of its events is being handled. In `NavigationStarting`,
  `ScriptDialogOpening` and `NewWindowRequested` it cannot, and throws `InvalidOperationException`.
- Handlers of `PermissionRequested`, `DownloadStarting` and `WebResourceRequested` are called within the call of the engine too.
- The body of a request and of a response is held in memory.
- When the main process of the engine ends (`ProcessFailed` with `BrowserProcessExited`), placing, hiding and focusing the web view do
  nothing, so that the layout of the host goes on; other calls throw. Close the web view and make another.
- `ScriptDialogOpening` has no deferral.

Differences of the engine from the other systems:

- `AreDefaultScriptDialogsEnabled` and other settings apply from the next navigation.
- Cookies are deleted a moment after the call.
- `ExecuteScriptAsync` gives the value for a script that throws something other than an `Error` (`throw 1` gives `1`).
- A refused connection has the status `Unknown`, not `CannotConnect`.
- `NavigateToString` takes at most 2 MB.
- A new window that no handler takes opens in a window of the engine.

## Android WebView

The backend is source that the SDK compiles into an Android head (`OpenAvalon.WebView2.Android*.cs`), because the Core
assembly is not built against the Android SDK. It shares the calls between page and application with the `WebBrowser`
control. `samples/WebView2Hello` checks it (Android WebView 133, API 36): navigation with its events and redirections,
history, scripts, scripts before those of the page, messages both ways, script dialogs, POST, user agent, errors and
HTTP status, moves inside the document, hiding and clipping, cookies, objects of the host, requests, permissions, downloads,
new windows and the end of the process of the page.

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
- `NewWindowRequested` is raised for a link with a target and for `window.open`. Without a handler what the user tapped opens in the
  system's browser. With `NewWindow`, a page of `window.open` and its opener know each other; one of a link and its opener do not.
- Cookies belong to the application. `GetCookiesAsync` and `DeleteCookies` need an address
  (`NotSupportedException` without one). A WebView older than its cookie-info feature tells only names and values.
- `WebResourceRequested`: a handler can answer in place of the server, but a change of the request is not sent (a warning goes to
  the log). The body of the request is not there. Filters are for `All`, `Document`, `Image` and `Stylesheet`; others throw
  `NotSupportedException`, and `ResourceContext` is `Other` for the rest.
- `PermissionRequested`: left alone, the page gets nothing. The application needs the permission of the system too (`CAMERA`,
  `RECORD_AUDIO`, `ACCESS_FINE_LOCATION`), which the web view does not ask for. `IsUserInitiated` is always false.
- Downloads: the application fetches the file again with the cookies of the page, so one that answers a form that was posted, and one
  that a page has made itself (`blob:`, `data:`), do not work. Without a handler the file goes to the download folder of the application.
  `Pause` and `Resume` throw `NotSupportedException`.
- `MoveFocusRequested` is not raised.
- Scripts added with `AddScriptToExecuteOnDocumentCreatedAsync` run in frames too, as in WebView2, but messages reach only
  the top document. A WebView older than its document-start feature runs them when the page starts, which can be late.
- Plain `http` addresses need `UsesCleartextTraffic` in the application's manifest, and the network needs the
  `INTERNET` permission.
- When the process of the page ends, another web view takes its place without the history; `Reload` shows the page again.
