using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using OpenAvalon.Web.WebView2.Core;

namespace WebView2Hello;

/// <summary>What the page in a WebBrowser calls through window.external.</summary>
[ComVisible(true)]
public sealed class Host
{
    public string Name => "host ü";

    public int Add(int a, int b) => a + b;
}

/// <summary>What the control has to do on every platform, one line a check, with a web server on the same device.</summary>
internal static class Checks
{
    internal static int Failures { get; private set; }

    private static void Check(string name, bool passed, string? detail = null)
    {
        if (!passed) Failures++;
        Console.WriteLine($"WEBVIEW2HELLO {(passed ? "PASS" : "FAIL")} {name}{(passed || detail == null ? "" : " -> " + detail)}");
    }

    internal static async Task RunAsync(WebView2 control)
    {
        using var server = new Server();
        CoreWebView2 page = control.CoreWebView2!;
        var log = new List<string>();
        CoreWebView2NavigationCompletedEventArgs? completed = null;
        bool cancel = false;
        control.NavigationStarting += (_, e) =>
        {
            e.Cancel = cancel;
            log.Add($"starting {Name(e.Uri)}{(e.IsRedirected ? " redirected" : "")}");
        };
        control.SourceChanged += (_, e) => log.Add($"source {Name(page.Source)}{(e.IsNewDocument ? "" : " same")}");
        control.ContentLoading += (_, _) => log.Add("loading");
        control.NavigationCompleted += (_, e) =>
        {
            completed = e;
            log.Add($"completed {e.IsSuccess} {e.HttpStatusCode}");
        };

        async Task<string> Navigate(Action start)
        {
            log.Clear();
            completed = null;
            start();
            await Until(() => completed != null);
            await Task.Delay(150);
            return string.Join("; ", log);
        }

        try
        {
            string all = await Navigate(() => page.Navigate(server.Url + "a"));
            Check("navigate", all == "starting a; source a; loading; completed True 200", all);
            Check("title", page.DocumentTitle == "A", page.DocumentTitle);
            Check("script", await page.ExecuteScriptAsync("({ s: ['ü', 1, true, null] })") == """{"s":["ü",1,true,null]}""");
            Check("script without a value", await page.ExecuteScriptAsync("undefined") == "null" && await page.ExecuteScriptAsync("throw new Error('x')") == "null");
            string waited = page.ExecuteScript("document.title + ' ü \"'");
            Check("script that is waited for", waited is "\"A ü \\\"\"" or "\"A \\u00FC \\\"\"", waited);
            string failed = page.ExecuteScript("missing()");
            Check("script that is waited for and fails", failed == "null", failed);

            var messages = new List<string>();
            page.WebMessageReceived += (_, e) => messages.Add(Name(e.Source) + " " + e.WebMessageAsJson);
            await page.ExecuteScriptAsync("chrome.webview.postMessage({ n: 1 }); chrome.webview.postMessage('two')");
            await Until(() => messages.Count == 2);
            Check("messages of the page", string.Join("; ", messages) == """a {"n":1}; a "two" """.TrimEnd(), string.Join("; ", messages));
            await page.ExecuteScriptAsync("chrome.webview.addEventListener('message', e => chrome.webview.postMessage([e.data])); 0");
            messages.Clear();
            page.PostWebMessageAsJson("""{"a":[1,"é\n"]}""");
            await Until(() => messages.Count == 1);
            Check("message to the page", messages.FirstOrDefault() == """a [{"a":[1,"é\n"]}]""", string.Join("; ", messages));

            string id = await page.AddScriptToExecuteOnDocumentCreatedAsync("window.early = document.title === '' ? 'before' : 'after'");
            all = await Navigate(() => page.Navigate(server.Url + "b"));
            string early = await page.ExecuteScriptAsync("window.early + ' ' + window.seenByPage");
            Check("script before those of the page", early == "\"before before\"", early);
            page.RemoveScriptToExecuteOnDocumentCreated(id);

            all = await Navigate(() => page.Navigate(server.Url + "redirect"));
            Check("redirection", all == "starting redirect; starting a redirected; source a; loading; completed True 200", all);
            Check("script removed", await page.ExecuteScriptAsync("typeof window.early") == "\"undefined\"");
            Check("history", control.CanGoBack && !control.CanGoForward);
            all = await Navigate(control.GoBack);
            Check("back", Name(page.Source) == "b" && control.CanGoForward && log.LastOrDefault()?.StartsWith("completed True") == true, all);

            all = await Navigate(() => _ = page.ExecuteScriptAsync("location.href = '/a'"));
            Check("navigation of a script", all == "starting a; source a; loading; completed True 200", all);
            log.Clear();
            await page.ExecuteScriptAsync("history.pushState(null, '', '/pushed')");
            await Until(() => log.Count != 0);
            Check("move inside the document", log.FirstOrDefault() == "source pushed same" && Name(page.Source) == "pushed", string.Join("; ", log));

            cancel = true;
            all = await Navigate(() => page.Navigate(server.Url + "b"));
            cancel = false;
            Check("cancelled", all == "starting b; completed False 0" && completed!.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled && Name(page.Source) == "pushed", all);

            all = await Navigate(() => page.Navigate(server.Url + "missing"));
            Check("status 404", completed?.HttpStatusCode == 404, all);
            string closed;
            using (var other = new Server()) closed = other.Url;
            all = await Navigate(() => page.Navigate(closed));
            // The WebView2 runtime of Windows does not tell why the connection failed.
            Check("no server", completed is { IsSuccess: false, WebErrorStatus: CoreWebView2WebErrorStatus.CannotConnect } ||
                (OperatingSystem.IsWindows() && completed is { IsSuccess: false, WebErrorStatus: CoreWebView2WebErrorStatus.Unknown }), $"{all} {completed?.WebErrorStatus}");

            all = await Navigate(() => page.NavigateWithWebResourceRequest(page.Environment.CreateWebResourceRequest(
                server.Url + "echo", "POST", new MemoryStream("a=1"u8.ToArray()), "Content-Type: application/x-www-form-urlencoded")));
            string echo = await page.ExecuteScriptAsync("document.body.textContent");
            Check("post", echo == "\"POST a=1\"", echo + " " + all);

            page.Settings.AreDefaultScriptDialogsEnabled = false;
            page.ScriptDialogOpening += (_, e) =>
            {
                if (e.Kind == CoreWebView2ScriptDialogKind.Prompt) e.ResultText = e.Message + e.DefaultText;
                e.Accept();
            };
            await Navigate(() => page.Navigate(server.Url + "a")); // on Windows the setting applies from the next navigation
            string answers = await page.ExecuteScriptAsync("alert('x'); confirm('y') + ' ' + prompt('p', 'd')");
            Check("script dialogs", answers == "\"true pd\"", answers);

            page.Settings.UserAgent = "WebView2Hello/1";
            await Navigate(() => page.Navigate(server.Url + "agent"));
            string agent = await page.ExecuteScriptAsync("document.body.textContent");
            Check("user agent", agent == "\"WebView2Hello/1\"", agent);

            all = await Navigate(() => page.NavigateToString("<title>T</title><meta name=viewport content='width=device-width'><p>text ü"));
            Check("text", page.DocumentTitle == "T" && page.Source == "about:blank" && await page.ExecuteScriptAsync("document.body.textContent.trim()") == "\"text ü\"", all);
            Check("message from a text", await PostFromText(page, messages), string.Join("; ", messages));

            string width = await page.ExecuteScriptAsync("window.innerWidth");
            Check("as wide as the control", Math.Abs(double.Parse(width) - control.ActualWidth) <= 2, $"{width} / {control.ActualWidth}");
            string before = await page.ExecuteScriptAsync("document.visibilityState");
            control.Visibility = Visibility.Collapsed;
            await Task.Delay(400);
            string hidden = await page.ExecuteScriptAsync("document.visibilityState");
            control.Visibility = Visibility.Visible;
            await Task.Delay(400);
            string visible = await page.ExecuteScriptAsync("document.visibilityState");
            if (before == "\"hidden\"") Console.WriteLine("WEBVIEW2HELLO SKIP hidden with the control: the system shows nothing of the window (a locked screen, a covered window)");
            else Check("hidden with the control", hidden == "\"hidden\"" && visible == "\"visible\"", hidden + " " + visible);

            // A web view that is scrolled half out keeps its size, and the rest of the window is not covered.
            var panel = (DockPanel)control.Parent;
            panel.Children.Remove(control);
            control.Height = 300;
            var viewer = new ScrollViewer { Height = 200, Content = new StackPanel { Children = { control, new Border { Height = 600 } } } };
            panel.Children.Add(viewer);
            viewer.ScrollToVerticalOffset(150);
            await Task.Delay(600);
            string height = await page.ExecuteScriptAsync("window.innerHeight");
            Check("keeps its size when it is scrolled", Math.Abs(double.Parse(height) - 300) <= 2, height);
            viewer.ScrollToVerticalOffset(400);
            await Task.Delay(400);
            hidden = await page.ExecuteScriptAsync("document.visibilityState");
            Check("hidden when it is scrolled out", hidden == "\"hidden\"", hidden);
            ((StackPanel)viewer.Content).Children.Remove(control);
            panel.Children.Remove(viewer);
            control.Height = double.NaN;
            panel.Children.Add(control);
            await Task.Delay(400);

            await CheckFeatures(page, panel, server, Navigate);
            await CheckWebBrowser(panel, server);
        }
        catch (Exception e)
        {
            Check("no exception", false, e.ToString());
        }

        Console.WriteLine($"WEBVIEW2HELLO done, {Failures} failed");
    }

