// WebView2 on Android, compiled with the Android entry point (LibreWPF.Sdk.Entry.Android.cs), which registers it: the backend of
// OpenAvalon.Web.WebView2.Core over android.webkit.WebView. It is source in the app because the Core assembly is not built against
// the Android SDK. The calls between a page and the application, and the scripts that run before those of the page, are the code
// of the WebBrowser control (LibreWPF.Sdk.WebView.Android.cs).
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Android.Content;
using Android.Net.Http;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using Microsoft.Web.WebView2.Core;
using OpenAvalon.Web.WebView2.Core.Backends;
using AndroidWebView = Android.Webkit.WebView;
using DocumentStartScript = LibreWPF.Hosting.LibreWpfAndroidWebViewService.DocumentStartScript;
using ScriptBridge = LibreWPF.Hosting.LibreWpfAndroidWebViewService.ScriptBridge;

namespace LibreWPF.Hosting;

internal sealed class OpenAvalonAndroidWebViewBackendFactory : IWebViewBackendFactory
{
    // Not over a backend that the application has registered itself.
    internal static void EnsureRegistered()
    {
        if (WebViewBackends.Current == null) WebViewBackends.Register(new OpenAvalonAndroidWebViewBackendFactory());
    }

    public string BrowserVersionString => "Android WebView " + (AndroidWebView.CurrentWebViewPackage?.VersionName ?? "(unknown version)");

    public Task<IWebViewBackend> CreateAsync(WebViewBackendRequest request, IWebViewBackendClient client) =>
        Looper.MyLooper() == Looper.MainLooper
            ? Task.FromResult<IWebViewBackend>(new OpenAvalonAndroidWebViewBackend(request.ParentView, client))
            : throw new InvalidOperationException("A web view is created on the main thread.");
}

/// <summary>One WebView beside the view that the application draws into. All calls come on the main thread.</summary>
internal sealed partial class OpenAvalonAndroidWebViewBackend : IWebViewBackend
{
    private const string BlankPage = "about:blank";

    // window.chrome.webview of WebView2. Values cross as JSON text. The page's address goes first: a message says where it came from.
    // A new window is announced first: Android does not tell its address.
    private const string BridgeScript = $$"""
        ((send, ask) => {
            if (window.top !== window || window.chrome?.webview) return;
            const target = new EventTarget();
            const webview = {
                postMessage(message) { send(location.href + "\n" + JSON.stringify(message === undefined ? null : message)); },
                addEventListener: (type, listener, options) => target.addEventListener(type, listener, options),
                removeEventListener: (type, listener, options) => target.removeEventListener(type, listener, options),
                dispatchEvent: event => target.dispatchEvent(event),
            };
            Object.defineProperty(webview, "__deliver", {
                value: json => { target.dispatchEvent(new MessageEvent("message", { data: JSON.parse(json) })); },
            });
            const objects = {{WebViewHostObjects.Script}}(text => send("{{HostMark}}" + text), ask);
            webview.hostObjects = objects.hostObjects;
            Object.defineProperty(webview, "__answer", { value: objects.answer });
            const open = window.open;
            window.open = function (url, name, features) {
                try {
                    send("{{WindowMark}}" + new URL(url === undefined || url === "" ? "about:blank" : url, document.baseURI).href + "\n" + (features ?? ""));
                } catch { }
                return open.apply(this, arguments);
            };
            window.chrome = window.chrome || {};
            window.chrome.webview = webview;
        })
        """;

