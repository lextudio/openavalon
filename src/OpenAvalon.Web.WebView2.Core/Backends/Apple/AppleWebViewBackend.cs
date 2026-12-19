using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using static LeXtudio.Web.WebView2.Core.Backends.Apple.ObjC;

namespace LeXtudio.Web.WebView2.Core.Backends.Apple;

/// <summary>Creates web views on WKWebView, the system's web view of macOS and iOS.</summary>
[SupportedOSPlatform("macos")]
[SupportedOSPlatform("ios")]
internal sealed class AppleWebViewBackendFactory : IWebViewBackendFactory
{
    private const string WebKitLibrary = "/System/Library/Frameworks/WebKit.framework/WebKit";
    private string? _version;

    public string BrowserVersionString
    {
        get
        {
            if (_version == null)
            {
                NativeLibrary.Load(WebKitLibrary);
                using var pool = new Pool();
                nint bundle = Send(Class("NSBundle"), Sel("bundleWithIdentifier:"), NSString("com.apple.WebKit"));
                string? version = bundle == 0
                    ? null
                    : ObjC.ToString(Send(bundle, Sel("objectForInfoDictionaryKey:"), NSString("CFBundleVersion")));
                _version = version == null ? "WebKit" : "WebKit " + version;
            }

            return _version;
        }
    }

    public Task<IWebViewBackend> CreateAsync(WebViewBackendRequest request, IWebViewBackendClient client)
    {
        // The system allows views only on the main thread.
        if (SendBool(Class("NSThread"), Sel("isMainThread")) == 0)
        {
            throw new InvalidOperationException("A web view is created on the main thread.");
        }

        NativeLibrary.Load(WebKitLibrary); // the classes are found only after their framework is in the process
        using var pool = new Pool();
        return Task.FromResult<IWebViewBackend>(new AppleWebViewBackend(request, client));
    }
}

/// <summary>One WKWebView as a subview of the host's view.</summary>
[SupportedOSPlatform("macos")]
[SupportedOSPlatform("ios")]
internal sealed unsafe class AppleWebViewBackend : IWebViewBackend
{
    private const string DelegateClassName = "LeXtudioWebView2Delegate";
    private const string MessageHandlerName = "lextudioWebView2";
    private const nint AtDocumentStart = 0;

    // window.chrome.webview of WebView2, over WebKit's script message handler. Values cross as JSON text.
    private const string BridgeScript = """
        (function () {
          if (window.chrome && window.chrome.webview) return;
          const target = new EventTarget();
          const webview = {
            postMessage(message) {
              window.webkit.messageHandlers.lextudioWebView2.postMessage(JSON.stringify(message === undefined ? null : message));
            },
            addEventListener: (type, listener, options) => target.addEventListener(type, listener, options),
            removeEventListener: (type, listener, options) => target.removeEventListener(type, listener, options),
            dispatchEvent: event => target.dispatchEvent(event),
          };
          Object.defineProperty(webview, '__deliver', {
            value: json => target.dispatchEvent(new MessageEvent('message', { data: JSON.parse(json) })),
          });
          window.chrome = window.chrome || {};
          window.chrome.webview = webview;
        })();
        """;

    private static readonly ConcurrentDictionary<nint, WeakReference<AppleWebViewBackend>> s_views = new(); // by their delegate object
    private static nint s_delegateClass;

    private readonly IWebViewBackendClient _client;
    private readonly Dictionary<string, string> _documentScripts = [];
    private nint _view, _delegate, _parent;
    private string _source = "about:blank";
    private CoreWebView2Settings? _settings;
    private int _scriptId;

    // One navigation: allowed by the client (pending), then started by the system (active) until it finishes or fails.
    private ulong _lastNavigationId, _pendingId, _activeId;
    private nint _activeNavigation; // the system's WKNavigation of the active one
    private bool _provisional; // started, and its document not shown yet
    private bool _hostRequested; // the next navigation the system asks about comes from a call of the host
    private int _httpStatus;
    private int _dialogs; // scripts of the page that wait for the host
    private Rectangle _bounds;