    /// <summary>Cookies, objects of the host, requests, permissions, downloads and new windows.</summary>
    private static async Task CheckFeatures(CoreWebView2 page, DockPanel panel, Server server, Func<Action, Task<string>> navigate)
    {
        // Runs an asynchronous script and gives what it returns.
        async Task<string> Ask(string script)
        {
            string? answer = null;
            void Received(object? sender, CoreWebView2WebMessageReceivedEventArgs e) => answer ??= e.WebMessageAsJson;
            page.WebMessageReceived += Received;
            await page.ExecuteScriptAsync($"(async () => {{ try {{ return await (async () => {{ {script} }})(); }} catch (e) {{ return 'error ' + e; }} }})().then(v => chrome.webview.postMessage(v ?? null)); 0");
            await Until(() => answer != null);
            page.WebMessageReceived -= Received;
            return answer ?? "no answer";
        }

        await navigate(() => page.Navigate(server.Url + "a"));

        // Cookies
        CoreWebView2CookieManager cookies = page.CookieManager;
        cookies.DeleteAllCookies();
        CoreWebView2Cookie cookie = cookies.CreateCookie("host", "1", "127.0.0.1", "/");
        cookie.IsHttpOnly = true;
        cookie.Expires = DateTime.Now.AddHours(1);
        cookies.AddOrUpdateCookie(cookie);
        await page.ExecuteScriptAsync("document.cookie = 'script=2'");
        List<CoreWebView2Cookie> all = await cookies.GetCookiesAsync(server.Url);
        CoreWebView2Cookie? read = all.Find(c => c.Name == "host");
        Check("cookies are read", all.Count == 2 && read is { Value: "1", IsHttpOnly: true, IsSession: false, Domain: "127.0.0.1", Path: "/" } &&
            Math.Abs((read.Expires - cookie.Expires).TotalSeconds) < 2 && all.Find(c => c.Name == "script") is { Value: "2", IsSession: true },
            string.Join("; ", all.Select(c => $"{c.Name}={c.Value} {c.Domain} {c.Path} {c.Expires} {c.IsHttpOnly}")));
        string sent = await Ask("return (await (await fetch('/cookie')).text()).split('; ').sort().join('; ')");
        Check("cookies are sent", sent == "\"host=1; script=2\"" && await page.ExecuteScriptAsync("document.cookie") == "\"script=2\"", sent);
        cookies.DeleteCookie(cookie);
        cookies.DeleteCookies("script", server.Url);
        for (int i = 0; i < 40 && all.Count != 0; i++) // Windows deletes them a moment later
        {
            await Task.Delay(50);
            all = await cookies.GetCookiesAsync(server.Url);
        }
        Check("cookies are deleted", all.Count == 0, string.Join("; ", all.Select(c => c.Name)));

        // Objects of the host
        page.AddHostObjectToScript("host", new Host());
        string answers = await Ask("const { host, sync } = chrome.webview.hostObjects; return [await host.Name, await host.Add(2, 3), sync.host.Add(20, 22) + sync.host.Name]");
        Check("objects of the host", answers == """["host ü",5,"42host ü"]""", answers);
        answers = await Ask("try { return await chrome.webview.hostObjects.host.GetType(); } catch { return 'refused' }");
        Check("only their own members", answers == "\"refused\"", answers);
        page.RemoveHostObjectFromScript("host");

        // Requests: WKWebView does not show them.
        if (OperatingSystem.IsWindows() || OperatingSystem.IsAndroid())
        {
            string? seen = null;
            page.AddWebResourceRequestedFilter(server.Url + "made/*", CoreWebView2WebResourceContext.All);
            page.WebResourceRequested += async (_, e) =>
            {
                using CoreWebView2Deferral deferral = e.GetDeferral();
                await Task.Delay(50);
                seen = e.Request.Method + " " + Name(e.Request.Uri);
                e.Response = page.Environment.CreateWebResourceResponse(new MemoryStream("made ü"u8.ToArray()), 201, "Made", "Content-Type: text/plain; charset=utf-8\r\nX-Made: yes");
            };
            answers = await Ask("const r = await fetch('/made/x'); return [r.status, r.headers.get('X-Made'), await r.text()]");
            Check("the application answers a request", answers == """[201,"yes","made ü"]""" && seen == "GET made/x", answers + " " + seen);
        }
        else
        {
            bool isRefused = false;
            try
            {
                page.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            }
            catch (PlatformNotSupportedException)
            {
                isRefused = true;
            }
            Check("no requests here", isRefused);
        }

        // Permissions
        if (await page.ExecuteScriptAsync("document.visibilityState") != "\"visible\"")
        {
            Console.WriteLine("WEBVIEW2HELLO SKIP permissions: a page that nobody sees asks for none");
        }
        else if (OperatingSystem.IsWindows() || OperatingSystem.IsAndroid() || OperatingSystem.IsMacOSVersionAtLeast(27) || OperatingSystem.IsIOSVersionAtLeast(27))
        {
            var asked = new List<string>();
            page.PermissionRequested += async (_, e) =>
            {
                if (e.PermissionKind == CoreWebView2PermissionKind.MultipleAutomaticDownloads)
                {
                    e.State = CoreWebView2PermissionState.Allow; // else Windows never starts the second download below
                    return;
                }

                using CoreWebView2Deferral deferral = e.GetDeferral();
                asked.Add(e.PermissionKind.ToString());
                await Task.Delay(50);
                e.SavesInProfile = false;
                e.State = CoreWebView2PermissionState.Deny;
                e.Handled = true;
            };
            answers = await Ask("return await new Promise(r => navigator.geolocation.getCurrentPosition(() => r('place'), e => r(e.code)))");
            Check("a permission is refused", answers == "1" && string.Join(" ", asked) == "Geolocation", answers + " " + string.Join(" ", asked));
            if (OperatingSystem.IsAndroid())
            {
                asked.Clear();
                answers = await Ask("try { await navigator.mediaDevices.getUserMedia({ audio: true, video: true }); return 'got' } catch (e) { return e.name }");
                Check("camera and microphone are refused", answers == "\"NotAllowedError\"" && asked.Contains("Camera") && asked.Contains("Microphone"), answers + " " + string.Join(" ", asked));
            }
        }

        // Downloads
        string folder = Directory.CreateTempSubdirectory("webview2hello").FullName, path = Path.Combine(folder, "chosen name.bin");
        CoreWebView2DownloadOperation? operation = null;
        bool refuse = false;
        int received = 0;
        page.DownloadStarting += (_, e) =>
        {
            e.Cancel = refuse;
            e.ResultFilePath = path;
            e.Handled = true;
            operation = e.DownloadOperation;
            operation.BytesReceivedChanged += (_, _) => received++;
        };
        await page.ExecuteScriptAsync("location.href = '/file'; 0");
        await Until(() => operation != null && operation.State != CoreWebView2DownloadState.InProgress);
        Check("a download", operation is { State: CoreWebView2DownloadState.Completed, MimeType: "application/octet-stream", BytesReceived: 100000, TotalBytesToReceive: 100000 } &&
            received > 0 && File.Exists(path) && new FileInfo(path).Length == 100000 && Name(page.Source) == "a",
            $"{operation?.State} {operation?.InterruptReason} {operation?.MimeType} {operation?.BytesReceived}/{operation?.TotalBytesToReceive} {received} {page.Source}");
        refuse = true;
        operation = null;
        path = Path.Combine(folder, "refused.bin");
        await page.ExecuteScriptAsync("location.href = '/file'; 0");
        await Until(() => operation != null);
        await Task.Delay(2500); // longer than the server takes for the whole file
        Check("a download is refused", operation != null && !File.Exists(path), operation?.State.ToString() ?? "it did not start");
        Directory.Delete(folder, true);

        // New windows
        WebView2? second = null;
        bool isClosed = false;
        uint width = 0;
        page.NewWindowRequested += async (_, e) =>
        {
            using CoreWebView2Deferral deferral = e.GetDeferral();
            width = e.WindowFeatures.Width;
            second = new WebView2 { Height = 100 };
            DockPanel.SetDock(second, Dock.Bottom);
            panel.Children.Insert(0, second);
            await second.EnsureCoreWebView2Async(page.Environment);
            second.CoreWebView2!.WindowCloseRequested += (_, _) => isClosed = true;
            e.NewWindow = second.CoreWebView2;
        };
        await page.ExecuteScriptAsync("window.other = window.open('/b', 'second', 'width=320,height=200'); 0");
        await Until(() => second?.CoreWebView2?.DocumentTitle == "B");
        answers = second?.CoreWebView2 == null ? "no window" : await second.CoreWebView2.ExecuteScriptAsync("[document.title, window.opener !== null, typeof chrome.webview.postMessage]");
        Check("a page in a new window", answers == """["B",true,"function"]""" && width == 320, answers + " " + width);
        await page.ExecuteScriptAsync("other.close(); 0");
        await Until(() => isClosed);
        Check("a script closes the window", isClosed);
        void Close()
        {
            if (second == null) return;
            panel.Children.Remove(second);
            second.Dispose();
            second = null;
        }

        Close();
        await page.ExecuteScriptAsync("{ const link = document.createElement('a'); link.href = '/b'; link.target = '_blank'; document.body.append(link); link.click(); link.remove(); } 0");
        await Until(() => second?.CoreWebView2?.DocumentTitle == "B");
        Check("a link in a new window", second?.CoreWebView2?.DocumentTitle == "B" && Name(page.Source) == "a", second?.CoreWebView2?.Source + " " + page.Source);
        Close();

        if (OperatingSystem.IsAndroid())
        {
            CoreWebView2ProcessFailedKind? failed = null;
            page.ProcessFailed += (_, e) => failed = e.ProcessFailedKind;
            page.Navigate("chrome://crash");
            await Until(() => failed != null);
            string reloaded = await navigate(page.Reload);
            Check("goes on when the process of the page has ended", failed == CoreWebView2ProcessFailedKind.RenderProcessExited && page.DocumentTitle == "A" &&
                await page.ExecuteScriptAsync("chrome.webview.hostObjects !== undefined") == "true", failed + " " + reloaded);
        }
    }