    private readonly IWebViewBackendClient _client;
    // The view outlives an activity that Android recreates, and its dialogs and lists need the activity that shows it.
    private readonly MutableContextWrapper _context = new(Android.App.Application.Context);
    private readonly Handler _handler = new(Looper.MainLooper!);
    private ScriptBridge _bridge = null!;
    private string? _lateBridgeScript; // where the system cannot run a script before those of the page
    private readonly Dictionary<string, (string Script, Java.Lang.Object? Handle)> _documentScripts = [];
    private readonly FrameLayout _clip; // shows a part of the web view, which keeps its whole size inside it
    private AndroidWebView? _view;
    private View? _parent;
    private Rectangle _bounds;
    private Rectangle? _seen;
    private bool _isVisible = true, _areDialogsEnabled = true;
    private double _zoomFactor = 1;
    private int _scriptId;
    private int _dialogs; // scripts of the page that wait for the host

    // One navigation: asked for by the host (requested), allowed by the client (pending), then started by the system (active) until
    // it finishes or fails.
    private ulong _lastId, _pendingId, _activeId;
    private int _request;
    private string _pendingUrl = BlankPage;
    private readonly List<string> _stopped = []; // stopped before Android started to show it: it may start all the same
    private bool _hasDocument;
    // Of the navigation that is going on. Android may tell them before it starts to show the page.
    private int _httpStatus;
    private CoreWebView2WebErrorStatus? _error;

    internal OpenAvalonAndroidWebViewBackend(nint parent, IWebViewBackendClient client)
    {
        _client = client;
        _clip = new FrameLayout(_context);
        _clip.AddView(CreateView());
        SetParent(parent);
    }

    private AndroidWebView CreateView()
    {
        _view = new AndroidWebView(_context);
        WebSettings settings = _view.Settings!;
        settings.JavaScriptEnabled = true;
        settings.DomStorageEnabled = true;
        settings.UseWideViewPort = settings.LoadWithOverviewMode = true; // pages made for a desktop are fitted
        settings.BuiltInZoomControls = true;
        settings.DisplayZoomControls = false;
        settings.SetSupportMultipleWindows(true); // for OnCreateWindow
        settings.JavaScriptCanOpenWindowsAutomatically = true; // the host decides (NewWindowRequested), as with WebView2
        _view.SetWebViewClient(new PageClient(this));
        _view.SetWebChromeClient(new WindowClient(this));
        _view.SetDownloadListener(new DownloadStarter(this));
        _view.FocusChange += (_, e) => Guard(() => _client.FocusChanged(e.HasFocus));
        _bridge = new ScriptBridge(_view, _handler, OnHostCall, OnMessage);
        string script = BridgeScript + "(" + _bridge.GetNotifyFunction() + ", " + _bridge.GetAskFunction() + ");";
        if (DocumentStartScript.Add(_view, script) == null) _lateBridgeScript = script;
        return _view;
    }

    private AndroidWebView View => _view ?? throw new ObjectDisposedException(nameof(IWebViewBackend));

    public string Source { get; private set; } = BlankPage;

    public string DocumentTitle => View.Title ?? string.Empty;

    public bool CanGoBack => View.CanGoBack();

    public bool CanGoForward => View.CanGoForward();

    // An exception must not go back into Android, which would end the application.
    private void Guard(Action action)
    {
        if (_view == null) return;
        try
        {
            action();
        }
        catch (Exception e)
        {
            LibreWpfAndroidWebViewService.Report(e);
        }
    }

    // ---- Navigation

    public void Navigate(string uri) => Navigate(uri, "GET", [], null);

    public void Navigate(string uri, string method, IReadOnlyList<KeyValuePair<string, string>> headers, byte[]? body)
    {
        bool isPost = method.Equals("POST", StringComparison.OrdinalIgnoreCase);
        if (!isPost && !method.Equals("GET", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException($"Android's WebView navigates with GET and POST only, not with {method}.");
        if (isPost && headers.Any(header => !header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) ||
            !header.Value.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)))
            throw new NotSupportedException("Android's WebView sends no headers of the application with a POST request; the content type is that of a form.");

        Start(uri, view =>
        {
            // Only for pages of the application; the WebView refuses links from other pages to files.
            if (uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) view.Settings!.AllowFileAccess = true;
            if (isPost)
            {
                view.PostUrl(uri, body ?? []);
                return;
            }
            var fields = new Dictionary<string, string>();
            foreach ((string name, string value) in headers) fields[name] = value;
            view.LoadUrl(uri, fields);
        });
    }

