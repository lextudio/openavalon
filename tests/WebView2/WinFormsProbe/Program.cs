using System.Net;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using LeXtudio.DevFlow.Agent.Core;
using LeXtudio.DevFlow.Agent.WinForms;
using LeXtudio.Web.WebView2.Core;
using Microsoft.Maui.DevFlow.Agent.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WinFormsProbe;

/// <summary>What DevFlow can ask the probe while its form is open.</summary>
[DevFlowUIThread]
public static class ProbeActions
{
    internal static WebView2? WebView { get; set; }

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

                if (int.TryParse(Environment.GetEnvironmentVariable("WINFORMSPROBE_HOLD"), out int hold))
                {
                    await Task.Delay(hold * 1000); // for a look at the form
                }

                webView.Dispose();
                Check("disposed", webView.CoreWebView2 == null);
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

        private static async Task Until(Func<bool> condition, int seconds = 15)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(seconds);
            while (!condition() && DateTime.UtcNow < end)
            {
                await Task.Delay(50);
            }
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

                string body = context.Request.Url!.AbsolutePath switch
                {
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
