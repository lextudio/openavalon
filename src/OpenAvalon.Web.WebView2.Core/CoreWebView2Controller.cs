using System.Drawing;
using OpenAvalon.Web.WebView2.Core.Backends;

namespace Microsoft.Web.WebView2.Core;

/// <summary>Why the web view gets the keyboard focus.</summary>
public enum CoreWebView2MoveFocusReason
{
    /// <summary>The host's code asked for it.</summary>
    Programmatic = 0,

    /// <summary>The focus moved forward into the web view (Tab): its first element gets it.</summary>
    Next = 1,

    /// <summary>The focus moved backward into the web view (Shift+Tab): its last element gets it.</summary>
    Previous = 2,
}

/// <summary>The web view as a native view inside the host's window: its place, visibility, zoom and focus.</summary>
public class CoreWebView2Controller
{
    private readonly IWebViewBackend _backend;
    private Rectangle _bounds;
    private bool _isVisible = true;
    private double _zoomFactor = 1;
    private bool _closed;
    private IntPtr _parentWindow;

    internal CoreWebView2Controller(CoreWebView2 webView, IWebViewBackend backend, IntPtr parentWindow)
    {
        CoreWebView2 = webView;
        _backend = backend;
        _parentWindow = parentWindow;
        webView.ZoomFactorChanged = zoomFactor =>
        {
            // The engine also reports what the host has set.
            if (Math.Abs(zoomFactor - _zoomFactor) > 0.0001)
            {
                _zoomFactor = zoomFactor;
                ZoomFactorChanged?.Invoke(this, EventArgs.Empty);
            }
        };
        webView.FocusChanged = focused => (focused ? GotFocus : LostFocus)?.Invoke(this, EventArgs.Empty);
        webView.MoveFocusRequested = reason =>
        {
            CoreWebView2MoveFocusRequestedEventArgs e = new(reason);
            MoveFocusRequested?.Invoke(this, e);
            return e.Handled;
        };
    }

    internal IWebViewBackend Backend
    {
        get
        {
            ThrowIfClosed();
            return _backend;
        }
    }

    /// <summary>The page inside this view.</summary>
    public CoreWebView2 CoreWebView2 { get; }

    /// <summary>The native view the web view is in. Set to move the web view into another one.</summary>
    public IntPtr ParentWindow
    {
        get => _parentWindow;
        set
        {
            ThrowIfClosed();
            if (value == IntPtr.Zero)
            {
                throw new ArgumentException("A web view needs a parent view.", nameof(value));
            }

            if (_parentWindow != value)
            {
                _parentWindow = value;
                _backend.SetParent(value);
            }
        }
    }

    /// <summary>Where the web view is inside its parent, in the parent's coordinates.</summary>
    public Rectangle Bounds
    {
        get => _bounds;
        set
        {
            ThrowIfClosed();
            _bounds = value;
            _backend.SetBounds(value);
        }
    }

    /// <summary>Whether the web view is shown.</summary>
    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            ThrowIfClosed();
            _isVisible = value;
            _backend.SetVisible(value);
        }
    }

    /// <summary>The zoom of the page, 1 for 100%.</summary>
    public double ZoomFactor
    {
        get => _zoomFactor;
        set
        {
            ThrowIfClosed();
            if (!(value > 0) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            if (_zoomFactor == value)
            {
                return;
            }

            _zoomFactor = value;
            _backend.SetZoomFactor(value);
            ZoomFactorChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The web view got the keyboard focus.</summary>
    public event EventHandler<object>? GotFocus;

    /// <summary>The web view lost the keyboard focus.</summary>
    public event EventHandler<object>? LostFocus;

    /// <summary>
    /// The user moved the keyboard focus out of the page (Tab past its last element, Shift+Tab before its first). A host
    /// that moves the focus to its next control sets <see cref="CoreWebView2MoveFocusRequestedEventArgs.Handled"/>.
    /// </summary>
    public event EventHandler<CoreWebView2MoveFocusRequestedEventArgs>? MoveFocusRequested;

    /// <summary><see cref="ZoomFactor"/> changed.</summary>
    public event EventHandler<object>? ZoomFactorChanged;

    /// <summary>Gives the web view the keyboard focus.</summary>
    public void MoveFocus(CoreWebView2MoveFocusReason reason)
    {
        ThrowIfClosed();
        _backend.MoveFocus(reason);
    }

    /// <summary>Removes the web view and frees the engine's resources for it. Later calls throw.</summary>
    public void Close()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        CoreWebView2.Detach();
        _backend.Dispose();
    }

    private void ThrowIfClosed()
    {
        if (_closed)
        {
            throw new InvalidOperationException("The web view is closed.");
        }
    }
}