    public void NavigateToString(string html) =>
        Start(BlankPage, view => view.LoadDataWithBaseURL(BlankPage, html, "text/html", "utf-8", null));

    public void Reload() => Start(View.Url ?? _endedUrl ?? BlankPage, view =>
    {
        if (_endedUrl == null) view.Reload();
        else view.LoadUrl(_endedUrl); // the page of a process that has ended, in the web view that took its place
        _endedUrl = null;
    });

    public void GoBack() => GoInHistory(-1);

    public void GoForward() => GoInHistory(1);

    private void GoInHistory(int steps)
    {
        if (View.CanGoBackOrForward(steps) && View.CopyBackForwardList() is { } list &&
            list.GetItemAtIndex(list.CurrentIndex + steps)?.Url is { } url)
            Start(url, view => view.GoBackOrForward(steps));
    }

    public void Stop()
    {
        AndroidWebView view = View;
        _request++;
        if (_pendingId != 0) _stopped.Add(_pendingUrl);
        view.StopLoading();
        Cancel(ref _pendingId);
        Cancel(ref _activeId);
    }

    private void Cancel(ref ulong id)
    {
        if (id == 0) return;
        ulong cancelled = id;
        id = 0;
        _client.NavigationCompleted(cancelled, false, 0, CoreWebView2WebErrorStatus.OperationCanceled);
    }

    // Android does not ask about what the application starts. The client is asked later, as by the other systems, and not at all
    // about a navigation that was replaced or stopped before.
    private void Start(string url, Action<AndroidWebView> load)
    {
        _ = View;
        int request = ++_request;
        _handler.Post(() => Guard(() =>
        {
            if (request != _request || !Ask(url, isUserInitiated: false)) return;
            if (request != _request || _view == null) return; // a handler has started another one, or closed the view
            ForgetErrors();
            load(_view);
        }));
    }

    // Raises NavigationStarting for a new navigation. False: it was cancelled.
    private bool Ask(string url, bool isUserInitiated)
    {
        ulong id = ++_lastId;
        int request = _request;
        if (_client.NavigationStarting(id, url, isUserInitiated, isRedirected: false))
        {
            _client.NavigationCompleted(id, false, 0, CoreWebView2WebErrorStatus.OperationCanceled);
            return false;
        }
        if (request != _request || _view == null)
        {
            _client.NavigationCompleted(id, false, 0, CoreWebView2WebErrorStatus.OperationCanceled); // the handler has replaced it
            return false;
        }
        Cancel(ref _pendingId);
        (_pendingId, _pendingUrl) = (id, url);
        return true;
    }

    // Links and redirections, and not what the application starts or a form that is posted. True: Android must not load it.
    private bool OnLink(Android.Net.Uri address, bool isUserInitiated, bool isRedirect)
    {
        string url = address.ToString()!;
        if (address.Scheme?.ToLowerInvariant() is not ("http" or "https" or "file" or "about" or "data" or "blob" or "javascript"))
        {
            // mailto:, tel: and the like, which the WebView cannot load.
            if (isUserInitiated) LibreWpfAndroidWebViewService.OpenExternally(address);
            return true;
        }
        ForgetErrors();
        if (!isRedirect || _pendingId == 0) return !Ask(url, isUserInitiated);
        int request = _request;
        if (_client.NavigationStarting(_pendingId, url, isUserInitiated, isRedirected: true))
        {
            Cancel(ref _pendingId);
            return true;
        }
        _pendingUrl = url;
        return request != _request || _view == null;
    }