    /// <summary>WPF's own control, which shows its pages with the same engine.</summary>
    private static async Task CheckWebBrowser(DockPanel panel, Server server)
    {
        var browser = new WebBrowser { Height = 120, ObjectForScripting = new Host() };
        DockPanel.SetDock(browser, Dock.Bottom);
        panel.Children.Insert(0, browser);
        int completed = 0;
        browser.LoadCompleted += (_, _) => completed++;
        browser.Navigate(new Uri(server.Url + "a"));
        await Until(() => completed == 1);
        Check("WebBrowser navigates", Name(browser.Source?.ToString() ?? "") == "a", browser.Source?.ToString());
        browser.NavigateToString("""
            <title>S</title><script>
            function twice(n) { return n * 2; }
            function callHost() { return window.external.Name + " " + window.external.Add(2, 3); }
            </script>
            """);
        await Until(() => completed == 2);
        Check("WebBrowser calls the page", browser.InvokeScript("twice", 21) is 42);
        Check("the page calls the application", browser.InvokeScript("callHost") is "host ü 5", browser.InvokeScript("callHost")?.ToString());
        panel.Children.Remove(browser);
        browser.Dispose();
    }

    private static async Task<bool> PostFromText(CoreWebView2 page, List<string> messages)
    {
        messages.Clear();
        await page.ExecuteScriptAsync("chrome.webview.postMessage(1)");
        await Until(() => messages.Count == 1);
        return messages.Count == 1 && messages[0].EndsWith(" 1", StringComparison.Ordinal);
    }

