using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;
using Microsoft.Web.WebView2.Core;
using static OpenAvalon.Web.WebView2.Core.Backends.Windows.Com;

namespace OpenAvalon.Web.WebView2.Core.Backends.Windows;

// Permissions, downloads, new windows, the requests of the page, cookies and objects of the host.
internal sealed unsafe partial class WindowsWebViewBackend
{
    private readonly List<Download> _downloads = [];

    private void ConnectFeatures()
    {
        On(_webView, Slot.AddPermissionRequested, Iid.PermissionRequested, OnPermissionRequested);
        On(_webView, Slot.AddNewWindowRequested, Iid.NewWindowRequested, OnNewWindowRequested);
        On(_webView, Slot.AddProcessFailed, Iid.ProcessFailed, args =>
        {
            var kind = (CoreWebView2ProcessFailedKind)GetInt(args, Slot.ProcessFailedGetKind);
            Report(() => _client.ProcessFailed(kind));
        });
        On(_webView, Slot.AddWindowCloseRequested, Iid.WindowCloseRequested, _ => Report(_client.WindowCloseRequested));
        On(_webView, Slot.AddWebResourceRequested, Iid.WebResourceRequested, OnWebResourceRequested);
        On(_controller, Slot.ControllerAddZoomFactorChanged, Iid.ZoomFactorChanged, _ =>
        {
            double zoomFactor = GetDouble(_controller, Slot.ControllerGetZoomFactor);
            Report(() => _client.ZoomFactorChanged(zoomFactor));
        });

        nint webView4 = Query(_webView, Iid.WebView4);
        if (webView4 != 0) // an older runtime only shows its own list of downloads
        {
            try
            {
                On(webView4, Slot.AddDownloadStarting, Iid.DownloadStarting, OnDownloadStarting);
            }
            finally
            {
                Release(ref webView4);
            }
        }
    }

    // Gives the engine the answer of the handlers, now or when they have completed their deferrals.
    private void Answer(nint args, int deferralSlot, WebViewDeferrableEventArgs data, Action<nint> apply)
    {
        if (!data.IsDeferred)
        {
            data.WhenCompleted(() => apply(args));
            return;
        }

        nint deferral = GetObject(args, deferralSlot);
        AddRef(args);
        data.WhenCompleted(() =>
        {
            try
            {
                if (_container != 0) // else the page is gone
                {
                    apply(args);
                }
            }
            finally
            {
                TryCall(deferral, Slot.DeferralComplete);
                Release(ref deferral);
                Release(ref args);
            }
        });
    }

    private void OnPermissionRequested(nint args)
    {
        var data = new CoreWebView2PermissionRequestedEventArgs(GetString(args, Slot.PermissionGetUri),
            (CoreWebView2PermissionKind)GetInt(args, Slot.PermissionGetKind), GetBool(args, Slot.PermissionGetIsUserInitiated));
        _client.PermissionRequested(data);
        Answer(args, Slot.PermissionGetDeferral, data, native =>
        {
            Put(native, Slot.PermissionPutState, (int)data.State);
            nint more = Query(native, Iid.PermissionRequestedArgs3);
            if (more != 0)
            {
                try
                {
                    Put(more, Slot.Permission2PutHandled, data.Handled);
                    Put(more, Slot.Permission3PutSavesInProfile, data.SavesInProfile);
                }
                finally
                {
                    Release(ref more);
                }
            }
        });
    }