    private void OnStarted(string url)
    {
        // The end of a navigation that Stop has reported already.
        if (_pendingId == 0 && _stopped.Remove(url)) return;
        _stopped.Clear();
        if (_pendingId == 0 && !Ask(url, isUserInitiated: false)) // what Android did not ask about, such as a form
        {
            _view?.StopLoading();
            return;
        }
        if (_view == null) return;
        Cancel(ref _activeId);
        (_activeId, _pendingId) = (_pendingId, 0);
        Source = url;
        _endedUrl = null;
        _hasDocument = true;
        if (_lateBridgeScript != null) _view.EvaluateJavascript(_lateBridgeScript, null);
        foreach ((string script, Java.Lang.Object? handle) in _documentScripts.Values)
            if (handle == null) _view.EvaluateJavascript(script, null);
        _client.SourceChanged(isNewDocument: true);
        _client.ContentLoading(_activeId, isErrorPage: false);
        _client.HistoryChanged();
    }

    // Comes also for a page that could not be loaded, for one that was stopped, and for a move inside the document.
    private void OnFinished(string url)
    {
        if (_activeId == 0)
        {
            if (_pendingId == 0 || !IsSameDocument(url, Source)) return;
            OnMoved(url);
            ulong moved = _pendingId;
            _pendingId = 0;
            _client.NavigationCompleted(moved, true, 0, CoreWebView2WebErrorStatus.Unknown);
            return;
        }
        ApplyZoom();
        ulong id = _activeId;
        _activeId = 0;
        // Android tells the status only of a request that failed.
        int status = _httpStatus != 0 || _error != null || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? _httpStatus : 200;
        CoreWebView2WebErrorStatus? error = _error;
        ForgetErrors();
        _client.NavigationCompleted(id, error == null, status, error ?? CoreWebView2WebErrorStatus.Unknown);
    }

    private void ForgetErrors() => (_httpStatus, _error) = (0, null);

    // The address changed without a new document: a fragment, or the page's History API.
    private void OnMoved(string url)
    {
        if (url == Source) return;
        Source = url;
        _client.SourceChanged(isNewDocument: false);
    }

    private static bool IsSameDocument(string left, string right) => left.Split('#')[0] == right.Split('#')[0];

    private static CoreWebView2WebErrorStatus GetErrorStatus(ClientError error) => error switch
    {
        ClientError.HostLookup => CoreWebView2WebErrorStatus.HostNameNotResolved,
        ClientError.Connect => CoreWebView2WebErrorStatus.CannotConnect,
        ClientError.Timeout => CoreWebView2WebErrorStatus.Timeout,
        ClientError.Io => CoreWebView2WebErrorStatus.ConnectionAborted,
        ClientError.RedirectLoop => CoreWebView2WebErrorStatus.RedirectFailed,
        ClientError.Authentication => CoreWebView2WebErrorStatus.ValidAuthenticationCredentialsRequired,
        ClientError.ProxyAuthentication => CoreWebView2WebErrorStatus.ValidProxyAuthenticationRequired,
        ClientError.FailedSslHandshake => CoreWebView2WebErrorStatus.CertificateIsInvalid,
        _ => CoreWebView2WebErrorStatus.UnexpectedError,
    };

    // ---- Scripts and messages

    public Task<string> ExecuteScriptAsync(string script)
    {
        var result = new ScriptResult();
        View.EvaluateJavascript(script, result);
        return result.Task;
    }

    // Android gives the result to the main thread, which cannot wait for it: the script answers through the bridge.
    public string ExecuteScript(string script)
    {
        AndroidWebView view = View;
        ThrowIfPageWaits();
        if (!_hasDocument || !view.Settings!.JavaScriptEnabled)
            throw new InvalidOperationException("There is no page whose scripts can run.");
        return _bridge.Evaluate(view, $$"""
            (() => {
                try {
                    return JSON.stringify((0, eval)({{ToJson(script)}})) ?? "null";
                } catch {
                    return "null";
                }
            })()
            """) ?? "null";
    }