    private static string Name(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) && uri.Scheme == "http" ? uri.AbsolutePath.TrimStart('/') : address;

    private static async Task Until(Func<bool> condition)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(8);
        while (!condition() && DateTime.UtcNow < end) await Task.Delay(30);
    }

    /// <summary>A web server small enough to run on a phone.</summary>
    private sealed class Server : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        internal Server()
        {
            _listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/";
            _ = Task.Run(ListenAsync);
        }

        internal string Url { get; }

        public void Dispose() => _listener.Stop();

        private async Task ListenAsync()
        {
            try
            {
                while (true)
                {
                    TcpClient client = await _listener.AcceptTcpClientAsync();
                    _ = Task.Run(() => AnswerAsync(client));
                }
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
            }
        }

        private static async Task AnswerAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    var stream = client.GetStream();
                    var received = new List<byte>();
                    var buffer = new byte[4096];
                    string text;
                    int body;
                    do
                    {
                        int count = await stream.ReadAsync(buffer);
                        if (count == 0) return;
                        received.AddRange(buffer.AsSpan(0, count));
                        text = Encoding.Latin1.GetString(received.ToArray());
                        body = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    }
                    while (body < 0 || text.Length - body - 4 < Length(text[..body]));

                    string[] request = text.Split(' ', 3);
                    (string status, string content) = request[1] switch
                    {
                        "/a" => ("200 OK", "<title>A</title><p>a"),
                        "/b" => ("200 OK", "<script>window.seenByPage = window.early</script><title>B</title><p>b"),
                        "/redirect" => ("302 Found\r\nLocation: /a", ""),
                        "/echo" => ("200 OK", request[0] + " " + text[(body + 4)..]),
                        "/cookie" => ("200 OK", Header(text[..body], "Cookie")),
                        "/file" => ("200 OK\r\nContent-Disposition: attachment; filename=hello.bin", new string(' ', 100000)),
                        "/agent" => ("200 OK", Header(text[..body], "User-Agent")),
                        _ => ("404 Not Found", "<title>Missing</title>"),
                    };
                    byte[] bytes = Encoding.UTF8.GetBytes(content);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 {status}\r\nContent-Type: {(request[1] == "/file" ? "application/octet-stream" : "text/html; charset=utf-8")}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
                    if (request[1] == "/file")
                    {
                        // In parts: a file that is there at once is complete before the engine reports any progress.
                        foreach (byte[] part in bytes.Chunk(10000))
                        {
                            await stream.WriteAsync(part);
                            await stream.FlushAsync();
                            await Task.Delay(150);
                        }
                    }
                    else
                    {
                        await stream.WriteAsync(bytes);
                    }
                }
                catch (IOException)
                {
                    // The browser closes connections it opened ahead.
                }
            }
        }

        private static int Length(string headers) => int.TryParse(Header(headers, "Content-Length"), out int length) ? length : 0;

        private static string Header(string headers, string name) =>
            headers.Split("\r\n").FirstOrDefault(line => line.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..].Trim() ?? "";
    }
}