    private void OnNewWindowRequested(nint args)
    {
        CoreWebView2WindowFeatures features;
        nint native = GetObject(args, Slot.NewWindowGetFeatures);
        try
        {
            features = new CoreWebView2WindowFeatures
            {
                HasPosition = GetBool(native, 3),
                HasSize = GetBool(native, 4),
                Left = (uint)GetInt(native, 5),
                Top = (uint)GetInt(native, 6),
                Height = (uint)GetInt(native, 7),
                Width = (uint)GetInt(native, 8),
                ShouldDisplayMenuBar = GetBool(native, 9),
                ShouldDisplayStatus = GetBool(native, 10),
                ShouldDisplayToolbar = GetBool(native, 11),
                ShouldDisplayScrollBars = GetBool(native, 12),
            };
        }
        finally
        {
            Release(ref native);
        }

        var data = new CoreWebView2NewWindowRequestedEventArgs(
            GetString(args, Slot.NewWindowGetUri), GetBool(args, Slot.NewWindowGetIsUserInitiated), features);
        _client.NewWindowRequested(data);
        Answer(args, Slot.NewWindowGetDeferral, data, answered =>
        {
            if (data.NewWindow is { } window)
            {
                if (window.AttachedBackend is not WindowsWebViewBackend { _webView: not 0 } other)
                {
                    throw new InvalidOperationException("The new window has no web view of this engine, or it is closed.");
                }

                PutObject(answered, Slot.NewWindowPutNewWindow, other._webView);
            }

            if (data.Handled || data.NewWindow != null)
            {
                Put(answered, Slot.NewWindowPutHandled, true); // else the engine opens a window of its own
            }
        });
    }

    private void OnDownloadStarting(nint args)
    {
        var download = new Download(this, GetObject(args, Slot.DownloadGetOperation));
        _downloads.Add(download);
        string path = GetString(args, Slot.DownloadGetPath);
        var data = new CoreWebView2DownloadStartingEventArgs(new CoreWebView2DownloadOperation(download), path);
        _client.DownloadStarting(data);
        Answer(args, Slot.DownloadGetDeferral, data, native =>
        {
            if (data.Cancel)
            {
                Put(native, Slot.DownloadPutCancel, true);
                return;
            }

            if (data.ResultFilePath != path)
            {
                Put(native, Slot.DownloadPutPath, data.ResultFilePath);
            }

            if (data.Handled)
            {
                Put(native, Slot.DownloadPutHandled, true);
            }
        });
    }

    public void AddRequestFilter(string uri, CoreWebView2WebResourceContext context) => PutFilter(Slot.AddWebResourceRequestedFilter, uri, context);

    public void RemoveRequestFilter(string uri, CoreWebView2WebResourceContext context) => PutFilter(Slot.RemoveWebResourceRequestedFilter, uri, context);

    private void PutFilter(int slot, string uri, CoreWebView2WebResourceContext context)
    {
        nint webView = WebView;
        fixed (char* text = uri)
        {
            Check(((delegate* unmanaged[Stdcall]<nint, char*, int, int>)Method(webView, slot))(webView, text, (int)context));
        }
    }

    private void OnWebResourceRequested(nint args)
    {
        nint native = GetObject(args, Slot.ResourceGetRequest), nativeHeaders = 0;
        string uri, method;
        Stream? content;
        List<KeyValuePair<string, string>> headers;
        try
        {
            uri = GetString(native, Slot.RequestGetUri);
            method = GetString(native, Slot.RequestGetMethod);
            content = ReadStream(GetObject(native, Slot.RequestGetContent));
            nativeHeaders = GetObject(native, Slot.RequestGetHeaders);
            headers = ReadHeaders(nativeHeaders);
        }
        finally
        {
            Release(ref nativeHeaders);
            Release(ref native);
        }

        var request = new CoreWebView2WebResourceRequest(uri, method, content, null);
        foreach ((string name, string value) in headers)
        {
            request.Headers.SetHeader(name, value);
        }

        var data = new CoreWebView2WebResourceRequestedEventArgs(request, (CoreWebView2WebResourceContext)GetInt(args, Slot.ResourceGetContext));
        _client.WebResourceRequested(data);
        Answer(args, Slot.ResourceGetDeferral, data, answered =>
        {
            if (data.Response is { } response)
            {
                Respond(answered, response);
            }
            else
            {
                Change(answered, request, uri, method, content, headers);
            }
        });
    }

    private void Respond(nint args, CoreWebView2WebResourceResponse response)
    {
        var lines = new StringBuilder();
        foreach ((string name, string value) in response.Headers)
        {
            lines.Append(name).Append(": ").Append(value).Append("\r\n");
        }

        nint stream = 0, native = 0;
        try
        {
            stream = CreateStream(response.Content);
            fixed (char* reason = response.ReasonPhrase, headers = lines.ToString())
            {
                Check(((delegate* unmanaged[Stdcall]<nint, nint, int, char*, char*, nint*, int>)Method(_environment, Slot.EnvironmentCreateResponse))(
                    _environment, stream, response.StatusCode, reason, headers, &native));
            }

            PutObject(args, Slot.ResourcePutResponse, native);
        }
        finally
        {
            Release(ref native);
            Release(ref stream);
        }
    }

