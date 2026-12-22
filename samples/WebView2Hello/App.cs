using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Button = System.Windows.Controls.Button; // Android has one too

namespace WebView2Hello;

/// <summary>A page and the application send each other messages. WEBVIEW2HELLO_CHECK=1 goes through <see cref="Checks"/>.</summary>
public sealed class App : System.Windows.Application
{
    private const string Page = """
        <!doctype html><title>Hello</title><meta name=viewport content="width=device-width">
        <body style="font: 17px system-ui; padding: 16px">
        <h2>A page in WebView2</h2>
        <button style="font: inherit" onclick="chrome.webview.postMessage({ clicks: ++clicks })">Tell the application</button>
        <p id=answer></p>
        <script>
            let clicks = 0;
            chrome.webview.addEventListener("message", e => answer.textContent = e.data);
        </script>
        """;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var status = new TextBlock { Text = "Starting", Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap };
        var button = new Button { Content = "Tell the page", Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 0, 12), HorizontalAlignment = HorizontalAlignment.Left };
        var webView = new WebView2();
        var panel = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(status, Dock.Top);
        DockPanel.SetDock(button, Dock.Top);
        panel.Children.Add(status);
        panel.Children.Add(button);
        panel.Children.Add(webView);
        MainWindow = new Window { Title = "WebView2Hello", Width = 520, Height = 480, Content = panel };
        MainWindow.Show();

        button.Click += (_, _) => webView.CoreWebView2?.PostWebMessageAsString($"The application says it is {DateTime.Now:T}.");
        webView.WebMessageReceived += (_, message) => status.Text = "The page says " + message.WebMessageAsJson;
        Start(webView, status);
    }

    private async void Start(WebView2 webView, TextBlock status)
    {
        try
        {
            await webView.EnsureCoreWebView2Async();
            status.Text = webView.CoreWebView2!.Environment.BrowserVersionString;
            Console.WriteLine("WEBVIEW2HELLO engine " + status.Text);
            if (Environment.GetEnvironmentVariable("WEBVIEW2HELLO_CHECK") == "1")
            {
                await Checks.RunAsync(webView);
                status.Text = Checks.Failures == 0 ? "All checks passed" : $"{Checks.Failures} checks failed";
                if (!OperatingSystem.IsIOS() && !OperatingSystem.IsAndroid())
                {
                    Shutdown();
                    return;
                }
            }

            webView.NavigateToString(Page);
        }
        catch (PlatformNotSupportedException e)
        {
            // Linux: OpenAvalon has no backend for it yet. Windows: the WebView2 runtime is not installed.
            status.Text = e.Message;
            Console.WriteLine("WEBVIEW2HELLO no engine: " + e.Message);
        }
    }
}
