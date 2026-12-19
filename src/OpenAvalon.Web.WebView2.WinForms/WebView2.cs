using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using LeXtudio.Web.WebView2.Core;
using LibreWinForms.Platform;
using Microsoft.Web.WebView2.Core;

namespace Microsoft.Web.WebView2.WinForms;

/// <summary>
/// Shows web pages, with the API of Microsoft's WebView2 control for Windows Forms. The pages are drawn by a native
/// view of the system, which lies above everything Windows Forms draws in the window, as the window of Microsoft's
/// control does on Windows.
/// </summary>
public class WebView2 : Control
{
    private readonly TaskCompletionSource _initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<Control> _ancestors = [];
    private CoreWebView2Environment? _environment;
    private CoreWebView2Controller? _controller;
    private Uri? _source;
    private double _zoomFactor = 1;
    private bool _requested, _creating, _closed;

    /// <summary>Creates the control. The web view itself is made when the control is shown and has an address, or on request.</summary>
    public WebView2()
    {
        SetStyle(ControlStyles.Selectable, true);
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
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CoreWebView2? CoreWebView2 => _controller?.CoreWebView2;

    /// <summary>The address shown. Setting it navigates, and makes the web view if there is none yet.</summary>
    [DefaultValue(null)]
    public Uri? Source
    {
        get => _source;
        set
        {
            if (value == null)
            {
                throw new NotImplementedException("The Source of a WebView2 cannot be set to null.");
            }

            if (!value.IsAbsoluteUri)
            {
                throw new ArgumentException("Only absolute URIs are allowed.", nameof(value));
            }

            _source = value;
            if (CoreWebView2 is { } webView)
            {
                if (webView.Source != value.AbsoluteUri)
                {
                    webView.Navigate(value.AbsoluteUri);
                }
            }
            else if (!_closed)
            {
                _ = EnsureCoreWebView2Async();
            }
        }
    }

    /// <summary>The zoom of the page, 1 for 100%.</summary>
    [DefaultValue(1.0)]
    public double ZoomFactor
    {
        get => _zoomFactor;
        set
        {
            _zoomFactor = value;
            if (_controller != null && _controller.ZoomFactor != value)
            {
                _controller.ZoomFactor = value;
            }
        }
    }

    /// <summary>Whether <see cref="GoBack"/> has a page to go to.</summary>
    [Browsable(false)]
    public bool CanGoBack => CoreWebView2?.CanGoBack == true;

    /// <summary>Whether <see cref="GoForward"/> has a page to go to.</summary>
    [Browsable(false)]
    public bool CanGoForward => CoreWebView2?.CanGoForward == true;

    /// <summary>
    /// Makes the web view if there is none yet. The task ends when it is there, which needs the control to be shown in
    /// a form: until then the task waits.
    /// </summary>
    /// <param name="environment">The environment to make it in; null for the default one.</param>
    public Task EnsureCoreWebView2Async(CoreWebView2Environment? environment = null)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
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

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_closed)
        {
            _closed = true;
            Watch(null);
            _controller?.Close();
            _controller = null;
            _initialized.TrySetException(new ObjectDisposedException(nameof(WebView2)));
        }