    // Only what a handler has changed goes back.
    private static void Change(nint args, CoreWebView2WebResourceRequest request, string uri, string method, Stream? content, List<KeyValuePair<string, string>> headers)
    {
        nint native = GetObject(args, Slot.ResourceGetRequest), nativeHeaders = 0, stream = 0;
        try
        {
            if (request.Uri != uri)
            {
                Put(native, Slot.RequestPutUri, request.Uri);
            }

            if (request.Method != method)
            {
                Put(native, Slot.RequestPutMethod, request.Method);
            }

            if (!ReferenceEquals(request.Content, content))
            {
                stream = CreateStream(request.Content);
                PutObject(native, Slot.RequestPutContent, stream);
            }

            nativeHeaders = GetObject(native, Slot.RequestGetHeaders);
            foreach ((string name, _) in headers)
            {
                if (!request.Headers.Contains(name))
                {
                    Put(nativeHeaders, Slot.RequestHeadersRemove, name);
                }
            }

            foreach ((string name, string value) in request.Headers)
            {
                if (!headers.Contains(new(name, value)))
                {
                    fixed (char* key = name, text = value)
                    {
                        Check(((delegate* unmanaged[Stdcall]<nint, char*, char*, int>)Method(nativeHeaders, Slot.RequestHeadersSet))(nativeHeaders, key, text));
                    }
                }
            }
        }
        finally
        {
            Release(ref stream);
            Release(ref nativeHeaders);
            Release(ref native);
        }
    }