    public void RunEventsUntil(Task task)
    {
        ThrowIfPageWaits();
        if (!task.IsCompleted) throw new NotSupportedException("The main thread of Android cannot wait for the web view.");
    }

    private void ThrowIfPageWaits()
    {
        if (_dialogs != 0)
            throw new InvalidOperationException("A script of the page is calling the host and waits for it to return. Call the page later.");
    }

    public Task<string> AddDocumentCreatedScriptAsync(string script)
    {
        string id = (++_scriptId).ToString(CultureInfo.InvariantCulture);
        _documentScripts.Add(id, (script, DocumentStartScript.Add(View, script)));
        return Task.FromResult(id);
    }

    public void RemoveDocumentCreatedScript(string id)
    {
        if (_documentScripts.Remove(id, out (string Script, Java.Lang.Object? Handle) added) && added.Handle != null)
            DocumentStartScript.Remove(added.Handle);
    }

    public void PostWebMessage(string json) =>
        View.EvaluateJavascript("window.chrome?.webview?.__deliver(" + ToJson(json) + ")", null);

    private void OnMessage(string text)
    {
        if (_view == null) return;
        if (text.StartsWith(HostMark, StringComparison.Ordinal))
        {
            string? answer = _hostObjects.Receive(text[HostMark.Length..], "window.chrome.webview.__answer");
            if (answer != null) _view?.EvaluateJavascript(answer, null);
            return;
        }
        if (text.StartsWith(WindowMark, StringComparison.Ordinal))
        {
            OnWindowAnnounced(text[WindowMark.Length..]);
            return;
        }
        int end = text.IndexOf('\n');
        _client.WebMessageReceived(text[..end], text[(end + 1)..]);
    }

    private static string ToJson(string text) => "\"" + JsonEncodedText.Encode(text) + "\"";

    // ---- Settings, place and focus

    public void ApplySettings(CoreWebView2Settings settings)
    {
        _settings = settings;
        _hostObjects.IsAllowed = settings.AreHostObjectsAllowed;
        WebSettings target = View.Settings!;
        target.JavaScriptEnabled = settings.IsScriptEnabled;
        target.UserAgentString = settings.UserAgent; // empty: the system's own
        target.SetSupportZoom(settings.IsZoomControlEnabled);
        _areDialogsEnabled = settings.AreDefaultScriptDialogsEnabled;
    }

    public void SetZoomFactor(double zoomFactor)
    {
        _ = View;
        _zoomFactor = zoomFactor;
        ApplyZoom(always: true);
    }

    // The zoom of a WebView is that of two fingers, which does not lay the page out again; this does.
    private void ApplyZoom(bool always = false)
    {
        if (_hasDocument && (always || _zoomFactor != 1))
            _view?.EvaluateJavascript("document.documentElement.style.zoom = " + _zoomFactor.ToString(CultureInfo.InvariantCulture), null);
    }

    public Size GetParentSize() => _parent == null ? Size.Empty : new Size(_parent.Width, _parent.Height);

    public void SetParent(nint parentView)
    {
        _ = View;
        _parent = Java.Lang.Object.GetObject<View>(parentView, JniHandleOwnership.DoNotTransfer);
        Layout();
    }

    public void SetBounds(Rectangle bounds)
    {
        _bounds = bounds;
        Layout();
    }

    public void SetClip(Rectangle? clip)
    {
        _seen = clip;
        Layout();
    }

    public void SetVisible(bool visible)
    {
        _isVisible = visible;
        Layout();
    }

