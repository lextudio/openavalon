# What each backend covers

## WKWebView (macOS; iOS not run yet)

Works, and checked by `samples/MacProbe`:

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
- Controller: `Bounds`, `IsVisible`, `ZoomFactor`, `MoveFocus`, `ParentWindow` (settable), `Close`.
- Beyond Microsoft's API (`LeXtudio.Web.WebView2.Core.CoreWebView2Extensions`): `ExecuteScript`, which returns when
  the script has run, and `GetParentSize`.

Differences from WebView2:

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

Not there yet: `GotFocus` / `LostFocus`, `AreDefaultContextMenusEnabled`, `window.open`, downloads, request interception, cookies, host objects, permissions.