    private static List<KeyValuePair<string, string>> ReadHeaders(nint headers)
    {
        var read = new List<KeyValuePair<string, string>>();
        nint iterator = GetObject(headers, Slot.RequestHeadersGetIterator);
        try
        {
            while (GetBool(iterator, Slot.HeadersHasCurrent))
            {
                nint name = 0, value = 0;
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, nint*, int>)Method(iterator, Slot.HeadersGetCurrent))(iterator, &name, &value));
                read.Add(new(TakeString(name), TakeString(value)));
                GetInt(iterator, Slot.HeadersMoveNext);
            }
        }
        finally
        {
            Release(ref iterator);
        }

        return read;
    }

    // Reads a stream of the engine to its end, puts it back to its start and releases it.
    private static MemoryStream? ReadStream(nint stream)
    {
        if (stream == 0)
        {
            return null;
        }

        try
        {
            var read = new MemoryStream();
            byte[] buffer = new byte[16384];
            fixed (byte* bytes = buffer)
            {
                while (true)
                {
                    uint count = 0;
                    Check(((delegate* unmanaged[Stdcall]<nint, byte*, uint, uint*, int>)Method(stream, 3))(stream, bytes, (uint)buffer.Length, &count));
                    if (count == 0)
                    {
                        break;
                    }

                    read.Write(buffer, 0, (int)count);
                }
            }

            _ = ((delegate* unmanaged[Stdcall]<nint, long, uint, ulong*, int>)Method(stream, 5))(stream, 0, 0, null); // some cannot seek
            read.Position = 0;
            return read;
        }
        finally
        {
            Release(ref stream);
        }
    }

    // A stream of COM with what is left of the content, to release; 0 for none.
    private static nint CreateStream(Stream? content)
    {
        if (content == null)
        {
            return 0;
        }

        using var copy = new MemoryStream();
        content.CopyTo(copy);
        return CreateStream(copy.GetBuffer().AsSpan(0, (int)copy.Length));
    }

    private static nint CreateStream(ReadOnlySpan<byte> content)
    {
        fixed (byte* bytes = content)
        {
            nint stream = SHCreateMemStream(bytes, (uint)content.Length); // copies
            return stream != 0 ? stream : throw new OutOfMemoryException();
        }
    }

    [RequiresUnreferencedCode("The members of the object are found by reflection.")]
    public void AddHostObject(string name, object value)
    {
        nint webView = WebView, dispatch = HostObject.Create(value);
        try
        {
            ComVariant variant = ComVariant.CreateRaw(VarEnum.VT_DISPATCH, dispatch); // the reference stays ours
            fixed (char* text = name)
            {
                Check(((delegate* unmanaged[Stdcall]<nint, char*, ComVariant*, int>)Method(webView, Slot.AddHostObject))(webView, text, &variant));
            }
        }
        finally
        {
            Release(ref dispatch);
        }
    }

    public void RemoveHostObject(string name) => Put(WebView, Slot.RemoveHostObject, name);

    public IWebViewCookies Cookies
    {
        get
        {
            _ = WebView;
            return new CookieStore(this);
        }
    }

    /// <summary>The cookies, through the manager of the web view.</summary>
    private sealed class CookieStore(WindowsWebViewBackend owner) : IWebViewCookies
    {
        public Task<List<CoreWebView2Cookie>> GetAsync(string? uri)
        {
            var answer = new TaskCompletionSource<List<CoreWebView2Cookie>>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Fail(Exception e) => answer.TrySetException(e);
            owner._closing += Fail;
            nint manager = GetObject(owner.WebView, Slot.GetCookieManager);
            nint handler = ComCallback.Create(Iid.GetCookiesCompleted, (hr, list) =>
            {
                owner._closing -= Fail;
                try
                {
                    Check((int)hr);
                    answer.TrySetResult(Read(list));
                }
                catch (Exception e)
                {
                    answer.TrySetException(e);
                }

                return Ok;
            });
            try
            {
                fixed (char* text = uri)
                {
                    Check(((delegate* unmanaged[Stdcall]<nint, char*, nint, int>)Method(manager, Slot.CookiesGet))(manager, text, handler));
                }
            }
            catch
            {
                owner._closing -= Fail;
                throw;
            }
            finally
            {
                Release(ref handler);
                Release(ref manager);
            }

            return answer.Task;
        }

        private static List<CoreWebView2Cookie> Read(nint list)
        {
            var cookies = new List<CoreWebView2Cookie>();
            uint count = (uint)GetInt(list, 3);
            for (uint i = 0; i < count; i++)
            {
                nint cookie = 0;
                Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Method(list, 4))(list, i, &cookie));
                try
                {
                    double expires = GetDouble(cookie, Slot.CookieGetExpires);
                    cookies.Add(new CoreWebView2Cookie(GetString(cookie, Slot.CookieGetName), GetString(cookie, Slot.CookieGetValue),
                        GetString(cookie, Slot.CookieGetDomain), GetString(cookie, Slot.CookieGetPath))
                    {
                        Expires = expires < 0 ? DateTime.MinValue : DateTime.UnixEpoch.AddSeconds(expires).ToLocalTime(),
                        IsHttpOnly = GetBool(cookie, Slot.CookieGetIsHttpOnly),
                        IsSecure = GetBool(cookie, Slot.CookieGetIsSecure),
                        SameSite = (CoreWebView2CookieSameSiteKind)GetInt(cookie, Slot.CookieGetSameSite),
                    });
                }
                finally
                {
                    Release(ref cookie);
                }
            }

            return cookies;
        }

        public void Set(CoreWebView2Cookie cookie)
        {
            nint manager = GetObject(owner.WebView, Slot.GetCookieManager), native = 0;
            try
            {
                fixed (char* name = cookie.Name, value = cookie.Value, domain = cookie.Domain, path = cookie.Path)
                {
                    Check(((delegate* unmanaged[Stdcall]<nint, char*, char*, char*, char*, nint*, int>)Method(manager, Slot.CookiesCreate))(
                        manager, name, value, domain, path, &native));
                }

                double expires = cookie.IsSession ? -1 : (cookie.Expires.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds;
                Check(((delegate* unmanaged[Stdcall]<nint, double, int>)Method(native, Slot.CookiePutExpires))(native, expires));
                Put(native, Slot.CookiePutIsHttpOnly, cookie.IsHttpOnly);
                Put(native, Slot.CookiePutIsSecure, cookie.IsSecure);
                Put(native, Slot.CookiePutSameSite, (int)cookie.SameSite);
                PutObject(manager, Slot.CookiesSet, native);
            }
            finally
            {
                Release(ref native);
                Release(ref manager);
            }
        }

        public void Delete(string name, string? uri)
        {
            nint manager = GetObject(owner.WebView, Slot.GetCookieManager);
            try
            {
                fixed (char* key = name, address = uri)
                {
                    Check(((delegate* unmanaged[Stdcall]<nint, char*, char*, int>)Method(manager, Slot.CookiesDelete))(manager, key, address));
                }
            }
            finally
            {
                Release(ref manager);
            }
        }

        public void Delete(string name, string? domain, string? path)
        {
            nint manager = GetObject(owner.WebView, Slot.GetCookieManager);
            try
            {
                fixed (char* key = name, host = domain, folder = path)
                {
                    Check(((delegate* unmanaged[Stdcall]<nint, char*, char*, char*, int>)Method(manager, Slot.CookiesDeleteInPath))(manager, key, host, folder));
                }
            }
            finally
            {
                Release(ref manager);
            }
        }

        public void DeleteAll()
        {
            nint manager = GetObject(owner.WebView, Slot.GetCookieManager);
            try
            {
                Call(manager, Slot.CookiesDeleteAll);
            }
            finally
            {
                Release(ref manager);
            }
        }
    }

    /// <summary>A download of the engine. After the web view is closed it tells what it was then.</summary>
    private sealed class Download : IWebViewDownload
    {
        private readonly WindowsWebViewBackend _owner;
        private nint _operation;
        private (ulong? Total, long Received, DateTime End, string Path, CoreWebView2DownloadState State, CoreWebView2DownloadInterruptReason Reason) _last;

        internal Download(WindowsWebViewBackend owner, nint operation)
        {
            _owner = owner;
            _operation = operation;
            Uri = GetString(operation, 9);
            ContentDisposition = GetString(operation, 10);
            MimeType = GetString(operation, 11);
            On(3, Iid.BytesReceivedChanged, WebViewDownloadChange.BytesReceived);
            On(5, Iid.EstimatedEndTimeChanged, WebViewDownloadChange.EstimatedEndTime);
            On(7, Iid.StateChanged, WebViewDownloadChange.State);
        }

        private void On(int slot, in Guid iid, WebViewDownloadChange change) =>
            _owner.On(_operation, slot, iid, _ => _owner.Report(() => Changed?.Invoke(change)));

        public Action<WebViewDownloadChange>? Changed { get; set; }

        public string Uri { get; }

        public string ContentDisposition { get; }

        public string MimeType { get; }

        public ulong? TotalBytesToReceive => _operation == 0 ? _last.Total : (long)GetULong(_operation, 12) is var total and > 0 ? (ulong)total : null;

        public long BytesReceived => _operation == 0 ? _last.Received : (long)GetULong(_operation, 13);

        public DateTime EstimatedEndTime => _operation == 0 ? _last.End
            : DateTime.TryParse(GetString(_operation, 14), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime end) ? end : default;

        public string ResultFilePath => _operation == 0 ? _last.Path : GetString(_operation, 15);

        public CoreWebView2DownloadState State => _operation == 0 ? _last.State : (CoreWebView2DownloadState)GetInt(_operation, 16);

        public CoreWebView2DownloadInterruptReason InterruptReason => _operation == 0 ? _last.Reason : (CoreWebView2DownloadInterruptReason)GetInt(_operation, 17);

        public bool CanResume => _operation != 0 && GetBool(_operation, 21);

        public void Cancel() => Call(Operation, 18);

        public void Pause() => Call(Operation, 19);

        public void Resume() => Call(Operation, 20);

        private nint Operation => _operation != 0 ? _operation : throw new InvalidOperationException("The web view of the download is closed.");

        internal void Close()
        {
            if (_operation != 0)
            {
                try
                {
                    _last = (TotalBytesToReceive, BytesReceived, EstimatedEndTime, ResultFilePath, State, InterruptReason);
                }
                catch (Exception e) when (e is COMException or InvalidOperationException)
                {
                    _last = (null, 0, default, string.Empty, CoreWebView2DownloadState.Interrupted, CoreWebView2DownloadInterruptReason.UserShutdown);
                }

                Release(ref _operation);
            }
        }
    }
}
