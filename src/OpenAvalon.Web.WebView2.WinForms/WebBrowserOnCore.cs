using System.Drawing;
using System.Text.Json;
using OpenAvalon.Web.WebView2.Core;
using OpenAvalon.Web.WebView2.Core.Backends;
using LibreWinForms.Platform;
using Microsoft.Web.WebView2.Core;

namespace OpenAvalon.Web.WebView2.WinForms;

/// <summary>Puts Windows Forms' own <see cref="System.Windows.Forms.WebBrowser"/> control on the engine of WebView2 Core.</summary>
public static class WebBrowserOnCore
{
    /// <summary>
    /// From now on a WebBrowser control shows its pages through WebView2 Core. Call it before the first WebBrowser is
    /// created; disposing the result leaves later controls empty again.
    /// </summary>
    public static IDisposable Register() => LibreWebBrowsers.Register(new Service());

    private sealed class Service : ILibreWebBrowserService
    {
        public ILibreWebBrowser? Create(ILibreWebBrowserClient client, string documentScript) =>
            WebViewBackends.Current == null ? null : new WebView(client, documentScript);
    }

    // The control navigates before it has a place in a window, and the web view needs a parent view: calls wait until then.
    private sealed class WebView(ILibreWebBrowserClient client, string documentScript) : ILibreWebBrowser
    {
        private readonly List<Action<CoreWebView2>> _waiting = [];
        private CoreWebView2Controller? _controller;
        private bool _creating, _disposed, _hasNavigated;
        private string? _requested; // the address of a navigation that waits
        private (nint Window, Rectangle Bounds, Rectangle Clip, Size Client)? _place;
        private bool _hasFocus;
        private ulong _starting, _shown;
        private string _startingUri = string.Empty;

        public string? Url => _controller == null ? _requested : _hasNavigated ? _controller.CoreWebView2.Source : null;

        public string Title => _controller?.CoreWebView2.DocumentTitle ?? string.Empty;

        public bool CanGoBack => _controller?.CoreWebView2.CanGoBack == true;

        public bool CanGoForward => _controller?.CoreWebView2.CanGoForward == true;

        public string EngineVersion => _controller?.CoreWebView2.Environment.BrowserVersionString ?? string.Empty;

        public void Navigate(string url, byte[]? postData, string? headers)
        {
            _requested = url;
            Run(webView =>
            {
                if (postData == null && string.IsNullOrWhiteSpace(headers))
                {
                    webView.Navigate(url);
                }
                else
                {
                    webView.NavigateWithWebResourceRequest(webView.Environment.CreateWebResourceRequest(
                        url, postData == null ? "GET" : "POST", postData == null ? null : new MemoryStream(postData), headers));
                }
            });
        }

        public void NavigateToHtml(string html)
        {
            _requested = "about:blank";
            Run(webView => webView.NavigateToString(html));
        }

        public void Stop()
        {
            _waiting.Clear();
            _controller?.CoreWebView2.Stop();
        }

        public void GoBack() => Run(webView => webView.GoBack());

        public void GoForward() => Run(webView => webView.GoForward());

        public void Refresh() => Run(webView => webView.Reload());

        public string? Evaluate(string script)
        {
            if (_controller == null)
            {
                return null;
            }

            try
            {
                using JsonDocument value = JsonDocument.Parse(_controller.CoreWebView2.ExecuteScript(script));
                return value.RootElement.ValueKind == JsonValueKind.String ? value.RootElement.GetString() : null;
            }
            catch (Exception e) when (e is InvalidOperationException or JsonException)
            {
                return null; // a script of the page waits for the application, or the script failed
            }
        }

        public bool HasFocus => _hasFocus;

        public void Show(nint windowHandle, Rectangle bounds, Rectangle clip, Size client)
        {
            _place = (windowHandle, bounds, clip, client);
            if (_controller != null)
            {
                Place();
            }
            else if (!_creating && !_disposed && LibreNativeViews.TryGetHost(windowHandle, out nint host))
            {
                _creating = true;
                Create(host);
            }
        }

        public void Hide()
        {
            _place = null;
            if (_controller != null)
            {
                _controller.IsVisible = false;
            }
        }

        public void Focus(LibreWebBrowserFocus reason) => _controller?.MoveFocus(reason switch
        {
            LibreWebBrowserFocus.Next => CoreWebView2MoveFocusReason.Next,
            LibreWebBrowserFocus.Previous => CoreWebView2MoveFocusReason.Previous,
            _ => CoreWebView2MoveFocusReason.Programmatic,
        });

        public void ReleaseFocus() => _controller?.ReleaseFocus();

