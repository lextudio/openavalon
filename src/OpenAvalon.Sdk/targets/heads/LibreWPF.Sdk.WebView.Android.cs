// Web pages on Android, compiled with the Android entry point (LibreWPF.Sdk.Entry.Android.cs), which registers the service:
// WebBrowser shows them in Android's WebView, a view above the surface that WPF draws into. It is source in the app because
// ProGPU.Wpf, which has the web view of the other systems, is not built against the Android SDK.
#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Android.Content;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using ProGPU.Wpf.Interop;
using AndroidWebView = Android.Webkit.WebView;

namespace LibreWPF.Hosting;

internal sealed class LibreWpfAndroidWebViewService : IPortableWebViewService
{
    private static readonly LibreWpfAndroidWebViewService s_default = new();

    internal static void EnsureRegistered() => PortableWpfServiceRegistry.EnsureWebView(s_default);

    public IPortableWebView? Create(IPortableWebViewClient client, string documentScript) =>
        Looper.MyLooper() == Looper.MainLooper ? new WebView(client, documentScript) : null;

    internal static void Report(Exception e) => Android.Util.Log.Error("LibreWPF", "WebBrowser: " + e);

    // For the links of a page in a WebBrowser, and for Hyperlinks. False: no app takes it.
    internal static bool OpenExternally(Android.Net.Uri address)
    {
        // A link must not reach a component of the application or a file through another scheme.
        if (address.Scheme?.ToLowerInvariant() is null or "intent" or "file" or "content" or "javascript" or "android-app") return false;
        try
        {
            var intent = new Intent(Intent.ActionView, address);
            intent.AddCategory(Intent.CategoryBrowsable);
            intent.AddFlags(ActivityFlags.NewTask);
            Android.App.Application.Context.StartActivity(intent);
            return true;
        }
        catch (Exception e) when (e is ActivityNotFoundException or Java.Lang.SecurityException)
        {
            Report(e);
            return false;
        }
    }

    private sealed class WebView : IPortableWebView
    {
        private readonly IPortableWebViewClient _client;
        // The view outlives an activity that Android recreates, and its dialogs and lists need the activity that shows it.
        private readonly MutableContextWrapper _context = new(Android.App.Application.Context);
        private readonly Handler _handler = new(Looper.MainLooper!);
        private readonly ScriptBridge _bridge;
        private readonly string? _lateDocumentScript; // where the system cannot run a script before those of the page
        private AndroidWebView? _view;
        private View? _parent;
        private int _navigation;
        // What the client has allowed and Android has not started to show, and what was stopped before that: it may start all the same.
        private readonly List<string> _allowed = [], _stopped = [];
        private bool _isLoading, _restoreCache;
        private string? _url;

        internal WebView(IPortableWebViewClient client, string documentScript)
        {
            _client = client;
            _view = new AndroidWebView(_context);
            WebSettings settings = _view.Settings!;
            settings.JavaScriptEnabled = true;
            settings.DomStorageEnabled = true;
            settings.UseWideViewPort = settings.LoadWithOverviewMode = true; // pages made for a desktop are fitted
            settings.BuiltInZoomControls = true;
            settings.DisplayZoomControls = false;
            settings.SetSupportMultipleWindows(true); // for OnCreateWindow
            _view.SetWebViewClient(new PageClient(this));
            _view.SetWebChromeClient(new WindowClient());
            _bridge = new ScriptBridge(_view, _handler, Answer);
            string script = _bridge.GetDocumentScript(documentScript);
            if (!DocumentStartScript.TryAdd(_view, script)) _lateDocumentScript = script;
        }

        private AndroidWebView View => _view ?? throw new ObjectDisposedException(nameof(IPortableWebView));

        public string? Url => _url;

        public bool CanGoBack => View.CanGoBack();

        public bool CanGoForward => View.CanGoForward();

