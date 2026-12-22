# WebView2 API: what is there and what is not

A record of 2026-12-21 against Microsoft's package `Microsoft.Web.WebView2` 1.0.3405.78 (stable API, public members; its COM interfaces
are left out). [webview2.md](webview2.md) describes how the parts behave. Both lists come from the metadata of the assemblies:

```bash
dotnet run tests/WebView2/CompareApi.cs -- ~/.nuget/packages/microsoft.web.webview2/1.0.3405.78/lib_manual/netcoreapp3.0
```

| Assembly | Types there | Members there |
|---|---|---|
| Core | 37 of 127 | 319 of 1083 |
| Wpf | 1 of 4 | 25 of 159 |
| WinForms | 1 of 2 | 21 of 44 |

A property counts once for reading and once for setting, and an enumeration by its values, so the numbers say how much is missing, not
how much an application would miss. **Code that uses a missing member does not compile.** Nothing in the second list exists as an empty shell.

## There

"yes" means that the backend does it, not that each value or corner of it has been tried. Windows is the WebView2 runtime,
x64. iOS and Android were tried on a simulator and an emulator only. Linux and the browser have no backend.

### CoreWebView2

| Member | Windows | macOS | iOS | Android |
|---|---|---|---|---|
| `Navigate`, `NavigateToString`, `Reload`, `Stop`, `GoBack`, `GoForward`, `CanGoBack`, `CanGoForward`, `Source`, `DocumentTitle` | yes | yes | yes | yes |
| `NavigateWithWebResourceRequest` | yes | yes | yes | GET with headers; POST as a form without headers |
| `NavigationStarting`, `ContentLoading`, `SourceChanged`, `HistoryChanged`, `DocumentTitleChanged` | yes | yes | yes | yes |
| `NavigationCompleted` | yes | yes | yes | the HTTP status only of a request that failed; else 200 |
| `ExecuteScriptAsync` | yes | yes | yes | yes, not with `IsScriptEnabled` off |
| `AddScriptToExecuteOnDocumentCreatedAsync`, `RemoveScriptToExecuteOnDocumentCreated` | yes | top document only | top document only | yes |
| `PostWebMessageAsJson`, `PostWebMessageAsString`, `WebMessageReceived` | yes | top document only | top document only | top document only |
| `AddHostObjectToScript`, `RemoveHostObjectFromScript` | yes | top document only | top document only | top document only |
| `ScriptDialogOpening` (without a deferral) | yes | yes | yes | yes |
| `CookieManager` | yes | yes | yes | needs an address, except to set one and to delete all |
| `AddWebResourceRequestedFilter`, `RemoveWebResourceRequestedFilter`, `WebResourceRequested` | yes | **throws** | **throws** | answers; does not change a request |
| `NewWindowRequested` with `NewWindow`, `WindowCloseRequested` | yes | yes | yes | yes |
| `PermissionRequested` | yes | camera, microphone; place from 27 on | the same, and motion sensors | camera, microphone, place, MIDI |
| `DownloadStarting`, `CoreWebView2DownloadOperation` | yes | `Pause` and `Resume` **throw** | as on macOS | as on macOS; no `blob:`, `data:` or answer to a POST |
| `ProcessFailed` | yes | `RenderProcessExited` only | `RenderProcessExited` only | `RenderProcessExited` only |

### Settings, controller and environment

| Member | Windows | macOS | iOS | Android |
|---|---|---|---|---|
| `IsScriptEnabled`, `IsWebMessageEnabled`, `AreDefaultScriptDialogsEnabled`, `AreHostObjectsAllowed`, `UserAgent` | yes | yes | yes; the system shows no script dialogs of its own | yes |
| `IsZoomControlEnabled` | yes | yes | no effect | yes |
| `AreDevToolsEnabled` | yes | yes | yes | no effect |
| `AreDefaultContextMenusEnabled` | yes | no effect | no effect | no effect |
| `Bounds`, `IsVisible`, `ParentWindow`, `ZoomFactor`, `Close` | yes | yes | yes | yes |
| `ZoomFactorChanged` by the user | yes | never | never | never |
| `MoveFocus` | yes | yes | without the direction | yes |
| `GotFocus`, `LostFocus` | yes | yes | never | yes |
| `MoveFocusRequested` | yes | yes | never | never |
| `CoreWebView2Environment.CreateAsync`: browser folder, `UserDataFolder`, `AdditionalBrowserArguments`, `Language` | yes | no effect | no effect | no effect |
| `BrowserVersionString`, `CreateWebResourceRequest`, `CreateWebResourceResponse` | yes | yes | yes | yes |

### Controls

`WebView2` for WPF and for Windows Forms: `Source`, `CoreWebView2`, `EnsureCoreWebView2Async(environment)`,
`CoreWebView2InitializationCompleted`, `NavigateToString`, `Reload`, `Stop`, `GoBack`, `GoForward`, `CanGoBack`, `CanGoForward`,
`ExecuteScriptAsync`, `ZoomFactor`, and the events of navigation, source, content, messages and zoom. The WPF control has the
dependency properties `SourceProperty`, `CanGoBackProperty`, `CanGoForwardProperty` and `ZoomFactorProperty`. Windows Forms is for the desktop only.

## Not there

On no platform, Windows included. The table groups them; the tool above names each one. The last column is what we would build on where the system has something for it. It is from what is
known of these systems, not from a trial. On Windows the runtime has all of it.

