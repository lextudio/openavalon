// The rest of WebView2 on Android (OpenAvalon.WebView2.Android.cs): objects of the host, cookies, requests, permissions, downloads,
// new windows and the end of the page's process.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Webkit;
using Microsoft.Web.WebView2.Core;
using OpenAvalon.Web.WebView2.Core.Backends;
using AndroidWebView = Android.Webkit.WebView;
using DocumentStartScript = LibreWPF.Hosting.LibreWpfAndroidWebViewService.DocumentStartScript;

namespace LibreWPF.Hosting;

internal sealed partial class OpenAvalonAndroidWebViewBackend
{
    // How the texts of the bridge begin that are no messages of the page: those begin with its address.
    private const string HostMark = "!host:", WindowMark = "!window:";

    private readonly WebViewHostObjects _hostObjects = new();
    private readonly List<Download> _downloads = [];
    private CoreWebView2Settings? _settings;
    private string? _endedUrl; // of the page whose process has ended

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

    // A script that waits (ScriptBridge.GetAskFunction).
    private string? OnHostCall(string text, string? request)
    {
        if (_view == null || request == null) return null;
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

    public IWebViewCookies Cookies
    {
        get
        {
            _ = View;
            return new CookieStore();
        }
    }

    /// <summary>The cookies of all web views of the application. Android gives those of one address only.</summary>
    private sealed class CookieStore : IWebViewCookies
    {
        private static CookieManager Native => CookieManager.Instance!;

        public Task<List<CoreWebView2Cookie>> GetAsync(string? uri) => Task.FromResult(Get(uri ??
            throw new NotSupportedException("Android gives only the cookies of an address, not all.")));

        private static List<CoreWebView2Cookie> Get(string uri)
        {
            var address = new Uri(uri, UriKind.Absolute);
            // An older WebView tells names and values only.
            IEnumerable<string> headers = DocumentStartScript.GetCookies(uri) ??
                (IEnumerable<string>)(Native.GetCookie(uri) ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return [.. headers.Select(header => Read(header, address.Host))];
        }

        private static CoreWebView2Cookie Read(string header, string host)
        {
            string[] parts = header.Split(';', StringSplitOptions.TrimEntries);
            int equals = parts[0].IndexOf('=');
            string domain = host, path = "/";
            var expires = DateTime.MinValue;
            bool isHttpOnly = false, isSecure = false;
            var sameSite = CoreWebView2CookieSameSiteKind.None;
            foreach (string part in parts.AsSpan(1))
            {
                int end = part.IndexOf('=');
                string name = (end < 0 ? part : part[..end]).ToLowerInvariant(), value = end < 0 ? string.Empty : part[(end + 1)..];
                switch (name)
                {
                    case "domain" when value.Length != 0: domain = value.StartsWith('.') || value == host ? value : "." + value; break;
                    case "path" when value.Length != 0: path = value; break;
                    case "expires" when DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset time): expires = time.LocalDateTime; break;
                    case "httponly": isHttpOnly = true; break;
                    case "secure": isSecure = true; break;
                    case "samesite": sameSite = value.ToLowerInvariant() switch { "strict" => CoreWebView2CookieSameSiteKind.Strict, "lax" => CoreWebView2CookieSameSiteKind.Lax, _ => sameSite }; break;
                }
            }
            return new CoreWebView2Cookie(equals < 0 ? string.Empty : parts[0][..equals], parts[0][(equals + 1)..], domain, path)
            {
                Expires = expires,
                IsHttpOnly = isHttpOnly,
                IsSecure = isSecure,
                SameSite = sameSite,
            };
        }

        public void Set(CoreWebView2Cookie cookie) => Set(cookie, cookie.IsSession ? null : cookie.Expires);

        private static void Set(CoreWebView2Cookie cookie, DateTime? expires)
        {
            string path = cookie.Path.Length == 0 ? "/" : cookie.Path;
            var header = new StringBuilder(cookie.Name).Append('=').Append(cookie.Value).Append("; Path=").Append(path);
            if (cookie.Domain.StartsWith('.')) header.Append("; Domain=").Append(cookie.Domain); // else for this host only
            if (expires is { } time) header.Append("; Expires=").Append(time.ToUniversalTime().ToString("R", CultureInfo.InvariantCulture));
            if (cookie.IsHttpOnly) header.Append("; HttpOnly");
            if (cookie.IsSecure) header.Append("; Secure");
            if (cookie.SameSite != CoreWebView2CookieSameSiteKind.None) header.Append("; SameSite=").Append(cookie.SameSite);
            else if (cookie.IsSecure) header.Append("; SameSite=None"); // refused without Secure
            Native.SetCookie($"{(cookie.IsSecure ? "https" : "http")}://{cookie.Domain.TrimStart('.')}{path}", header.ToString());
        }

        private static void Expire(CoreWebView2Cookie cookie) => Set(cookie, DateTime.UnixEpoch);

        public void Delete(string name, string? uri)
        {
            if (string.IsNullOrEmpty(uri)) throw new NotSupportedException("Android deletes only the cookies of an address, or all.");
            foreach (CoreWebView2Cookie cookie in Get(uri))
                if (cookie.Name == name) Expire(cookie);
        }

        public void Delete(string name, string? domain, string? path)
        {
            if (string.IsNullOrEmpty(domain)) throw new NotSupportedException("Android deletes only the cookies of a domain, or all.");
            foreach (string scheme in new[] { "http", "https" })
                foreach (CoreWebView2Cookie cookie in Get($"{scheme}://{domain.TrimStart('.')}{(string.IsNullOrEmpty(path) ? "/" : path)}"))
                    if (cookie.Name == name && cookie.Domain.Equals(domain, StringComparison.OrdinalIgnoreCase) && (string.IsNullOrEmpty(path) || cookie.Path == path)) Expire(cookie);
        }

        public void DeleteAll() => Native.RemoveAllCookies(null);
    }

    // ---- Requests

    private volatile (string Uri, CoreWebView2WebResourceContext Context)[] _filters = [];

    public void AddRequestFilter(string uri, CoreWebView2WebResourceContext context)
    {
        _ = View;
        if (context is not (CoreWebView2WebResourceContext.All or CoreWebView2WebResourceContext.Document or CoreWebView2WebResourceContext.Stylesheet or CoreWebView2WebResourceContext.Image))
            throw new NotSupportedException("Android does not tell what a page loads something as, except documents, style sheets and images. Use CoreWebView2WebResourceContext.All.");
        _filters = [.. _filters, (uri, context)];
    }

    public void RemoveRequestFilter(string uri, CoreWebView2WebResourceContext context)
    {
        _ = View;
        int index = Array.IndexOf(_filters, (uri, context));
        if (index >= 0) _filters = [.. _filters.Where((_, i) => i != index)];
    }

    // On a thread of the WebView, which waits for the handlers on the main thread.
    private WebResourceResponse? OnRequest(IWebResourceRequest native)
    {
        (string Uri, CoreWebView2WebResourceContext Context)[] filters = _filters;
        if (filters.Length == 0 || native.Url?.ToString() is not { } uri) return null;
        IDictionary<string, string> headers = native.RequestHeaders ?? new Dictionary<string, string>();
        string accept = headers.FirstOrDefault(header => header.Key.Equals("Accept", StringComparison.OrdinalIgnoreCase)).Value ?? string.Empty;
        CoreWebView2WebResourceContext context = native.IsForMainFrame || accept.StartsWith("text/html", StringComparison.Ordinal) ? CoreWebView2WebResourceContext.Document
            : accept.StartsWith("text/css", StringComparison.Ordinal) ? CoreWebView2WebResourceContext.Stylesheet
            : accept.StartsWith("image/", StringComparison.Ordinal) ? CoreWebView2WebResourceContext.Image
            : CoreWebView2WebResourceContext.Other;
        if (!filters.Any(filter => (filter.Context == CoreWebView2WebResourceContext.All || filter.Context == context) && Matches(filter.Uri, uri))) return null;

        string method = native.Method ?? "GET";
        var answer = new TaskCompletionSource<WebResourceResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _handler.Post(() =>
        {
            var request = new CoreWebView2WebResourceRequest(uri, method, null, null);
            foreach ((string name, string value) in headers) request.Headers.SetHeader(name, value);
            var data = new CoreWebView2WebResourceRequestedEventArgs(request, context);
            Guard(() => _client.WebResourceRequested(data));
            data.WhenCompleted(() =>
            {
                WebResourceResponse? response = null;
                try
                {
                    response = Create(data.Response);
                    if (response == null && (request.Uri != uri || request.Method != method || request.Content != null || request.Headers.Count() != headers.Count ||
                        request.Headers.Any(header => !headers.TryGetValue(header.Key, out string? value) || value != header.Value)))
                        Android.Util.Log.Warn("LibreWPF", "WebView2: Android can answer the request in place of the server, but not change it: " + uri);
                }
                catch (Exception e)
                {
                    LibreWpfAndroidWebViewService.Report(e);
                }
                answer.TrySetResult(response);
            });
        });
        return answer.Task.GetAwaiter().GetResult();
    }

    private static bool Matches(string pattern, string text)
    {
        int p = 0, t = 0, star = -1, from = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && pattern[p] == '*') (star, from) = (p++, t);
            else if (p < pattern.Length && (pattern[p] == '?' || char.ToLowerInvariant(pattern[p]) == char.ToLowerInvariant(text[t]))) (p, t) = (p + 1, t + 1);
            else if (star >= 0) (p, t) = (star + 1, ++from);
            else return false;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }

