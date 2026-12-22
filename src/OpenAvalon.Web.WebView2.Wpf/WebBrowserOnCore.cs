using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using OpenAvalon.Web.WebView2.Core;
using OpenAvalon.Web.WebView2.Core.Backends;
using Microsoft.Web.WebView2.Core;
using ProGPU.Wpf.Interop;

namespace OpenAvalon.Web.WebView2.Wpf;

/// <summary>Puts WPF's own <see cref="System.Windows.Controls.WebBrowser"/> control on the engine of WebView2 Core.</summary>
public static class WebBrowserOnCore
{
    /// <summary>
    /// From now on a WebBrowser control shows its pages through WebView2 Core. Call it before the first WebBrowser is
    /// used; disposing the result gives the control back what OpenAvalon has built in.
    /// </summary>
    public static IDisposable Register() => PortableWpfServiceRegistry.RegisterWebView(new Service());

    private sealed class Service : IPortableWebViewService
    {
        public IPortableWebView? Create(IPortableWebViewClient client, string documentScript) =>
            WebViewBackends.Current == null ? null : new WebView(client, documentScript);
    }

    // The control navigates before it has a place in a window, and the web view needs a parent view: calls wait until then.
    private sealed class WebView(IPortableWebViewClient client, string documentScript) : IPortableWebView
    {
        private readonly List<Action<CoreWebView2>> _waiting = [];
        private CoreWebView2Controller? _controller;
        private bool _creating, _disposed, _hasNavigated;
        private string? _requested; // the address of a navigation that waits
        private (nint Parent, Rect Bounds, Rect Visible, System.Windows.Size Client)? _place;
        private ulong _starting, _shown;
        private string _startingUri = string.Empty;

        public string? Url => _controller == null ? _requested : _hasNavigated ? _controller.CoreWebView2.Source : null;

        public bool CanGoBack => _controller?.CoreWebView2.CanGoBack == true;

        public bool CanGoForward => _controller?.CoreWebView2.CanGoForward == true;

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

        public void NavigateToHtml(ReadOnlySpan<byte> document)
        {
            // As a browser reads a file: a byte order mark decides, else UTF-8.
            using var reader = new StreamReader(new MemoryStream(document.ToArray()), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string html = reader.ReadToEnd();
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

        public void Refresh(bool noCache) => Run(webView => webView.Reload());

        public string? Evaluate(string script)
        {
            if (_controller == null)
            {
                throw new InvalidOperationException("The page is not shown yet.");
            }

            // A script that throws gives null, as a value that is no string does not belong here.
            string json = _controller.CoreWebView2.ExecuteScript(script);
            using JsonDocument value = JsonDocument.Parse(json);
            return value.RootElement.ValueKind == JsonValueKind.String
                ? value.RootElement.GetString()
                : throw new InvalidOperationException("The script failed or did not return a string.");
        }

        public void Show(nint parent, in PortableRect bounds, double clientWidth, double clientHeight) => Show(parent, bounds, bounds, clientWidth, clientHeight);

        // The control passes what its containers leave to be seen of it.
        public void Show(nint parent, in PortableRect bounds, in PortableRect visible, double clientWidth, double clientHeight)
        {
            _place = (parent, new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height), new Rect(visible.X, visible.Y, visible.Width, visible.Height),
                new System.Windows.Size(clientWidth, clientHeight));
            if (_controller != null)
            {
                Place();
            }
            else if (!_creating)
            {
                _creating = true;
                Create(parent);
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
            if (_place is not var (parent, bounds, visible, client))
            {
                _controller!.IsVisible = false;
                return;
            }

            _controller!.ParentWindow = parent;
            System.Drawing.Size parentSize = _controller.GetParentSize();
            _controller.Bounds = WebViewPlacement.ToParent(bounds, client, parentSize);
            _controller.SetClip(WebViewPlacement.ToParent(visible, client, parentSize));
            _controller.IsVisible = true;
        }

        private async void Create(nint parent)
        {
            try
            {
                CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync();
                CoreWebView2Controller controller = await environment.CreateCoreWebView2ControllerAsync(parent);
                if (_disposed)
                {
                    controller.Close();
                    return;
                }

                CoreWebView2 webView = controller.CoreWebView2;
                webView.Settings.AreDefaultScriptDialogsEnabled = false; // WPF shows them, and window.external comes through prompt()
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

                    client.LoadCompleted(url);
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
