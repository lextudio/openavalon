using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using static OpenAvalon.Web.WebView2.Core.Backends.Apple.ObjC;

namespace OpenAvalon.Web.WebView2.Core.Backends.Apple;

// Objects of the host, cookies, permissions, downloads, new windows and the end of the page's process.
internal sealed unsafe partial class AppleWebViewBackend
{
    private const string ProgressKey = "completedUnitCount";

    private static readonly Dictionary<nint, NewWindow> s_newWindows = []; // by their delegate object

    private readonly WebViewHostObjects _hostObjects = new();
    private readonly List<Download> _downloads = [];

    private static void AddFeatureMethods(nint type)
    {
        AddMethod(type, Sel("webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint>)&OnCreateWindow, "@@:@@@@");
        AddMethod(type, Sel("webViewDidClose:"), (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnClose, "v@:@");
        AddMethod(type, Sel("webViewWebContentProcessDidTerminate:"), (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnProcessEnded, "v@:@");
        AddMethod(type, Sel("webView:requestMediaCapturePermissionForOrigin:initiatedByFrame:type:decisionHandler:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint, void>)&OnMediaPermission, "v@:@@@q@?");
        AddMethod(type, Sel("webView:requestDeviceOrientationAndMotionPermissionForOrigin:initiatedByFrame:decisionHandler:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&OnMotionPermission, "v@:@@@@?");
        // From macOS 27 and iOS 27 on; an older system asks the user itself, or refuses.
        AddMethod(type, Sel("webView:requestGeolocationPermissionForOrigin:initiatedByFrame:decisionHandler:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&OnPlacePermission, "v@:@@@@?");
        AddMethod(type, Sel("webView:navigationAction:didBecomeDownload:"), (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&OnDownload, "v@:@@@");
        AddMethod(type, Sel("webView:navigationResponse:didBecomeDownload:"), (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&OnDownload, "v@:@@@");
        AddMethod(type, Sel("download:decideDestinationUsingResponse:suggestedFilename:completionHandler:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&OnDownloadDestination, "v@:@@@@?");
        AddMethod(type, Sel("downloadDidFinish:"), (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnDownloadFinished, "v@:@");
        AddMethod(type, Sel("download:didFailWithError:resumeData:"), (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&OnDownloadFailed, "v@:@@@");
    }

    public void AddRequestFilter(string uri, CoreWebView2WebResourceContext context) => throw NoRequests();

    public void RemoveRequestFilter(string uri, CoreWebView2WebResourceContext context) => throw NoRequests();

    private static PlatformNotSupportedException NoRequests() =>
        new("WKWebView, the web view of macOS and iOS, does not show its http requests to the application.");

    // ---- Objects of the host

    [RequiresUnreferencedCode("The members of the object are found by reflection.")]
    public void AddHostObject(string name, object value)
    {
        _ = View;
        _hostObjects.Add(name, value);
    }

    public void RemoveHostObject(string name)
    {
        _ = View;
        _hostObjects.Remove(name);
    }

    private void OnHostMessage(string message)
    {
        string? script = _hostObjects.Receive(message, "window.chrome.webview.__answer");
        if (script != null && _view != 0) // the object may have closed it
        {
            Send(_view, Sel("evaluateJavaScript:completionHandler:"), NSString(script), 0);
        }
    }

    private string OnHostCall(string request)
    {
        _dialogs++;
        try
        {
            return _hostObjects.Answer(request);
        }
        finally
        {
            _dialogs--;
        }
    }

    // ---- Cookies

    public IWebViewCookies Cookies => new CookieStore(this);

    private sealed class CookieStore(AppleWebViewBackend owner) : IWebViewCookies
    {
        // The cookies that were set while an answer was awaited that says which ones to delete: they are not meant.
        private static readonly List<HashSet<(string Name, string Domain, string Path)>> s_setSince = [];

        private nint Data => Send(Send(owner.View, Sel("configuration")), Sel("websiteDataStore"));

        private nint Native => Send(Data, Sel("httpCookieStore"));

        public Task<List<CoreWebView2Cookie>> GetAsync(string? uri)
        {
            using var pool = new Pool();
            Uri? address = uri == null ? null : new Uri(uri, UriKind.Absolute);
            var answer = new TaskCompletionSource<List<CoreWebView2Cookie>>(TaskCreationOptions.RunContinuationsAsynchronously);
            Get(cookies => answer.TrySetResult([.. cookies.Select(c => c.Cookie).Where(cookie => address == null || IsSentTo(cookie, address))]));
            return answer.Task;
        }

        private void Get(Action<List<(CoreWebView2Cookie Cookie, nint Native)>> answer) => SendVoid(Native, Sel("getAllCookies:"), OnceBlock((list, _) =>
        {
            var cookies = new List<(CoreWebView2Cookie, nint)>();
            nint count = SendNInt(list, Sel("count"));
            for (nint i = 0; i < count; i++)
            {
                nint native = Send(list, Sel("objectAtIndex:"), i);
                cookies.Add((Read(native), native));
            }

            answer(cookies);
        }));

        private static bool IsSentTo(CoreWebView2Cookie cookie, Uri address)
        {
            string host = address.Host, domain = cookie.Domain, path = cookie.Path.Length == 0 ? "/" : cookie.Path;
            return (host.Equals(domain.TrimStart('.'), StringComparison.OrdinalIgnoreCase) ||
                    (domain.StartsWith('.') && host.EndsWith(domain, StringComparison.OrdinalIgnoreCase))) &&
                (address.AbsolutePath == path || address.AbsolutePath.StartsWith(path.TrimEnd('/') + "/", StringComparison.Ordinal)) &&
                (!cookie.IsSecure || address.Scheme == Uri.UriSchemeHttps);
        }

        private static CoreWebView2Cookie Read(nint cookie)
        {
            string Text(string key) => ObjC.ToString(Send(cookie, Sel(key))) ?? string.Empty;
            nint expires = Send(cookie, Sel("expiresDate"));
            return new CoreWebView2Cookie(Text("name"), Text("value"), Text("domain"), Text("path"))
            {
                Expires = expires == 0 || SendBool(cookie, Sel("isSessionOnly")) != 0
                    ? DateTime.MinValue
                    : DateTime.UnixEpoch.AddSeconds(Math.Min(SendDouble(expires, Sel("timeIntervalSince1970")), 1e11)).ToLocalTime(),
                IsHttpOnly = SendBool(cookie, Sel("isHTTPOnly")) != 0,
                IsSecure = SendBool(cookie, Sel("isSecure")) != 0,
                SameSite = Text("sameSitePolicy").ToLowerInvariant() switch
                {
                    "strict" => CoreWebView2CookieSameSiteKind.Strict,
                    "lax" => CoreWebView2CookieSameSiteKind.Lax,
                    _ => CoreWebView2CookieSameSiteKind.None,
                },
            };
        }

        // Autoreleased.
        private static nint Create(CoreWebView2Cookie cookie)
        {
            nint properties = Send(Class("NSMutableDictionary"), Sel("dictionary"));
            void Put(string key, nint value) => SendVoid(properties, Sel("setObject:forKey:"), value, NSString(key));
            Put("Name", NSString(cookie.Name));
            Put("Value", NSString(cookie.Value));
            Put("Domain", NSString(cookie.Domain));
            Put("Path", NSString(cookie.Path.Length == 0 ? "/" : cookie.Path));
            if (!cookie.IsSession)
            {
                Put("Expires", SendDate(Class("NSDate"), Sel("dateWithTimeIntervalSince1970:"), (cookie.Expires.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds));
            }

            if (cookie.IsSecure)
            {
                Put("Secure", NSString("TRUE"));
            }

            if (cookie.IsHttpOnly)
            {
                Put("HttpOnly", NSString("TRUE"));
            }

            if (cookie.SameSite != CoreWebView2CookieSameSiteKind.None)
            {
                Put("SameSite", NSString(cookie.SameSite == CoreWebView2CookieSameSiteKind.Strict ? "strict" : "lax"));
            }

            nint native = Send(Class("NSHTTPCookie"), Sel("cookieWithProperties:"), properties);
            return native != 0 ? native : throw new ArgumentException("The system does not accept the cookie " + cookie.Name + ".", nameof(cookie));
        }

        private static (string, string, string) GetKey(CoreWebView2Cookie cookie) =>
            (cookie.Name, cookie.Domain.ToLowerInvariant(), cookie.Path.Length == 0 ? "/" : cookie.Path);

        public void Set(CoreWebView2Cookie cookie)
        {
            using var pool = new Pool();
            SendVoid(Native, Sel("setCookie:completionHandler:"), Create(cookie), 0);
            foreach (HashSet<(string, string, string)> set in s_setSince)
            {
                set.Add(GetKey(cookie));
            }
        }

        public void Delete(string name, string? uri)
        {
            Uri? address = string.IsNullOrEmpty(uri) ? null : new Uri(uri, UriKind.Absolute);
            DeleteWhere(cookie => cookie.Name == name && (address == null || IsSentTo(cookie, address)));
        }

        public void Delete(string name, string? domain, string? path)
        {
            DeleteWhere(cookie => cookie.Name == name && (string.IsNullOrEmpty(domain) || cookie.Domain.Equals(domain, StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrEmpty(path) || cookie.Path == path));
        }

        // The system deletes only a cookie that is the same in everything, so they are read first.
        private void DeleteWhere(Predicate<CoreWebView2Cookie> isMeant)
        {
            using var pool = new Pool();
            nint store = Send(Native, Sel("retain"));
            var since = new HashSet<(string, string, string)>();
            s_setSince.Add(since);
            // Within the answer, before anything else can set a cookie.
            Get(cookies =>
            {
                s_setSince.Remove(since);
                foreach ((CoreWebView2Cookie cookie, nint native) in cookies)
                {
                    if (isMeant(cookie) && !since.Contains(GetKey(cookie)))
                    {
                        SendVoid(store, Sel("deleteCookie:completionHandler:"), native, 0);
                    }
                }

                SendVoid(store, Sel("release"));
            });
        }

        public void DeleteAll()
        {
            using var pool = new Pool();
            nint types = Send(Class("NSSet"), Sel("setWithObject:"), NSString("WKWebsiteDataTypeCookies"));
            SendVoid(Data, Sel("removeDataOfTypes:modifiedSince:completionHandler:"), types, Send(Class("NSDate"), Sel("distantPast")), OnceBlock(static (_, _) => { }));
        }
    }

    // ---- Permissions

    private const nint Ask = 0, Grant = 1, Refuse = 2;

    [UnmanagedCallersOnly]
    private static void OnMediaPermission(nint self, nint command, nint view, nint origin, nint frame, nint type, nint decision)
    {
        const nint Camera = 0, Microphone = 1;
        AskHost(self, origin, decision, type switch
        {
            Camera => [CoreWebView2PermissionKind.Camera],
            Microphone => [CoreWebView2PermissionKind.Microphone],
            _ => [CoreWebView2PermissionKind.Camera, CoreWebView2PermissionKind.Microphone],
        });
    }

    [UnmanagedCallersOnly]
    private static void OnMotionPermission(nint self, nint command, nint view, nint origin, nint frame, nint decision) =>
        AskHost(self, origin, decision, CoreWebView2PermissionKind.OtherSensors);

    [UnmanagedCallersOnly]
    private static void OnPlacePermission(nint self, nint command, nint view, nint origin, nint frame, nint decision) =>
        AskHost(self, origin, decision, CoreWebView2PermissionKind.Geolocation);

    private static void AskHost(nint self, nint origin, nint decision, params CoreWebView2PermissionKind[] kinds)
    {
        nint answer = CopyBlock(decision);
        var questions = new List<CoreWebView2PermissionRequestedEventArgs>();
        Run(self, backend =>
        {
            string host = ObjC.ToString(Send(origin, Sel("host"))) ?? string.Empty;
            nint port = SendNInt(origin, Sel("port"));
            string uri = $"{ObjC.ToString(Send(origin, Sel("protocol")))}://{host}{(port == 0 ? "" : ":" + port)}/";
            foreach (CoreWebView2PermissionKind kind in kinds)
            {
                var question = new CoreWebView2PermissionRequestedEventArgs(uri, kind, isUserInitiated: false); // the system does not tell
                questions.Add(question);
                backend._client.PermissionRequested(question);
            }
        });

        int open = questions.Count;
        if (open == 0)
        {
            CallCopy(answer, Refuse);
        }

        foreach (CoreWebView2PermissionRequestedEventArgs question in questions)
        {
            question.WhenCompleted(() =>
            {
                if (--open == 0)
                {
                    CallCopy(answer, questions.Exists(q => q.State == CoreWebView2PermissionState.Deny) ? Refuse
                        : questions.TrueForAll(q => q.State == CoreWebView2PermissionState.Allow) ? Grant : Ask);
                }
            });
        }
    }

    // ---- New windows

    [UnmanagedCallersOnly]
    private static nint OnCreateWindow(nint self, nint command, nint view, nint configuration, nint action, nint features)
    {
        nint created = 0;
        Run(self, backend => created = backend.OnCreateWindow(configuration, action, features));
        return created;
    }

    private nint OnCreateWindow(nint configuration, nint action, nint features)
    {
        const nint LinkActivated = 0;
        nint url = Send(Send(action, Sel("request")), Sel("URL"));
        string address = UrlToString(url) is { Length: > 0 } text ? text : "about:blank";
        bool isUserInitiated = SendNInt(action, Sel("navigationType")) == LinkActivated;
        uint? Number(string key) => Send(features, Sel(key)) is var number and not 0 ? (uint)Math.Clamp(SendDouble(number, Sel("doubleValue")), 0, uint.MaxValue) : null;
        bool Flag(string key) => Send(features, Sel(key)) is var number and not 0 && SendBool(number, Sel("boolValue")) != 0;
        uint? left = Number("x"), top = Number("y"), width = Number("width"), height = Number("height");
        var data = new CoreWebView2NewWindowRequestedEventArgs(address, isUserInitiated, new CoreWebView2WindowFeatures
        {
            HasPosition = left != null && top != null,
            HasSize = width != null && height != null,
            Left = left ?? 0,
            Top = top ?? 0,
            Width = width ?? 0,
            Height = height ?? 0,
            ShouldDisplayMenuBar = Flag("menuBarVisibility"),
            ShouldDisplayStatus = Flag("statusBarVisibility"),
            ShouldDisplayToolbar = Flag("toolbarsVisibility"),
        });
        _client.NewWindowRequested(data);

        // The page waits for the window here, not for the end of a deferral: it gets a web view that the other one takes over later.
        NewWindow? window = data.IsDeferred || data.NewWindow != null ? new NewWindow(configuration) : null;
        data.WhenCompleted(() =>
        {
            if (data.NewWindow is { } taken)
            {
                if (taken.AttachedBackend is not AppleWebViewBackend { _view: not 0 } other)
                {
                    window!.Close();
                    throw new InvalidOperationException("The new window has no web view of this engine, or it is closed.");
                }

                other.Take(window!);
                return;
            }

            window?.Close();
            if (!data.Handled && isUserInitiated)
            {
                using var pool = new Pool();
                OpenExternally(Send(Class("NSURL"), Sel("URLWithString:"), NSString(address)), address);
            }
        });
        return window?.View ?? 0;
    }

    /// <summary>The web view of a page that was opened by another one, until the host has said where it is shown.</summary>
    private sealed class NewWindow
    {
        private nint _action, _preferences, _decision; // the first navigation, which waits

        internal NewWindow(nint configuration)
        {
            // The configuration is that of the page that opens the window. What tells the two apart is the controller.
            nint controller = Send(Send(Class("WKUserContentController"), Sel("alloc")), Sel("init"));
            Send(configuration, Sel("setUserContentController:"), controller);
            SendVoid(controller, Sel("release"));
            Delegate = Send(Send(GetDelegateClass(), Sel("alloc")), Sel("init"));
            View = CreateView(configuration, Delegate);
            s_newWindows.Add(Delegate, this);
        }

        internal nint View { get; }

        internal nint Delegate { get; }

        internal bool IsClosed { get; set; } // by its opener

        internal void Hold(nint action, nint preferences, nint decision)
        {
            Continue(isShown: false); // a later one replaces it
            (_action, _preferences, _decision) = (Send(action, Sel("retain")), Send(preferences, Sel("retain")), CopyBlock(decision));
        }

        internal void Continue(bool isShown)
        {
            if (_decision == 0)
            {
                return;
            }

            (nint action, nint preferences, nint decision) = (_action, _preferences, _decision);
            _decision = 0;
            nint policy = isShown ? Decide(Delegate, action, preferences) : 0;
            ((delegate* unmanaged<nint, nint, nint, void>)((Block*)decision)->Invoke)(decision, policy, preferences);
            ReleaseBlock(decision);
            SendVoid(action, Sel("release"));
            SendVoid(preferences, Sel("release"));
        }

        internal void Close()
        {
            using var pool = new Pool();
            Continue(isShown: false);
            s_newWindows.Remove(Delegate);
            ReleaseView(View);
            SendVoid(Delegate, Sel("release"));
        }
    }

    // The page of a new window goes on in this web view, whose own one has shown nothing yet.
    private void Take(NewWindow window)
    {
        if (_lastNavigationId != 0)
        {
            window.Close();
            throw new InvalidOperationException("The web view of a new window must not have navigated.");
        }

        using var pool = new Pool();
        (nint view, nint handler) = (_view, _delegate);
        UnobserveView(view, handler);
        bool isMac = OperatingSystem.IsMacOS();
        if (isMac)
        {
            Detach(handler);
        }

        s_newWindows.Remove(window.Delegate);
        s_views.TryRemove(handler, out _);
        (_view, _delegate) = (window.View, window.Delegate);
        s_views[_delegate] = new WeakReference<AppleWebViewBackend>(this);
        foreach (string script in _documentScripts.Values)
        {
            AddUserScript(UserContentController, script);
        }

        ObserveView();
        PutView();
        if (isMac)
        {
            Attach();
        }

        Layout();
        ReleaseView(view);
        SendVoid(handler, Sel("release"));
        if (_settings != null)
        {
            ApplySettings(_settings);
        }

        if (_zoomFactor != 1)
        {
            SetZoomFactor(_zoomFactor);
        }

        window.Continue(isShown: true);
        if (window.IsClosed)
        {
            _client.WindowCloseRequested();
        }
    }

    [UnmanagedCallersOnly]
    private static void OnClose(nint self, nint command, nint view)
    {
        if (s_newWindows.TryGetValue(self, out NewWindow? window))
        {
            window.IsClosed = true;
            return;
        }

        Run(self, backend => backend._client.WindowCloseRequested());
    }

    // ---- The process of the page

    [UnmanagedCallersOnly]
    private static void OnProcessEnded(nint self, nint command, nint view) => Run(self, backend =>
    {
        foreach (ulong id in new[] { backend._activeId, backend._pendingId })
        {
            if (id != 0)
            {
                backend._client.NavigationCompleted(id, false, 0, CoreWebView2WebErrorStatus.UnexpectedError);
            }
        }

        (backend._activeId, backend._pendingId, backend._provisional) = (0, 0, false);
        backend._client.ProcessFailed(CoreWebView2ProcessFailedKind.RenderProcessExited);
    });

    // ---- Downloads

    // What the web view cannot show, and what the server sends as a file.
    private static bool IsDownload(nint response, nint answer)
    {
        if (Class("WKDownload") == 0)
        {
            return false;
        }

        if (SendBool(response, Sel("canShowMIMEType")) == 0)
        {
            return true;
        }

        return answer != 0 && GetHeader(answer, "Content-Disposition").TrimStart().StartsWith("attachment", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetHeader(nint response, string name) => Responds(response, "valueForHTTPHeaderField:")
        ? ObjC.ToString(Send(response, Sel("valueForHTTPHeaderField:"), NSString(name))) ?? string.Empty
        : string.Empty;

    [UnmanagedCallersOnly]
    private static void OnDownload(nint self, nint command, nint view, nint cause, nint download)
    {
        bool isTaken = false;
        Run(self, backend =>
        {
            Send(download, Sel("setDelegate:"), self);
            backend._downloads.Add(new Download(backend, download));
            isTaken = true;
        });
        if (!isTaken)
        {
            SendVoid(download, Sel("cancel:"), 0);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnDownloadDestination(nint self, nint command, nint native, nint response, nint name, nint completed)
    {
        nint answer = CopyBlock(completed);
        CoreWebView2DownloadStartingEventArgs? data = null;
        Download? download = null;
        Run(self, backend =>
        {
            download = backend._downloads.Find(d => d.IsOf(native));
            if (download == null)
            {
                return;
            }

            download.Read(response);
            string path = GetFreePath(GetDownloadFolder(), Path.GetFileName(ObjC.ToString(name)) is { Length: > 0 } file ? file : "download");
            data = new CoreWebView2DownloadStartingEventArgs(new CoreWebView2DownloadOperation(download), path);
            backend._client.DownloadStarting(data);
        });
        if (data == null || download == null)
        {
            CallCopy(answer, 0);
            return;
        }

        data.WhenCompleted(() =>
        {
            nint pool = PushPool();
            nint destination = 0;
            try
            {
                if (!data.Cancel && download.IsRunning)
                {
                    destination = download.Start(data.ResultFilePath);
                }
            }
            catch (Exception e)
            {
                Report(e);
            }

            CallCopy(answer, destination);
            if (destination == 0)
            {
                download.End(CoreWebView2DownloadState.Interrupted,
                    data.Cancel ? CoreWebView2DownloadInterruptReason.UserCanceled : CoreWebView2DownloadInterruptReason.FileFailed);
            }

            PopPool(pool);
        });
    }

    private static string GetDownloadFolder()
    {
        // An application of iOS has no folder for downloads: that of its documents, which the user may be able to see.
        string folder = OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string GetFreePath(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        for (int i = 1; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
        }

        return path;
    }

    [UnmanagedCallersOnly]
    private static void OnDownloadFinished(nint self, nint command, nint native) => Run(self, backend =>
        backend._downloads.Find(d => d.IsOf(native))?.End(CoreWebView2DownloadState.Completed, CoreWebView2DownloadInterruptReason.None));

    [UnmanagedCallersOnly]
    private static void OnDownloadFailed(nint self, nint command, nint native, nint error, nint resumeData) => Run(self, backend =>
        backend._downloads.Find(d => d.IsOf(native))?.End(CoreWebView2DownloadState.Interrupted, (long)SendNInt(error, Sel("code")) switch
        {
            -999 => CoreWebView2DownloadInterruptReason.UserCanceled, // NSURLErrorCancelled
            -1001 => CoreWebView2DownloadInterruptReason.NetworkTimeout,
            -1009 => CoreWebView2DownloadInterruptReason.NetworkDisconnected,
            <= -3000 and >= -3007 => CoreWebView2DownloadInterruptReason.FileFailed,
            _ => CoreWebView2DownloadInterruptReason.NetworkFailed,
        }));

    private void OnDownloadProgress(nint progress) => _downloads.Find(d => d.IsProgress(progress))?.OnProgress();

    private void CancelDownloads()
    {
        foreach (Download download in _downloads.ToArray())
        {
            download.Cancel(CoreWebView2DownloadInterruptReason.UserShutdown);
        }
    }

    /// <summary>A WKDownload. Its delegate is that of the web view.</summary>
    private sealed class Download : IWebViewDownload
    {
        private readonly AppleWebViewBackend _owner;
        private readonly Stopwatch _time = new();
        private nint _native, _progress;

        internal Download(AppleWebViewBackend owner, nint native)
        {
            _owner = owner;
            _native = Send(native, Sel("retain"));
            Uri = UrlToString(Send(Send(native, Sel("originalRequest")), Sel("URL"))) ?? string.Empty;
        }

        public Action<WebViewDownloadChange>? Changed { get; set; }

        public string Uri { get; private set; }

        public string ContentDisposition { get; private set; } = string.Empty;

        public string MimeType { get; private set; } = string.Empty;

        public ulong? TotalBytesToReceive { get; private set; }

        public long BytesReceived { get; private set; }

        public DateTime EstimatedEndTime { get; private set; } = DateTime.Now;

        public string ResultFilePath { get; private set; } = string.Empty;

        public CoreWebView2DownloadState State { get; private set; }

        public CoreWebView2DownloadInterruptReason InterruptReason { get; private set; }

        public bool CanResume => false;

        internal bool IsRunning => _native != 0;

        internal bool IsOf(nint native) => _native == native;

        internal bool IsProgress(nint progress) => _progress != 0 && _progress == progress;

        internal void Read(nint response)
        {
            Uri = UrlToString(Send(response, Sel("URL"))) ?? Uri;
            // What the server says: the system may tell what it guesses from the name.
            string type = GetHeader(response, "Content-Type").Split(';')[0].Trim();
            MimeType = type.Length != 0 ? type : ObjC.ToString(Send(response, Sel("MIMEType"))) ?? string.Empty;
            ContentDisposition = GetHeader(response, "Content-Disposition");
            long length = SendLong(response, Sel("expectedContentLength"));
            TotalBytesToReceive = length > 0 ? (ulong)length : null;
        }

        /// <summary>The file as an autoreleased NSURL.</summary>
        internal nint Start(string path)
        {
            ResultFilePath = path;
            File.Delete(path); // as WebView2; the system refuses to write over a file
            _progress = Send(Send(_native, Sel("progress")), Sel("retain"));
            SendVoid(_progress, Sel("addObserver:forKeyPath:options:context:"), _owner._delegate, NSString(ProgressKey), 0, 0);
            _time.Start();
            return Send(Class("NSURL"), Sel("fileURLWithPath:"), NSString(path));
        }

        internal void OnProgress()
        {
            long received = SendLong(_progress, Sel(ProgressKey));
            if (received <= BytesReceived)
            {
                return;
            }

            BytesReceived = received;
            Changed?.Invoke(WebViewDownloadChange.BytesReceived);
            if (TotalBytesToReceive is { } total && (ulong)received <= total && _native != 0)
            {
                EstimatedEndTime = DateTime.Now + _time.Elapsed * ((total - (ulong)received) / (double)received);
                Changed?.Invoke(WebViewDownloadChange.EstimatedEndTime);
            }
        }

        internal void End(CoreWebView2DownloadState state, CoreWebView2DownloadInterruptReason reason)
        {
            if (_native == 0)
            {
                return;
            }

            if (_progress != 0)
            {
                SendVoid(_progress, Sel("removeObserver:forKeyPath:"), _owner._delegate, NSString(ProgressKey));
                SendVoid(_progress, Sel("release"));
                _progress = 0;
            }

            SendVoid(_native, Sel("release"));
            _native = 0;
            _owner._downloads.Remove(this);
            (State, InterruptReason) = (state, reason);
            if (state == CoreWebView2DownloadState.Completed && File.Exists(ResultFilePath) && new FileInfo(ResultFilePath).Length is var length && length != BytesReceived)
            {
                BytesReceived = length;
                Changed?.Invoke(WebViewDownloadChange.BytesReceived);
            }

            Changed?.Invoke(WebViewDownloadChange.State);
        }

        public void Cancel()
        {
            using var pool = new Pool();
            Cancel(CoreWebView2DownloadInterruptReason.UserCanceled);
        }

        internal void Cancel(CoreWebView2DownloadInterruptReason reason)
        {
            if (_native == 0)
            {
                return;
            }

            bool hasFile = _progress != 0;
            string path = ResultFilePath;
            SendVoid(_native, Sel("cancel:"), OnceBlock((_, _) =>
            {
                if (hasFile)
                {
                    File.Delete(path);
                }
            }));
            End(CoreWebView2DownloadState.Interrupted, reason);
        }

        public void Pause() => throw new NotSupportedException("The web view of this system cannot pause a download.");

        public void Resume() => throw new NotSupportedException("The web view of this system cannot resume a download.");
    }
}