    private static WebResourceResponse? Create(CoreWebView2WebResourceResponse? response)
    {
        if (response == null) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, string value) in response.Headers) headers[name] = headers.TryGetValue(name, out string? before) ? before + ", " + value : value;
        string type = headers.GetValueOrDefault("Content-Type") ?? "text/plain";
        string? charset = type.Split(';').Skip(1).Select(part => part.Trim()).FirstOrDefault(part => part.StartsWith("charset=", StringComparison.OrdinalIgnoreCase))?["charset=".Length..].Trim('"');
        var content = new MemoryStream(); // read on another thread, after the handler may have closed its own
        response.Content?.CopyTo(content);
        content.Position = 0;
        return new WebResourceResponse(type.Split(';')[0].Trim(), charset, response.StatusCode, response.ReasonPhrase.Length == 0 ? "OK" : response.ReasonPhrase, headers, content);
    }

    // ---- Permissions

    private void OnPermissionRequest(PermissionRequest native)
    {
        string[] resources = native.GetResources() ?? [];
        var questions = new List<(string Resource, CoreWebView2PermissionRequestedEventArgs Data)>();
        foreach (string resource in resources)
        {
            var data = new CoreWebView2PermissionRequestedEventArgs(native.Origin?.ToString() ?? string.Empty,
                resource == PermissionRequest.ResourceAudioCapture ? CoreWebView2PermissionKind.Microphone
                : resource == PermissionRequest.ResourceVideoCapture ? CoreWebView2PermissionKind.Camera
                : resource == PermissionRequest.ResourceMidiSysex ? CoreWebView2PermissionKind.MidiSystemExclusiveMessages
                : CoreWebView2PermissionKind.UnknownPermission, isUserInitiated: false); // Android does not tell
            questions.Add((resource, data));
            Guard(() => _client.PermissionRequested(data));
        }
        if (questions.Count == 0) native.Deny();
        int open = questions.Count;
        foreach ((_, CoreWebView2PermissionRequestedEventArgs data) in questions)
            data.WhenCompleted(() =>
            {
                if (--open != 0) return;
                string[] granted = [.. questions.Where(q => q.Data.State == CoreWebView2PermissionState.Allow).Select(q => q.Resource)];
                if (granted.Length == 0) native.Deny();
                else native.Grant(granted);
            });
    }

    private void OnPlaceRequest(string origin, GeolocationPermissions.ICallback callback)
    {
        var data = new CoreWebView2PermissionRequestedEventArgs(origin, CoreWebView2PermissionKind.Geolocation, isUserInitiated: false);
        Guard(() => _client.PermissionRequested(data));
        data.WhenCompleted(() => callback.Invoke(origin, data.State == CoreWebView2PermissionState.Allow,
            data.SavesInProfile && data.State != CoreWebView2PermissionState.Default));
    }

    // ---- New windows

    private (string Url, string Features, long Time)? _announced;

    // A script is about to call window.open. No window comes of it when it has a name that is in use.
    private void OnWindowAnnounced(string text)
    {
        int end = text.IndexOf('\n');
        _announced = (text[..end], text[(end + 1)..], System.Environment.TickCount64);
    }

    private void OnCreateWindow(AndroidWebView view, Message answer, bool isUserGesture)
    {
        void Answer(AndroidWebView? window)
        {
            answer.Obj!.JavaCast<AndroidWebView.WebViewTransport>()!.WebView = window;
            answer.SendToTarget();
        }

        var announced = _announced;
        _announced = null;
        if (announced is not { } opened || System.Environment.TickCount64 - opened.Time > 2000)
        {
            // Of a link or a form: Android tells the address only to the view of the new window.
            var window = new AndroidWebView(view.Context!);
            window.SetWebViewClient(new NewWindowClient(this, isUserGesture));
            Answer(window);
            return;
        }

        var data = new CoreWebView2NewWindowRequestedEventArgs(opened.Url, isUserGesture, GetFeatures(opened.Features));
        Guard(() => _client.NewWindowRequested(data));
        data.WhenCompleted(() =>
        {
            OpenAvalonAndroidWebViewBackend? other = null;
            try
            {
                if (data.NewWindow != null) other = GetNewWindow(data.NewWindow);
                else if (!data.Handled && isUserGesture && Android.Net.Uri.Parse(opened.Url) is { } address) LibreWpfAndroidWebViewService.OpenExternally(address);
            }
            finally
            {
                if (other != null) other._hasDocument = true; // an empty one, until the page has loaded
                Answer(other?._view); // null: no window
            }
        });
    }

    private static OpenAvalonAndroidWebViewBackend GetNewWindow(CoreWebView2 window) =>
        WebViewBackends.GetBackend(window) is not OpenAvalonAndroidWebViewBackend { _view: not null } other ? throw new InvalidOperationException("The new window has no web view of this engine, or it is closed.")
        : other._lastId != 0 ? throw new InvalidOperationException("The web view of a new window must not have navigated.")
        : other;

    private static CoreWebView2WindowFeatures GetFeatures(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = part.IndexOf('=');
            values[equals < 0 ? part : part[..equals]] = equals < 0 ? "1" : part[(equals + 1)..];
        }
        uint? Number(string name, string other) => uint.TryParse(values.GetValueOrDefault(name) ?? values.GetValueOrDefault(other), CultureInfo.InvariantCulture, out uint number) ? number : null;
        bool Flag(string name) => values.GetValueOrDefault(name) is "1" or "yes" or "true";
        uint? left = Number("left", "screenX"), top = Number("top", "screenY"), width = Number("width", "innerWidth"), height = Number("height", "innerHeight");
        return new CoreWebView2WindowFeatures
        {
            HasPosition = left != null && top != null,
            HasSize = width != null && height != null,
            Left = left ?? 0,
            Top = top ?? 0,
            Width = width ?? 0,
            Height = height ?? 0,
            ShouldDisplayMenuBar = Flag("menubar"),
            ShouldDisplayStatus = Flag("status"),
            ShouldDisplayToolbar = Flag("toolbar"),
            ShouldDisplayScrollBars = Flag("scrollbars"),
        };
    }

    private sealed class NewWindowClient(OpenAvalonAndroidWebViewBackend owner, bool isUserGesture) : WebViewClient
    {
        private bool _isDone;

        public override bool ShouldOverrideUrlLoading(AndroidWebView? view, IWebResourceRequest? request)
        {
            End(view, request?.Url);
            return true;
        }

        // A form that is posted comes here only. What it posts is lost.
        public override void OnPageStarted(AndroidWebView? view, string? url, Android.Graphics.Bitmap? favicon)
        {
            if (url != null && url != BlankPage) End(view, Android.Net.Uri.Parse(url));
        }

        // Else the system ends the application.
        public override bool OnRenderProcessGone(AndroidWebView? view, RenderProcessGoneDetail? detail)
        {
            End(view, null);
            return true;
        }

        private void End(AndroidWebView? view, Android.Net.Uri? address)
        {
            if (_isDone || view == null) return;
            _isDone = true;
            view.StopLoading();
            owner._handler.Post(view.Destroy); // View.Post waits until the view is in a window, which this one never is
            if (address != null) owner.Guard(() => Ask(address));
        }

        private void Ask(Android.Net.Uri address)
        {
            var data = new CoreWebView2NewWindowRequestedEventArgs(address.ToString()!, isUserGesture, new CoreWebView2WindowFeatures());
            owner.Guard(() => owner._client.NewWindowRequested(data));
            data.WhenCompleted(() =>
            {
                if (data.NewWindow != null) GetNewWindow(data.NewWindow).Navigate(data.Uri); // the two pages do not know each other
                else if (!data.Handled && isUserGesture) LibreWpfAndroidWebViewService.OpenExternally(address);
            });
        }
    }

    // ---- The process of the page

    // Its web view is of no more use. Another one takes its place, so that Reload helps, as with WebView2.
    private void OnProcessEnded()
    {
        AndroidWebView ended = View;
        foreach ((_, Java.Lang.Object? handle) in _documentScripts.Values) handle?.Dispose();
        _clip.RemoveView(ended);
        _endedUrl = Source;
        _hasDocument = false;
        _request++;
        ended.Destroy();
        AndroidWebView view = CreateView();
        foreach ((string id, (string script, _)) in _documentScripts.ToArray()) _documentScripts[id] = (script, DocumentStartScript.Add(view, script));
        _clip.AddView(view);
        if (_settings != null) ApplySettings(_settings);
        Layout();
        foreach (ulong id in new[] { _activeId, _pendingId })
            if (id != 0) _client.NavigationCompleted(id, false, 0, CoreWebView2WebErrorStatus.UnexpectedError);
        (_activeId, _pendingId) = (0, 0);
        _client.ProcessFailed(CoreWebView2ProcessFailedKind.RenderProcessExited);
    }

    // ---- Downloads

    private void CancelDownloads()
    {
        foreach (Download download in _downloads.ToArray()) download.Cancel(CoreWebView2DownloadInterruptReason.UserShutdown);
    }

    // Android only tells that the server has sent a file: the application asks for it again.
    private sealed class DownloadStarter(OpenAvalonAndroidWebViewBackend owner) : Java.Lang.Object, IDownloadListener
    {
        public void OnDownloadStart(string? url, string? userAgent, string? contentDisposition, string? mimetype, long contentLength) => owner.Guard(() =>
        {
            owner.Cancel(ref owner._pendingId); // the page stays
            if (url == null || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                Android.Util.Log.Warn("LibreWPF", "WebView2: a file that a page has made itself (blob:, data:) cannot be downloaded.");
                return;
            }
            var download = new Download(owner, url, contentDisposition ?? string.Empty, mimetype ?? string.Empty, contentLength);
            string folder = (Android.App.Application.Context.GetExternalFilesDir(Android.OS.Environment.DirectoryDownloads) ?? Android.App.Application.Context.FilesDir!).AbsolutePath;
            string name = URLUtil.GuessFileName(url, contentDisposition, mimetype) ?? "download", path = Path.Combine(folder, name);
            for (int i = 1; File.Exists(path); i++) path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
            var data = new CoreWebView2DownloadStartingEventArgs(new CoreWebView2DownloadOperation(download), path);
            owner._downloads.Add(download);
            owner.Guard(() => owner._client.DownloadStarting(data));
            data.WhenCompleted(() =>
            {
                if (data.Cancel) download.Cancel();
                else download.Start(data.ResultFilePath, userAgent, owner.Source);
            });
        });
    }

    private sealed class Download(OpenAvalonAndroidWebViewBackend owner, string uri, string contentDisposition, string mimeType, long length) : IWebViewDownload
    {
        private static readonly HttpClient s_client = new(new HttpClientHandler { UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };

        private readonly CancellationTokenSource _cancelled = new();
        private readonly Stopwatch _time = new();

        public Action<WebViewDownloadChange>? Changed { get; set; }

        public string Uri => uri;

        public string ContentDisposition => contentDisposition;

        public string MimeType => mimeType;

        public ulong? TotalBytesToReceive { get; private set; } = length > 0 ? (ulong)length : null;

        public long BytesReceived { get; private set; }

        public DateTime EstimatedEndTime { get; private set; } = DateTime.Now;

        public string ResultFilePath { get; private set; } = string.Empty;

        public CoreWebView2DownloadState State { get; private set; }

        public CoreWebView2DownloadInterruptReason InterruptReason { get; private set; }

        public bool CanResume => false;

        internal async void Start(string path, string? userAgent, string page)
        {
            if (State != CoreWebView2DownloadState.InProgress) return; // cancelled, or the web view is closed
            ResultFilePath = path;
            var reason = CoreWebView2DownloadInterruptReason.NetworkFailed;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                if (CookieManager.Instance!.GetCookie(uri) is { Length: > 0 } cookies) request.Headers.TryAddWithoutValidation("Cookie", cookies);
                if (!string.IsNullOrEmpty(userAgent)) request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
                if (page.StartsWith("http", StringComparison.OrdinalIgnoreCase) && Origin(page) == Origin(uri)) request.Headers.Referrer = new Uri(page.Split('#')[0]);
                _time.Start();
                using HttpResponseMessage response = await s_client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, _cancelled.Token);
                if (!response.IsSuccessStatusCode)
                {
                    reason = (int)response.StatusCode switch
                    {
                        401 => CoreWebView2DownloadInterruptReason.ServerUnauthorized,
                        403 => CoreWebView2DownloadInterruptReason.ServerForbidden,
                        404 => CoreWebView2DownloadInterruptReason.ServerBadContent,
                        _ => CoreWebView2DownloadInterruptReason.ServerFailed,
                    };
                    End(CoreWebView2DownloadState.Interrupted, reason);
                    return;
                }
                if (response.Content.Headers.ContentLength is > 0 and var known) TotalBytesToReceive = (ulong)known;
                using Stream content = await response.Content.ReadAsStreamAsync(_cancelled.Token);
                reason = CoreWebView2DownloadInterruptReason.FileFailed;
                await using (var file = new FileStream(path, FileMode.Create, System.IO.FileAccess.Write, FileShare.Read, 1, useAsync: true))
                {
                    byte[] buffer = new byte[65536];
                    while (true)
                    {
                        reason = CoreWebView2DownloadInterruptReason.NetworkFailed;
                        int count = await content.ReadAsync(buffer, _cancelled.Token);
                        if (count == 0) break;
                        reason = CoreWebView2DownloadInterruptReason.FileFailed;
                        await file.WriteAsync(buffer.AsMemory(0, count), _cancelled.Token);
                        OnProgress(count);
                    }
                }
                End(CoreWebView2DownloadState.Completed, CoreWebView2DownloadInterruptReason.None);
            }
            catch (Exception e) when (e is IOException or HttpRequestException or System.OperationCanceledException or UnauthorizedAccessException or Java.Lang.Throwable)
            {
                if (_cancelled.IsCancellationRequested) TryDelete(path);
                else LibreWpfAndroidWebViewService.Report(e);
                End(CoreWebView2DownloadState.Interrupted, reason);
            }
        }

        private static string Origin(string address) => new Uri(address).GetLeftPart(UriPartial.Authority);

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LibreWpfAndroidWebViewService.Report(e);
            }
        }

        private void OnProgress(int count)
        {
            BytesReceived += count;
            Raise(WebViewDownloadChange.BytesReceived);
            if (TotalBytesToReceive is not { } total || (ulong)BytesReceived > total) return;
            EstimatedEndTime = DateTime.Now + _time.Elapsed * ((total - (ulong)BytesReceived) / (double)BytesReceived);
            Raise(WebViewDownloadChange.EstimatedEndTime);
        }

        private void End(CoreWebView2DownloadState state, CoreWebView2DownloadInterruptReason reason)
        {
            if (State != CoreWebView2DownloadState.InProgress) return;
            owner._downloads.Remove(this);
            (State, InterruptReason) = (state, reason);
            Raise(WebViewDownloadChange.State);
        }

        private void Raise(WebViewDownloadChange change)
        {
            try
            {
                Changed?.Invoke(change);
            }
            catch (Exception e)
            {
                LibreWpfAndroidWebViewService.Report(e);
            }
        }

        public void Cancel() => Cancel(CoreWebView2DownloadInterruptReason.UserCanceled);

        internal void Cancel(CoreWebView2DownloadInterruptReason reason)
        {
            _cancelled.Cancel();
            End(CoreWebView2DownloadState.Interrupted, reason);
        }

        public void Pause() => throw new NotSupportedException("A download cannot be paused on Android.");

        public void Resume() => throw new NotSupportedException("A download cannot be resumed on Android.");
    }
}
