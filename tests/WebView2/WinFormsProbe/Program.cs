using System.Net;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using LeXtudio.DevFlow.Agent.Core;
using LeXtudio.DevFlow.Agent.WinForms;
using LeXtudio.Web.WebView2.Core;
using Microsoft.Maui.DevFlow.Agent.Core;
using Microsoft.Web.WebView2.Core;
using LeXtudio.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.WinForms;

namespace WinFormsProbe;

/// <summary>What DevFlow can ask the probe while its form is open.</summary>
[DevFlowUIThread]
public static class ProbeActions
{
    internal static WebView2? WebView { get; set; }

    internal static WebBrowser? Browser { get; set; }

    [DevFlowAction("probe.browser", Description = "What the WebBrowser control shows, read through its document")]
    public static string BrowserState()
    {
        if (Browser is not { IsDisposed: false } browser)
        {
            return JsonSerializer.Serialize(new { success = false, error = "The WebBrowser control is not there." });
        }

        return JsonSerializer.Serialize(new
        {
            success = true,
            url = browser.Url?.ToString(),
            title = browser.DocumentTitle,
            readyState = browser.ReadyState.ToString(),
            elements = browser.Document?.All.Count,
            body = browser.Document?.Body?.InnerText,
            pageSize = browser.Document?.Window?.Size.ToString(),
            bounds = browser.FindForm() is { } form ? form.RectangleToClient(browser.RectangleToScreen(browser.ClientRectangle)).ToString() : null,
        });
    }

    [DevFlowAction("probe.state", Description = "Where the WebView2 control is, what it shows, and how wide its page is")]
    public static string State()
    {
        if (WebView is not { } webView || webView.FindForm() is not { } form)
        {
            return JsonSerializer.Serialize(new { success = false, error = "The form is not there yet." });
        }

        return JsonSerializer.Serialize(new
        {
            success = true,
            hasNativeHost = LibreWinForms.Platform.LibreNativeViews.TryGetHost(form.Handle, out _),
            client = form.ClientSize.ToString(),
            ready = webView.CoreWebView2 != null,
            source = webView.Source?.ToString(),
            bounds = form.RectangleToClient(webView.RectangleToScreen(webView.ClientRectangle)).ToString(),
            scale = webView.DeviceDpi / 96.0,
            pageWidth = webView.CoreWebView2?.ExecuteScript("window.innerWidth"),
            canGoBack = webView.CanGoBack,
        });
    }

    [DevFlowAction("probe.navigate", Description = "Navigates the WebView2 control to an absolute address")]
    public static string Navigate(string address)
    {
        WebView!.Source = new Uri(address);
        return JsonSerializer.Serialize(new { success = true });
    }

    [DevFlowAction("probe.script", Description = "Runs a script in the page and returns its value as JSON")]
    public static string Script(string javaScript) =>
        JsonSerializer.Serialize(new { success = true, result = WebView!.CoreWebView2!.ExecuteScript(javaScript) });
}

internal static class Program
{
    private static int s_failures;