    internal AppleWebViewBackend(WebViewBackendRequest request, IWebViewBackendClient client)
    {
        _client = client;
        _parent = GetParentView(request.ParentView);

        nint configuration = Send(Send(Class("WKWebViewConfiguration"), Sel("alloc")), Sel("init"));
        _delegate = Send(Send(GetDelegateClass(), Sel("alloc")), Sel("init"));
        s_views[_delegate] = new WeakReference<AppleWebViewBackend>(this);
        nint controller = Send(configuration, Sel("userContentController"));
        Send(controller, Sel("addScriptMessageHandler:name:"), _delegate, NSString(MessageHandlerName));
        AddUserScript(controller, BridgeScript);
        _view = SendInitWithFrame(Send(Class("WKWebView"), Sel("alloc")), Sel("initWithFrame:configuration:"), default, configuration);
        SendVoid(configuration, Sel("release"));
        Send(_view, Sel("setNavigationDelegate:"), _delegate);
        Send(_view, Sel("setUIDelegate:"), _delegate);
        SendVoid(_view, Sel("addObserver:forKeyPath:options:context:"), _delegate, NSString("title"), 0, 0);
        SendVoid(_view, Sel("addObserver:forKeyPath:options:context:"), _delegate, NSString("URL"), 0, 0);
        SendVoid(_view, Sel("addObserver:forKeyPath:options:context:"), _delegate, NSString("loading"), 0, 0);
        Attach();
    }

    // A window stands for its content view.
    private static nint GetParentView(nint parent) =>
        OperatingSystem.IsMacOS() && Responds(parent, "contentView") ? Send(parent, Sel("contentView")) : parent;

    private void Attach()
    {
        if (OperatingSystem.IsMacOS())
        {
            // Bounds count from the top: in a parent that counts from the bottom, the view keeps its distance from
            // the top when the parent changes its height.
            const nint MinYMargin = 8;
            Send(_view, Sel("setAutoresizingMask:"), SendBool(_parent, Sel("isFlipped")) == 0 ? MinYMargin : 0);
        }

        Send(_parent, Sel("addSubview:"), _view);
    }

    public Size GetParentSize()
    {
        Rect bounds = Bounds(_parent);
        return new Size((int)Math.Round(bounds.Width), (int)Math.Round(bounds.Height));
    }

    public void SetParent(nint parentView)
    {
        nint parent = GetParentView(parentView);
        if (parent != _parent)
        {
            SendVoid(View, Sel("removeFromSuperview"));
            _parent = parent;
            Attach();
            SetBounds(_bounds);
        }
    }

    public void RunEventsUntil(Task task)
    {
        // The process of the page does nothing else while a script there waits for an answer: the task would never end.
        if (_dialogs != 0)
        {
            throw new InvalidOperationException(
                "A script of the page is calling the host and waits for it to return. Call the page later.");
        }

        while (!task.IsCompleted)
        {
            // The answers come through the run loop of this thread.
            RunLoopOnce(0.05);
        }
    }

    ~AppleWebViewBackend()
    {
        // A view may be released on the main thread only; the observers go with the delegate there too.
        nint view = Interlocked.Exchange(ref _view, 0);
        nint handler = Interlocked.Exchange(ref _delegate, 0);
        if (handler != 0)
        {
            s_views.TryRemove(handler, out _);
        }

        if (view != 0)
        {
            SendPerform(view, Sel("performSelectorOnMainThread:withObject:waitUntilDone:"), Sel("removeFromSuperview"), 0, 0);
        }
    }

    public string Source => _source;

    public string DocumentTitle
    {
        get
        {
            using var pool = new Pool();
            return ObjC.ToString(Send(View, Sel("title"))) ?? string.Empty;
        }
    }

    public bool CanGoBack => SendBool(View, Sel("canGoBack")) != 0;

    public bool CanGoForward => SendBool(View, Sel("canGoForward")) != 0;

    private nint View
    {
        get
        {
            ObjectDisposedException.ThrowIf(_view == 0, this);
            return _view;
        }
    }

    public void Navigate(string uri)
    {
        using var pool = new Pool();
        nint address = Send(Class("NSURL"), Sel("URLWithString:"), NSString(uri));
        if (address == 0)
        {
            throw new ArgumentException("The system does not accept the address " + uri, nameof(uri));
        }

        _hostRequested = true;
        if (SendBool(address, Sel("isFileURL")) != 0)
        {
            // A page from a file may load what lies in its folder and below.
            Send(View, Sel("loadFileURL:allowingReadAccessToURL:"), address, Send(address, Sel("URLByDeletingLastPathComponent")));
            return;
        }

        Send(View, Sel("loadRequest:"), Send(Class("NSURLRequest"), Sel("requestWithURL:"), address));
    }

