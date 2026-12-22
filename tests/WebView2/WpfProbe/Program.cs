using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OpenAvalon.Web.WebView2.Wpf;
using OpenAvalon.Web.WebView2.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
#if DEVFLOW
using LeXtudio.DevFlow.Agent.Core;
using LeXtudio.DevFlow.Agent.Wpf;
using Microsoft.Maui.DevFlow.Agent.Core;
#endif

namespace WpfProbe;

/// <summary>What the page calls through window.external.</summary>
[ComVisible(true)]
public sealed class Scripting
{
    public string Name { get; set; } = "host";

    public int Add(int a, int b) => a + b;
}

#if DEVFLOW
/// <summary>What DevFlow can ask the probe while its window is open.</summary>
[DevFlowUIThread]
public static class ProbeActions
{
    internal static WebView2? WebView { get; set; }

    internal static WebBrowser? Browser { get; set; }

    [DevFlowAction("probe.state", Description = "Where the two controls are, what they show, and how wide their pages are")]
    public static string State()
    {
        if (WebView is not { } webView || Browser is not { } browser)
        {
            return JsonSerializer.Serialize(new { success = false, error = "The window is not there yet." });
        }

        PresentationSource? source = PresentationSource.FromVisual(webView);
        return JsonSerializer.Serialize(new
        {
            success = true,
            presentationSource = source?.GetType().FullName,
            hasNativeView = source is ProGPU.Wpf.Interop.IPortableNativeViewHost { NativeViewProvider: { } provider } && provider() != 0,
            webView2 = new
            {
                ready = webView.CoreWebView2 != null,
                source = webView.Source?.ToString(),
                bounds = Bounds(webView),
                pageWidth = webView.CoreWebView2?.ExecuteScript("window.innerWidth"),
                canGoBack = webView.CanGoBack,
            },
            webBrowser = new
            {
                source = browser.Source?.ToString(),
                bounds = Bounds(browser),
                pageWidth = Try(() => browser.InvokeScript("eval", "String(window.innerWidth)")?.ToString()),
                canGoBack = browser.CanGoBack,
            },
        });
    }

    [DevFlowAction("probe.navigate", Description = "Navigates a control: args are 'webview2' or 'webbrowser', and an absolute address")]
    public static string Navigate(string control, string address)
    {
        if (control == "webview2")
        {
            WebView!.Source = new Uri(address);
        }
        else
        {
            Browser!.Navigate(new Uri(address));
        }

        return JsonSerializer.Serialize(new { success = true });
    }

    [DevFlowAction("probe.script", Description = "Runs a script in the WebView2 control's page and returns its value as JSON")]
    public static string Script(string javaScript) =>
        JsonSerializer.Serialize(new { success = true, result = WebView!.CoreWebView2!.ExecuteScript(javaScript) });

    private static string Bounds(FrameworkElement element) =>
        Window.GetWindow(element) is { } window && element.IsVisible
            ? element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize)).ToString()
            : "not shown";

    private static string? Try(Func<string?> read)
    {
        try
        {
            return read();
        }
        catch (Exception e)
        {
            return e.GetType().Name + ": " + e.Message;
        }
    }
}
#endif

internal static class Program
{
    private static int s_failures;