    // The view lies in the container of its parent view, above it. Hidden, it is in no window: the activity may end.
    private void Layout()
    {
        AndroidWebView view = View;
        Rectangle seen = _seen is { } clip ? Rectangle.Intersect(clip, _bounds) : _bounds;
        if (!_isVisible || seen.Width <= 0 || seen.Height <= 0 || _parent?.Parent is not FrameLayout container)
        {
            if (_clip.Parent is not ViewGroup shown) return;
            HideKeyboard();
            shown.RemoveView(_clip);
            _context.SetBaseContext(Android.App.Application.Context);
            return;
        }

        Place(_clip, seen);
        Place(view, new Rectangle(_bounds.X - seen.X, _bounds.Y - seen.Y, _bounds.Width, _bounds.Height));
        if (_clip.Parent == container) return;
        (_clip.Parent as ViewGroup)?.RemoveView(_clip);
        _context.SetBaseContext(container.Context);
        container.AddView(_clip);
    }

    private static void Place(View view, Rectangle bounds)
    {
        if (view.LayoutParameters is FrameLayout.LayoutParams placed &&
            (placed.LeftMargin, placed.TopMargin, placed.Width, placed.Height) == (bounds.X, bounds.Y, bounds.Width, bounds.Height))
            return;
        view.LayoutParameters = new FrameLayout.LayoutParams(bounds.Width, bounds.Height, GravityFlags.Left | GravityFlags.Top)
        {
            LeftMargin = bounds.X,
            TopMargin = bounds.Y,
        };
    }

    public void MoveFocus(CoreWebView2MoveFocusReason reason) => View.RequestFocus(
        reason == CoreWebView2MoveFocusReason.Previous ? FocusSearchDirection.Backward : FocusSearchDirection.Forward);

    public void ReleaseFocus()
    {
        if (!View.HasFocus) return;
        HideKeyboard();
        View.ClearFocus();
        _parent?.RequestFocus();
    }

    private void HideKeyboard()
    {
        if (_view is { HasFocus: true } view && _context.GetSystemService(Context.InputMethodService) is Android.Views.InputMethods.InputMethodManager keyboard)
            keyboard.HideSoftInputFromWindow(view.WindowToken, Android.Views.InputMethods.HideSoftInputFlags.None);
    }

    public void Dispose()
    {
        if (_view is not { } view) return;
        CancelDownloads();
        _isVisible = false;
        Layout();
        _view = null;
        _request++;
        _clip.RemoveView(view);
        view.StopLoading();
        view.Destroy();
    }

    // ---- What the system reports

    private sealed class ScriptResult : Java.Lang.Object, IValueCallback
    {
        private readonly TaskCompletionSource<string> _result = new();

        internal Task<string> Task => _result.Task;

        public void OnReceiveValue(Java.Lang.Object? value) => _result.TrySetResult(value?.ToString() ?? "null");
    }

    private sealed class PageClient(OpenAvalonAndroidWebViewBackend owner) : WebViewClient
    {
        public override bool ShouldOverrideUrlLoading(AndroidWebView? view, IWebResourceRequest? request)
        {
            if (request is not { IsForMainFrame: true, Url: { } address }) return false;
            bool isStopped = true;
            owner.Guard(() => isStopped = owner.OnLink(address, request.HasGesture, request.IsRedirect));
            return isStopped;
        }

        public override void OnPageStarted(AndroidWebView? view, string? url, Android.Graphics.Bitmap? favicon) =>
            owner.Guard(() => owner.OnStarted(url ?? BlankPage));

        public override void OnPageFinished(AndroidWebView? view, string? url) => owner.Guard(() => owner.OnFinished(url ?? BlankPage));

        public override void DoUpdateVisitedHistory(AndroidWebView? view, string? url, bool isReload) => owner.Guard(() =>
        {
            // A new document reports its address when it starts.
            if (url != null && owner._pendingId == 0 && owner._hasDocument && IsSameOrigin(url, owner.Source)) owner.OnMoved(url);
            owner._client.HistoryChanged();
        });

        // The History API changes the address only within the site of the document.
        private static bool IsSameOrigin(string left, string right) =>
            Uri.TryCreate(left, UriKind.Absolute, out Uri? first) && Uri.TryCreate(right, UriKind.Absolute, out Uri? second) &&
            first.GetLeftPart(UriPartial.Authority) == second.GetLeftPart(UriPartial.Authority);