    public void Navigate(string uri, string method, IReadOnlyList<KeyValuePair<string, string>> headers, byte[]? body)
    {
        using var pool = new Pool();
        nint address = Send(Class("NSURL"), Sel("URLWithString:"), NSString(uri));
        if (address == 0)
        {
            throw new ArgumentException("The system does not accept the address " + uri, nameof(uri));
        }

        nint request = Send(Class("NSMutableURLRequest"), Sel("requestWithURL:"), address);
        Send(request, Sel("setHTTPMethod:"), NSString(method));
        foreach ((string name, string value) in headers)
        {
            Send(request, Sel("setValue:forHTTPHeaderField:"), NSString(value), NSString(name));
        }

        if (body != null)
        {
            fixed (byte* bytes = body)
            {
                Send(request, Sel("setHTTPBody:"), Send(Class("NSData"), Sel("dataWithBytes:length:"), (nint)bytes, body.Length));
            }
        }

        _hostRequested = true;
        Send(View, Sel("loadRequest:"), request);
    }

    public void NavigateToString(string html)
    {
        using var pool = new Pool();
        _hostRequested = true;
        Send(View, Sel("loadHTMLString:baseURL:"), NSString(html), 0);
    }

    public void Reload() => SendNavigation("reload");

    public void Stop() => SendVoid(View, Sel("stopLoading"));

    public void GoBack() => SendNavigation("goBack");

    public void GoForward() => SendNavigation("goForward");

    // The methods return a WKNavigation.
    private void SendNavigation(string method)
    {
        using var pool = new Pool();
        _hostRequested = true;
        Send(View, Sel(method));
    }

    public Task<string> ExecuteScriptAsync(string script)
    {
        using var pool = new Pool();
        var completion = new ScriptCompletion();
        Send(View, Sel("evaluateJavaScript:completionHandler:"), NSString(script), completion.Start());
        return completion.Task;
    }

    public Task<string> AddDocumentCreatedScriptAsync(string script)
    {
        using var pool = new Pool();
        string id = (++_scriptId).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _documentScripts.Add(id, script);
        AddUserScript(UserContentController, script);
        return Task.FromResult(id);
    }

    public void RemoveDocumentCreatedScript(string id)
    {
        if (!_documentScripts.Remove(id))
        {
            return;
        }

        // The system removes all or none.
        using var pool = new Pool();
        nint controller = UserContentController;
        SendVoid(controller, Sel("removeAllUserScripts"));
        AddUserScript(controller, BridgeScript);
        foreach (string script in _documentScripts.Values)
        {
            AddUserScript(controller, script);
        }
    }

    private nint UserContentController => Send(Send(View, Sel("configuration")), Sel("userContentController"));

    private static void AddUserScript(nint controller, string source)
    {
        nint script = SendScript(Send(Class("WKUserScript"), Sel("alloc")),
            Sel("initWithSource:injectionTime:forMainFrameOnly:"), NSString(source), AtDocumentStart, 1);
        Send(controller, Sel("addUserScript:"), script);
        SendVoid(script, Sel("release"));
    }

    public void PostWebMessage(string json)
    {
        using var pool = new Pool();
        string script = "window.chrome.webview.__deliver(" + JsonSerializer.Serialize(json) + ")";
        Send(View, Sel("evaluateJavaScript:completionHandler:"), NSString(script), 0);
    }

    public void ApplySettings(CoreWebView2Settings settings)
    {
        using var pool = new Pool();
        _settings = settings;
        nint view = View;
        Send(view, Sel("setCustomUserAgent:"), settings.UserAgent.Length == 0 ? 0 : NSString(settings.UserAgent));
        if (Responds(view, "setInspectable:"))
        {
            SendVoidBool(view, Sel("setInspectable:"), settings.AreDevToolsEnabled ? (byte)1 : (byte)0);
        }

        if (OperatingSystem.IsMacOS())
        {
            SendVoidBool(view, Sel("setAllowsMagnification:"), settings.IsZoomControlEnabled ? (byte)1 : (byte)0);
        }
    }