        public void Dispose()
        {
            _disposed = true;
            _waiting.Clear();
            _controller?.Close();
            _controller = null;
        }

        private void Run(Action<CoreWebView2> call)
        {
            if (_controller != null)
            {
                call(_controller.CoreWebView2);
            }
            else if (!_disposed)
            {
                _waiting.Add(call);
            }
        }

        private void Place()
        {
            if (_place is not var (window, bounds, clip, client) || !LibreNativeViews.TryGetHost(window, out nint host))
            {
                _controller!.IsVisible = false;
                return;
            }

            _controller!.ParentWindow = host;
            // The view counts in the units of its parent, which are not those of the form on every system.
            Size parent = _controller.GetParentSize();
            double scaleX = (double)parent.Width / client.Width, scaleY = (double)parent.Height / client.Height;
            Rectangle Scale(Rectangle area)
            {
                int left = (int)Math.Round(area.Left * scaleX), top = (int)Math.Round(area.Top * scaleY);
                return new Rectangle(left, top, (int)Math.Round(area.Right * scaleX) - left, (int)Math.Round(area.Bottom * scaleY) - top);
            }

            _controller.Bounds = Scale(bounds);
            _controller.SetClip(Scale(clip)); // the containers of the control, as windows would clip it on Windows
            _controller.IsVisible = true;
        }

        private async void Create(nint host)
        {
            try
            {
                CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync();
                CoreWebView2Controller controller = await environment.CreateCoreWebView2ControllerAsync(host);
                if (_disposed)
                {
                    controller.Close();
                    return;
                }

                CoreWebView2 webView = controller.CoreWebView2;
                webView.Settings.AreDefaultScriptDialogsEnabled = false; // the control shows them, and window.external comes through prompt()
                await webView.AddScriptToExecuteOnDocumentCreatedAsync(documentScript);
                if (_disposed)
                {
                    controller.Close(); // disposed while the script was added
                    return;
                }

                webView.NavigationStarting += (_, e) =>
                {
                    (_starting, _startingUri) = (e.NavigationId, e.Uri);
                    e.Cancel = !client.Navigating(e.Uri);
                };
                webView.ContentLoading += (_, e) =>
                {
                    (_shown, _hasNavigated) = (e.NavigationId, true);
                    client.Navigated(webView.Source);
                };
                webView.NavigationCompleted += (_, e) =>
                {
                    if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
                    {
                        return; // cancelled by a handler, or replaced by another navigation
                    }

                    // An address that cannot be loaded never shows a document: the control hears about it all the same.
                    string url = webView.Source;
                    if (e.NavigationId != _shown)
                    {
                        url = e.NavigationId == _starting ? _startingUri : url;
                        _hasNavigated = true;
                        client.Navigated(url);
                        if (_disposed)
                        {
                            return; // a handler of the application has disposed the control
                        }
                    }

                    client.Completed(url);
                };
                webView.DocumentTitleChanged += (_, _) => client.TitleChanged();
                webView.HistoryChanged += (_, _) => client.HistoryChanged();
                webView.WebMessageReceived += (_, e) => client.Message(e.WebMessageAsJson);
                webView.NewWindowRequested += (_, e) =>
                {
                    client.NewWindow(e.Uri);
                    e.Handled = true; // the control has no second window
                };
                webView.ScriptDialogOpening += (_, e) =>
                {
                    switch (e.Kind)
                    {
                        case CoreWebView2ScriptDialogKind.Alert:
                            client.Alert(e.Message);
                            e.Accept();
                            break;
                        case CoreWebView2ScriptDialogKind.Confirm when client.Confirm(e.Message):
                            e.Accept();
                            break;
                        case CoreWebView2ScriptDialogKind.Prompt when client.Prompt(e.Message, e.DefaultText) is { } answer:
                            e.ResultText = answer;
                            e.Accept();
                            break;
                    }
                };

                // The control takes the focus of the form with the web view, and the next control takes it after the page.
                controller.GotFocus += (_, _) =>
                {
                    _hasFocus = true;
                    client.GotFocus();
                };
                controller.LostFocus += (_, _) => _hasFocus = false;
                controller.MoveFocusRequested += (_, e) => e.Handled = client.MoveFocus(e.Reason == CoreWebView2MoveFocusReason.Next);
                _controller = controller;
                Place();
                Action<CoreWebView2>[] waiting = [.. _waiting];
                _waiting.Clear();
                foreach (Action<CoreWebView2> call in waiting)
                {
                    call(webView);
                }
            }
            catch (Exception e)
            {
                _creating = false;
                System.Diagnostics.Trace.TraceWarning("WebBrowser: the web view could not be created. " + e);
            }
        }
    }
}
