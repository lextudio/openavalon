using System.Windows;
using System.Windows.Threading;
using OpenAvalon.Web.WebView2.Core;
using OpenAvalon.Web.WebView2.Wpf;
using Microsoft.Web.WebView2.Core;

namespace Microsoft.Web.WebView2.Wpf;

/// <summary>
/// Shows web pages, with the API of Microsoft's WebView2 control for WPF. The pages are drawn by a native view of the
/// system, which lies above everything WPF draws in the window, as the window of Microsoft's control does on Windows.
/// </summary>
public class WebView2 : FrameworkElement, IDisposable
{
    /// <summary>Identifies <see cref="Source"/>.</summary>
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(Uri), typeof(WebView2), new PropertyMetadata(null, (d, e) => ((WebView2)d).OnSourceChanged((Uri?)e.NewValue)));

    /// <summary>Identifies <see cref="ZoomFactor"/>.</summary>
    public static readonly DependencyProperty ZoomFactorProperty = DependencyProperty.Register(
        nameof(ZoomFactor), typeof(double), typeof(WebView2), new PropertyMetadata(1.0, (d, e) => ((WebView2)d).OnZoomFactorChanged((double)e.NewValue)));

    private static readonly DependencyPropertyKey CanGoBackKey = DependencyProperty.RegisterReadOnly(
        nameof(CanGoBack), typeof(bool), typeof(WebView2), new PropertyMetadata(false));

    private static readonly DependencyPropertyKey CanGoForwardKey = DependencyProperty.RegisterReadOnly(
        nameof(CanGoForward), typeof(bool), typeof(WebView2), new PropertyMetadata(false));

    /// <summary>Identifies <see cref="CanGoBack"/>.</summary>
    public static readonly DependencyProperty CanGoBackProperty = CanGoBackKey.DependencyProperty;

    /// <summary>Identifies <see cref="CanGoForward"/>.</summary>
    public static readonly DependencyProperty CanGoForwardProperty = CanGoForwardKey.DependencyProperty;

    private readonly TaskCompletionSource _initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CoreWebView2Environment? _environment;
    private CoreWebView2Controller? _controller;
    private bool _requested, _creating, _disposed, _settingSource;

    /// <summary>Creates the control. The web view itself is made when the control is shown and has an address, or on request.</summary>
    public WebView2()
    {
        LayoutUpdated += (_, _) => Place();
        IsVisibleChanged += (_, _) => Place();
        Loaded += (_, _) => Place();
        PresentationSource.AddSourceChangedHandler(this, (_, _) => Place());
    }

    /// <summary>The web view is there (or could not be made): <see cref="CoreWebView2"/> can be used.</summary>
    public event EventHandler<CoreWebView2InitializationCompletedEventArgs>? CoreWebView2InitializationCompleted;

    /// <inheritdoc cref="Core.CoreWebView2.NavigationStarting"/>
    public event EventHandler<CoreWebView2NavigationStartingEventArgs>? NavigationStarting;

    /// <inheritdoc cref="Core.CoreWebView2.SourceChanged"/>
    public event EventHandler<CoreWebView2SourceChangedEventArgs>? SourceChanged;

    /// <inheritdoc cref="Core.CoreWebView2.ContentLoading"/>
    public event EventHandler<CoreWebView2ContentLoadingEventArgs>? ContentLoading;

    /// <inheritdoc cref="Core.CoreWebView2.NavigationCompleted"/>
    public event EventHandler<CoreWebView2NavigationCompletedEventArgs>? NavigationCompleted;

    /// <inheritdoc cref="Core.CoreWebView2.WebMessageReceived"/>
    public event EventHandler<CoreWebView2WebMessageReceivedEventArgs>? WebMessageReceived;

    /// <summary><see cref="ZoomFactor"/> changed.</summary>
    public event EventHandler<EventArgs>? ZoomFactorChanged;

    /// <summary>The page. Null until <see cref="CoreWebView2InitializationCompleted"/>.</summary>
    public CoreWebView2? CoreWebView2 => _controller?.CoreWebView2;

    /// <summary>The address shown. Setting it navigates, and makes the web view if there is none yet.</summary>
    public Uri? Source
    {
        get => (Uri?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>The zoom of the page, 1 for 100%.</summary>
    public double ZoomFactor
    {
        get => (double)GetValue(ZoomFactorProperty);
        set => SetValue(ZoomFactorProperty, value);
    }

    /// <summary>Whether <see cref="GoBack"/> has a page to go to.</summary>
    public bool CanGoBack => (bool)GetValue(CanGoBackProperty);

    /// <summary>Whether <see cref="GoForward"/> has a page to go to.</summary>
    public bool CanGoForward => (bool)GetValue(CanGoForwardProperty);

    /// <summary>
    /// Makes the web view if there is none yet. The task ends when it is there, which needs the control to be shown in
    /// a window: until then the task waits.
    /// </summary>
    /// <param name="environment">The environment to make it in; null for the default one.</param>
    public Task EnsureCoreWebView2Async(CoreWebView2Environment? environment = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        VerifyAccess();
        if (!_requested)
        {
            _requested = true;
            _environment = environment;
            Place();
        }

        return _initialized.Task;
    }

    /// <inheritdoc cref="Core.CoreWebView2.NavigateToString"/>
    public void NavigateToString(string htmlContent) => Ready.NavigateToString(htmlContent);

    /// <inheritdoc cref="Core.CoreWebView2.Reload"/>
    public void Reload() => Ready.Reload();

    /// <inheritdoc cref="Core.CoreWebView2.Stop"/>
    public void Stop() => Ready.Stop();

    /// <summary>Goes to the page before, if there is one.</summary>
    public void GoBack() => CoreWebView2?.GoBack();

    /// <summary>Goes to the page after, if there is one.</summary>
    public void GoForward() => CoreWebView2?.GoForward();

    /// <inheritdoc cref="Core.CoreWebView2.ExecuteScriptAsync"/>
    public Task<string> ExecuteScriptAsync(string javaScript) => Ready.ExecuteScriptAsync(javaScript);

    /// <summary>Closes the web view.</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Closes the web view.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _controller?.Close();
            _controller = null;
            _initialized.TrySetException(new ObjectDisposedException(nameof(WebView2)));
        }
    }

    private CoreWebView2 Ready => CoreWebView2 ?? throw new InvalidOperationException(
        "The web view is not there yet. Wait for EnsureCoreWebView2Async or CoreWebView2InitializationCompleted.");

    private void OnSourceChanged(Uri? source)
    {
        if (_settingSource)
        {
            return;
        }

        if (source == null)
        {
            throw new NotImplementedException("The Source of a WebView2 cannot be set to null.");
        }

        if (!source.IsAbsoluteUri)
        {
            throw new ArgumentException("Only absolute URIs are allowed.", nameof(Source));
        }

        if (CoreWebView2 is { } webView)
        {
            if (webView.Source != source.AbsoluteUri)
            {
                webView.Navigate(source.AbsoluteUri);
            }
        }
        else if (!_disposed)
        {
            _ = EnsureCoreWebView2Async();
        }
    }

    private void OnZoomFactorChanged(double zoomFactor)
    {
        if (_controller != null && _controller.ZoomFactor != zoomFactor)
        {
            _controller.ZoomFactor = zoomFactor;
        }
    }

    private void Place()
    {
        if (_disposed)
        {
            return;
        }

        bool isPlaced = WebViewPlacement.TryGet(this, out nint parent, out Rect bounds, out Rect visible, out Size client);
        bool isSeen = isPlaced && !visible.IsEmpty;
        if (_controller == null)
        {
            if (isPlaced && _requested && !_creating)
            {
                _creating = true;
                Create(parent);
            }

            return;
        }

        if (isPlaced)
        {
            _controller.ParentWindow = parent;
            System.Drawing.Size parentSize = _controller.GetParentSize();
            _controller.Bounds = WebViewPlacement.ToParent(bounds, client, parentSize);
            // The containers clip the view, as the windows they would be on Windows clip a child window.
            _controller.SetClip(WebViewPlacement.ToParent(visible, client, parentSize));
        }

        if (_controller.IsVisible != isSeen)
        {
            _controller.IsVisible = isSeen;
        }
    }

    private async void Create(nint parent)
    {
        Exception? failure = null;
        try
        {
            _environment ??= await CoreWebView2Environment.CreateAsync();
            CoreWebView2Controller controller = await _environment.CreateCoreWebView2ControllerAsync(parent);
            if (_disposed)
            {
                controller.Close();
                return;
            }

            CoreWebView2 webView = controller.CoreWebView2;
            // The system calls outside of any dispatcher operation: handlers run inside one, as they expect.
            webView.NavigationStarting += (_, e) => Raise(() => NavigationStarting?.Invoke(this, e));
            webView.ContentLoading += (_, e) => Raise(() => ContentLoading?.Invoke(this, e));
            webView.NavigationCompleted += (_, e) => Raise(() => NavigationCompleted?.Invoke(this, e));
            webView.WebMessageReceived += (_, e) => Raise(() => WebMessageReceived?.Invoke(this, e));
            webView.HistoryChanged += (_, _) => Raise(UpdateHistory);
            webView.SourceChanged += (_, e) => Raise(() =>
            {
                if (Uri.TryCreate(webView.Source, UriKind.Absolute, out Uri? source))
                {
                    _settingSource = true;
                    try
                    {
                        SetCurrentValue(SourceProperty, source);
                    }
                    finally
                    {
                        _settingSource = false;
                    }
                }

                SourceChanged?.Invoke(this, e);
            });
            controller.ZoomFactorChanged += (_, _) => Raise(() =>
            {
                SetCurrentValue(ZoomFactorProperty, controller.ZoomFactor);
                ZoomFactorChanged?.Invoke(this, EventArgs.Empty);
            });

            _controller = controller;
            if (ZoomFactor != 1)
            {
                controller.ZoomFactor = ZoomFactor;
            }

            Place();
        }
        catch (Exception e)
        {
            failure = e;
        }

        if (failure == null)
        {
            _initialized.TrySetResult();
        }
        else
        {
            _initialized.TrySetException(failure);
        }

        CoreWebView2InitializationCompleted?.Invoke(this, new CoreWebView2InitializationCompletedEventArgs(failure));
        if (failure == null && Source is { } address && CoreWebView2 is { } created)
        {
            created.Navigate(address.AbsoluteUri);
        }
    }

    private void UpdateHistory()
    {
        if (CoreWebView2 is { } webView)
        {
            SetValue(CanGoBackKey, webView.CanGoBack);
            SetValue(CanGoForwardKey, webView.CanGoForward);
        }
    }

    private void Raise(Action raise) => Dispatcher.Invoke(raise, DispatcherPriority.Send);
}