        public void Navigate(string url, byte[]? postData, string? headers)
        {
            var fields = new Dictionary<string, string>();
            foreach (string line in (headers ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = line.IndexOf(':');
                if (colon > 0) fields[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
            if (postData != null && fields.Count != 0)
                Android.Util.Log.Warn("LibreWPF", "WebBrowser: Android sends no headers of the application with a POST request.");

            Start(url, view =>
            {
                // Only for pages of the application; the WebView refuses links from other pages to files.
                if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) view.Settings!.AllowFileAccess = true;
                if (postData != null) view.PostUrl(url, postData);
                else view.LoadUrl(url, fields);
            });
        }

        public void NavigateToHtml(ReadOnlySpan<byte> document)
        {
            string text = Decode(document);
            Start("about:blank", view => view.LoadDataWithBaseURL("about:blank", text, "text/html", "utf-8", null));
        }

        // Android takes text only. The document says how it is encoded, as it would to the other systems.
        private static string Decode(ReadOnlySpan<byte> document)
        {
            if (document.StartsWith(Encoding.UTF8.Preamble)) return Encoding.UTF8.GetString(document[3..]);
            if (document.StartsWith(Encoding.Unicode.Preamble)) return Encoding.Unicode.GetString(document[2..]);
            if (document.StartsWith(Encoding.BigEndianUnicode.Preamble)) return Encoding.BigEndianUnicode.GetString(document[2..]);
            string start = Encoding.Latin1.GetString(document[..Math.Min(document.Length, 1024)]);
            Match charset = Regex.Match(start, "<meta[^>]*charset\\s*=\\s*[\"']?([\\w:.-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            string name = charset.Success ? charset.Groups[1].Value : "windows-1252";
            try
            {
                using var text = new Java.Lang.String(document.ToArray(), name); // knows more encodings than .NET has without a package
                return text.ToString();
            }
            catch (Java.IO.UnsupportedEncodingException)
            {
                return Encoding.UTF8.GetString(document);
            }
        }

        public void Stop()
        {
            _navigation++;
            _isLoading = false;
            _stopped.AddRange(_allowed);
            _allowed.Clear();
            View.StopLoading();
        }

        public void GoBack() => GoInHistory(-1);

        public void GoForward() => GoInHistory(1);

        private void GoInHistory(int steps)
        {
            if (View.CanGoBackOrForward(steps) && View.CopyBackForwardList() is { } list &&
                list.GetItemAtIndex(list.CurrentIndex + steps)?.Url is { } url)
                Start(url, view => view.GoBackOrForward(steps));
        }

        public void Refresh(bool noCache)
        {
            if (View.Url is not { } url) return;
            Start(url, view =>
            {
                if (noCache)
                {
                    view.Settings!.CacheMode = CacheModes.NoCache;
                    _restoreCache = true;
                }
                view.Reload();
            });
        }

        // Android does not ask about what the application starts. The client is asked later, as by the other systems, and not at
        // all about a navigation that was replaced or stopped before.
        private void Start(string url, Action<AndroidWebView> load)
        {
            int navigation = ++_navigation;
            string? previous = _url;
            _url = url;
            _handler.Post(() =>
            {
                if (navigation != _navigation || _view == null) return;
                try
                {
                    if (!_client.Navigating(url))
                    {
                        if (navigation == _navigation) _url = previous;
                        return;
                    }
                    if (navigation != _navigation || _view == null) return;
                    _allowed.Add(url);
                    load(_view);
                }
                catch (Exception e)
                {
                    Report(e);
                }
            });
        }

        public string? Evaluate(string script) => _bridge.Evaluate(View, script);

        private string? Answer(string text, string? defaultText) => _view == null ? null : _client.Prompt(text, defaultText);

        public void Show(nint parent, in PortableRect bounds, double clientWidth, double clientHeight)
        {
            AndroidWebView view = View;
            if (_parent?.Handle != parent) _parent = Java.Lang.Object.GetObject<View>(parent, JniHandleOwnership.DoNotTransfer);
            if (_parent?.Parent is not FrameLayout container || _parent.Width == 0 || _parent.Height == 0)
            {
                Hide();
                return;
            }

            double scaleX = _parent.Width / clientWidth, scaleY = _parent.Height / clientHeight;
            int left = (int)Math.Round(bounds.X * scaleX), top = (int)Math.Round(bounds.Y * scaleY);
            int width = (int)Math.Round((bounds.X + bounds.Width) * scaleX) - left, height = (int)Math.Round((bounds.Y + bounds.Height) * scaleY) - top;
            if (view.LayoutParameters is not FrameLayout.LayoutParams placed || view.Parent != container ||
                (placed.LeftMargin, placed.TopMargin, placed.Width, placed.Height) != (left, top, width, height))
                view.LayoutParameters = new FrameLayout.LayoutParams(width, height, GravityFlags.Left | GravityFlags.Top) { LeftMargin = left, TopMargin = top };

            if (view.Parent != container)
            {
                (view.Parent as ViewGroup)?.RemoveView(view);
                _context.SetBaseContext(container.Context);
                container.AddView(view);
            }
        }

        public void Hide()
        {
            _parent = null;
            if (_view?.Parent is not ViewGroup container) return;
            if (_view.HasFocus && _context.GetSystemService(Context.InputMethodService) is Android.Views.InputMethods.InputMethodManager keyboard)
                keyboard.HideSoftInputFromWindow(_view.WindowToken, Android.Views.InputMethods.HideSoftInputFlags.None);
            container.RemoveView(_view);
            _context.SetBaseContext(Android.App.Application.Context); // the activity may end
        }

        public void Dispose()
        {
            if (_view is not { } view) return;
            Hide();
            _view = null;
            _navigation++;
            view.StopLoading();
            view.Destroy();
        }

        private sealed class PageClient(WebView owner) : WebViewClient
        {
            // Links and redirections, and not what the application starts or a form that is posted.
            public override bool ShouldOverrideUrlLoading(AndroidWebView? view, IWebResourceRequest? request)
            {
                if (request is not { IsForMainFrame: true, Url: { } address }) return false;
                try
                {
                    string url = address.ToString()!;
                    if (address.Scheme?.ToLowerInvariant() is not ("http" or "https" or "file" or "about" or "data" or "blob" or "javascript"))
                    {
                        // mailto:, tel: and the like, which the WebView cannot load.
                        if (request.HasGesture) OpenExternally(address);
                        return true;
                    }
                    int navigation = owner._navigation;
                    if (!owner._client.Navigating(url) || navigation != owner._navigation) return true;
                    if (request.IsRedirect) owner._allowed.Clear(); // starts in place of the address that was asked for
                    owner._allowed.Add(url);
                    owner._url = url;
                    return false;
                }
                catch (Exception e)
                {
                    Report(e);
                    return true;
                }
            }

            public override void OnPageStarted(AndroidWebView? view, string? url, Android.Graphics.Bitmap? favicon)
            {
                if (view == null || owner._view == null) return;
                try
                {
                    string address = url ?? "about:blank";
                    int allowed = owner._allowed.IndexOf(address);
                    if (allowed < 0 && owner._stopped.Remove(address)) return;
                    if (owner._allowed.Count == 0 && !owner._client.Navigating(address))
                    {
                        view.StopLoading();
                        return;
                    }
                    if (allowed < 0) owner._allowed.Clear(); // the same address in another spelling
                    else owner._allowed.RemoveRange(0, allowed + 1);
                    owner._stopped.Clear();
                    owner._url = address;
                    owner._isLoading = true;
                    if (owner._lateDocumentScript != null) view.EvaluateJavascript(owner._lateDocumentScript, null);
                    owner._client.Navigated(address);
                }
                catch (Exception e)
                {
                    Report(e);
                }
            }

            // Comes also for a page that could not be loaded, and for one that was stopped.
            public override void OnPageFinished(AndroidWebView? view, string? url)
            {
                if (owner._restoreCache && view != null)
                {
                    view.Settings!.CacheMode = CacheModes.Default;
                    owner._restoreCache = false;
                }
                if (!owner._isLoading || owner._view == null) return;
                owner._isLoading = false;
                try
                {
                    owner._client.LoadCompleted(url ?? "about:blank");
                }
                catch (Exception e)
                {
                    Report(e);
                }
            }

            // Without this, Android ends the application when the process of the page has ended.
            public override bool OnRenderProcessGone(AndroidWebView? view, RenderProcessGoneDetail? detail)
            {
                Report(new InvalidOperationException("The process of the page has ended."));
                owner.Dispose();
                return true;
            }
        }

        // The dialogs of scripts are Android's own: it lets the script wait, while a WPF dialog cannot block here.
        private sealed class WindowClient : WebChromeClient
        {
            // A new window. As on Windows, it is one of the system's web browser, here only for links that the user has chosen.
            public override bool OnCreateWindow(AndroidWebView? view, bool isDialog, bool isUserGesture, Message? resultMsg)
            {
                if (!isUserGesture || view == null || resultMsg?.Obj is not { } transport) return false;
                // Android tells the address only to the view of the new window.
                var window = new AndroidWebView(view.Context!);
                window.SetWebViewClient(new NewWindowClient());
                transport.JavaCast<AndroidWebView.WebViewTransport>()!.WebView = window;
                resultMsg.SendToTarget();
                return true;
            }
        }

        private sealed class NewWindowClient : WebViewClient
        {
            public override bool ShouldOverrideUrlLoading(AndroidWebView? view, IWebResourceRequest? request)
            {
                if (request?.Url is { } address) OpenExternally(address);
                End(view);
                return true;
            }

            // Else the system ends the application.
            public override bool OnRenderProcessGone(AndroidWebView? view, RenderProcessGoneDetail? detail)
            {
                End(view);
                return true;
            }

            // View.Post waits until the view is in a window, which this one never is.
            private void End(AndroidWebView? view)
            {
                if (_isDone || view == null) return;
                _isDone = true;
                new Handler(Looper.MainLooper!).Post(view.Destroy);
            }

            private bool _isDone;
        }
    }

    /// <summary>
    /// Calls between the application and the scripts of a page that wait for each other. Android runs a script without waiting,
    /// and gives its value to the main thread, which must not wait for it. The results therefore come through a Java object that
    /// the page calls on another thread. All frames of a page see that object, so a message needs a token that only scripts of
    /// this class in the main frame know.
    /// </summary>
    internal sealed class ScriptBridge : Java.Lang.Object, IValueCallback
    {
        private const string JavaClass = "org/librewpf/ScriptBridge"; // android/java/org/librewpf/ScriptBridge.java
        private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(30);
        private readonly string _name = "librewpf" + Guid.NewGuid().ToString("N"), _token = Guid.NewGuid().ToString("N");
        private readonly BlockingCollection<Message> _messages = [];
        private readonly Handler _handler;
        private readonly Func<string, string?, string?> _answer;
        private readonly Action<string>? _notify;
        private int _evaluation, _answers;

        private sealed class Message(string text)
        {
            public string Text => text;

            public string? Answer;

            public readonly ManualResetEventSlim Answered = new();
        }

        /// <param name="view">The view whose pages get the object.</param>
        /// <param name="handler">Of the main thread.</param>
        /// <param name="answer">Answers a script that waits (see <see cref="GetDocumentScript"/>).</param>
        /// <param name="notify">Gets what a script sends without waiting (see <see cref="GetNotifyFunction"/>).</param>
        internal ScriptBridge(AndroidWebView view, Handler handler, Func<string, string?, string?> answer, Action<string>? notify = null)
        {
            (_handler, _answer, _notify) = (handler, answer, notify);
            nint type = JNIEnv.FindClass(JavaClass);
            try
            {
                nint constructor = JNIEnv.GetMethodID(type, "<init>", "(Landroid/webkit/ValueCallback;)V");
                using var bridge = GetObject<Java.Lang.Object>(JNIEnv.NewObject(type, constructor, new JValue(this)), JniHandleOwnership.TransferLocalRef)!;
                view.AddJavascriptInterface(bridge, _name);
            }
            finally
            {
                JNIEnv.DeleteGlobalRef(type);
            }
        }

        /// <summary>The script calls the application with window.prompt, which is the bridge while the script runs.</summary>
        internal string GetDocumentScript(string script) => $$"""
            (() => {
                if (window.top !== window) return;
                const bridge = window["{{_name}}"], prompt = window.prompt;
                window.prompt = (text, value) => bridge.call("{{_token}}c" + text + "\n" + value) ?? null;
                try {
                    {{script}}
                } finally {
                    window.prompt = prompt;
                }
            })();
            """;

        /// <summary>
        /// A JavaScript expression: a function that sends a text to the application and does not wait. Only a script that runs
        /// before those of the page may hold it. The function shows no token to a page that prints it.
        /// </summary>
        internal string GetNotifyFunction() => $$"""((bridge, token) => text => { bridge.call(token + text); })(window["{{_name}}"], "{{_token}}n")""";

        /// <summary>A JavaScript expression as <see cref="GetNotifyFunction"/>, of a function that waits for the answer to its text.</summary>
        internal string GetAskFunction() => $$"""((bridge, token) => text => bridge.call(token + text) ?? null)(window["{{_name}}"], "{{_token}}c\n")""";

        internal string? Evaluate(AndroidWebView view, string script)
        {
            // The page does nothing else while a script there waits for an answer.
            if (_answers != 0)
                throw new InvalidOperationException(
                    "A script of the page is calling the application and waits for it to return. Call the page later, for example with Dispatcher.BeginInvoke.");

            // A dialog would wait for the main thread, which waits for the script.
            string prefix = $"r{++_evaluation}\n";
            view.EvaluateJavascript($$"""
                (() => {
                    const names = ["alert", "confirm", "prompt"], dialogs = names.map(name => window[name]);
                    names.forEach(name => window[name] = () => { throw new Error("Android shows no dialog while the application waits for the script."); });
                    let result;
                    try {
                        result = "s" + ({{script}});
                    } catch (error) {
                        result = "e" + error;
                    } finally {
                        names.forEach((name, i) => window[name] = dialogs[i]);
                    }
                    window["{{_name}}"].call("{{_token}}{{prefix.TrimEnd('\n')}}\n" + result);
                })()
                """, null);
            while (_messages.TryTake(out Message? message, s_patience))
            {
                if (!message.Text.StartsWith(prefix, StringComparison.Ordinal))
                {
                    Process(message); // the script calls the application
                    continue;
                }
                string result = message.Text[prefix.Length..];
                return result[0] == 's' ? result[1..] : throw new InvalidOperationException(result[1..]);
            }
            throw new InvalidOperationException("The page does not answer.");
        }

        // On a thread of the WebView.
        void IValueCallback.OnReceiveValue(Java.Lang.Object? value)
        {
            if (value == null) return;
            string? text = JNIEnv.GetArrayItem<string>(value.Handle, 0);
            if (text?.StartsWith(_token, StringComparison.Ordinal) != true) return;
            var message = new Message(text[_token.Length..]);
            if (message.Text[0] == 'n')
            {
                _handler.Post(() =>
                {
                    try
                    {
                        _notify?.Invoke(message.Text[1..]);
                    }
                    catch (Exception e)
                    {
                        Report(e);
                    }
                });
                return;
            }
            _messages.Add(message);
            if (message.Text[0] != 'c') return;
            // Taken by the main thread, either there or where it waits for a script.
            _handler.Post(() =>
            {
                while (_messages.TryTake(out Message? next)) Process(next);
            });
            message.Answered.Wait();
            JNIEnv.SetArrayItem(value.Handle, 1, message.Answer);
        }

        private void Process(Message message)
        {
            if (message.Text[0] != 'c') return; // the result of a script nobody waits for any longer
            _answers++;
            try
            {
                int end = message.Text.IndexOf('\n');
                message.Answer = _answer(message.Text[1..end], message.Text[(end + 1)..]);
            }
            catch (Exception e)
            {
                Report(e);
            }
            finally
            {
                _answers--;
                message.Answered.Set();
            }
        }
    }

    /// <summary>
    /// Runs a script in each page before those of the page, and reads cookies. The Android SDK has no method for it: this does what
    /// the androidx.webkit library does (WebViewCompat.addDocumentStartJavaScript), without adding that library to each application.
    /// The WebView package offers its newer functions to it through interfaces with fixed names.
    /// </summary>
    internal static class DocumentStartScript
    {
        private const string Feature = "DOCUMENT_START_SCRIPT:1";

        private const string CookieFeature = "GET_COOKIE_INFO";

        internal static bool TryAdd(AndroidWebView view, string script) => Add(view, script) != null;

        /// <summary>The cookies sent to an address as the headers that set them. Null: this version of the WebView cannot tell.</summary>
        internal static IReadOnlyList<string>? GetCookies(string url)
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(28)) return null;
            try
            {
                Java.Lang.ClassLoader loader = AndroidWebView.WebViewClassLoader;
                Java.Lang.Object factory = GetFactory(loader);
                if (!HasFeature(loader, factory, CookieFeature)) return null;
                Java.Lang.Object converter = Call(loader, factory, "WebViewProviderFactoryBoundaryInterface", "getWebkitToCompatConverter")!;
                Java.Lang.Object manager = Call(loader, converter, "WebkitToCompatConverterBoundaryInterface", "convertCookieManager", CookieManager.Instance!)!;
                using var address = new Java.Lang.String(url);
                using var list = Call(loader, manager, "WebViewCookieManagerBoundaryInterface", "getCookieInfo", address)?.JavaCast<Java.Util.IList>();
                var cookies = new List<string>();
                for (int i = 0; i < (list?.Size() ?? 0); i++) cookies.Add(list!.Get(i)!.ToString()!);
                return cookies;
            }
            catch (Exception e) when (e is Java.Lang.Throwable or InvalidCastException or NullReferenceException or InvalidOperationException)
            {
                Android.Util.Log.Warn("LibreWPF", "WebView2: the attributes of the cookies are not known. " + e.Message);
                return null;
            }
        }

        private static Java.Lang.Object GetFactory(Java.Lang.ClassLoader loader) =>
            Java.Lang.Class.ForName("org.chromium.support_lib_glue.SupportLibReflectionUtil", false, loader)!
                .GetDeclaredMethod("createWebViewProviderFactory")!.Invoke(null)!;

        private static bool HasFeature(Java.Lang.ClassLoader loader, Java.Lang.Object factory, string feature) =>
            Call(loader, factory, "WebViewProviderFactoryBoundaryInterface", "getSupportedFeatures") is { } features &&
            JNIEnv.GetArray<string>(features.Handle)?.Contains(feature) == true;

        /// <summary>For <see cref="Remove"/>. Null: this version of the WebView cannot do it.</summary>
        internal static Java.Lang.Object? Add(AndroidWebView view, string script)
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(28)) return null;
            try
            {
                Java.Lang.ClassLoader loader = AndroidWebView.WebViewClassLoader;
                Java.Lang.Object factory = GetFactory(loader);
                if (!HasFeature(loader, factory, Feature)) return null;
                Java.Lang.Object provider = Call(loader, factory, "WebViewProviderFactoryBoundaryInterface", "createWebView", view)!;
                using var origins = Java.Lang.Object.GetObject<Java.Lang.Object>(JNIEnv.NewArray(new[] { "*" }), JniHandleOwnership.TransferLocalRef)!;
                using var text = new Java.Lang.String(script);
                return Call(loader, provider, "WebViewProviderBoundaryInterface", "addDocumentStartJavaScript", text, origins);
            }
            catch (Exception e) when (e is Java.Lang.Throwable or InvalidCastException or NullReferenceException)
            {
                Android.Util.Log.Warn("LibreWPF", "WebBrowser: scripts of a page may run before window.external is there. " + e.Message);
                return null;
            }
        }

        internal static void Remove(Java.Lang.Object script) =>
            Call(AndroidWebView.WebViewClassLoader, script, "ScriptHandlerBoundaryInterface", "remove");

        private static Java.Lang.Object? Call(Java.Lang.ClassLoader loader, Java.Lang.Object handler, string type, string method, params Java.Lang.Object[] arguments)
        {
            Java.Lang.Class declaring = Java.Lang.Class.ForName("org.chromium.support_lib_boundary." + type, false, loader)!;
            Java.Lang.Reflect.Method target = declaring.GetMethods()!.First(candidate => candidate.Name == method);
            return handler.JavaCast<Java.Lang.Reflect.IInvocationHandler>()!.Invoke(null, target, arguments);
        }
    }
}
