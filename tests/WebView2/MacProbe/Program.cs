using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using OpenAvalon.Web.WebView2.Core;
using Microsoft.Web.WebView2.Core;

// The acceptance run of the WKWebView backend: a window that is never shown, a web server on this machine, and
// checks of what the WebView2 API reports. Prints one line per check; the exit code is the number of failures.
// The main thread's run loop is pumped by hand; what is awaited goes on there (Loop).
internal static partial class Program
{
    private static readonly List<string> s_log = [];
    private static int s_failed;

    private static int Main()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Console.WriteLine("macOS only.");
            return 1;
        }

        SynchronizationContext.SetSynchronizationContext(s_loop);
        using var server = new Server();
        nint window = CreateWindow();
        CoreWebView2Environment environment = Wait(CoreWebView2Environment.CreateAsync());
        Check("engine", environment.BrowserVersionString.StartsWith("WebKit", StringComparison.Ordinal), environment.BrowserVersionString);
        CoreWebView2Controller controller = Wait(environment.CreateCoreWebView2ControllerAsync(window));
        CoreWebView2 webView = controller.CoreWebView2;
        controller.Bounds = new Rectangle(0, 0, 640, 480);
        webView.Settings.AreDefaultScriptDialogsEnabled = false; // a dialog would wait for a person
        webView.Settings.UserAgent = "Probe/1";

        var messages = new List<CoreWebView2WebMessageReceivedEventArgs>();
        string? block = null;
        webView.NavigationStarting += (_, e) =>
        {
            s_log.Add($"starting {e.NavigationId} {Path(e.Uri)} redirected={e.IsRedirected}");
            e.Cancel = block != null && e.Uri.EndsWith(block, StringComparison.Ordinal);
        };
        webView.SourceChanged += (_, e) => s_log.Add($"source new={e.IsNewDocument}");
        webView.ContentLoading += (_, e) => s_log.Add($"loading {e.NavigationId}");
        webView.HistoryChanged += (_, _) => s_log.Add("history");
        webView.DocumentTitleChanged += (_, _) => s_log.Add("title " + webView.DocumentTitle);
        webView.NavigationCompleted += (_, e) => s_log.Add($"completed {e.NavigationId} {e.IsSuccess} {e.HttpStatusCode} {e.WebErrorStatus}");
        webView.WebMessageReceived += (_, e) => messages.Add(e);

        // A page.
        string[] log = Navigate(() => webView.Navigate(server.Url + "a"));
        Check("navigation events", Without(log, "title").SequenceEqual(
            ["starting 1 /a redirected=False", "source new=True", "loading 1", "history", "completed 1 True 200 Unknown"]), Join(log));
        Pump(() => webView.DocumentTitle == "A");
        Check("title", webView.DocumentTitle == "A" && s_log.Contains("title A"), webView.DocumentTitle);
        Check("source", webView.Source == server.Url + "a", webView.Source);

        // Scripts: the result is JSON.
        foreach ((string script, string expected) in new[]
        {
            ("1+1", "2"), ("'a'+'b'", "\"ab\""), ("({a:[1,true,null]})", "{\"a\":[1,true,null]}"), ("undefined", "null"),
            ("null", "null"), ("throw new Error('x')", "null"), ("0/0", "null"), ("document.title", "\"A\""),
            ("navigator.userAgent", "\"Probe/1\""), ("confirm('q')", "false"), ("true", "true"),
        })
        {
            string result = Wait(webView.ExecuteScriptAsync(script));
            Check("script " + script, result == expected, result);
        }

        // Messages both ways; the page echoes what it gets.
        webView.PostWebMessageAsString("hi");
        webView.PostWebMessageAsJson("{\"n\":1}");
        Pump(() => messages.Count >= 2);
        Check("messages", messages.Count == 2 && messages[0].WebMessageAsJson == "{\"echo\":\"hi\"}" &&
            messages[1].WebMessageAsJson == "{\"echo\":{\"n\":1}}" && messages[0].Source == server.Url + "a",
            string.Join(" | ", messages.Select(m => m.WebMessageAsJson + " from " + m.Source)));

        // A script for every new document, and its removal.
        string id = Wait(webView.AddScriptToExecuteOnDocumentCreatedAsync("window.__mark = 7"));
        Navigate(() => webView.Reload());
        Check("document script", Wait(webView.ExecuteScriptAsync("window.__mark")) == "7");
        webView.RemoveScriptToExecuteOnDocumentCreated(id);
        Navigate(() => webView.Reload());
        Check("document script removed", Wait(webView.ExecuteScriptAsync("window.__mark")) == "null");
        Check("bridge kept", Wait(webView.ExecuteScriptAsync("typeof window.chrome.webview.postMessage")) == "\"function\"");

        // A redirect is one navigation.
        log = Without(Navigate(() => webView.Navigate(server.Url + "redirect")), "title");
        ulong redirect = LastId();
        Check("redirect", log.SequenceEqual(
        [
            $"starting {redirect} /redirect redirected=False", $"starting {redirect} /a redirected=True", "source new=True",
            $"loading {redirect}", "history", $"completed {redirect} True 200 Unknown",
        ]), Join(log));

        // An HTTP error with a page.
        log = Without(Navigate(() => webView.Navigate(server.Url + "missing")), "title");
        Check("http 404", log[^1] == $"completed {LastId()} True 404 Unknown", Join(log));

        // A handler cancels.
        string before = webView.Source;
        block = "/blocked";
        log = Navigate(() => webView.Navigate(server.Url + "blocked"));
        block = null;
        Check("cancel", log.SequenceEqual([$"starting {LastId()} /blocked redirected=False", $"completed {LastId()} False 0 OperationCanceled"]) &&
            webView.Source == before, Join(log));

        // Nothing listens there.
        Trace.Listeners.Add(new ConsoleTraceListener());
        log = Navigate(() => webView.Navigate(server.ClosedUrl));
        Check("cannot connect", log[^1] == $"completed {LastId()} False 0 CannotConnect", Join(log));

        // HTML text, then a move inside the document.
        log = Without(Navigate(() => webView.NavigateToString("<title>S</title><p id='x'>text</p>")), "title");
        Pump(() => webView.DocumentTitle == "S");
        Check("html text", log[^1] == $"completed {LastId()} True 0 Unknown" && webView.DocumentTitle == "S" && webView.Source == "about:blank",
            Join(log) + " | " + webView.Source);
        Navigate(() => webView.Navigate(server.Url + "a"));
        int from = s_log.Count;
        Wait(webView.ExecuteScriptAsync("history.pushState(null, '', '/a?pushed')"));
        Pump(() => s_log.Skip(from).Contains("source new=False"));
        Check("same document", s_log.Skip(from).Contains("source new=False") && webView.Source == server.Url + "a?pushed", webView.Source);

        // History: back inside the document, then back to the document before.
        Check("can go back", webView.CanGoBack && !webView.CanGoForward);
        from = s_log.Count;
        webView.GoBack();
        Pump(() => webView.Source == server.Url + "a");
        Check("back in the document", webView.Source == server.Url + "a" && s_log.Skip(from).Contains("source new=False") && webView.CanGoForward,
            Join(s_log.Skip(from)) + " | " + webView.Source);
        Navigate(() => webView.Navigate(server.Url + "missing"));
        log = Without(Navigate(() => webView.GoBack()), "title");
        // A document from the page cache has no HTTP answer: the status is 0.
        Check("go back", log[^1].EndsWith(" Unknown", StringComparison.Ordinal) && log[^1].Contains(" True ") && webView.Source == server.Url + "a",
            Join(log) + " | " + webView.Source);

        // Scripts of the page off; the host's still run.
        webView.Settings.IsScriptEnabled = false;
        Navigate(() => webView.Navigate(server.Url + "scripted"));
        string ran = Wait(webView.ExecuteScriptAsync("document.body.dataset.ran || 'no'"));
        Check("page scripts off", ran == "\"no\"", ran);
        webView.Settings.IsScriptEnabled = true;
        Navigate(() => webView.Reload());
        Check("page scripts on", Wait(webView.ExecuteScriptAsync("document.body.dataset.ran || 'no'")) == "\"yes\"");

        // A form post with a header.
        Navigate(() => webView.NavigateWithWebResourceRequest(environment.CreateWebResourceRequest(
            server.Url + "echo", "POST", new MemoryStream(Encoding.UTF8.GetBytes("a=1&b=2")), "X-Probe: yes\r\nContent-Type: application/x-www-form-urlencoded")));
        string echo = Wait(webView.ExecuteScriptAsync("document.body.textContent"));
        Check("post", echo == "\"POST yes a=1&b=2\"", echo);

        // Script dialogs go to the host while the engine's own are off.
        var dialogs = new List<string>();
        bool refusedInDialog = false;
        webView.ScriptDialogOpening += (_, e) =>
        {
            // The page runs nothing while its script waits here.
            try { webView.ExecuteScript("1"); } catch (InvalidOperationException) { refusedInDialog = true; }
            dialogs.Add($"{e.Kind} {e.Message} {e.DefaultText}");
            if (e.Message != "no") e.Accept();
            if (e.Kind == CoreWebView2ScriptDialogKind.Prompt) e.ResultText = "typed";
        };
        string answers = Wait(webView.ExecuteScriptAsync("[alert('hello'), confirm('sure'), confirm('no'), prompt('name', 'd'), prompt('no', 'd')]"));
        Check("dialogs", answers == "[null,true,false,\"typed\",null]" &&
            dialogs.SequenceEqual(["Alert hello ", "Confirm sure ", "Confirm no ", "Prompt name d", "Prompt no d"]), answers + " | " + Join(dialogs));

        Check("script at once", webView.ExecuteScript("6*7") == "42" && refusedInDialog);

        // A link into a new window: the host takes it, and the page stays.
        var windows = new List<string>();
        webView.NewWindowRequested += (_, e) =>
        {
            windows.Add(Path(e.Uri));
            e.Handled = true; // else the backend opens the system's browser
        };
        Navigate(() => webView.Navigate(server.Url + "a"));
        Wait(webView.ExecuteScriptAsync("document.body.insertAdjacentHTML('beforeend', '<a id=l target=_blank href=/missing>x</a>'); document.getElementById('l').click()"));
        Pump(() => windows.Count > 0, 5);
        Check("new window", windows.SequenceEqual(["/missing"]) && webView.Source == server.Url + "a", Join(windows) + " | " + webView.Source);

        // What WindowsProbe checks too. A page asks for permissions only while it is seen; the
        // screen may be locked.
        SendPolicy(FindWebView(Send(Send(window, Sel("contentView")), Sel("subviews"))), Sel("_setWindowOcclusionDetectionEnabled:"), 0);
        SendVoid(window, Sel("orderFrontRegardless"));
        Pump(() => webView.ExecuteScript("document.visibilityState") == "\"visible\"", 3);
        UseMockCamera(Send(Send(window, Sel("contentView")), Sel("subviews")));
        webView.Settings.AreHostObjectsAllowed = true;
        string folder = Directory.CreateTempSubdirectory("macprobe").FullName;
        var features = Features.RunAsync(environment, webView, window, server.Url, folder, Check);
        Pump(() => features.IsCompleted, 120);
        Check("features", features.IsCompletedSuccessfully, features.Exception?.ToString() ?? "not finished");
        Directory.Delete(folder, true);

        // The process of the page ends, and a new one takes over.
        CoreWebView2ProcessFailedKind? failed = null;
        webView.ProcessFailed += (_, e) => failed = e.ProcessFailedKind;
        Navigate(() => webView.Navigate(server.Url + "a"));
        int process = SendInt(FindWebView(Send(Send(window, Sel("contentView")), Sel("subviews"))), Sel("_webProcessIdentifier"));
        if (process > 0) System.Diagnostics.Process.GetProcessById(process).Kill();
        Pump(() => failed != null);
        Check("the process of the page ends", failed == CoreWebView2ProcessFailedKind.RenderProcessExited, failed?.ToString());
        Navigate(() => webView.Reload());
        Check("reload after that", webView.ExecuteScript("document.title") == "\"A\"", webView.ExecuteScript("document.title"));

        // Into another window, where it goes on.
        nint second = CreateWindow();
        controller.ParentWindow = second;
        controller.Bounds = new Rectangle(10, 20, 300, 200);
        Check("parent size", controller.GetParentSize() is { Width: > 100, Height: > 100 }, controller.GetParentSize().ToString());
        nint views = Send(Send(second, Sel("contentView")), Sel("subviews"));
        Check("another parent", Send(views, Sel("count")) == 1 && Send(Send(Send(window, Sel("contentView")), Sel("subviews")), Sel("count")) == 0 &&
            webView.ExecuteScript("document.title") == "\"A\"", webView.ExecuteScript("document.title"));

        // The view.
        controller.ZoomFactor = 1.25;
        controller.IsVisible = false;
        controller.IsVisible = true;
        controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        controller.Close();
        bool refused = false;
        try { webView.Navigate(server.Url + "a"); } catch (InvalidOperationException) { refused = true; }
        Check("closed", refused);

        Console.WriteLine(s_failed == 0 ? "ALL PASSED" : $"{s_failed} FAILED");
        return s_failed;
    }

    private static string Path(string uri) => Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) && parsed.Scheme.StartsWith("http", StringComparison.Ordinal)
        ? parsed.PathAndQuery
        : uri;

    private static string Join(IEnumerable<string> lines) => string.Join("; ", lines);

    private static string[] Without(string[] lines, string prefix) => lines.Where(l => !l.StartsWith(prefix, StringComparison.Ordinal)).ToArray();

    private static ulong LastId() => ulong.Parse(s_log.Last(l => l.StartsWith("completed ", StringComparison.Ordinal)).Split(' ')[1]);

    // Runs a navigation to its end and returns what was logged for it.
    private static string[] Navigate(Action start)
    {
        int from = s_log.Count;
        start();
        Pump(() => s_log.Skip(from).Any(l => l.StartsWith("completed ", StringComparison.Ordinal)));
        Pump(() => false, 0.2); // what follows the end (a title)
        return s_log.Skip(from).ToArray();
    }

    private static void Check(string name, bool passed, string? detail = null)
    {
        if (!passed) s_failed++;
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}{(passed || detail == null ? "" : " -> " + detail)}");
    }

    private static T Wait<T>(Task<T> task)
    {
        Pump(() => task.IsCompleted);
        return task.IsCompleted ? task.GetAwaiter().GetResult() : throw new TimeoutException("The task did not complete.");
    }

    private static void Pump(Func<bool> done, double seconds = 15)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(seconds);
        while (!done() && DateTime.UtcNow < end)
        {
            s_loop.Run();
            CFRunLoopRunInMode(s_defaultMode, 0.02, 1);
        }
    }

    private static readonly Loop s_loop = new();

    private sealed class Loop : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback, object?)> _queue = new();

        public override void Post(SendOrPostCallback callback, object? state) => _queue.Enqueue((callback, state));

        internal void Run()
        {
            while (_queue.TryDequeue(out (SendOrPostCallback Callback, object? State) next)) next.Callback(next.State);
        }
    }

    // The web view lies in a container, the only view in the window.
    private static nint FindWebView(nint views)
    {
        nint inner = Send(Send(views, Sel("firstObject")), Sel("subviews"));
        for (nint i = 0; i < Send(inner, Sel("count")); i++)
        {
            nint view = Send(inner, Sel("objectAtIndex:"), i);
            if (SendBool(view, Sel("isKindOfClass:"), GetClass("WKWebView")) != 0) return view;
        }

        return 0;
    }

    // WebKit's own for tests: no camera is used, and the system asks nobody.
    private static void UseMockCamera(nint views)
    {
        nint preferences = Send(Send(FindWebView(views), Sel("configuration")), Sel("preferences"));
        SendPolicy(preferences, Sel("_setMockCaptureDevicesEnabled:"), 1);
        SendPolicy(preferences, Sel("_setMediaDevicesEnabled:"), 1);
        SendPolicy(preferences, Sel("_setMockCaptureDevicesPromptEnabled:"), 1);
    }

    private sealed class Server : IDisposable
    {
        private readonly HttpListener _listener = new();

        internal Server()
        {
            int port = 20000 + Environment.ProcessId % 20000;
            Url = $"http://127.0.0.1:{port}/";
            _listener.Prefixes.Add(Url);
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (_listener.IsListening)
                {
                    HttpListenerContext context;
                    try { context = await _listener.GetContextAsync(); } catch (Exception) { return; }
                    string path = context.Request.Url!.AbsolutePath;
                    string body = path switch
                    {
                        "/a" => "<title>A</title><p>page</p><script>window.chrome.webview.addEventListener('message', e => " +
                            "window.chrome.webview.postMessage({ echo: e.data }));</script>",
                        "/scripted" => "<title>Scripted</title><body><script>document.body.dataset.ran = 'yes';</script></body>",
                        "/missing" => "<title>Missing</title><p>404</p>",
                        "/echo" => $"{context.Request.HttpMethod} {context.Request.Headers["X-Probe"]} " +
                            new StreamReader(context.Request.InputStream).ReadToEnd(),
                        "/cookie" => context.Request.Headers["Cookie"] ?? "",
                        "/file" => new string(' ', 100000),
                        _ => "<title>Other</title>",
                    };
                    if (path == "/redirect")
                    {
                        context.Response.StatusCode = 302;
                        context.Response.RedirectLocation = Url + "a";
                        body = string.Empty;
                    }
                    else if (path == "/missing")
                    {
                        context.Response.StatusCode = 404;
                    }

                    byte[] bytes = Encoding.UTF8.GetBytes(body);
                    context.Response.ContentType = path == "/file" ? "application/octet-stream" : "text/html; charset=utf-8";
                    if (path == "/file") context.Response.AddHeader("Content-Disposition", "attachment; filename=probe.bin");
                    context.Response.ContentLength64 = bytes.Length;
                    try
                    {
                        for (int start = 0; start < bytes.Length; start += 25000)
                        {
                            await context.Response.OutputStream.WriteAsync(bytes.AsMemory(start, Math.Min(25000, bytes.Length - start)));
                            if (path == "/file") await Task.Delay(300); // long enough to report how far it is
                        }

                        context.Response.Close();
                    }
                    catch (Exception)
                    {
                    }
                }
            });
        }

        internal string Url { get; }

        /// <summary>An address on this machine where nothing listens.</summary>
        internal string ClosedUrl
        {
            get
            {
                var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                listener.Stop();
                return $"http://127.0.0.1:{port}/";
            }
        }

        public void Dispose() => _listener.Close();
    }

    // ---- A window for the web view to live in: it has to be in one to load and to run scripts at full speed.

    private static readonly nint s_defaultMode = Marshal.ReadIntPtr(NativeLibrary.GetExport(
        NativeLibrary.Load("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation"), "kCFRunLoopDefaultMode"));

    private static nint CreateWindow()
    {
        NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
        nint application = Send(GetClass("NSApplication"), Sel("sharedApplication"));
        SendPolicy(application, Sel("setActivationPolicy:"), 1); // no Dock icon
        const nuint Titled = 1, Buffered = 2;
        return SendWindow(Send(GetClass("NSWindow"), Sel("alloc")), Sel("initWithContentRect:styleMask:backing:defer:"),
            new CGRect(0, 0, 640, 480), Titled, Buffered, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct CGRect(double X, double Y, double Width, double Height);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static partial int CFRunLoopRunInMode(nint mode, double seconds, byte returnAfterSourceHandled);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetClass(string name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Sel(string name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector, nint argument);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial byte SendBool(nint receiver, nint selector, nint argument);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial int SendInt(nint receiver, nint selector);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial void SendVoid(nint receiver, nint selector);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial byte SendPolicy(nint receiver, nint selector, nint policy);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial nint SendWindow(nint receiver, nint selector, CGRect rect, nuint style, nuint backing, byte defer);
}