    public void SetBounds(Rectangle bounds)
    {
        _bounds = bounds;
        var frame = new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        if (OperatingSystem.IsMacOS() && SendBool(_parent, Sel("isFlipped")) == 0)
        {
            // WebView2 counts from the top; a view of macOS that is not flipped counts from the bottom.
            frame = frame with { Y = Bounds(_parent).Height - bounds.Y - bounds.Height };
        }

        SendVoidRect(View, Sel("setFrame:"), frame);
    }

    public void SetVisible(bool visible) => SendVoidBool(View, Sel("setHidden:"), visible ? (byte)0 : (byte)1);

    public void SetZoomFactor(double zoomFactor)
    {
        nint view = View;
        if (Responds(view, "setPageZoom:"))
        {
            SendVoidDouble(view, Sel("setPageZoom:"), zoomFactor);
        }
    }

    public void MoveFocus(CoreWebView2MoveFocusReason reason)
    {
        nint view = View;
        if (OperatingSystem.IsMacOS())
        {
            nint window = Send(view, Sel("window"));
            if (window != 0)
            {
                SendBool(window, Sel("makeFirstResponder:"), view);
            }
        }
        else
        {
            SendBool(view, Sel("becomeFirstResponder"));
        }
    }

    public void Dispose()
    {
        nint view = Interlocked.Exchange(ref _view, 0);
        nint handler = Interlocked.Exchange(ref _delegate, 0);
        if (view != 0)
        {
            using var pool = new Pool();
            SendVoid(view, Sel("stopLoading"));
            if (handler != 0)
            {
                SendVoid(view, Sel("removeObserver:forKeyPath:"), handler, NSString("title"));
                SendVoid(view, Sel("removeObserver:forKeyPath:"), handler, NSString("URL"));
                SendVoid(view, Sel("removeObserver:forKeyPath:"), handler, NSString("loading"));
                // The content controller holds the handler until it is taken out.
                SendVoid(Send(Send(view, Sel("configuration")), Sel("userContentController")),
                    Sel("removeScriptMessageHandlerForName:"), NSString(MessageHandlerName));
            }

            SendVoid(view, Sel("removeFromSuperview"));
            SendVoid(view, Sel("release"));
        }

        if (handler != 0)
        {
            s_views.TryRemove(handler, out _);
            SendVoid(handler, Sel("release"));
        }

        GC.SuppressFinalize(this);
    }

    // ---- What the system reports.

    /// <returns>Whether the navigation may go on.</returns>
    private bool OnNavigationAction(string uri, bool isUserInitiated)
    {
        // The system asks again when a server redirects a navigation that has started.
        bool isRedirected = _provisional && _activeId != 0 && !_hostRequested && !isUserInitiated;
        _hostRequested = false;
        ulong id = isRedirected ? _activeId : ++_lastNavigationId;
        if (_client.NavigationStarting(id, uri, isUserInitiated, isRedirected))
        {
            if (isRedirected)
            {
                // The system then reports the started navigation as cancelled, which is already said here.
                _activeId = 0;
                _provisional = false;
            }

            _client.NavigationCompleted(id, false, 0, CoreWebView2WebErrorStatus.OperationCanceled);
            return false;
        }

        if (!isRedirected)
        {
            _pendingId = id;
        }

        return true;
    }

    private void OnStarted(nint navigation)
    {
        if (_pendingId == 0)
        {
            _pendingId = ++_lastNavigationId;
        }

        if (_activeId != 0)
        {
            // Replaced before it finished.
            _client.NavigationCompleted(_activeId, false, 0, CoreWebView2WebErrorStatus.OperationCanceled);
        }

        (_activeId, _pendingId) = (_pendingId, 0);
        _activeNavigation = navigation;
        _provisional = true;
        _httpStatus = 0;
    }

    private void OnCommitted(nint navigation)
    {
        if (navigation != _activeNavigation || _activeId == 0)
        {
            return;
        }

        _source = UrlToString(Send(View, Sel("URL"))) ?? "about:blank";
        _provisional = false;
        _client.SourceChanged(isNewDocument: true);
        _client.ContentLoading(_activeId, isErrorPage: false);
        _client.HistoryChanged();
    }

    private void OnFinished(nint navigation)
    {
        if (navigation != _activeNavigation || _activeId == 0)
        {
            return;
        }

        ulong id = _activeId;
        _activeId = 0;
        _client.NavigationCompleted(id, true, _httpStatus, CoreWebView2WebErrorStatus.Unknown);
        OnUrlChanged(); // a move inside the document while it loaded
    }