        public override void OnReceivedError(AndroidWebView? view, IWebResourceRequest? request, WebResourceError? error)
        {
            if (request?.IsForMainFrame == true) owner._error = error == null ? CoreWebView2WebErrorStatus.UnexpectedError : GetErrorStatus(error.ErrorCode);
        }

        public override void OnReceivedHttpError(AndroidWebView? view, IWebResourceRequest? request, WebResourceResponse? errorResponse)
        {
            if (request?.IsForMainFrame == true) owner._httpStatus = errorResponse?.StatusCode ?? 0;
        }

        public override void OnReceivedSslError(AndroidWebView? view, SslErrorHandler? handler, SslError? error)
        {
            handler?.Cancel();
            owner._error = error?.PrimaryError == SslErrorType.Expired ? CoreWebView2WebErrorStatus.CertificateExpired : CoreWebView2WebErrorStatus.CertificateIsInvalid;
        }

        // Without this, Android ends the application when the process of the page has ended.
        public override bool OnRenderProcessGone(AndroidWebView? view, RenderProcessGoneDetail? detail)
        {
            owner.Guard(owner.OnProcessEnded);
            return true;
        }

        // On a thread of the WebView.
        public override WebResourceResponse? ShouldInterceptRequest(AndroidWebView? view, IWebResourceRequest? request) =>
            request == null ? null : owner.OnRequest(request);
    }

    private sealed class WindowClient(OpenAvalonAndroidWebViewBackend owner) : WebChromeClient
    {
        public override void OnReceivedTitle(AndroidWebView? view, string? title) => owner.Guard(owner._client.DocumentTitleChanged);

        public override bool OnJsAlert(AndroidWebView? view, string? url, string? message, JsResult? result) =>
            Answer(CoreWebView2ScriptDialogKind.Alert, url, message, null, result);

        public override bool OnJsConfirm(AndroidWebView? view, string? url, string? message, JsResult? result) =>
            Answer(CoreWebView2ScriptDialogKind.Confirm, url, message, null, result);

        public override bool OnJsPrompt(AndroidWebView? view, string? url, string? message, string? defaultValue, JsPromptResult? result) =>
            Answer(CoreWebView2ScriptDialogKind.Prompt, url, message, defaultValue, result);

        // False: Android shows its own dialog.
        private bool Answer(CoreWebView2ScriptDialogKind kind, string? url, string? message, string? defaultText, JsResult? result)
        {
            if (owner._areDialogsEnabled || result == null) return false;
            string? answer = null;
            owner._dialogs++;
            try
            {
                owner.Guard(() => answer = owner._client.ScriptDialogOpening(url ?? BlankPage, kind, message ?? string.Empty, defaultText ?? string.Empty));
            }
            finally
            {
                owner._dialogs--;
            }
            if (answer == null) result.Cancel();
            else if (result is JsPromptResult prompt) prompt.Confirm(answer);
            else result.Confirm();
            return true;
        }

        public override bool OnCreateWindow(AndroidWebView? view, bool isDialog, bool isUserGesture, Message? resultMsg)
        {
            if (view == null || resultMsg?.Obj == null) return false;
            owner.Guard(() => owner.OnCreateWindow(view, resultMsg, isUserGesture));
            return true;
        }

        public override void OnCloseWindow(AndroidWebView? window) => owner.Guard(owner._client.WindowCloseRequested);

        public override void OnPermissionRequest(PermissionRequest? request)
        {
            if (request != null) owner.Guard(() => owner.OnPermissionRequest(request));
        }

        public override void OnGeolocationPermissionsShowPrompt(string? origin, GeolocationPermissions.ICallback? callback)
        {
            if (callback != null) owner.Guard(() => owner.OnPlaceRequest(origin ?? string.Empty, callback));
        }
    }
}
