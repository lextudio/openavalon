# What each backend covers

## WKWebView (macOS; iOS not run yet)

Works, and checked by `samples/MacProbe`:

- `Navigate`, `NavigateToString`, `Reload`, `Stop`, `GoBack`, `GoForward`, `Source`, `DocumentTitle`, `CanGoBack`,
  `CanGoForward`.
- `NavigationStarting` (cancellable; a server redirect raises it again with the same id and `IsRedirected`),
  `SourceChanged`, `ContentLoading`, `HistoryChanged`, `DocumentTitleChanged`, `NavigationCompleted` with the HTTP
  status and a `CoreWebView2WebErrorStatus` mapped from the system's error.
- `ExecuteScriptAsync`: the result as JSON; `null` for no value, a value JSON cannot hold, and a script that throws.
- `AddScriptToExecuteOnDocumentCreatedAsync`, `RemoveScriptToExecuteOnDocumentCreated`.
- `window.chrome.webview.postMessage` and its `message` event, `WebMessageReceived`, `PostWebMessageAsJson`,
  `PostWebMessageAsString`.
- Settings: `IsScriptEnabled` (the page's scripts; the host's still run), `IsWebMessageEnabled`, `UserAgent`,
  `AreDevToolsEnabled` (macOS 13.3 or later), `IsZoomControlEnabled`, `AreDefaultScriptDialogsEnabled`.
- Controller: `Bounds`, `IsVisible`, `ZoomFactor`, `MoveFocus`, `Close`.

Differences from WebView2:

- A move inside one document (a fragment, the History API, a step in the history that stays in the document) raises
  `SourceChanged` and `HistoryChanged`; `NavigationStarting` and `NavigationCompleted` come only when WebKit asks its
  host about the move.
- A document shown from the page cache (`GoBack`) completes with HTTP status 0.
- `alert`, `confirm` and `prompt` show a plain system dialog on macOS (WKWebView leaves them to its host); on iOS they
  return at once, as with `AreDefaultScriptDialogsEnabled` off.
- `IsScriptEnabled` applies from the next navigation.
- Messages and document scripts reach the top document only, not frames.

Not there yet: `GotFocus` / `LostFocus`, `AreDefaultContextMenusEnabled`, new windows (a link that opens one does
nothing), downloads, request interception, cookies, host objects, permissions.