    private void OnFailed(nint navigation, nint code)
    {
        if (navigation != _activeNavigation || _activeId == 0)
        {
            return; // one that another navigation replaced, or that the client cancelled
        }

        ulong id = _activeId;
        _activeId = 0;
        _provisional = false;
        CoreWebView2WebErrorStatus status = GetErrorStatus(code);
        if (status == CoreWebView2WebErrorStatus.UnexpectedError)
        {
            Trace.TraceWarning($"WebView2: the navigation failed with the system's error {code}.");
        }

        _client.NavigationCompleted(id, false, _httpStatus, status);
    }

    // The address moved without a new document: a fragment, the page's History API, or a step in the history that
    // stays in the document. Looked at when the address changes and when loading ends, since a step in the history
    // counts as loading for a moment.
    private void OnUrlChanged()
    {
        // While a document loads, the address is that navigation's, which reports it when the document is shown.
        if (_provisional || _view == 0 || SendBool(_view, Sel("isLoading")) != 0)
        {
            return;
        }

        string url = UrlToString(Send(_view, Sel("URL"))) ?? "about:blank";
        if (url == _source)
        {
            return;
        }

        _source = url;
        _client.SourceChanged(isNewDocument: false);
        _client.HistoryChanged();
        if (_pendingId != 0)
        {
            // A navigation the client allowed and that needed no load.
            ulong id = _pendingId;
            _pendingId = 0;
            _client.NavigationCompleted(id, true, 0, CoreWebView2WebErrorStatus.Unknown);
        }
    }

    private static CoreWebView2WebErrorStatus GetErrorStatus(nint code) => (long)code switch
    {
        -999 => CoreWebView2WebErrorStatus.OperationCanceled, // NSURLErrorCancelled
        102 => CoreWebView2WebErrorStatus.OperationCanceled, // WebKit: the load was interrupted
        -1001 => CoreWebView2WebErrorStatus.Timeout,
        -1003 or -1006 => CoreWebView2WebErrorStatus.HostNameNotResolved,
        -1004 => CoreWebView2WebErrorStatus.CannotConnect,
        -1005 => CoreWebView2WebErrorStatus.ConnectionAborted,
        -1009 => CoreWebView2WebErrorStatus.Disconnected,
        -1007 => CoreWebView2WebErrorStatus.RedirectFailed,
        -1011 => CoreWebView2WebErrorStatus.ErrorHttpInvalidServerResponse,
        -1013 => CoreWebView2WebErrorStatus.ValidAuthenticationCredentialsRequired,
        -1201 or -1204 => CoreWebView2WebErrorStatus.CertificateExpired,
        -1202 or -1203 => CoreWebView2WebErrorStatus.CertificateIsInvalid,
        -1205 or -1206 => CoreWebView2WebErrorStatus.ClientCertificateContainsErrors,
        _ => CoreWebView2WebErrorStatus.UnexpectedError,
    };

    // ---- The delegate class: navigation, script dialogs, messages of the page and changes of title and address.