        base.Dispose(disposing);
    }

    /// <inheritdoc/>
    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);
        Watch(this);
        Place();
    }

    /// <inheritdoc/>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Watch(this);
        Place();
    }

    /// <inheritdoc/>
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        Place();
    }

    /// <inheritdoc/>
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Place();
    }

    /// <inheritdoc/>
    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        Place();
    }

    private CoreWebView2 Ready => CoreWebView2 ?? throw new InvalidOperationException(
        "The web view is not there yet. Wait for EnsureCoreWebView2Async or CoreWebView2InitializationCompleted.");

    // The native view lies in the window, not in this control: it has to follow when a container above moves, is
    // resized, hidden or put elsewhere.
    private void Watch(Control? from)
    {
        foreach (Control ancestor in _ancestors)
        {
            ancestor.LocationChanged -= OnAncestorChanged;
            ancestor.SizeChanged -= OnAncestorChanged;
            ancestor.VisibleChanged -= OnAncestorChanged;
            ancestor.ParentChanged -= OnAncestorParentChanged;
        }

        _ancestors.Clear();
        for (Control? ancestor = from?.Parent; ancestor != null; ancestor = ancestor.Parent)
        {
            _ancestors.Add(ancestor);
            ancestor.LocationChanged += OnAncestorChanged;
            ancestor.SizeChanged += OnAncestorChanged;
            ancestor.VisibleChanged += OnAncestorChanged;
            ancestor.ParentChanged += OnAncestorParentChanged;
        }
    }

    private void OnAncestorChanged(object? sender, EventArgs e) => Place();

    private void OnAncestorParentChanged(object? sender, EventArgs e)
    {
        Watch(this);
        Place();
    }

    // False while the control is not shown in a form whose window takes native views. The bounds lie in the client
    // area of the form, whose size is given.
    private bool TryGetPlace(out nint host, out Rectangle bounds, out Size client)
    {
        host = 0;
        bounds = default;
        client = default;
        if (!Visible || !IsHandleCreated || Width <= 0 || Height <= 0 ||
            TopLevelControl is not Form { Visible: true, IsHandleCreated: true } form)
        {
            return false;
        }

        Size size = form.ClientSize;
        if (size.Width <= 0 || size.Height <= 0 || !LibreNativeViews.TryGetHost(form.Handle, out host))
        {
            return false;
        }

        for (Control? ancestor = Parent; ancestor != null; ancestor = ancestor.Parent)
        {
            if (!ancestor.Visible)
            {
                return false;
            }
        }

        bounds = form.RectangleToClient(RectangleToScreen(ClientRectangle));
        client = size;
        return true;
    }

    private void Place()
    {
        if (_closed)
        {
            return;
        }

        bool isPlaced = TryGetPlace(out nint host, out Rectangle bounds, out Size client);
        if (_controller == null)
        {
            if (isPlaced && _requested && !_creating)
            {
                _creating = true;
                Create(host);
            }

            return;
        }

        if (isPlaced)
        {
            _controller.ParentWindow = host;
            // The view counts in the units of its parent, which are not those of the form on every system.
            Size parent = _controller.GetParentSize();
            double scaleX = (double)parent.Width / client.Width, scaleY = (double)parent.Height / client.Height;
            int left = (int)Math.Round(bounds.Left * scaleX), top = (int)Math.Round(bounds.Top * scaleY);
            _controller.Bounds = new Rectangle(left, top, (int)Math.Round(bounds.Right * scaleX) - left, (int)Math.Round(bounds.Bottom * scaleY) - top);
        }

        if (_controller.IsVisible != isPlaced)
        {
            _controller.IsVisible = isPlaced;
        }
    }

    private async void Create(nint host)
    {
        Exception? failure = null;
        try
        {
            _environment ??= await CoreWebView2Environment.CreateAsync();
            CoreWebView2Controller controller = await _environment.CreateCoreWebView2ControllerAsync(host);
            if (_closed)
            {
                controller.Close();
                return;
            }

            CoreWebView2 webView = controller.CoreWebView2;
            webView.NavigationStarting += (_, e) => NavigationStarting?.Invoke(this, e);
            webView.ContentLoading += (_, e) => ContentLoading?.Invoke(this, e);
            webView.NavigationCompleted += (_, e) => NavigationCompleted?.Invoke(this, e);
            webView.WebMessageReceived += (_, e) => WebMessageReceived?.Invoke(this, e);
            webView.SourceChanged += (_, e) =>
            {
                if (Uri.TryCreate(webView.Source, UriKind.Absolute, out Uri? source))
                {
                    _source = source;
                }

                SourceChanged?.Invoke(this, e);
            };
            controller.ZoomFactorChanged += (_, _) =>
            {
                _zoomFactor = controller.ZoomFactor;
                ZoomFactorChanged?.Invoke(this, EventArgs.Empty);
            };

            _controller = controller;
            if (_zoomFactor != 1)
            {
                controller.ZoomFactor = _zoomFactor;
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
        if (failure == null && _source is { } address && CoreWebView2 is { } created)
        {
            created.Navigate(address.AbsoluteUri);
        }
    }
}
