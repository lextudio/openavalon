using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using OpenAvalon.Web.WebView2.Core;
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
    private bool _hasFocus; // the native view has the keyboard
    private CoreWebView2MoveFocusReason _focusReason; // while the control is selected
    private CoreWebView2MoveFocusReason? _pendingFocus; // the control got the focus while its view was not shown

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

    // As a child window of Windows: the Tab order of the form runs through the page, and a click into the page moves
    // the focus of the form to the control.

    /// <inheritdoc/>
    protected override void Select(bool directed, bool forward)
    {
        _focusReason = !directed ? CoreWebView2MoveFocusReason.Programmatic
            : forward ? CoreWebView2MoveFocusReason.Next : CoreWebView2MoveFocusReason.Previous;
        try
        {
            base.Select(directed, forward);
        }
        finally
        {
            _focusReason = CoreWebView2MoveFocusReason.Programmatic;
        }
    }

    /// <inheritdoc/>
    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (_hasFocus)
        {
            return;
        }

        if (_controller is { IsVisible: true } controller)
        {
            controller.MoveFocus(_focusReason);
        }
        else
        {
            _pendingFocus = _focusReason; // for when it shows: created, or scrolled into view by its container
        }
    }

    /// <inheritdoc/>
    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _pendingFocus = null;
        _controller?.ReleaseFocus();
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
    private bool TryGetPlace(out nint host, out Rectangle bounds, out Rectangle clip, out Size client)
    {
        host = 0;
        bounds = clip = default;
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

        // The containers clip the view, as the windows they would be on Windows clip a child window.
        bounds = form.RectangleToClient(RectangleToScreen(ClientRectangle));
        clip = new Rectangle(Point.Empty, size);
        for (Control? ancestor = Parent; ancestor != null && ancestor != form; ancestor = ancestor.Parent)
        {
            clip.Intersect(form.RectangleToClient(ancestor.RectangleToScreen(ancestor.ClientRectangle)));
        }

        clip.Intersect(bounds);
        client = size;
        return true; // placed, though its containers may hide all of it (an empty clip)
    }

    private void Place()
    {
        if (_closed)
        {
            return;
        }

        // As a child window of Windows, the view exists and follows the control while its containers hide it.
        bool isPlaced = TryGetPlace(out nint host, out Rectangle bounds, out Rectangle clip, out Size client);
        bool isSeen = isPlaced && clip.Width > 0 && clip.Height > 0;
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
            Rectangle Scale(Rectangle area)
            {
                int left = (int)Math.Round(area.Left * scaleX), top = (int)Math.Round(area.Top * scaleY);
                return new Rectangle(left, top, (int)Math.Round(area.Right * scaleX) - left, (int)Math.Round(area.Bottom * scaleY) - top);
            }

            _controller.Bounds = Scale(bounds);
            _controller.SetClip(Scale(clip));
        }

        if (_controller.IsVisible != isSeen)
        {
            _controller.IsVisible = isSeen;
        }

        if (isSeen && _pendingFocus is { } reason && Focused && !_hasFocus)
        {
            _pendingFocus = null;
            _controller.MoveFocus(reason);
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
            controller.GotFocus += (_, _) =>
            {
                _hasFocus = true;
                if (!Focused && CanFocus)
                {
                    Focus();
                }
            };
            controller.LostFocus += (_, _) => _hasFocus = false;
            controller.MoveFocusRequested += (_, e) =>
            {
                // On to the control after or before this one, as Tab does in the form.
                if (TopLevelControl is { } top && Focused)
                {
                    top.SelectNextControl(this, e.Reason == CoreWebView2MoveFocusReason.Next, tabStopOnly: true, nested: true, wrap: true);
                    e.Handled = !Focused;
                }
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