    private static nint GetDelegateClass()
    {
        if (s_delegateClass != 0)
        {
            return s_delegateClass;
        }

        nint type = AllocateClassPair(Class("NSObject"), DelegateClassName, 0);
        if (type == 0)
        {
            // Registered by another load of this assembly.
            return s_delegateClass = Class(DelegateClassName);
        }

        AddMethod(type, Sel("webView:decidePolicyForNavigationAction:preferences:decisionHandler:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&DecideAction, "v@:@@@@?");
        AddMethod(type, Sel("webView:decidePolicyForNavigationResponse:decisionHandler:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DecideResponse, "v@:@@@?");
        AddMethod(type, Sel("webView:didStartProvisionalNavigation:"), (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&DidStart, "v@:@@");
        AddMethod(type, Sel("webView:didCommitNavigation:"), (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&DidCommit, "v@:@@");
        AddMethod(type, Sel("webView:didFinishNavigation:"), (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&DidFinish, "v@:@@");
        AddMethod(type, Sel("webView:didFailNavigation:withError:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DidFail, "v@:@@@");
        AddMethod(type, Sel("webView:didFailProvisionalNavigation:withError:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DidFail, "v@:@@@");
        AddMethod(type, Sel("webView:runJavaScriptAlertPanelWithMessage:initiatedByFrame:completionHandler:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&OnAlert, "v@:@@@@?");
        AddMethod(type, Sel("webView:runJavaScriptConfirmPanelWithMessage:initiatedByFrame:completionHandler:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&OnConfirm, "v@:@@@@?");
        AddMethod(type, Sel("webView:runJavaScriptTextInputPanelWithPrompt:defaultText:initiatedByFrame:completionHandler:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint, void>)&OnPrompt, "v@:@@@@@?");
        AddMethod(type, Sel("userContentController:didReceiveScriptMessage:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&OnScriptMessage, "v@:@@");
        AddMethod(type, Sel("observeValueForKeyPath:ofObject:change:context:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&OnValueChanged, "v@:@@@^v");
        nint protocol = GetProtocol("WKScriptMessageHandler");
        if (protocol != 0)
        {
            AddProtocol(type, protocol);
        }

        RegisterClassPair(type);
        return s_delegateClass = type;
    }

    private static AppleWebViewBackend? Find(nint handler) =>
        s_views.TryGetValue(handler, out WeakReference<AppleWebViewBackend>? reference) && reference.TryGetTarget(out AppleWebViewBackend? view)
            ? view
            : null;

    // As with WebView2, where the events come through COM, an exception of a handler does not reach the system.
    private static void Report(Exception e) => Trace.TraceError("WebView2: an event handler failed. " + e);

    [UnmanagedCallersOnly]
    private static void DecideAction(nint self, nint command, nint view, nint action, nint preferences, nint decision)
    {
        const nint LinkActivated = 0, FormSubmitted = 1;
        bool allow = false;
        try
        {
            nint frame = Send(action, Sel("targetFrame"));
            if (frame == 0)
            {
                // A new window. The page stays where it is.
                nint url = Send(Send(action, Sel("request")), Sel("URL"));
                bool isUserInitiated = SendNInt(action, Sel("navigationType")) == LinkActivated;
                if (Find(self) is { } owner && UrlToString(url) is { } address &&
                    !owner._client.NewWindowRequested(address, isUserInitiated) && isUserInitiated)
                {
                    OpenExternally(url, address);
                }
            }
            else if (SendBool(frame, Sel("isMainFrame")) == 0)
            {
                allow = true;
            }
            else if (Find(self) is { } backend)
            {
                // The page's own scripts only: those of the host run either way.
                if (Responds(preferences, "setAllowsContentJavaScript:"))
                {
                    SendVoidBool(preferences, Sel("setAllowsContentJavaScript:"), backend._settings?.IsScriptEnabled == false ? (byte)0 : (byte)1);
                }

                string uri = UrlToString(Send(Send(action, Sel("request")), Sel("URL"))) ?? "about:blank";
                allow = backend.OnNavigationAction(uri, SendNInt(action, Sel("navigationType")) is LinkActivated or FormSubmitted);
            }
        }
        catch (Exception e)
        {
            Report(e);
        }

        // Here and below, the block must be called exactly once.
        ((delegate* unmanaged<nint, nint, nint, void>)((Block*)decision)->Invoke)(decision, allow ? 1 : 0, preferences);
    }

    // What a web browser shows only: a link must not start another program through another scheme.
    private static void OpenExternally(nint url, string address)
    {
        if (!address.StartsWith("https:", StringComparison.OrdinalIgnoreCase) && !address.StartsWith("http:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            SendBool(Send(Class("NSWorkspace"), Sel("sharedWorkspace")), Sel("openURL:"), url);
        }
        else
        {
            SendVoid(Send(Class("UIApplication"), Sel("sharedApplication")), Sel("openURL:options:completionHandler:"), url,
                Send(Class("NSDictionary"), Sel("dictionary")), 0, 0);
        }
    }

    [UnmanagedCallersOnly]
    private static void DecideResponse(nint self, nint command, nint view, nint response, nint decision)
    {
        try
        {
            nint answer = Send(response, Sel("response"));
            if (SendBool(response, Sel("isForMainFrame")) != 0 && Find(self) is { } backend && answer != 0 && Responds(answer, "statusCode"))
            {
                backend._httpStatus = (int)SendNInt(answer, Sel("statusCode"));
            }
        }
        catch (Exception e)
        {
            Report(e);
        }

        ((delegate* unmanaged<nint, nint, void>)((Block*)decision)->Invoke)(decision, 1);
    }

    [UnmanagedCallersOnly]
    private static void DidStart(nint self, nint command, nint view, nint navigation) => Run(self, backend => backend.OnStarted(navigation));

    [UnmanagedCallersOnly]
    private static void DidCommit(nint self, nint command, nint view, nint navigation) => Run(self, backend => backend.OnCommitted(navigation));

    [UnmanagedCallersOnly]
    private static void DidFinish(nint self, nint command, nint view, nint navigation) => Run(self, backend => backend.OnFinished(navigation));

    [UnmanagedCallersOnly]
    private static void DidFail(nint self, nint command, nint view, nint navigation, nint error) =>
        Run(self, backend => backend.OnFailed(navigation, SendNInt(error, Sel("code"))));

    [UnmanagedCallersOnly]
    private static void OnScriptMessage(nint self, nint command, nint controller, nint message) => Run(self, backend =>
    {
        // The bridge script posts JSON text.
        nint body = Send(message, Sel("body"));
        if (body == 0 || !IsKind(body, "NSString") || ObjC.ToString(body) is not { } json)
        {
            return;
        }

        string source = UrlToString(Send(Send(Send(message, Sel("frameInfo")), Sel("request")), Sel("URL"))) ?? backend._source;
        backend._client.WebMessageReceived(source, json);
    });

    [UnmanagedCallersOnly]
    private static void OnValueChanged(nint self, nint command, nint keyPath, nint target, nint change, nint context) => Run(self, backend =>
    {
        if (ObjC.ToString(keyPath) == "title")
        {
            backend._client.DocumentTitleChanged();
        }
        else
        {
            backend.OnUrlChanged();
        }
    });

    private static void Run(nint self, Action<AppleWebViewBackend> action)
    {
        nint pool = PushPool();
        try
        {
            if (Find(self) is { } backend)
            {
                action(backend);
            }
        }
        catch (Exception e)
        {
            Report(e);
        }
        finally
        {
            PopPool(pool);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnAlert(nint self, nint command, nint view, nint text, nint frame, nint completed)
    {
        Run(self, backend => backend.ShowDialog(CoreWebView2ScriptDialogKind.Alert, ObjC.ToString(text) ?? string.Empty, null));
        ((delegate* unmanaged<nint, void>)((Block*)completed)->Invoke)(completed);
    }

    [UnmanagedCallersOnly]
    private static void OnConfirm(nint self, nint command, nint view, nint text, nint frame, nint completed)
    {
        bool isConfirmed = false;
        Run(self, backend => isConfirmed = backend.ShowDialog(CoreWebView2ScriptDialogKind.Confirm, ObjC.ToString(text) ?? string.Empty, null) != null);
        ((delegate* unmanaged<nint, byte, void>)((Block*)completed)->Invoke)(completed, isConfirmed ? (byte)1 : (byte)0);
    }

    [UnmanagedCallersOnly]
    private static void OnPrompt(nint self, nint command, nint view, nint text, nint defaultText, nint frame, nint completed)
    {
        nint pool = PushPool();
        string? result = null;
        Run(self, backend => result = backend.ShowDialog(
            CoreWebView2ScriptDialogKind.Prompt, ObjC.ToString(text) ?? string.Empty, ObjC.ToString(defaultText) ?? string.Empty));
        ((delegate* unmanaged<nint, nint, void>)((Block*)completed)->Invoke)(completed, result == null ? 0 : NSString(result));
        PopPool(pool);
    }

    /// <summary>
    /// The engine's own dialog for alert, confirm and prompt, which WKWebView leaves to its host.
    /// </summary>
    /// <returns>Null when the dialog was cancelled or not accepted; else the text typed, or an empty text.</returns>
    private string? ShowDialog(CoreWebView2ScriptDialogKind kind, string message, string? input)
    {
        _dialogs++;
        try
        {
            return AnswerDialog(kind, message, input);
        }
        finally
        {
            _dialogs--;
        }
    }

    private string? AnswerDialog(CoreWebView2ScriptDialogKind kind, string message, string? input)
    {
        bool cancel = kind != CoreWebView2ScriptDialogKind.Alert;
        if (_settings?.AreDefaultScriptDialogsEnabled == false)
        {
            // The host's turn (CoreWebView2.ScriptDialogOpening).
            return _client.ScriptDialogOpening(_source, kind, message, input ?? string.Empty);
        }

        // On iOS the dialog is not offered yet: alert returns, confirm is false and prompt is null.
        if (!OperatingSystem.IsMacOS())
        {
            return cancel ? null : string.Empty;
        }

        nint alert = Send(Send(Class("NSAlert"), Sel("alloc")), Sel("init"));
        try
        {
            Send(alert, Sel("setMessageText:"), NSString(message));
            Send(alert, Sel("addButtonWithTitle:"), NSString("OK"));
            if (cancel)
            {
                Send(alert, Sel("addButtonWithTitle:"), NSString("Cancel"));
            }

            nint field = 0;
            if (input != null)
            {
                field = SendInitWithFrame(Send(Class("NSTextField"), Sel("alloc")), Sel("initWithFrame:"), new Rect(0, 0, 260, 24));
                Send(field, Sel("setStringValue:"), NSString(input));
                Send(alert, Sel("setAccessoryView:"), field);
                SendVoid(field, Sel("release"));
            }

            const nint FirstButton = 1000;
            if (SendNInt(alert, Sel("runModal")) != FirstButton)
            {
                return null;
            }

            return field == 0 ? string.Empty : ObjC.ToString(Send(field, Sel("stringValue"))) ?? string.Empty;
        }
        finally
        {
            SendVoid(alert, Sel("release"));
        }
    }

    /// <summary>A script that runs, and the block that takes its result.</summary>
    private sealed class ScriptCompletion
    {
        private const int IsGlobal = 1 << 28; // the system neither copies nor frees such a block
        private const nint FragmentsAllowed = 1 << 2, WithoutEscapingSlashes = 1 << 3;

        // The system may look at a block after it has called it. Blocks are therefore used again and never freed.
        // Used on the main thread only, where scripts start and complete.
        private static readonly Stack<nint> s_free = new();
        private static readonly Dictionary<nint, ScriptCompletion> s_running = [];
        private static nint s_descriptor;

        private readonly TaskCompletionSource<string> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task<string> Task => _result.Task;

        internal nint Start()
        {
            if (!s_free.TryPop(out nint block))
            {
                if (s_descriptor == 0)
                {
                    nuint* descriptor = (nuint*)NativeMemory.Alloc(2, (nuint)sizeof(nuint));
                    (descriptor[0], descriptor[1]) = (0, (nuint)sizeof(Block));
                    s_descriptor = (nint)descriptor;
                }

                block = (nint)NativeMemory.Alloc((nuint)sizeof(Block));
                *(Block*)block = new Block
                {
                    Type = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock"),
                    Flags = IsGlobal,
                    Invoke = (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnCompleted,
                    Descriptor = s_descriptor,
                };
            }

            s_running.Add(block, this);
            return block;
        }

        [UnmanagedCallersOnly]
        private static void OnCompleted(nint block, nint result, nint error)
        {
            if (!s_running.Remove(block, out ScriptCompletion? completion))
            {
                return;
            }

            s_free.Push(block);
            string json = "null";
            try
            {
                // As WebView2: a script that throws, and a value JSON cannot hold, give null.
                if (error == 0)
                {
                    json = ToJson(result);
                }
            }
            catch (Exception e)
            {
                Report(e);
            }

            completion._result.TrySetResult(json);
        }

        private static string ToJson(nint value)
        {
            if (value == 0 || IsKind(value, "NSNull"))
            {
                return "null";
            }

            if (IsKind(value, "NSNumber"))
            {
                // NSJSONSerialization raises an Objective-C exception for these.
                if (!double.IsFinite(SendDouble(value, Sel("doubleValue"))))
                {
                    return "null";
                }
            }
            else if (IsKind(value, "NSArray") || IsKind(value, "NSDictionary"))
            {
                if (SendBool(Class("NSJSONSerialization"), Sel("isValidJSONObject:"), value) == 0)
                {
                    return "null";
                }
            }
            else if (!IsKind(value, "NSString"))
            {
                return "null"; // a date
            }

            nint data = Send(Class("NSJSONSerialization"), Sel("dataWithJSONObject:options:error:"), value, FragmentsAllowed | WithoutEscapingSlashes, 0);
            if (data == 0)
            {
                return "null";
            }

            return Marshal.PtrToStringUTF8(Send(data, Sel("bytes")), (int)SendNInt(data, Sel("length"))) ?? "null";
        }
    }
}