    [STAThread]
    private static int Main()
    {
        var application = new Application();
#if DEVFLOW
        // For a look inside while it runs (with WPFPROBE_HOLD=<seconds> the window stays after the checks):
        // GET /api/v1/ui/tree, and the actions probe.state, probe.navigate and probe.script (ProbeActions below).
        if (int.TryParse(Environment.GetEnvironmentVariable("WPFPROBE_DEVFLOW"), out int port))
        {
            application.AddWpfDevFlowAgent(new AgentOptions { Port = port, RequireMutationLease = false });
        }
#endif
        application.Startup += (_, _) => Run(application);
        application.Run();
        Console.WriteLine(s_failures == 0 ? "ALL PASSED" : s_failures + " FAILED");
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

    private static async void Run(Application application)
    {
        // WPFPROBE_BUILTIN=1 leaves the WebBrowser control on what OpenAvalon has built in, for a comparison.
        using var registration = Environment.GetEnvironmentVariable("WPFPROBE_BUILTIN") == "1" ? null : WebBrowserOnCore.Register();
        using var server = new Server();
        var webView = new WebView2 { Margin = new Thickness(10) };
        var browser = new WebBrowser { Margin = new Thickness(10) };
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var caption = new TextBlock { Text = "WebView2 (left), WebBrowser (right)", Margin = new Thickness(10) };
        Grid.SetColumnSpan(caption, 2);
        Grid.SetRow(webView, 1);
        Grid.SetRow(browser, 1);
        Grid.SetColumn(browser, 1);
        grid.Children.Add(caption);
        grid.Children.Add(webView);
        grid.Children.Add(browser);
        var window = new Window { Title = "WebView2 probe", Width = 900, Height = 500, Content = grid };
        window.Show();
#if DEVFLOW
        (ProbeActions.WebView, ProbeActions.Browser) = (webView, browser);
#endif

        try
        {
            // ---- The WebView2 control.
            var events = new List<string>();
            webView.CoreWebView2InitializationCompleted += (_, e) => events.Add("initialized " + e.IsSuccess);
            webView.NavigationStarting += (_, e) => events.Add("starting " + new Uri(e.Uri).AbsolutePath);
            webView.SourceChanged += (_, _) => events.Add("source");
            webView.ContentLoading += (_, _) => events.Add("loading");
            webView.NavigationCompleted += (_, e) => events.Add("completed " + e.IsSuccess + " in operation " + (Dispatcher.CurrentDispatcher == webView.Dispatcher));
            Check("no web view before it is asked for", webView.CoreWebView2 == null);

            webView.Source = new Uri(server.Url + "a");
            await webView.EnsureCoreWebView2Async();
            Check("web view", webView.CoreWebView2 != null);
            await Until(() => events.Any(e => e.StartsWith("completed")));
            Check("navigation by Source", string.Join("; ", events) == "initialized True; starting /a; source; loading; completed True in operation True",
                string.Join("; ", events));
            Check("script", await webView.ExecuteScriptAsync("document.title") == "\"A\"");

            // The native view lies where the control is: the page is as wide as the control.
            string width = await webView.ExecuteScriptAsync("window.innerWidth");
            Check("placed", Math.Abs(double.Parse(width) - webView.ActualWidth) <= 1 && webView.ActualWidth > 100, $"{width} / {webView.ActualWidth}");
            window.Width = 700;
            await Until(() => Math.Abs(webView.ActualWidth - 330) <= 2);
            await Task.Delay(300);
            width = await webView.ExecuteScriptAsync("window.innerWidth");
            Check("follows the layout", Math.Abs(double.Parse(width) - webView.ActualWidth) <= 1, $"{width} / {webView.ActualWidth}");

            string? message = null;
            webView.WebMessageReceived += (_, e) => message = e.WebMessageAsJson;
            await webView.ExecuteScriptAsync("window.chrome.webview.postMessage({n: 1})");
            await Until(() => message != null);
            Check("message", message == "{\"n\":1}", message);

            webView.CoreWebView2!.Navigate(server.Url + "b");
            await Until(() => webView.Source?.AbsolutePath == "/b" && webView.CanGoBack);
            Check("source follows, history", webView.Source?.AbsolutePath == "/b" && webView.CanGoBack && !webView.CanGoForward);
            webView.ZoomFactor = 1.5;
            Check("zoom", webView.ZoomFactor == 1.5);

            webView.Visibility = Visibility.Collapsed;
            await Task.Delay(200);
            string hidden = await webView.ExecuteScriptAsync("document.visibilityState");
            Check("hidden with the control", hidden == "\"hidden\"", hidden);
            webView.Visibility = Visibility.Visible;

            // ---- WPF's WebBrowser control on the same engine.
            var log = new List<string>();
            browser.Navigating += (_, e) => log.Add("navigating " + e.Uri?.AbsolutePath);
            browser.Navigated += (_, e) => log.Add("navigated " + e.Uri?.AbsolutePath);
            browser.LoadCompleted += (_, e) => log.Add("completed " + e.Uri?.AbsolutePath);
            browser.ObjectForScripting = new Scripting();
            browser.Navigate(new Uri(server.Url + "scripted"));
            await Until(() => log.Any(e => e.StartsWith("completed")));
            Check("WebBrowser events", string.Join("; ", log) == "navigating /scripted; navigated /scripted; completed /scripted", string.Join("; ", log));
            string browserWidth = (string)browser.InvokeScript("eval", "String(window.innerWidth)");
            Check("WebBrowser placed", Math.Abs(double.Parse(browserWidth) - browser.ActualWidth) <= 1, $"{browserWidth} / {browser.ActualWidth}");
            Check("WebBrowser source", browser.Source?.AbsolutePath == "/scripted", browser.Source?.ToString());
            Check("InvokeScript", browser.InvokeScript("twice", 21) is 42 && (string)browser.InvokeScript("greet", "you") == "hello you",
                browser.InvokeScript("twice", 21)?.ToString());
            Check("window.external", (string)browser.InvokeScript("callHost") == "host 5");

            log.Clear();
            browser.NavigateToString("<title>S</title><p id='t'>text</p><script>function text() { return document.getElementById('t').textContent; }</script>");
            await Until(() => log.Any(e => e.StartsWith("completed")));
            Check("NavigateToString", (string)browser.InvokeScript("text") == "text" && browser.Source == null, string.Join("; ", log) + " | " + browser.Source);

            log.Clear();
            browser.Navigate(new Uri(server.Url + "echo"), null, Encoding.UTF8.GetBytes("a=1"), "X-Probe: yes\r\nContent-Type: application/x-www-form-urlencoded");
            await Until(() => log.Any(e => e.StartsWith("completed")));
            Check("post", (string)browser.InvokeScript("eval", "document.body.textContent") == "POST yes a=1",
                browser.InvokeScript("eval", "document.body.textContent")?.ToString());

            log.Clear();
            bool cancel = true;
            browser.Navigating += (_, e) => e.Cancel = cancel;
            browser.Navigate(new Uri(server.Url + "a"));
            await Task.Delay(800);
            Check("cancelled", string.Join("; ", log) == "navigating /a" && browser.Source?.AbsolutePath == "/echo", string.Join("; ", log) + " | " + browser.Source);
            cancel = false;

            browser.Navigate(new Uri(server.Url + "a"));
            await Until(() => browser.Source?.AbsolutePath == "/a" && browser.CanGoBack);
            log.Clear();
            browser.GoBack();
            await Until(() => log.Any(e => e.StartsWith("completed")));
            Check("back", browser.Source?.AbsolutePath == "/echo" && browser.CanGoForward, browser.Source + " | " + string.Join("; ", log));

            // ---- Both controls in a ScrollViewer: what is scrolled out of its viewport is not there, as a child window of
            // Windows is clipped by the windows of its containers.
            if (OperatingSystem.IsMacOS())
            {
                webView.ZoomFactor = 1; // the page measures its size in CSS pixels
                await RunScrolled("WebView2", grid, webView, 0, async script => await webView.ExecuteScriptAsync(script));
                await RunScrolled("WebBrowser", grid, browser, 1, script => Task.FromResult("\"" + browser.InvokeScript("eval", script) + "\""));
            }

            if (Environment.GetEnvironmentVariable("WPFPROBE_HOLD") is { Length: > 0 } hold)
            {
                await Task.Delay(int.Parse(hold) * 1000); // for a look at the window
            }

            webView.Dispose();
            browser.Dispose();
            Check("disposed", webView.CoreWebView2 == null);
        }
        catch (Exception e)
        {
            Check("no exception", false, e.ToString());
        }

        application.Shutdown();
    }

    // The control moves into a ScrollViewer in its cell, below 150 units of other content, with 300 units of height.
    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private static async Task RunScrolled(string name, Grid grid, FrameworkElement control, int column, Func<string, Task<string>> eval)
    {
        grid.Children.Remove(control);
        control.Margin = new Thickness(0);
        control.Height = 300;
        var viewer = new ScrollViewer
        {
            Margin = new Thickness(10),
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Content = new StackPanel { Children = { new Border { Height = 150 }, control, new Border { Height = 600 } } },
        };
        Grid.SetRow(viewer, 1);
        Grid.SetColumn(viewer, column);
        grid.Children.Add(viewer);
        await Task.Delay(500);

        var root = (Visual)PresentationSource.FromVisual(viewer)!.RootVisual;
        Rect port = viewer.TransformToAncestor(root).TransformBounds(new Rect(viewer.RenderSize));
        double x = port.X + port.Width / 2;
        var above = new Point(x, port.Y - 5); // the caption row
        var inside = new Point(x, port.Y + 100);
        viewer.ScrollToVerticalOffset(250); // the control lies from 100 above the viewport to 200 inside it
        await Task.Delay(500);
        Check(name + ": clipped by the viewport of a ScrollViewer", NativeHit.HitsWebView(control, inside) && !NativeHit.HitsWebView(control, above),
            $"inside {NativeHit.HitsWebView(control, inside)}, above {NativeHit.HitsWebView(control, above)}, viewport {port}");
        string height = await eval("String(window.innerHeight)");
        Check(name + ": keeps its size when clipped", Math.Abs(double.Parse(height.Trim('"'), System.Globalization.CultureInfo.InvariantCulture) - control.ActualHeight) <= 1,
            $"{height} / {control.ActualHeight}");

        viewer.ScrollToVerticalOffset(460); // all of it above the viewport, its bottom 10 units behind the caption row
        await Task.Delay(500);
        var behindCaption = new Point(x, port.Y - 20);
        string visibility = await eval("document.visibilityState");
        Check(name + ": hidden when scrolled out", !NativeHit.HitsWebView(control, behindCaption) && visibility == "\"hidden\"", visibility);

        viewer.ScrollToVerticalOffset(0);
        await Task.Delay(500);
        visibility = await eval("document.visibilityState");
        Check(name + ": shown when scrolled back", NativeHit.HitsWebView(control, new Point(x, port.Y + 200)) && visibility == "\"visible\"", visibility);
    }

    private static async Task Until(Func<bool> condition, int seconds = 15)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition() && DateTime.UtcNow < end)
        {
            await Task.Delay(50);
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
                    "/scripted" => "<title>Scripted</title><script>function twice(n) { return n * 2; } function greet(s) { return 'hello ' + s; } " +
                        "function callHost() { return window.external.Name + ' ' + window.external.Add(2, 3); }</script>",
                    "/echo" => $"{context.Request.HttpMethod} {context.Request.Headers["X-Probe"]} " + new StreamReader(context.Request.InputStream).ReadToEnd(),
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