| Missing | Members | macOS, iOS, Android |
|---|---|---|
| Local content under a host name | `SetVirtualHostNameToFolderMapping`, `ClearVirtualHostNameToFolderMapping` | Android: the request interception we have. WKWebView: only under a scheme of its own |
| Own schemes | `CoreWebView2CustomSchemeRegistration`, `CustomSchemeRegistrations` | `WKURLSchemeHandler`; Android's request interception |
| Creation properties of the controls | `CoreWebView2CreationProperties`, `CreationProperties`, `EnsureCoreWebView2Async(environment, options)` | ours to write; most values mean something on Windows only |
| Controller options, profiles | `CoreWebView2ControllerOptions`, `Profile`, `CoreWebView2Profile` (private mode, clearing data, download folder, color scheme, extensions, stored permissions) | WKWebView: `WKWebsiteDataStore` for private mode and clearing; Android: in part |
| Background color | `DefaultBackgroundColor` on the controller and the controls | possible on all |
| Loading events | `DOMContentLoaded`, `WebResourceResponseReceived`, `NavigationKind`, `RequestHeaders` of `NavigationStarting` | `DOMContentLoaded` by a script; responses in part |
| Script results with errors | `ExecuteScriptWithResultAsync` | possible on all |
| Frames | `FrameCreated`, `CoreWebView2Frame`, `FrameNavigationStarting`, `FrameNavigationCompleted`, `CoreWebView2FrameInfo` | WKWebView: in part; Android: hardly |
| Pictures, PDF, printing | `CapturePreviewAsync`, `PrintAsync`, `PrintToPdfAsync`, `PrintToPdfStreamAsync`, `ShowPrintUI`, `CoreWebView2PrintSettings` | WKWebView has snapshots, PDF and printing; Android has a print adapter |
| Find in the page | `Find`, `CoreWebView2FindOptions` | both have a search |
| Signing in and certificates | `BasicAuthenticationRequested`, `ClientCertificateRequested`, `ServerCertificateErrorDetected` | both ask their host |
| Context menu | `ContextMenuRequested`, `CreateContextMenuItem` and their types | macOS: in part |
| Icon of the page | `FaviconUri`, `FaviconChanged`, `GetFaviconAsync` | Android has it; WKWebView by a script |
| Sound, full screen, status bar | `IsMuted`, `IsDocumentPlayingAudio`, `ContainsFullScreenElement`, `StatusBarText` and their events | in part |
| Developer tools | `CallDevToolsProtocolMethodAsync`, `GetDevToolsProtocolEventReceiver`, `OpenDevToolsWindow`, `OpenTaskManagerWindow` | the protocol belongs to Chromium: no |
| Keys | `AcceleratorKeyPressed`, `AreBrowserAcceleratorKeysEnabled` | ours to write |
| Scale | `RasterizationScale`, `BoundsMode`, `ShouldDetectMonitorScaleChanges`, `SetBoundsAndZoomFactor`, `NotifyParentWindowPositionChanged` | the system does it |
| Drawing in the visual tree | `CoreWebView2CompositionController`, `CoreWebView2PointerInfo`, WPF's `WebView2CompositionControl` | no counterpart known |
| Processes and memory | `BrowserProcessId`, `GetProcessInfos`, `BrowserProcessExited`, `TrySuspendAsync`, `Resume`, `MemoryUsageTargetLevel`; `Reason`, `ExitCode` and more of `ProcessFailed` | mostly no |
| Shared memory, files in messages | `CreateSharedBuffer`, `PostSharedBufferToScript`, `AdditionalObjects`, file system handles | no counterpart known |
| Saving, the engine's own windows | `ShowSaveAsUIAsync`, `SaveAsUIShowing`, `SaveFileSecurityCheckStarting`, the default download dialog | no |
| Notifications, screen capture, other applications | `NotificationReceived`, `ScreenCaptureStarting`, `LaunchingExternalUriScheme` | in part |
| Other settings | autofill, passwords, pinch zoom, swipe navigation, status bar, built-in error page, PDF toolbar, reputation check, non-client regions | swipe navigation on macOS and iOS; the rest mostly no |
| Other options of the environment | release channel, tracking prevention, single sign-on, extensions, scroll bar style, crash reporting, `TargetCompatibleBrowserVersion` | no: they belong to Edge |
| Design time and other members of the controls | `BeginInit`, `EndInit`, `DesignModeForegroundColor`, `AllowExternalDrop`, the interface `IWebView2` | ours to write |
| Small ones | the deferral of `ScriptDialogOpening`; `Name` and `OriginalSourceFrameInfo` of `NewWindowRequested`; `GetHeaders`, `GetIterator` of headers; filters with a source kind; `CompareBrowserVersions`; `WebView2RuntimeNotFoundException` (ours is `PlatformNotSupportedException`); `CreateFromComICoreWebView2`, `GetComICoreWebView2`; `FailureReportFolderPath`, `NewBrowserVersionAvailable`, `SetLoaderDllFolderPath`, `FrameId`, `HostObjectHelper` | ours to write, except the COM ones and those of the runtime |

The tool also names `Effect`, `Opacity`, `ContextMenu`, `Font`, `Text` and the like as missing from the controls. Microsoft's controls
hide these members of their base class; ours have them from it.

## What cannot be done

- **macOS and iOS:** WKWebView shows its host no http or https request, so `WebResourceRequested` stays closed there.
- **Android:** a request can be answered but not changed, all cookies cannot be listed, and a file that the page made itself does not
  reach the application through the download listener in a usable form.
- **macOS, iOS and Android:** the DevTools protocol and what belongs to Edge.