    [STAThread]
    private static int Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new ProbeContext());
        return s_failures;
    }

    private static void Check(string name, bool passed, string? detail = null)
    {
        if (!passed)
        {
            s_failures++;
        }

        Console.WriteLine((passed ? "PASS " : "FAIL ") + name + (passed || detail == null ? string.Empty : " -> " + detail));
    }

    private sealed class ProbeContext : ApplicationContext
    {
        private readonly WinFormsAgentService? _agent;

        internal ProbeContext()
        {
            // For a look inside while it runs (with WINFORMSPROBE_HOLD=<seconds> the form stays after the checks):
            // GET /api/v1/ui/tree, and the actions probe.state, probe.navigate and probe.script.
            if (int.TryParse(Environment.GetEnvironmentVariable("WINFORMSPROBE_DEVFLOW"), out int port))
            {
                _agent = this.AddWinFormsDevFlowAgent(new AgentOptions { Port = port, RequireMutationLease = false });
            }

            var form = new Form { Text = "WebView2 probe", ClientSize = new Size(800, 500) };
            var caption = new Label { Text = "WebView2 below, in a panel", Dock = DockStyle.Top, Height = 40 };
            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
            var webView = new WebView2 { Dock = DockStyle.Fill };
            panel.Controls.Add(webView);
            form.Controls.Add(panel);
            form.Controls.Add(caption);
            MainForm = form;
            ProbeActions.WebView = webView;
            form.Shown += (_, _) => Run(form, panel, webView);
            form.Show();
        }

        private async void Run(Form form, Panel panel, WebView2 webView)
        {
            using var server = new Server();
            try
            {
                var events = new List<string>();
                webView.CoreWebView2InitializationCompleted += (_, e) => events.Add("initialized " + e.IsSuccess);
                webView.NavigationStarting += (_, e) => events.Add("starting " + new Uri(e.Uri).AbsolutePath);
                webView.SourceChanged += (_, _) => events.Add("source");
                webView.ContentLoading += (_, _) => events.Add("loading");
                webView.NavigationCompleted += (_, e) => events.Add("completed " + e.IsSuccess);
                Check("no web view before it is asked for", webView.CoreWebView2 == null);

                webView.Source = new Uri(server.Url + "a");
                await webView.EnsureCoreWebView2Async();
                Check("web view", webView.CoreWebView2 != null);
                await Until(() => events.Any(e => e.StartsWith("completed")));
                Check("navigation by Source", string.Join("; ", events) == "initialized True; starting /a; source; loading; completed True", string.Join("; ", events));
                Check("script", await webView.ExecuteScriptAsync("document.title") == "\"A\"");

                // The native view lies where the control is: the page is as large as the control. The form counts in
                // pixels and the page in units of 1/96 inch.
                async Task<bool> IsPlaced(string name)
                {
                    await Task.Delay(300);
                    string width = await webView.ExecuteScriptAsync("window.innerWidth"), height = await webView.ExecuteScriptAsync("window.innerHeight");
                    double scale = webView.DeviceDpi / 96.0;
                    bool placed = Math.Abs(double.Parse(width) * scale - webView.Width) <= scale && Math.Abs(double.Parse(height) * scale - webView.Height) <= scale && webView.Width > 100;
                    Check(name, placed, $"{width}x{height} at {scale} / {webView.Width}x{webView.Height}");
                    return placed;
                }

                await IsPlaced("placed");
                form.ClientSize = new Size(600, 400);
                await IsPlaced("follows the form");
                panel.Padding = new Padding(40);
                await IsPlaced("follows its container");

                string? message = null;
                webView.WebMessageReceived += (_, e) => message = e.WebMessageAsJson;
                await webView.ExecuteScriptAsync("window.chrome.webview.postMessage({n: 1})");
                await Until(() => message != null);
                Check("message", message == "{\"n\":1}", message);

                webView.CoreWebView2!.Navigate(server.Url + "b");
                await Until(() => webView.Source?.AbsolutePath == "/b" && webView.CanGoBack);
                Check("source follows, history", webView.Source?.AbsolutePath == "/b" && webView.CanGoBack && !webView.CanGoForward);
                webView.GoBack();
                await Until(() => webView.Source?.AbsolutePath == "/a");
                Check("back", webView.Source?.AbsolutePath == "/a" && webView.CanGoForward, webView.Source?.ToString());

                webView.NavigateToString("<title>S</title><p>text</p>");
                await Until(() => webView.CoreWebView2.DocumentTitle == "S");
                Check("NavigateToString", webView.CoreWebView2.DocumentTitle == "S");

                panel.Visible = false;
                await Task.Delay(300);
                string hidden = await webView.ExecuteScriptAsync("document.visibilityState");
                panel.Visible = true;
                await IsPlaced("shown again with its container");
                Check("hidden with its container", hidden == "\"hidden\"", hidden);

                if (OperatingSystem.IsMacOS())
                {
                    await RunFocusAndClip("WebView2", panel, webView,
                        async html =>
                        {
                            bool done = false;
                            void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e) => done = true;
                            webView.NavigationCompleted += Completed;
                            webView.NavigateToString(html);
                            await Until(() => done);
                            webView.NavigationCompleted -= Completed;
                        },
                        async script => JsonSerializer.Deserialize<string>(await webView.ExecuteScriptAsync(script)) ?? "?");
                }

                webView.Dispose();
                Check("disposed", webView.CoreWebView2 == null);

                // Created while its container hides all of it, as a child window of Windows would be.
                var hiddenView = new WebView2 { Bounds = new Rectangle(5000, 5000, 200, 100) };
                panel.Controls.Add(hiddenView);
                Task ensure = hiddenView.EnsureCoreWebView2Async();
                await Task.WhenAny(ensure, Task.Delay(10000));
                bool created = ensure.IsCompletedSuccessfully && hiddenView.CoreWebView2 != null;
                hiddenView.Bounds = new Rectangle(20, 20, 200, 100);
                await Task.Delay(300);
                string seen = created ? JsonSerializer.Deserialize<string>(await hiddenView.ExecuteScriptAsync("document.visibilityState")) ?? "?" : "-";
                Check("created outside its container, shown once inside", created && seen == "visible", $"{ensure.Status} {seen}");
                panel.Controls.Remove(hiddenView);
                hiddenView.Dispose();
                panel.Controls.Remove(webView);

                // Windows Forms' own control, on the same engine.
                using IDisposable registration = WebBrowserOnCore.Register();
                var browser = new WebBrowser { Dock = DockStyle.Fill };
                ProbeActions.Browser = browser;
                await RunBrowser(panel, browser, server);

                if (int.TryParse(Environment.GetEnvironmentVariable("WINFORMSPROBE_HOLD"), out int hold))
                {
                    await Task.Delay(hold * 1000); // for a look at the form
                }

                browser.Dispose();
                Check("WebBrowser: disposed", browser.IsDisposed && browser.Document == null);

                // A form closed while its web view is alive: the window goes before the control is disposed.
                var other = new Form { Text = "Closed with its web view", ClientSize = new Size(300, 200) };
                var inside = new WebBrowser { Dock = DockStyle.Fill };
                other.Controls.Add(inside);
                bool loaded = false;
                inside.DocumentCompleted += (_, _) => loaded = true;
                other.Show();
                inside.DocumentText = "<title>C</title><input id='c'>";
                await Until(() => loaded && inside.DocumentTitle == "C");
                inside.Focus();
                await Task.Delay(300);
                other.Close();
                await Task.Delay(500);
                Check("WebBrowser: its form closed while it lives", loaded && other.IsDisposed && inside.IsDisposed, $"{loaded} {other.IsDisposed} {inside.IsDisposed}");
                form.Activate();
            }
            catch (Exception e)
            {
                Check("no exception", false, e.ToString());
            }

            Console.WriteLine(s_failures == 0 ? "ALL PASSED" : s_failures + " FAILED");
            form.Close();
            if (_agent != null)
            {
                // Waiting for the agent to stop on this thread, which serves its requests, never ends.
                Environment.Exit(s_failures);
            }

            Environment.ExitCode = s_failures;
            ExitThread();
        }

        private static async Task RunBrowser(Panel panel, WebBrowser browser, Server server)
        {
            var events = new List<string>();
            browser.Navigating += (_, e) => events.Add("navigating " + e.Url.AbsolutePath);
            browser.Navigated += (_, e) => events.Add("navigated " + e.Url.AbsolutePath);
            browser.DocumentCompleted += (_, e) => events.Add("completed " + e.Url.AbsolutePath);
            int titles = 0, backChanges = 0;
            browser.DocumentTitleChanged += (_, _) => titles++;
            browser.CanGoBackChanged += (_, _) => backChanges++;
            var host = new ScriptingHost();
            browser.ObjectForScripting = host;

            Check("WebBrowser: nothing before a navigation", browser.Document == null && browser.Url == null && browser.ReadyState == WebBrowserReadyState.Uninitialized);
            browser.Navigate(server.Url + "w"); // before the control is in a form
            panel.Controls.Add(browser);
            await Until(() => events.Contains("completed /w"));
            Check("WebBrowser: events of a navigation", string.Join("; ", events) == "navigating /w; navigated /w; completed /w", string.Join("; ", events));
            Check("WebBrowser: state", browser.ReadyState == WebBrowserReadyState.Complete && !browser.IsBusy && browser.DocumentTitle == "W" && titles > 0
                && browser.Url?.AbsolutePath == "/w" && browser.DocumentType == "text/html" && browser.EncryptionLevel == WebBrowserEncryptionLevel.Insecure
                && browser.Version > new Version(0, 0),
                $"{browser.ReadyState} {browser.IsBusy} {browser.DocumentTitle} {titles} {browser.Url} {browser.DocumentType} {browser.EncryptionLevel} {browser.Version}");

            HtmlDocument document = browser.Document!;
            await Task.Delay(300);
            Size page = document.Window!.Size;
            double scale = browser.DeviceDpi / 96.0;
            Check("WebBrowser: placed", Math.Abs(page.Width * scale - browser.Width) <= scale && Math.Abs(page.Height * scale - browser.Height) <= scale && browser.Width > 100,
                $"{page} at {scale} / {browser.Size}");

            HtmlElement paragraph = document.GetElementById("p")!;
            Check("document: reads", document.Title == "W" && document.Url?.AbsolutePath == "/w" && document.Body?.TagName == "BODY"
                && paragraph.InnerText == "text" && paragraph.GetAttribute("name") == "para" && paragraph.Parent == document.Body
                && document.GetElementsByTagName("p").Count == 1 && document.Links.Count == 1 && document.All.Count > 5
                && document.BackColor.ToArgb() == Color.FromArgb(0x10, 0x20, 0x30).ToArgb() && document.GetElementById("none") == null
                && document.All["p"] == paragraph && document.Window.Url == document.Url,
                $"{document.Title} {document.Url} {document.Body?.TagName} {paragraph.InnerText} {paragraph.GetAttribute("name")} {document.Links.Count} {document.All.Count} {document.BackColor}");

            paragraph.InnerHtml = "<b>bold</b>";
            paragraph.SetAttribute("title", "tip");
            paragraph.Style = "color: red;";
            HtmlElement added = document.CreateElement("span")!;
            added.InnerText = "new";
            added.Id = "added";
            document.Body!.AppendChild(added);
            document.Title = "W2";
            Check("document: writes", paragraph.FirstChild?.TagName == "B" && paragraph.GetAttribute("title") == "tip" && paragraph.Style.Contains("red")
                && document.GetElementById("added")?.InnerText == "new" && added.Parent == document.Body && document.Title == "W2" && paragraph.OuterHtml.StartsWith("<p"),
                $"{paragraph.OuterHtml} | {paragraph.Style} | {document.GetElementById("added")?.OuterHtml} | {document.Title}");

            Check("document: InvokeScript", Equals(document.InvokeScript("add", [2, 3]), 5) && Equals(document.InvokeScript("join", ["a", "b"]), "ab")
                && document.InvokeScript("missing") == null, $"{document.InvokeScript("add", [2, 3])} {document.InvokeScript("join", ["a", "b"])}");
            Check("window.external", Equals(document.InvokeScript("callHost"), 42) && Equals(document.InvokeScript("hostName"), "host") && host.Calls == 1,
                $"{document.InvokeScript("hostName")} {host.Calls}");

            HtmlElement button = document.GetElementById("btn")!;
            string? clicked = null;
            int plain = 0;
            button.Click += (sender, e) => clicked = e.EventType + " " + (sender as HtmlElement)?.Id;
            button.AttachEventHandler("onclick", (_, _) => plain++);
            button.InvokeMember("click");
            await Until(() => clicked != null && plain == 1);
            Check("element: event", clicked == "click btn" && plain == 1 && document.Title == "clicked", $"{clicked} {plain} {document.Title}");

            // Without scroll bars the document hides what overflows; what the page had set comes back with them.
            const string settings = "String(__lwf.menu) + ' ' + document.documentElement.style.overflow";
            object? untouched = document.InvokeScript("eval", ["document.documentElement.style.overflow = 'scroll'; " + settings]);
            browser.IsWebBrowserContextMenuEnabled = false;
            browser.ScrollBarsEnabled = false;
            object? off = document.InvokeScript("eval", [settings]);
            browser.IsWebBrowserContextMenuEnabled = true;
            browser.ScrollBarsEnabled = true;
            object? on = document.InvokeScript("eval", [settings]);
            Check("WebBrowser: page settings", Equals(untouched, "true scroll") && Equals(off, "false hidden") && Equals(on, "true scroll"), $"{untouched} | {off} | {on}");

            events.Clear();
            browser.Navigate(server.Url + "a");
            await Until(() => events.Contains("completed /a"));
            Check("WebBrowser: history", browser.CanGoBack && !browser.CanGoForward && backChanges == 1 && browser.Document != document
                && paragraph.InnerText.Length == 0 && document.Title.Length == 0 && document.Window.History!.Length == 0 && browser.Document!.Window!.History!.Length == 2,
                $"{browser.CanGoBack} {browser.CanGoForward} {backChanges} {paragraph.InnerText} {browser.Document?.Window?.History?.Length}");
            Check("WebBrowser: GoBack", browser.GoBack());
            await Until(() => browser.Url?.AbsolutePath == "/w" && browser.CanGoForward);
            Check("WebBrowser: went back", browser.Url?.AbsolutePath == "/w" && browser.CanGoForward && !browser.CanGoBack && !browser.GoBack(), browser.Url?.ToString());

            WebBrowserNavigatingEventHandler cancel = (_, e) => e.Cancel = e.Url.AbsolutePath == "/b";
            browser.Navigating += cancel;
            events.Clear();
            browser.Navigate(server.Url + "b");
            await Task.Delay(700);
            browser.Navigating -= cancel;
            Check("WebBrowser: a cancelled navigation", browser.Url?.AbsolutePath == "/w" && !events.Contains("navigated /b") && !browser.IsBusy, string.Join("; ", events));

            events.Clear();
            browser.Navigate(server.Url + "echo", null, Encoding.UTF8.GetBytes("k=v"), "Content-Type: application/x-www-form-urlencoded\r\n");
            await Until(() => events.Contains("completed /echo"));
            Check("WebBrowser: post", browser.Document?.GetElementById("got")?.InnerText == "POST k=v", browser.Document?.Body?.InnerText);

            events.Clear();
            browser.DocumentText = "<title>T</title><p id='t'>typed</p>";
            await Until(() => events.Any(e => e.StartsWith("completed")) && browser.DocumentTitle == "T");
            using (var reader = new StreamReader(browser.DocumentStream!))
            {
                string text = reader.ReadToEnd();
                Check("WebBrowser: DocumentText", browser.DocumentTitle == "T" && browser.DocumentText.Contains("typed") && text == browser.DocumentText
                    && browser.Document?.GetElementById("t")?.InnerText == "typed", browser.DocumentText);
            }

            panel.Visible = false;
            await Task.Delay(300);
            object? hidden = browser.Document!.InvokeScript("eval", ["document.visibilityState"]);
            panel.Visible = true;
            await Task.Delay(300);
            Check("WebBrowser: hidden and shown with its container", Equals(hidden, "hidden")
                && Equals(browser.Document.InvokeScript("eval", ["document.visibilityState"]), "visible"), hidden?.ToString());

            if (OperatingSystem.IsMacOS())
            {
                await RunFocusAndClip("WebBrowser", panel, browser,
                    async html =>
                    {
                        events.Clear();
                        browser.DocumentText = html;
                        await Until(() => events.Any(e => e.StartsWith("completed")) && browser.DocumentTitle == "F");
                    },
                    script => Task.FromResult(browser.Document?.InvokeScript("eval", [script]) as string ?? "?"));
            }
        }

        // What a child window of Windows gives a control for nothing: the Tab order of the form runs through the page, a
        // click into it moves the focus there, and the containers clip it. Driven with the system's own events.
        [System.Runtime.Versioning.SupportedOSPlatform("macos")]
        private static async Task RunFocusAndClip(string name, Panel panel, Control view, Func<string, Task> load, Func<string, Task<string>> eval)
        {
            Form form = view.FindForm()!;
            if (!LibreWinForms.Platform.LibreNativeViews.TryGetHost(form.Handle, out nint window))
            {
                Check(name + ": the window of the form", false);
                return;
            }

            var before = new TextBox { Dock = DockStyle.Top, TabIndex = 0 };
            var after = new Button { Text = "After", Dock = DockStyle.Bottom, TabIndex = 2 };
            var keys = new List<string>();
            after.PreviewKeyDown += (_, e) => keys.Add("after " + e.KeyData);
            before.PreviewKeyDown += (_, e) => keys.Add("before " + e.KeyData);
            view.TabIndex = 1;
            panel.Controls.Add(before);
            panel.Controls.Add(after);
            view.BringToFront(); // the docked view fills what the two others leave
            await load("<title>F</title><input id='i1'><input id='i2'>");
            string active = "?";
            async Task<bool> Active(string id)
            {
                active = await eval("document.activeElement ? document.activeElement.id : ''");
                return active == id;
            }

            async Task Wait(Func<Task<bool>> condition)
            {
                DateTime end = DateTime.UtcNow.AddSeconds(5);
                while (!await condition() && DateTime.UtcNow < end)
                {
                    await Task.Delay(50);
                }
            }

            AppKit.Activate(window);
            await Task.Delay(500);
            before.Focus();
            await Until(() => before.Focused, 5);
            string start = $"{before.Focused} {AppKit.FirstResponder(window)}";

            AppKit.Tab(window, shift: false);
            await Wait(async () => view.Focused && await Active("i1"));
            Check(name + ": Tab into the page", view.Focused && active == "i1" && AppKit.FirstResponder(window) == "WKWebView",
                $"start {start}; {view.Focused} '{active}' {AppKit.FirstResponder(window)}");
            AppKit.Tab(window, shift: false);
            await Wait(() => Active("i2"));
            AppKit.Tab(window, shift: false);
            await Until(() => after.Focused, 5);
            string forward = AppKit.FirstResponder(window);
            Check(name + ": Tab through the page and out", after.Focused && forward != "WKWebView" && !forward.Contains("FocusEdge"),
                $"{after.Focused} {forward} '{active}'");

            AppKit.Tab(window, shift: true);
            await Wait(async () => view.Focused && await Active("i2"));
            Check(name + ": Shift+Tab into the page", view.Focused && active == "i2",
                $"{view.Focused} '{active}' {AppKit.FirstResponder(window)} before={before.Focused} after={after.Focused} keys={string.Join(",", keys)}");
            AppKit.Tab(window, shift: true);
            await Wait(() => Active("i1"));
            AppKit.Tab(window, shift: true);
            await Until(() => before.Focused, 5);
            Check(name + ": Shift+Tab out of the page", before.Focused && AppKit.FirstResponder(window) != "WKWebView",
                $"{before.Focused} {AppKit.FirstResponder(window)} '{active}'");

            double scale = view.DeviceDpi / 96.0;
            Point middle = form.PointToClient(view.PointToScreen(new Point(view.Width / 2, view.Height / 2)));
            AppKit.Click(window, middle, scale);
            await Until(() => view.Focused, 5);
            Check(name + ": a click into the page takes the focus", view.Focused && AppKit.FirstResponder(window) == "WKWebView",
                $"{view.Focused} {AppKit.FirstResponder(window)}");

            // A container smaller than the control: the page keeps its size, and only what the container shows is there.
            panel.Controls.Remove(before);
            panel.Controls.Remove(after);
            before.Dispose();
            after.Dispose();
            panel.Dock = DockStyle.None;
            panel.Bounds = new Rectangle(50, 60, 300, 200);
            view.Dock = DockStyle.None;
            view.Bounds = new Rectangle(150, 100, 300, 200);
            await Task.Delay(500);
            Rectangle shown = form.RectangleToClient(panel.RectangleToScreen(Rectangle.Intersect(panel.ClientRectangle, view.Bounds)));
            Rectangle whole = form.RectangleToClient(view.RectangleToScreen(view.ClientRectangle));
            Point inside = new(shown.Left + shown.Width / 2, shown.Top + shown.Height / 2);
            Point outside = new(whole.Right - 20, whole.Bottom - 20);
            string width = await eval("String(window.innerWidth)");
            Check(name + ": clipped by its container", AppKit.HitsWebView(window, inside, scale) && !AppKit.HitsWebView(window, outside, scale)
                && double.TryParse(width, out double pageWidth) && Math.Abs(pageWidth * scale - view.Width) <= scale,
                $"shown {shown}, whole {whole}: {AppKit.HitsWebView(window, inside, scale)} {AppKit.HitsWebView(window, outside, scale)} page width {width}");
            view.Bounds = new Rectangle(400, 10, 300, 200);
            await Task.Delay(300);
            string visibility = await eval("document.visibilityState");
            Check(name + ": hidden outside its container", !AppKit.HitsWebView(window, new Point(470, 90), scale) && visibility == "hidden", visibility);
            panel.Dock = DockStyle.Fill;
            view.Dock = DockStyle.Fill;
        }

        private static async Task Until(Func<bool> condition, int seconds = 15)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(seconds);
            while (!condition() && DateTime.UtcNow < end)
            {
                await Task.Delay(50);
            }
        }
    }

    /// <summary>What the page reaches as window.external.</summary>
    public sealed class ScriptingHost
    {
        public int Calls { get; private set; }

        public string Name => "host";

        public int Twice(int value)
        {
            Calls++;
            return value * 2;
        }
    }

    private sealed class Server : IDisposable
    {
        private readonly HttpListener _listener = new();

        internal Server()
        {
            Url = $"http://127.0.0.1:{20000 + Environment.ProcessId % 20000}/";
            _listener.Prefixes.Add(Url);
            _listener.Start();
            _ = Task.Run(ServeAsync);
        }

        internal string Url { get; }

        public void Dispose() => _listener.Close();

        private async Task ServeAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                string posted = context.Request.HasEntityBody ? new StreamReader(context.Request.InputStream).ReadToEnd() : string.Empty;
                string body = context.Request.Url!.AbsolutePath switch
                {
                    "/w" => """
                        <title>W</title><body bgcolor="#102030"><p id="p" name="para">text</p><input id="in" value="v">
                        <button id="btn" onclick="document.title='clicked'">B</button><a href="/a">link</a>
                        <script>
                        function add(a, b) { return a + b; }
                        function join(a, b) { return a + b; }
                        function callHost() { return window.external.Twice(21); }
                        function hostName() { return window.external.Name; }
                        </script></body>
                        """,
                    "/echo" => $"<title>E</title><p id=\"got\">{context.Request.HttpMethod} {WebUtility.HtmlEncode(posted)}</p>",
                    "/a" => "<title>A</title><p>a</p>",
                    "/b" => "<title>B</title><p>b</p>",
                    _ => "<title>Other</title>",
                };
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                context.Response.ContentType = "text/html; charset=utf-8";
                context.Response.OutputStream.Write(bytes);
                context.Response.Close();
            }
        }
    }
}
