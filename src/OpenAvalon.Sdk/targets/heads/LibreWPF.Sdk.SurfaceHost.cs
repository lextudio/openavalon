using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.ProGPU;
using System.Windows.Threading;
using ProGPU.Backend;
using ProGPU.Wpf.Interop;
using Silk.NET.WebGPU;
using ProGpuCompositor = global::ProGPU.Scene.Compositor;

// Compiled into every iOS, Android and browser head of a LibreWPF.Sdk single project (LibreWPF.Sdk.SingleProject.targets; turn off with
// EnableLibreWpfSurfaceHost=false). It needs PresentationFramework types (Window, Border, Binding), which ProGPU.Wpf sits below,
// so it ships as source with the SDK instead of in a package assembly.
namespace LibreWPF.Hosting;

/// <summary>
/// The text of the focused <see cref="TextBox"/> and its selection, as the platform keyboard sees it
/// (<see cref="LibreWpfSurfaceHost.TextDocument"/>): autocorrection and suggestions read the words around the caret and
/// replace them.
/// </summary>
internal sealed record TextDocumentState(string Text, int SelectionStart, int SelectionLength)
{
    public int SelectionEnd => SelectionStart + SelectionLength;
}

/// <summary>The keyboard an editable element asks for (<see cref="LibreWpfSurfaceHost.TextInput"/>).</summary>
internal sealed record TextInputOptions(bool Password, bool Multiline, TextInputScope Scope);

/// <summary>
/// The keyboard layout, from the element's <c>InputScope</c>. Code is the text of a control that draws its own (a code
/// editor): typed as it is, without capitals, corrections or typographic quotes.
/// </summary>
internal enum TextInputScope { Text, Number, Phone, Email, Url, Code }

/// <summary>
/// Hosts a WPF element on one GPU surface without a WPF <see cref="Window"/> and without the Silk-bound
/// <c>ProGpuWpfWindowHost</c>: a portable PresentationSource owns layout and input, the public
/// <see cref="ProGpuWpfCompositionTarget"/> renders the visual tree, and the platform (UIKit here, nothing
/// on the macOS check) supplies the surface, the frame clock and the pointer events.
/// </summary>
/// <remarks>
/// As on the desktop, every source is laid out in device-independent units and carries the device scale, which the frame applies
/// when it is drawn; nothing in the visual tree shows it. The platform's side of the host, its size and its input, is in pixels.
/// </remarks>
internal sealed unsafe partial class LibreWpfSurfaceHost : IDisposable
{
    // WpfInputEventKind / WpfMouseButton values, as PortableWindowInputEvent carries them.
    private const int KindKeyDown = 0, KindKeyUp = 1, KindTextInput = 2;
    private const int KindMouseMove = 3, KindMouseDown = 4, KindMouseUp = 5, KindMouseWheel = 6, KindMouseLeave = 7;
    private const int ButtonLeft = 1, ButtonRight = 2;

    // The source of the plain content; every window has its own (see "Window mode").
    private readonly IPortablePresentationSourceHost _contentSource;
    private readonly IPortableWindowActivationServiceRegistrar _input;
    private readonly ProGpuWpfCompositionTarget _target;
    private readonly Border _root;
    private uint _pixelWidth = 1, _pixelHeight = 1;
    private double _deviceScale = 1;
    // Set when WPF asks for a frame (the source's RenderRequested, as the desktop window host uses it), when the surface
    // changes, and on input; Render clears it. The platform clock ticks every vsync, but the GPU work runs only when this is set.
    private bool _needsRender = true;

    /// <summary>
    /// A host for <see cref="Window"/>s: this host registers itself as LibreWPF's window host, so <c>new Window().Show()</c>,
    /// <c>Application.Run(window)</c> or an <c>App.xaml</c> <c>StartupUri</c> puts that window on the surface, full screen; the
    /// last window shown is on top. <c>Application.Run</c> returns once the application has started (the platform owns
    /// the loop); call it after creating this host.
    /// </summary>
    public LibreWpfSurfaceHost(WgpuContext context, TextureFormat renderFormat)
        : this(context, renderFormat, new Border())
    {
        LibreWpfWindowRouter.Add(this, _input);
        PlatformTheme.Register();
        // The platform owns the event loop: Application.Run starts the application (Startup, StartupUri, MainWindow)
        // and returns, and every frame's PumpDispatcher keeps it running (PresentationFramework reads this switch).
        AppContext.SetSwitch("LibreWPF.Application.PlatformOwnsRunLoop", true);
        // Platform callbacks (touches, frames) run outside any dispatcher operation: give them the dispatcher's context,
        // so an await started in a WPF handler resumes on this thread, as Dispatcher.Run arranges on the desktop.
        if (SynchronizationContext.Current is not DispatcherSynchronizationContext)
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
    }

    public LibreWpfSurfaceHost(WgpuContext context, TextureFormat renderFormat, UIElement content)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(content);
        // What ProGpuWpfWindowHost would do: portable media backend plus text, geometry, document and rasterizer services.
        ProGpuWpfNativeMediaServices.Initialize();
        if (!PortableWpfServiceRegistry.TryGetWindowActivationService(PortableWpfServiceKey.PresentationFramework, out var input))
            throw new InvalidOperationException("PresentationFramework has not registered its portable activation service.");
        _input = input;
        CreateTouchScreen(input);

        // Its padding is the safe area: paint it with the content's background so the system bars sit on the page.
        _root = new Border { Child = content };
        if (content is System.Windows.Controls.Control control)
            _root.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(control.Background)) { Source = control });
        _contentSource = CreateSource();
        _contentSource.RootVisual = _root;
        // The compositor's options are those of the desktop's windows: a frame compiles only what changed, and there is no GPU
        // hit-test index. Input asks WPF here, and building the index waits for the GPU, which a page cannot.
        var options = ProGpuWpfIncrementalScenePages.ApplyTo(null) ?? global::ProGPU.Scene.CompositorOptions.Default;
        _target = new ProGpuWpfCompositionTarget(
            context, new ProGpuCompositor(context, renderFormat, options), ownsContext: false, ownsCompositor: true)
        {
            // As the desktop host: draws bitmaps that are only pixels in memory (RenderTargetBitmap, WriteableBitmap).
            WpfImageSourceAdapter = new global::System.Windows.Media.ProGPU.Composition.Mil.WpfBitmapSourceImageAdapter(),
        };
        LibreWpfPopupService.Attach(this);
    }

    public UIElement Root => _root;

    internal long RenderedFrames { get; private set; }

    internal uint PixelWidth => _pixelWidth;

    internal uint PixelHeight => _pixelHeight;

    /// <summary>The source of the window on top, else of the plain content: the one that takes the input.</summary>
    public object PresentationSource => ActiveSource;

    /// <summary>The platform's view that the surface belongs to. Native views, such as the pages of a WebBrowser, are put into it.</summary>
    public Func<nint>? NativeView
    {
        set
        {
            _nativeView = value;
            UpdateNativeViews();
        }
    }

    private Func<nint>? _nativeView;

    // A native view lies over the whole surface, so only the source on top may show its own: a page in a window below would
    // cover the dialog. Without a provider the control hides its view, and shows it again when its window is back on top.
    private void UpdateNativeViews()
    {
        IPortablePresentationSourceHost active = ActiveSource;
        SetNativeView(_contentSource);
        foreach (IPortablePresentationSourceHost source in _windowSources.Values)
            SetNativeView(source);

        void SetNativeView(IPortablePresentationSourceHost source)
        {
            var host = (IPortableNativeViewHost)source;
            Func<nint>? view = ReferenceEquals(source, active) ? _nativeView : null;
            if (host.NativeViewProvider == view)
                return;
            host.NativeViewProvider = view;
            // The web views in it look at that when the layout is updated.
            (source.RootVisual as UIElement)?.InvalidateArrange();
        }
    }

    public ProGpuWpfCompositionTarget Target => _target;

    /// <summary>Whether the next tick should render: something changed since the last <see cref="Render"/>.</summary>
    // Polls the retained WPF sources like the desktop host does each frame: a visual that changes after
    // the last frame without raising LayoutUpdated (the caret placed by a deferred Render-priority update
    // after a keystroke) would otherwise stay stale until something else requested a frame.
    public bool NeedsRender => _needsRender || (_needsRender = _target.DetectWpfSourceChanges());

    /// <summary>Forces the next tick to render (a new surface, a lost swap chain).</summary>
    public void InvalidateRender() => _needsRender = true;

    // As the desktop window host does with a MediaContext invalidation: name the changed source to the target, whose next
    // frame then replays only the retained branches drawn from it (a frame with no dirty source keeps the retained scene).
    // A visual in a popup is drawn on the popup layer, which is replayed every frame, so it only needs a frame: naming it would
    // make the main tree replay in full. Any other source is named, also one outside the main tree: the window below a
    // floating window is drawn into the main tree through a VisualBrush.
    internal void InvalidateSource(object source)
    {
        if (source is not DependencyObject node || node is not (Visual or System.Windows.Media.Media3D.Visual3D) ||
            !IsPopupRoot(GetVisualTreeTop(node)))
        {
            _target.WpfInvalidationTracker.MarkDirty(source);
        }

        _needsRender = true;
    }

    private bool IsPopupRoot(DependencyObject visual)
    {
        foreach (HostedPopup popup in _popups)
        {
            if (ReferenceEquals(popup.Source.RootVisual, visual))
                return true;
        }
        return false;
    }

    private static DependencyObject GetVisualTreeTop(DependencyObject node)
    {
        DependencyObject top = node;
        for (DependencyObject? parent = VisualTreeHelper.GetParent(node); parent != null; parent = VisualTreeHelper.GetParent(parent))
            top = parent;
        return top;
    }

    // Memory pressure: shrink the grown glyph atlases back to their initial size. Their generation changes, so
    // retained pictures rebuild and the next frame rasterizes the glyphs it still needs.
    public void TrimCaches()
    {
        _target.Compositor.Atlas.Trim();
        _needsRender = true;
    }

    /// <summary>Sizes the source to the surface in pixels; <paramref name="scale"/> is points-to-pixels.</summary>
    public void Resize(uint pixelWidth, uint pixelHeight, double scale)
    {
        pixelWidth = Math.Max(1, pixelWidth);
        pixelHeight = Math.Max(1, pixelHeight);
        // Called every tick by the platform hosts: only a real change re-lays out and renders.
        if (pixelWidth == _pixelWidth && pixelHeight == _pixelHeight && scale == _deviceScale)
            return;
        _pixelWidth = pixelWidth;
        _pixelHeight = pixelHeight;
        _deviceScale = scale;
        // Frames are recorded in pixels with the device scale on their roots, so the compositor stays at scale 1. Layer caches
        // (BitmapCache) still rasterise at the device scale, as WPF's do at the device DPI.
        _target.Compositor.HostContentScale = (float)PixelsPerUnit;
        _sized = true;
        SizeSource(_contentSource);
        foreach (IPortablePresentationSourceHost source in _windowSources.Values)
            SizeSource(source);
        LibreWpfPopupService.UpdateScale(this);
        // The occluded rect is in the window's units, so it follows the size.
        ApplyInsets();
    }

    // The surface in device-independent units.
    private double UnitWidth => _pixelWidth / PixelsPerUnit;

    private double UnitHeight => _pixelHeight / PixelsPerUnit;

    // A source that fills the surface: sized in units, with the device scale, and a screen point is a pixel of the surface.
    private void SizeSource(IPortablePresentationSourceHost source)
    {
        double scale = PixelsPerUnit;
        source.SetDeviceScale(scale, scale);
        if (source is IPortableDesktopGeometryHost geometry)
            geometry.SetDesktopTransform(new PortableDesktopTransform(0, 0, scale, scale));
        source.SetClientSize(UnitWidth, UnitHeight);
    }

    private Thickness _safeArea;
    private double _inputPaneHeight, _reportedInputPaneHeight;

    /// <summary>
    /// The system areas (status bar, home indicator, cutouts) in points, like UIKit's safe-area insets. Content is kept out
    /// of them unless a window opts out (<see cref="PlatformInsets.AppliesSafeAreaProperty"/>); every window can read them
    /// (<see cref="PlatformInsets.SafeAreaInsetsProperty"/>).
    /// </summary>
    public void SetSafeArea(double left, double top, double right, double bottom)
    {
        var safeArea = new Thickness(left, top, right, bottom);
        if (_safeArea == safeArea)
            return;
        _safeArea = safeArea;
        ApplyInsets();
    }

    private Thickness _systemGestures;

    /// <summary>
    /// The edges, in points, where the system takes a drag for a gesture of its own, whatever is drawn there. Content may be
    /// there, but nothing that has to be dragged: a placed window keeps its top edge out of them.
    /// </summary>
    public void SetSystemGestures(double left, double top, double right, double bottom)
    {
        var gestures = new Thickness(left, top, right, bottom);
        if (_systemGestures == gestures)
            return;
        _systemGestures = gestures;
        foreach (var (window, placed) in _placed.ToArray())
            UpdatePlacement(window, placed);
    }

    /// <summary>
    /// The height of the soft keyboard (or another input pane) over the bottom of the surface, in points; 0 when hidden.
    /// The layout area shrinks by it unless a window opts out (<see cref="PlatformInsets.AvoidsInputPaneProperty"/>).
    /// </summary>
    public void SetInputPane(double occludedHeight)
    {
        _reportedInputPaneHeight = Math.Max(0, occludedHeight);
        ApplyInputPane();
    }

    // Not while a finger is down: a touch that takes the focus from a TextBox hides the keyboard, and the layout would move away
    // from under the finger. A ScrollViewer takes that for a flick, and a Button does not get the lift. UpdateTextInput applies
    // it in the first frame without a touch.
    private void ApplyInputPane()
    {
        if (_touch.IsTouching || _inputPaneHeight == _reportedInputPaneHeight)
            return;
        bool shown = _reportedInputPaneHeight > _inputPaneHeight;
        _inputPaneHeight = _reportedInputPaneHeight;
        ApplyInsets();
        // The window is now laid out above the keyboard; the box being typed in may be under it still, as when a box low on
        // the page opened it. Once the new layout is done, its ScrollViewer brings it into view.
        if (shown && System.Windows.Input.Keyboard.FocusedElement is FrameworkElement focused && Window.GetWindow(focused) is { } window &&
            _windows.Contains(window))
        {
            focused.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => focused.BringIntoView());
        }
    }

    private void ApplyInsets()
    {
        _root.Padding = PaddingFor(null);
        foreach (Window window in _windows)
            PublishInsets(window);
        LayOutWindows();
        foreach (var (window, placed) in _placed.ToArray())
            UpdatePlacement(window, placed);
        _needsRender = true;
    }

    private void PublishInsets(Window window)
    {
        window.SetValue(PlatformInsets.SafeAreaInsetsPropertyKey, _safeArea);
        double width = UnitWidth, height = UnitHeight;
        window.SetValue(PlatformInsets.InputPaneOccludedRectPropertyKey,
            _inputPaneHeight > 0 ? new Rect(0, Math.Max(0, height - _inputPaneHeight), width, Math.Min(height, _inputPaneHeight)) : Rect.Empty);
    }

    // What the host keeps clear for a window (or the plain content when null): the safe area unless the window opted out,
    // and at the bottom the input pane unless it opted out of that.
    // Only the window on top makes room for the input pane: the one below a dialog keeps its place while the user types.
    private Thickness PaddingFor(Window? window)
    {
        bool safe = window == null || PlatformInsets.GetAppliesSafeArea(window);
        bool avoid = window == null || (ReferenceEquals(window, ActiveWindow) && PlatformInsets.GetAvoidsInputPane(window));
        Thickness padding = safe ? _safeArea : default;
        if (avoid && _inputPaneHeight > 0)
            padding.Bottom = Math.Max(padding.Bottom, _inputPaneHeight);
        return padding;
    }

    // A window changed one of its PlatformInsets opt-outs.
    internal void OnInsetsPreferenceChanged(Window window)
    {
        if (_windows.Contains(window))
            LayOutWindows();
    }

    // ---- Window mode -------------------------------------------------------------------------------------------------
    // A Window must be the root of its tree, and as on the desktop each one has a source of its own, from the first time it is
    // shown until it is closed. A window that another one covers, or that is hidden, stays the root of its source: taking it out
    // would raise Unloaded and, when it is back on top, Loaded again. The safe area becomes the window's BorderThickness,
    // painted with its Background.
    private readonly List<Window> _windows = new();

    // Also the hidden windows', which are not in _windows.
    private readonly Dictionary<Window, IPortablePresentationSourceHost> _windowSources = new();
    private bool _sized;

    // The source that takes the input.
    private IPortablePresentationSourceHost ActiveSource =>
        ActiveWindow is { } window && _windowSources.TryGetValue(window, out IPortablePresentationSourceHost? source) ? source : _contentSource;

    private IPortablePresentationSourceHost CreateSource()
    {
        IPortablePresentationSourceHost source = PortablePresentationSourceHost.Create();
        source.RenderRequested += (_, _) => _needsRender = true;
        source.CursorRequested += (_, _) =>
        {
            if (ReferenceEquals(source, ActiveSource))
                RequestCursor(source);
        };
        return source;
    }

    private void AttachWindow(Window window)
    {
        if (_windowSources.ContainsKey(window))
            return;
        // Hidden on another surface and shown again on this one.
        foreach (LibreWpfSurfaceHost host in LibreWpfWindowRouter.Hosts)
        {
            if (host != this)
                host.ReleaseWindow(window);
        }
        IPortablePresentationSourceHost source = CreateSource();
        if (_sized)
            SizeSource(source);
        _windowSources.Add(window, source);
        source.RootVisual = window;
    }

    /// <summary>The window is closed (or moves to another surface): its source goes, which raises <c>Unloaded</c>.</summary>
    internal void ReleaseWindow(Window window)
    {
        RemoveWindow(window);
        ReleasePlacedWindow(window);
        if (_windowSources.Remove(window, out IPortablePresentationSourceHost? source))
        {
            source.RootVisual = null;
            LibreWpfPopupService.DestroyPopupsOf(this, source);
            source.Dispose();
        }
        // After that: a new template takes the content out of the tree, which would raise its Unloaded once more.
        RestoreTemplate(window);
    }

    /// <summary>
    /// Whether the system bars (status bar, home indicator, Android navigation bar) over the page should use dark icons:
    /// true when the background under them (the active window's, else the content's) is a light solid colour.
    /// The platform head applies it (Android <c>WindowInsetsController</c> light bars, iOS <c>UIStatusBarStyle.DarkContent</c>).
    /// </summary>
    public bool PrefersDarkSystemBarIcons
    {
        get
        {
            Brush? background = ActiveWindow?.Background ?? _root.Background;
            if (background is not SolidColorBrush { Color: var c })
                return false;
            // Relative luminance (sRGB weights, no gamma: good enough to pick black or white icons).
            return (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0 > 0.5;
        }
    }

    /// <summary>The window on the surface, if this host shows windows.</summary>
    public Window? ActiveWindow => _windows.Count == 0 ? null : _windows[^1];

    // The window the back gesture is for: the one with the keyboard. While a dialog runs that is the dialog, also after a press
    // beside it activated the window below, which may be waiting in its Closing handler for the answer.
    private Window? BackWindow
    {
        get
        {
            if (System.Windows.Interop.ComponentDispatcher.IsThreadModal &&
                _popups.FindLast(popup => popup.Window is { ShowActivated: true } && IsShown(popup)) is { } dialog)
                return dialog.Window;
            return FocusWindow;
        }
    }

    // Closes the menu, the drop-down or the other popup that closes on a press outside: each holds the mouse while it is open, and
    // closes when it loses it. A popup without the mouse (a tooltip) is not in the way.
    private bool DismissPopup()
    {
        if (System.Windows.Input.Mouse.Captured == null || !_popups.Exists(popup => popup.Window == null && IsShown(popup)))
            return false;
        System.Windows.Input.Mouse.Capture(null);
        _needsRender = true;
        return true;
    }

    /// <summary>
    /// Raises <see cref="PlatformNavigation.BackRequestedEvent"/> for the platform's back gesture, from the focused element
    /// of the window on top (else its content, else the window), bubbling. Returns true when a handler marked it handled: the window
    /// then stays open. Otherwise the head closes the window (<see cref="RequestClose"/>). An open menu or drop-down takes the
    /// gesture first: it closes, and that is all.
    /// </summary>
    public bool RequestBack()
    {
        if (DismissPopup())
            return true;
        if (BackWindow is not { } window)
            return false;
        UIElement target = System.Windows.Input.Keyboard.FocusedElement is UIElement focused &&
            ReferenceEquals(Window.GetWindow(focused), window) ? focused
            // Bubbling goes up only: with nothing focused, start at the page so handlers on it and on the window both run.
            : window.Content as UIElement ?? window;
        var args = new RoutedEventArgs(PlatformNavigation.BackRequestedEvent, target);
        target.RaiseEvent(args);
        _needsRender = true;
        return args.Handled;
    }

    /// <summary>
    /// Asks the window on the surface to close, as the platform's back gesture would: WPF raises <c>Closing</c> (which can
    /// cancel) and then <c>Closed</c>. Returns true when the window closed (or there was none), false when it was canceled.
    /// </summary>
    public bool RequestClose()
    {
        if (BackWindow is not { } window)
            return true;
        _input.TryCloseWindow(window, out PortableWindowCloseResult result);
        return result != PortableWindowCloseResult.Canceled;
    }

    /// <summary>
    /// The platform is ending the app (activity destroyed, scene disconnected): closes every window, top first, through
    /// WPF's own close (Closing, Closed), then shuts the application down. A Closing handler cannot keep the app alive here.
    /// </summary>
    public void CloseAll()
    {
        CloseWindows();
        System.Windows.Application.Current?.Shutdown();
        DrainDispatcher();
    }

    /// <summary>
    /// The platform is releasing this surface but not the app (an iPadOS scene of its own was closed): closes the windows on
    /// it, top first, through WPF's own close (Closing, Closed).
    /// </summary>
    public void CloseWindows()
    {
        foreach (Window window in _placed.Keys.ToArray())
            window.Close();
        for (int i = _windows.Count - 1; i >= 0; i--)
        {
            if (i < _windows.Count)
                _windows[i].Close();
        }
    }

    /// <summary>Whether <paramref name="window"/> is shown on this surface.</summary>
    public bool Contains(Window window) =>
        _windows.Contains(window) || (_placed.TryGetValue(window, out HostedPopup? placed) && placed.Visible);

    /// <summary>The last window on this surface was closed or hidden (a scene of its own then goes away).</summary>
    public event EventHandler? Emptied;

    // A window shown over another one that asks for its own size (an Owner, a Width or Height, SizeToContent) floats: it is
    // drawn as a centred card over a dimmed picture of the window below (a VisualBrush), and only the card takes input, as a
    // modal dialog would. Every other window fills the screen. The requested size is remembered before the host makes the
    // window full screen (its root is the source's root, so it always spans the surface).
    private sealed record FloatingWindow(double Width, double Height, SizeToContent SizeToContent);
    private readonly Dictionary<Window, FloatingWindow> _floating = new();
    // The card's template and the window's own one. A hidden window keeps the card, so its content stays loaded.
    private readonly Dictionary<Window, (ControlTemplate Card, ControlTemplate? Own)> _floatingTemplates = new();

    private void RestoreTemplate(Window window)
    {
        if (_floatingTemplates.Remove(window, out (ControlTemplate Card, ControlTemplate? Own) templates) &&
            ReferenceEquals(window.Template, templates.Card))
            window.Template = templates.Own;
    }

    /// <summary>Whether <paramref name="window"/> is drawn as a centred card over the window below it.</summary>
    public bool IsFloating(Window window) => _floating.ContainsKey(window);

    // Window.MinWidth and the like are in the way when the host makes the window as large as the surface (a message box has
    // them, and was laid out in a corner). They apply to the card of a floating window; a window that fills the screen has none.
    private readonly record struct SizeLimits(double MinWidth, double MaxWidth, double MinHeight, double MaxHeight)
    {
        internal static readonly SizeLimits None = new(0, double.PositiveInfinity, 0, double.PositiveInfinity);

        internal static SizeLimits Of(Window window) => new(window.MinWidth, window.MaxWidth, window.MinHeight, window.MaxHeight);

        // As current values, so that a style or a binding stays in place.
        internal void ApplyTo(Window window)
        {
            window.SetCurrentValue(FrameworkElement.MinWidthProperty, MinWidth);
            window.SetCurrentValue(FrameworkElement.MaxWidthProperty, MaxWidth);
            window.SetCurrentValue(FrameworkElement.MinHeightProperty, MinHeight);
            window.SetCurrentValue(FrameworkElement.MaxHeightProperty, MaxHeight);
        }
    }

    private readonly Dictionary<Window, SizeLimits> _limits = new();

    private SizeLimits TakeLimits(Window window)
    {
        SizeLimits limits = SizeLimits.Of(window);
        if (limits != SizeLimits.None) // also when the application has set one while the window is shown
        {
            _limits[window] = limits;
            SizeLimits.None.ApplyTo(window);
            return limits;
        }
        return _limits.TryGetValue(window, out limits) ? limits : SizeLimits.None;
    }

    internal void ShowWindow(Window window)
    {
        LibreWpfWindowRouter.EnsureMediaContextRender(window);
        if (_placed.ContainsKey(window) || IsPlacedByApplication(window))
        {
            PlaceWindow(window);
            return;
        }
        if (!_windows.Contains(window) && _windows.Count > 0 && !_floating.ContainsKey(window) &&
            (window.Owner != null || !double.IsNaN(window.Width) || !double.IsNaN(window.Height) ||
             window.SizeToContent != SizeToContent.Manual))
        {
            _floating[window] = new FloatingWindow(window.Width, window.Height, window.SizeToContent);
            window.SizeToContent = SizeToContent.Manual;
        }
        if (!_floating.ContainsKey(window))
            RestoreTemplate(window); // it floated before it was hidden
        _windows.Remove(window);
        _windows.Add(window);
        PublishInsets(window);
        AttachWindow(window);
        OnActiveWindowChanged();
    }

    internal void RemoveWindow(Window window)
    {
        if (HidePlacedWindow(window) || !_windows.Remove(window))
            return;
        if (_limits.Remove(window, out SizeLimits limits))
            limits.ApplyTo(window);
        if (_floating.Remove(window, out FloatingWindow? floating))
        {
            window.Width = floating.Width;
            window.Height = floating.Height;
            window.SizeToContent = floating.SizeToContent;
        }
        OnActiveWindowChanged();
        if (_windows.Count == 0)
            Emptied?.Invoke(this, EventArgs.Empty);
    }

    private void OnActiveWindowChanged()
    {
        UpdateNativeViews();
        LayOutWindows();
        LibreWpfWindowRouter.UpdateActivation();
        _needsRender = true;
    }

    private bool _appActive;

    /// <summary>Whether the platform reports this surface in the foreground and active (see <see cref="SetActive"/>).</summary>
    internal bool IsAppActive => _appActive;

    /// <summary>
    /// The platform's foreground state (iOS scene active, Android activity resumed). While the app is active the window on
    /// top of the surface is the active WPF window (<see cref="Window.IsActive"/>, <c>Activated</c>) and <see cref="Application.Activated"/> is
    /// raised; when the app is interrupted (another app, the app switcher, a system alert) both are deactivated.
    /// </summary>
    public void SetActive(bool active)
    {
        _appActive = active;
        LibreWpfWindowRouter.UpdateActivation();
        if (active) PumpDispatcher();
        else DrainDispatcher();
    }

    // Bottom first: a floating window draws the one below it. An application may show or close a window meanwhile.
    private void LayOutWindows()
    {
        foreach (Window window in _windows.ToArray())
        {
            if (_windows.Contains(window))
                LayOutWindow(window);
        }
    }

    private void LayOutWindow(Window window)
    {
        SizeLimits limits = TakeLimits(window);
        window.Width = UnitWidth;
        window.Height = UnitHeight;
        if (_floating.TryGetValue(window, out FloatingWindow? floating))
        {
            LayOutFloatingWindow(window, floating, limits);
            _needsRender = true;
            return;
        }
        window.BorderThickness = PaddingFor(window);
        if (window.BorderBrush != window.Background)
            window.SetBinding(Control.BorderBrushProperty, new System.Windows.Data.Binding(nameof(Window.Background)) { Source = window });
        _needsRender = true;
    }

    // Grid (the dimmed window below, full surface)
    //   Border card (the window's Background, centred, the requested size within the safe area)
    //     DockPanel
    //       TextBlock (the window's Title, in place of a title bar)
    //       AdornerDecorator > ContentPresenter (the window's Content)
    private void LayOutFloatingWindow(Window window, FloatingWindow floating, SizeLimits limits)
    {
        int index = _windows.IndexOf(window);
        Window? below = index > 0 ? _windows[index - 1] : null;
        var surface = new Rect(0, 0, UnitWidth, UnitHeight);
        Thickness safe = PaddingFor(window);
        double maxWidth = Math.Max(1, surface.Width - safe.Left - safe.Right - 32);
        double maxHeight = Math.Max(1, surface.Height - safe.Top - safe.Bottom - 32);
        maxWidth = Math.Min(maxWidth, limits.MaxWidth);
        maxHeight = Math.Min(maxHeight, limits.MaxHeight);
        double minWidth = Math.Min(limits.MinWidth, maxWidth), minHeight = Math.Min(limits.MinHeight, maxHeight);
        // Centred in what the safe area and the keyboard leave, 16 from their edges.
        var margin = new Thickness(safe.Left + 16, safe.Top + 16, safe.Right + 16, safe.Bottom + 16);

        var backdrop = new DrawingGroup();
        if (below != null)
        {
            // Brush the window's template root, not the window: a VisualBrush lays out an element without a parent itself, at
            // its natural size (VisualBrush.DoLayout: Measure(infinity), Arrange(DesiredSize)). The page below then switched to
            // a narrow layout and Stretch.Fill blew it up. The template root has the window as its parent, so it keeps the
            // full-surface layout. The viewbox is the surface in the template root's space, where a VisualBrush's content lives,
            // so the picture lines up with the surface whatever the content's own bounds are.
            Visual picture = VisualTreeHelper.GetChildrenCount(below) > 0 && VisualTreeHelper.GetChild(below, 0) is Visual belowRoot ? belowRoot : below;
            backdrop.Children.Add(new GeometryDrawing(new VisualBrush(picture)
            {
                Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = surface,
            }, null,
                new RectangleGeometry(surface)));
        }
        backdrop.Children.Add(new GeometryDrawing(new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x66, 0, 0, 0)), null,
            new RectangleGeometry(surface)));

        // Re-layout (a keyboard, a rotation, new insets) keeps the card's template: a new one would rebuild the window's
        // visual tree and take keyboard focus away from the element being typed into.
        if (_floatingTemplates.TryGetValue(window, out (ControlTemplate Card, ControlTemplate? Own) existing) && ReferenceEquals(window.Template, existing.Card) &&
            VisualTreeHelper.GetChildrenCount(window) > 0 && VisualTreeHelper.GetChild(window, 0) is Grid { Children.Count: > 0 } grid &&
            grid.Children[0] is Border built)
        {
            // The backdrop holds the window below and the surface size: refresh it, the template stays.
            grid.Background = new DrawingBrush(backdrop) { Stretch = Stretch.Fill };
            built.Margin = margin;
            built.MaxWidth = maxWidth;
            built.MaxHeight = maxHeight;
            built.MinWidth = minWidth;
            built.MinHeight = minHeight;
            // It may have been given another size while it was hidden. (Math.Min keeps NaN, which leaves the size to the content.)
            built.Width = floating.SizeToContent is SizeToContent.Manual or SizeToContent.Height ? Math.Min(floating.Width, maxWidth) : double.NaN;
            built.Height = floating.SizeToContent is SizeToContent.Manual or SizeToContent.Width ? Math.Min(floating.Height, maxHeight) : double.NaN;
            return;
        }

        var root = new FrameworkElementFactory(typeof(Grid));
        root.SetValue(Panel.BackgroundProperty, new DrawingBrush(backdrop) { Stretch = Stretch.Fill });
        var card = new FrameworkElementFactory(typeof(Border));
        card.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        card.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        card.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        card.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        card.SetValue(FrameworkElement.MarginProperty, margin);
        card.SetValue(FrameworkElement.MaxWidthProperty, maxWidth);
        card.SetValue(FrameworkElement.MaxHeightProperty, maxHeight);
        card.SetValue(FrameworkElement.MinWidthProperty, minWidth);
        card.SetValue(FrameworkElement.MinHeightProperty, minHeight);
        if (!double.IsNaN(floating.Width) && floating.SizeToContent is SizeToContent.Manual or SizeToContent.Height)
            card.SetValue(FrameworkElement.WidthProperty, Math.Min(floating.Width, maxWidth));
        if (!double.IsNaN(floating.Height) && floating.SizeToContent is SizeToContent.Manual or SizeToContent.Width)
            card.SetValue(FrameworkElement.HeightProperty, Math.Min(floating.Height, maxHeight));
        var adorner = new FrameworkElementFactory(typeof(System.Windows.Documents.AdornerDecorator));
        adorner.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var panel = new FrameworkElementFactory(typeof(DockPanel));
        // A window that draws its own title bar has its title in its content.
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(window) == null)
            panel.AppendChild(CreateCardTitle());
        panel.AppendChild(adorner);
        card.AppendChild(panel);
        root.AppendChild(card);
        var template = new ControlTemplate(typeof(Window)) { VisualTree = root };
        _floatingTemplates[window] = (template, _floatingTemplates.TryGetValue(window, out existing) ? existing.Own : window.Template);
        window.Template = template;
        window.ApplyTemplate();
    }

    // Not higher than the title bar that a message box leaves room for (32).
    private static FrameworkElementFactory CreateCardTitle()
    {
        var style = new Style(typeof(TextBlock));
        foreach ((string path, object value) in new (string, object)[] { (nameof(Window.Title), ""), (nameof(Window.WindowStyle), WindowStyle.None) })
        {
            var trigger = new DataTrigger
            {
                Binding = new System.Windows.Data.Binding(path) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent }, Value = value,
            };
            trigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
            style.Triggers.Add(trigger);
        }

        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetValue(FrameworkElement.StyleProperty, style);
        title.SetValue(TextBlock.TextProperty, new TemplateBindingExtension(Window.TitleProperty));
        title.SetValue(TextBlock.FontSizeProperty, 14.0);
        title.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        title.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 10, 12, 2));
        title.SetValue(DockPanel.DockProperty, Dock.Top);
        return title;
    }

    /// <summary>The entry point's own nested event loop: runs until the argument gives false. It can ask after each pump.</summary>
    internal static Action<Func<bool>>? NestedLoop { get; set; }

    /// <summary>Raised after WPF work has run, on its thread.</summary>
    internal static event Action? Pumped;

    // ShowDialog blocks until the dialog ends, but the platform owns the event loop. On iOS the host runs the main run loop
    // nested (UIKit's own modal pattern): the display link keeps pumping WPF and rendering, touches keep arriving. Android's
    // and the browser's entry points bring a loop of their own (NestedLoop).
    internal static void RunDialog(object activation, Func<bool> keepRunning)
    {
        if (NestedLoop != null)
        {
            NestedLoop(keepRunning);
            return;
        }
        if (!OperatingSystem.IsIOS())
            throw new PlatformNotSupportedException(
                "Window.ShowDialog cannot block on this platform (its event loop cannot run nested). Call Show() and handle Closed instead.");
        while (keepRunning())
            CFRunLoopRunInMode(s_defaultRunLoopMode.Value, 0.05, 1);
    }

    // Dispatcher.PushFrame waits for more input in the platform's loop, as it does for Window.ShowDialog: DragDrop.DoDragDrop and
    // an application's own DispatcherFrame would return at once otherwise. Not in a browser that cannot suspend a call.
    internal static void UsePlatformLoopForFrames()
    {
        if (NestedLoop == null && !OperatingSystem.IsIOS())
            return;
        int uiThread = Environment.CurrentManagedThreadId;
        PortableWpfServiceRegistry.NativeInputPump = () =>
        {
            // The dispatcher of another thread has no platform input: it only waits for its queue.
            if (Environment.CurrentManagedThreadId != uiThread)
                return;
            bool ran = false;
            RunDialog(uiThread, () => !ran && (ran = true));
        };
    }

    private static readonly Lazy<nint> s_defaultRunLoopMode = new(static () =>
    {
        nint coreFoundation = System.Runtime.InteropServices.NativeLibrary.Load(
            "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation");
        return System.Runtime.InteropServices.Marshal.ReadIntPtr(
            System.Runtime.InteropServices.NativeLibrary.GetExport(coreFoundation, "kCFRunLoopDefaultMode"));
    });

    [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern int CFRunLoopRunInMode(nint mode, double seconds, byte returnAfterSourceHandled);

    // How long one PumpDispatcher call runs WPF work before the platform gets its turn.
    private const int PumpMilliseconds = 100;

    /// <summary>
    /// Runs the WPF work that is due (input, data binding, layout, render callbacks) without blocking. When the work goes on
    /// (an application's start), it stops after the operation that passes 0.1 s, so that the platform's own events (touch,
    /// focus) are not kept waiting, which Android reports as "not responding"; the next frame's call continues.
    /// </summary>
    public static void PumpDispatcher() => PumpDispatcher(PumpMilliseconds);

    /// <summary>Runs all the WPF work that is due: for a platform callback after which no frame may come.</summary>
    internal static void DrainDispatcher() => PumpDispatcher(int.MaxValue);

    private static void PumpDispatcher(int milliseconds)
    {
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        var frame = new DispatcherFrame();
        DispatcherOperation end = dispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        long start = Environment.TickCount64;
        DispatcherHookEventHandler stopWhenDue = (_, _) =>
        {
            // Once: setting Continue posts an operation, whose end would come here again. While a dialog that was opened in
            // this call runs its own loop, that would go on for ever.
            if (frame.Continue && Environment.TickCount64 - start >= milliseconds) frame.Continue = false;
        };
        dispatcher.Hooks.OperationCompleted += stopWhenDue;
        try
        {
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            dispatcher.Hooks.OperationCompleted -= stopWhenDue;
            // Still queued when the time was up.
            end.Abort();
        }
        Pumped?.Invoke();
    }

    /// <summary>Replays the visual tree and renders it into <paramref name="targetView"/> (a surface or offscreen texture).</summary>
    public void Render(TextureView* targetView)
    {
        _needsRender = false;
        UIElement root = (UIElement?)ActiveWindow ?? _root;
        root.UpdateLayout();
        // The application or a style may have given the window another border: put the safe area back before drawing.
        if (ActiveWindow is { } window && !_floating.ContainsKey(window) && window.BorderThickness != PaddingFor(window))
        {
            LayOutWindows();
            root.UpdateLayout();
        }
        // Pick up visual state that changed without new render data (a caret arranged to a new offset), as the desktop
        // host does each frame; otherwise the retained branch replays its previous position.
        _target.DetectWpfSourceChanges();
        // A floating window's backdrop draws the window below through a VisualBrush, which follows that window only when the
        // whole tree is replayed: a change in the window below is not in the tree that is drawn.
        bool replayAll = ActiveWindow is { } top && _floating.ContainsKey(top);
        _target.ReplayVisualSubtree(root, _pixelWidth, _pixelHeight, PixelsPerUnit, CollectionsMarshal.AsSpan(CollectPopupOverlays()), replayAll);
        _target.Render(_pixelWidth, _pixelHeight, _pixelWidth, _pixelHeight, 1f, targetView);
        RenderedFrames++;
    }

    // ---- Text input --------------------------------------------------------------------------------------------------
    // The platform keyboard (iOS UIKeyInput, Android InputConnection) types into the focused WPF element through the same
    // portable key and text events as a desktop keyboard. The host only says when an editable element has keyboard focus.

    private IInputElement? _textTarget;
    // The element being edited was tapped since the last UpdateTextInput.
    private bool _textTapped;

    /// <summary>What the platform keyboard should look like; null when no editable element has keyboard focus.</summary>
    public TextInputOptions? TextInput { get; private set; }

    /// <summary>The element being edited was tapped before the last <see cref="UpdateTextInput"/>: its caret may have moved.</summary>
    public bool TextTapped { get; private set; }

    /// <summary>
    /// Re-reads the keyboard focus after the dispatcher ran. Returns true when the editable target changed (gained, lost or
    /// moved to another element): the head then shows, reconfigures or hides its keyboard. Otherwise a keyboard the user
    /// dismissed stays down until the text is tapped again, which returns true too. Not while a finger is down: its press may still turn out to
    /// be a pan, which gives the focus back (<see cref="IPortableTouchMouse.PressWithdrawn"/>).
    /// </summary>
    public bool UpdateTextInput()
    {
        ApplyInputPane();
        TextTapped = false;
        if (_touch.IsTouching)
            return false;
        IInputElement? focused = System.Windows.Input.Keyboard.FocusedElement;
        if (_compositionTarget != null && !ReferenceEquals(focused, _compositionTarget))
            SetCompositionBeforeCaret(0);
        // With several surfaces (iPadOS scenes) the keyboard belongs to the one showing the focused element.
        if (!Owns(focused))
            focused = null;
        TextInputOptions? options = focused switch
        {
            System.Windows.Controls.Primitives.TextBoxBase { IsEnabled: true, IsReadOnly: false } box =>
                new TextInputOptions(false, box.AcceptsReturn, ScopeOf(box)),
            PasswordBox { IsEnabled: true } => new TextInputOptions(true, false, TextInputScope.Text),
            UIElement element when IsCustomEditor(element) => new TextInputOptions(false, true,
                ScopeOf(element) is var scope && scope != TextInputScope.Text ? scope : TextInputScope.Code),
            _ => null,
        };
        IInputElement? target = options == null ? null : focused;
        bool tapped = TextTapped = _textTapped;
        _textTapped = false;
        if (ReferenceEquals(target, _textTarget))
            return tapped && target != null && _inputPaneHeight <= 0;
        _textTarget = target;
        TextInput = options;
        return true;
    }

    /// <summary>
    /// Whether <paramref name="element"/> is no text box of WPF's but takes typing all the same: a control that draws its own
    /// text, such as AvalonEdit's TextArea, tells UI Automation that it has text and a value that is not read-only.
    /// </summary>
    internal static bool IsCustomEditor(UIElement element) =>
        element is { IsEnabled: true } and not (System.Windows.Controls.Primitives.TextBoxBase or PasswordBox) &&
        System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(element) is { } peer &&
        peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Text) is System.Windows.Automation.Provider.ITextProvider &&
        peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Value) is
            System.Windows.Automation.Provider.IValueProvider { IsReadOnly: false };

    // One surface owns every element, as before scenes existed. With several, an element belongs to the surface of its
    // window; one outside any window (a popup's content) to the key surface.
    private bool Owns(IInputElement? element)
    {
        if (element is not DependencyObject d || LibreWpfWindowRouter.HostCount <= 1)
            return element != null;
        return Window.GetWindow(d) is { } window ? _windows.Contains(window) : LibreWpfWindowRouter.IsKeyHost(this);
    }

    private static TextInputScope ScopeOf(DependencyObject element)
    {
        if (System.Windows.Input.InputMethod.GetInputScope(element) is not { Names.Count: > 0 } scope ||
            scope.Names[0] is not System.Windows.Input.InputScopeName name)
            return TextInputScope.Text;
        return name.NameValue switch
        {
            System.Windows.Input.InputScopeNameValue.Number or System.Windows.Input.InputScopeNameValue.Digits or
                System.Windows.Input.InputScopeNameValue.NumberFullWidth => TextInputScope.Number,
            System.Windows.Input.InputScopeNameValue.TelephoneNumber or
                System.Windows.Input.InputScopeNameValue.TelephoneLocalNumber => TextInputScope.Phone,
            System.Windows.Input.InputScopeNameValue.EmailSmtpAddress or
                System.Windows.Input.InputScopeNameValue.EmailUserName => TextInputScope.Email,
            System.Windows.Input.InputScopeNameValue.Url => TextInputScope.Url,
            _ => TextInputScope.Text,
        };
    }

    /// <summary>Types <paramref name="text"/> into the focused element; a line break is the Enter key.</summary>
    public void InsertText(string text)
    {
        HideEditMenu();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\n' && i > 0 && text[i - 1] == '\r')
                continue;
            if (c is '\n' or '\r')
                SendKey("Enter");
            else
                Send(new PortableWindowInputEvent(KindTextInput, character: c));
        }
    }

    /// <summary>
    /// Replaces the <paramref name="count"/> characters before the caret with <paramref name="text"/>: an input method
    /// updating the text it is composing (iOS marked text, Android composing text) or committing its final text.
    /// </summary>
    public void ReplaceBeforeCaret(int count, string text)
    {
        for (int i = 0; i < count; i++)
            SendKey("Back");
        InsertText(text);
    }

    /// <summary>
    /// The input method changed the text it is composing, which ends at the caret, from <paramref name="oldText"/> to
    /// <paramref name="newText"/>: retypes only what follows their common prefix.
    /// </summary>
    public void ReplaceComposition(string oldText, string newText)
    {
        int same = 0;
        while (same < oldText.Length && same < newText.Length && oldText[same] == newText[same])
            same++;
        ReplaceBeforeCaret(oldText.Length - same, newText[same..]);
        SetCompositionBeforeCaret(newText.Length);
    }

    private LeXtudio.UI.Text.Core.ICoreTextCompositionTarget? _compositionTarget;

    /// <summary>
    /// The input method is composing the last <paramref name="length"/> characters before the caret, or nothing (0). An
    /// element that draws its own text, such as a code editor, underlines them itself; that of a WPF text box is
    /// underlined with <see cref="SetComposition"/>.
    /// </summary>
    public void SetCompositionBeforeCaret(int length)
    {
        var target = length > 0
            ? System.Windows.Input.Keyboard.FocusedElement as LeXtudio.UI.Text.Core.ICoreTextCompositionTarget
            : null;
        LeXtudio.UI.Text.Core.ICoreTextCompositionTarget? last = _compositionTarget;
        _compositionTarget = target;
        if (last != null && !ReferenceEquals(last, target))
            last.SetComposition(0);
        target?.SetComposition(length);
    }

    /// <summary>
    /// Where the caret of the focused editable element is, in surface pixels (the input method's candidate window goes
    /// next to it); the element's bounds when it has no caret position; null without an editable element.
    /// </summary>
    public Rect? TextInputCaretRect()
    {
        if (_textTarget is not Visual visual)
            return null;
        Rect caret = visual switch
        {
            TextBox box => box.GetRectFromCharacterIndex(box.CaretIndex),
            RichTextBox rich => rich.CaretPosition.GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward),
            _ => Rect.Empty,
        };
        Rect local = caret.IsEmpty ? new Rect(((UIElement)visual).RenderSize) : caret;
        return ToSurface(visual, local);
    }

    /// <summary>
    /// The text and selection of the focused <see cref="TextBox"/>, or of the paragraph of a <see cref="RichTextBox"/> that
    /// holds its selection; null for a password, a selection across paragraphs or no editable element, whose text the
    /// keyboard does not see (it then edits only what it is composing, at the caret).
    /// </summary>
    public TextDocumentState? TextDocument() =>
        EditableText.Of(_textTarget) is { } text ? new TextDocumentState(text.Text, text.SelectionStart, text.SelectionLength) : null;

    /// <summary>
    /// Replaces <paramref name="length"/> characters of the focused text from <paramref name="start"/>
    /// with <paramref name="text"/> (see <see cref="TextDocument"/>), as typing over a selection (one undo step per change, the box's own rules apply):
    /// an autocorrection or suggestion replacing a word, or an input method updating its composition. Only what follows
    /// the common prefix is retyped.
    /// </summary>
    public void ReplaceTextRange(int start, int length, string text)
    {
        if (EditableText.Of(_textTarget) is not { } box)
        {
            InsertText(text);
            return;
        }
        string current = box.Text;
        start = Math.Clamp(start, 0, current.Length);
        length = Math.Clamp(length, 0, current.Length - start);
        int same = 0;
        while (same < length && same < text.Length && current[start + same] == text[same])
            same++;
        if (same == length && same == text.Length)
            return;
        box.Select(start + same, length - same);
        if (same == text.Length)
            SendKey("Back");
        else if (box.ReplaceSelection(text[same..]))
        {
            HideEditMenu();
            _needsRender = true;
        }
        else
            InsertText(text[same..]);
    }

    /// <summary>Moves the focused text's selection (the keyboard moved the caret or selected a word; see <see cref="TextDocument"/>).</summary>
    public void SelectTextRange(int start, int length)
    {
        if (EditableText.Of(_textTarget) is not { } box)
            return;
        start = Math.Clamp(start, 0, box.Text.Length);
        box.Select(start, Math.Clamp(length, 0, box.Text.Length - start));
        _needsRender = true;
    }

    /// <summary>The keyboard's delete key: removes the selection or the character before the caret.</summary>
    public void DeleteBackward() => SendKey("Back");

    /// <summary>Presses and releases a WPF <see cref="System.Windows.Input.Key"/> by name ("Enter", "Left", "Delete", ...).</summary>
    public void SendKey(string key)
    {
        HideEditMenu();
        Send(new PortableWindowInputEvent(KindKeyDown, key: key));
        Send(new PortableWindowInputEvent(KindKeyUp, key: key));
    }

    private bool Send(PortableWindowInputEvent input)
    {
        _needsRender = true;
        return _input.TryProcessPresentationSourceInputEvent(
            _activePlaced != null && _placed.TryGetValue(_activePlaced, out HostedPopup? placed) ? placed.Source : ActiveSource, input);
    }

    // A touch is the left mouse button, except where the touch text selection (below) takes it (a long press, or a
    // selection handle being dragged) or a manipulation keeps the mouse away from it ("Touch to mouse", further below).
    public bool PointerDown(double x, double y)
    {
        // A touch on a popup (a drop-down, a menu) has no text selection: it is only the mouse. A placed window has.
        if (PopupAt(x, y) is { Window: null })
        {
            HideEditMenu();
            // Where the touch began, for telling a pan from a tap.
            _touchX = x;
            _touchY = y;
        }
        else if (BeginTouch(x, y))
        {
            TouchTakenBySelection();
            return true;
        }
        return !PromotePress(x, y, out bool handled) || handled;
    }

    public bool PointerMove(double x, double y) => MoveTouch(x, y) || MouseHeldBack || Send(KindMouseMove, x, y, 0);

    public bool PointerUp(double x, double y)
    {
        // The lift is the touch's last position: a platform may report no move before it (a quick flick, a busy thread).
        if (_draggedHandle == 0 && !_longPressed)
            MoveTouch(x, y);
        WithdrawFlick(x, y);
        bool heldBack = MouseHeldBack;
        EndPromotion(up: true);
        if (EndTouch(x, y, out bool tappedCaret) || heldBack)
            return true;
        // A mouse has always moved to where its button goes up, and WPF takes no position from the button.
        Send(KindMouseMove, x, y, 0);
        bool handled = Send(KindMouseUp, x, y, ButtonLeft);
        if (tappedCaret)
            ShowEditMenu();
        return handled;
    }

    /// <summary>
    /// The system took the touch for something of its own (a gesture from the edge): the press ends without a click, and what
    /// was dragged is let go. Without it the button stays down, and the next touch goes on with the drag.
    /// </summary>
    public bool PointerCancel()
    {
        if (System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
        {
            System.Windows.Input.Mouse.Capture(null);
            // Off the surface: it is no release over an element.
            Send(KindMouseUp, -1, -1, ButtonLeft);
        }
        return PointerLeave();
    }

    public bool PointerLeave()
    {
        bool heldBack = MouseHeldBack;
        CancelTouch();
        EndPromotion(up: false);
        return heldBack || Send(KindMouseLeave, 0, 0, 0);
    }

    // A pointer event goes to the topmost popup under it, else to the surface's source, in the units of either; WPF's
    // mouse device keeps a capture across the sources (a drop-down that captured the mouse sees the tap outside it).
    private bool Send(int kind, double x, double y, int button, HardwareModifiers modifiers = HardwareModifiers.None, double wheel = 0)
    {
        _needsRender = true;
        UpdateLayoutForInput();
        if (MovePlacedWindow(kind, x, y))
            return true;
        HostedPopup? target = kind == KindMouseLeave ? null : PopupAt(x, y);
        if (kind == KindMouseDown)
            ActivateUnderPointer(target);
        Point local = ToSource(target, x, y);
        return SendTo(target?.Source ?? ActiveSource, kind, local.X, local.Y, button, modifiers, wheel);
    }

    // A pixel of the surface in the units of a popup's source, or of the source that fills the surface.
    private Point ToSource(HostedPopup? popup, double x, double y) =>
        popup?.ToLocal(x, y) ?? new Point(x / PixelsPerUnit, y / PixelsPerUnit);

    private object? _pointerSource;

    // A touch lands where it lands: the pointer jumps into another source (a popup, or back out of it) with no motion before
    // it. WPF takes the activating event's point as the pointer's last position and hit-tests again only when it moves, so the
    // element under the pointer would stay the one in the source it left; synchronizing the mouse hit-tests where it is now.
    private bool SendTo(object source, int kind, double x, double y, int button, HardwareModifiers modifiers, double wheel)
    {
        bool entered = kind != KindMouseLeave && !ReferenceEquals(source, _pointerSource);
        _pointerSource = kind == KindMouseLeave ? null : source;
        bool handled = _input.TryProcessPresentationSourceInputEvent(source,
            new PortableWindowInputEvent(kind, x: x, y: y, deltaY: wheel, button: button, modifiers: (int)modifiers));
        if (entered && kind == KindMouseMove)
        {
            UpdateLayoutForInput();
            System.Windows.Input.Mouse.Synchronize();
        }
        return handled;
    }

    // In Windows the layout comes before the next input. Here a tap sends a move and a press at once, and the move can change the
    // layout: a Hyperlink loses its underline under the pointer. Text without a valid layout gives its TextBlock when it is hit,
    // so the press would miss the Hyperlink. (WPF updates every tree of the thread, popups too.)
    private void UpdateLayoutForInput() => ((UIElement?)ActiveWindow ?? _root).UpdateLayout();

    public void Dispose()
    {
        LibreWpfPopupService.Detach(this);
        LibreWpfWindowRouter.Remove(this);
        foreach (Window window in _windowSources.Keys.ToArray())
            ReleaseWindow(window);
        _target.Dispose();
        _contentSource.Dispose();
    }
}

/// <summary>
/// Routes WPF windows to the surfaces that show them. LibreWPF has one window host, registered once; a phone has one surface,
/// an iPad can have one per scene. A window goes to the surface of its owner, else to the surface the user works in (the key
/// one), unless it asks for a surface of its own (<see cref="PlatformWindows.OpensNewSceneProperty"/>) and the platform can
/// open one. The router also owns activation across surfaces: the application is active while any surface is, and the
/// active window is the one on top of the key surface.
/// </summary>
internal static class LibreWpfWindowRouter
{
    private static IPortableWindowActivationServiceRegistrar? s_input;
    private static readonly List<LibreWpfSurfaceHost> s_hosts = new();
    // Windows waiting for the surface the platform is opening for them.
    private static readonly HashSet<Window> s_pending = new();
    // Windows WPF is showing on a surface the platform opened for them first (PlatformWindows.NewWindowRequested).
    private static readonly Dictionary<Window, LibreWpfSurfaceHost> s_showOn = new();
    private static LibreWpfSurfaceHost? s_keyHost;
    private static bool s_appActive;
    private static Window? s_activatedWindow;
    // Set while the platform moves the user from one of the app's surfaces to another at the app's request (iOS: a scene
    // opened for a window, or the previous scene brought forward when one closes). No surface is active in between, for
    // about a second; activation is held as it was until a surface becomes active or the hand-over ends.
    private static int s_handOver;
    private static int s_lastHandOver;

    /// <summary>
    /// Set by a platform head that can open a surface per window (the iOS head on an iPad that supports multiple scenes):
    /// asks the platform for one and returns true, or returns false to show the window on an existing surface. The new
    /// surface takes the window with <see cref="TakePending"/>.
    /// </summary>
    internal static Func<Window, bool>? OpenSurface { get; set; }

    internal static void Add(LibreWpfSurfaceHost host, IPortableWindowActivationServiceRegistrar input)
    {
        if (s_input == null)
        {
            s_input = input;
            input.Register(CreateWindowCallbacks());
            LibreWpfSurfaceHost.UsePlatformLoopForFrames();
        }
        s_hosts.Add(host);
        s_keyHost ??= host;
    }

    internal static void Remove(LibreWpfSurfaceHost host)
    {
        if (!s_hosts.Remove(host))
            return;
        if (ReferenceEquals(s_keyHost, host))
            s_keyHost = s_hosts.Count > 0 ? s_hosts[0] : null;
        UpdateActivation();
    }

    internal static LibreWpfSurfaceHost? HostOf(Window window) => s_hosts.Find(host => host.Contains(window));

    // MediaContext ticks animations and raises CompositionTarget.Rendering (which also drives manipulation frames) only
    // while a host has registered for its render requests, as the desktop window host does. It posts its own dispatcher
    // operations (promoted by dispatcher timers); every frame's PumpDispatcher runs them, so a request only needs to mark
    // the surfaces for a frame when it names a changed source. Registered once, with the first window shown, for the
    // life of the process: the dispatcher outlives every surface.
    private static IDisposable? s_mediaContextRender;

    internal static void EnsureMediaContextRender(Window window)
    {
        if (s_mediaContextRender != null || s_input == null)
            return;
        s_input.TryRegisterMediaContextRenderService(window, OnMediaContextRenderRequested, out s_mediaContextRender);
    }

    private static void OnMediaContextRenderRequested(object? invalidatedSource, TimeSpan delay)
    {
        if (invalidatedSource == null)
            return;
        foreach (LibreWpfSurfaceHost host in s_hosts)
            host.InvalidateSource(invalidatedSource);
    }

    internal static IReadOnlyList<LibreWpfSurfaceHost> Hosts => s_hosts;

    internal static int HostCount => s_hosts.Count;

    internal static bool IsKeyHost(LibreWpfSurfaceHost host) => ReferenceEquals(s_keyHost, host);

    /// <summary>The surface the user works in (iOS: the key window's scene) changed.</summary>
    internal static void SetKeyHost(LibreWpfSurfaceHost host)
    {
        if (ReferenceEquals(s_keyHost, host) || !s_hosts.Contains(host))
            return;
        s_keyHost = host;
        UpdateActivation();
    }

    /// <summary>
    /// The platform is about to move the user to another of the app's surfaces at the app's request. Returns a token for
    /// <see cref="EndHandOver"/>, which the platform calls when the request fails or after a timeout; a surface becoming active
    /// ends the hand-over as well.
    /// </summary>
    internal static int BeginHandOver() => s_handOver = ++s_lastHandOver;

    /// <summary>Ends the hand-over <paramref name="token"/> started (all of them when 0, e.g. the app went to the background).</summary>
    internal static void EndHandOver(int token = 0)
    {
        if (s_handOver == 0 || (token != 0 && token != s_handOver))
            return;
        s_handOver = 0;
        UpdateActivation();
    }

    /// <summary>
    /// Shows a window WPF has not shown yet on <paramref name="host"/>, a surface the platform opened before the app had a
    /// window for it: <see cref="Window.Show"/> runs as usual and the window lands there.
    /// </summary>
    internal static void ShowOn(LibreWpfSurfaceHost host, Window window)
    {
        s_showOn[window] = host;
        try { window.Show(); }
        finally { s_showOn.Remove(window); }
    }

    /// <summary>A new surface claims the window it was opened for; false when the window was closed meanwhile.</summary>
    internal static bool TakePending(Window window) => s_pending.Remove(window);

    private static PortableWindowActivationCallbacks CreateWindowCallbacks() => new(
        activate: window => window as Window,
        show: activation => Show((Window)activation),
        hide: activation => Hide((Window)activation),
        close: activation => Release((Window)activation),
        dispose: activation => Release((Window)activation),
        // A phone has no window frame or title bar, and a window that fills the surface has no position: those requests are
        // accepted and ignored. A window the application placed itself moves and resizes.
        setTitle: static (_, _) => { },
        setClientSize: static (window, width, height) => HostOf((Window)window)?.ResizePlacedWindow((Window)window, width, height),
        setPosition: static (window, _, _) => HostOf((Window)window)?.OnPlacedWindowMoved((Window)window),
        setTopmost: static (_, _) => { },
        setWindowState: static (_, _) => { },
        setWindowBorder: static (_, _, _) => { },
        dragMove: static window => HostOf((Window)window)?.BeginMove((Window)window) == true,
        requestActivation: static window =>
        {
            HostOf((Window)window)?.ActivateWindow((Window)window);
            return true;
        },
        setIcon: static (_, _) => { })
    {
        RunDialog = LibreWpfSurfaceHost.RunDialog,
        // The dialog's window is already off the surface when WPF releases it: nothing native to wait for.
        ReleaseDialog = static (_, release) => release(),
    };

    private static void Show(Window window)
    {
        if (HostOf(window) is { } shown)
        {
            shown.ShowWindow(window);
            return;
        }
        if (s_showOn.TryGetValue(window, out LibreWpfSurfaceHost? target))
        {
            target.ShowWindow(window);
            return;
        }
        if (s_pending.Contains(window))
            return;
        if (PlatformWindows.GetOpensNewScene(window) && OpenSurface is { } open)
        {
            s_pending.Add(window);
            if (open(window))
                return;
            s_pending.Remove(window);
        }
        ShowInPlace(window);
    }

    /// <summary>Shows <paramref name="window"/> on its owner's surface, else on the key one (the platform could not open one of its own).</summary>
    internal static void ShowInPlace(Window window)
    {
        LibreWpfSurfaceHost? host = window.Owner is { } owner && HostOf(owner) is { } ownerHost ? ownerHost : s_keyHost;
        (host ?? (s_hosts.Count > 0 ? s_hosts[0] : null))?.ShowWindow(window);
    }

    private static void Hide(Window window)
    {
        s_pending.Remove(window);
        HostOf(window)?.RemoveWindow(window);
    }

    private static void Release(Window window)
    {
        s_pending.Remove(window);
        foreach (LibreWpfSurfaceHost host in s_hosts.ToArray())
            host.ReleaseWindow(window);
    }

    /// <summary>
    /// Re-evaluates activation after a surface's foreground state, its windows or the key surface changed. Application.Activated
    /// comes before the window's Activated, and Deactivated after it, as on Win32.
    /// </summary>
    internal static void UpdateActivation()
    {
        if (s_input is not { } input)
            return;
        LibreWpfSurfaceHost? focus = s_keyHost is { IsAppActive: true } ? s_keyHost : s_hosts.Find(host => host.IsAppActive);
        if (focus == null && s_handOver != 0)
            return;
        s_handOver = 0;
        if (focus != null && !s_appActive)
        {
            s_appActive = true;
            input.TrySetApplicationActivationState(true);
        }
        Window? target = focus?.FocusWindow;
        if (!ReferenceEquals(target, s_activatedWindow))
        {
            if (s_activatedWindow is { } previous &&
                !(input.TryIsWindowDisposed(previous, out bool disposed) && disposed))
                input.TrySetActivationState(previous, false);
            s_activatedWindow = target;
            if (target != null)
                input.TrySetActivationState(target, true);
        }
        if (focus == null && s_appActive)
        {
            s_appActive = false;
            input.TrySetApplicationActivationState(false);
        }
    }
}

/// <summary>How a <see cref="Window"/> is placed where the platform has system windows of its own (iPadOS scenes, Android tasks).</summary>
public static class PlatformWindows
{
    /// <summary>
    /// When true, <see cref="Window.Show"/> opens the window in a scene of its own where the platform supports several
    /// (iPadOS, with <c>UIApplicationSupportsMultipleScenes</c> in the app's <c>Info.plist</c>; Android in split screen, with
    /// freeform windows or on a large screen, as an activity and task of its own); the user can place it beside the others,
    /// and closing the scene closes the window. Closing or hiding the window closes its scene; showing it again
    /// opens a new one. Elsewhere, and when the system refuses, the window is shown as usual. False by default.
    /// </summary>
    public static readonly DependencyProperty OpensNewSceneProperty = DependencyProperty.RegisterAttached(
        "OpensNewScene", typeof(bool), typeof(PlatformWindows), new PropertyMetadata(false));

    public static bool GetOpensNewScene(Window window) => (bool)window.GetValue(OpensNewSceneProperty);

    public static void SetOpensNewScene(Window window, bool value) => window.SetValue(OpensNewSceneProperty, value);

    /// <summary>
    /// The system shows a new window of the app that the app did not open itself: on iPadOS the user asked for one (the
    /// app's "New Window" or the "+" of its windows in App Exposé), or a window of an earlier run is restored.
    /// On Android a second instance of the app's activity starts in a task of its own (a launcher's "New window" where the
    /// app declares multiple instances, or an intent with <c>FLAG_ACTIVITY_MULTIPLE_TASK</c>). Set
    /// <see cref="NewWindowRequestedEventArgs.Window"/> to a window that is not shown yet: it is shown in that scene, marked
    /// <see cref="OpensNewSceneProperty"/>, and closing either closes the other. Left null, the system window is closed again.
    /// Raised on the UI thread, after <c>Application.Startup</c>.
    /// </summary>
    public static event EventHandler<NewWindowRequestedEventArgs>? NewWindowRequested;

    /// <summary>The window the app gives a system window it did not ask for, or null (see <see cref="NewWindowRequested"/>).</summary>
    internal static Window? RequestNewWindow()
    {
        var e = new NewWindowRequestedEventArgs();
        NewWindowRequested?.Invoke(null, e);
        if (e.Window is not { } window)
            return null;
        if (window.IsVisible || LibreWpfWindowRouter.HostOf(window) != null)
        {
            Console.Error.WriteLine("[LibreWPF] NewWindowRequested: the window is already shown; the new system window is closed.");
            return null;
        }
        SetOpensNewScene(window, true);
        return window;
    }
}

/// <summary>Data for <see cref="PlatformWindows.NewWindowRequested"/>.</summary>
public sealed class NewWindowRequestedEventArgs : EventArgs
{
    /// <summary>The window to show in the new system window; null closes it again.</summary>
    public Window? Window { get; set; }
}

/// <summary>The platform's navigation gestures, as routed events on WPF elements.</summary>
public static class PlatformNavigation
{
    /// <summary>
    /// The platform's back gesture or button (Android). Bubbles from the focused element of the window on top (its content
    /// when nothing is focused) up to the window. Mark it handled to stay on the window (close a panel, go back a page); unhandled, the window closes as
    /// before (Closing can still cancel), and the app ends when no window is left.
    /// </summary>
    public static readonly RoutedEvent BackRequestedEvent = EventManager.RegisterRoutedEvent(
        "BackRequested", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(PlatformNavigation));

    public static void AddBackRequestedHandler(UIElement element, RoutedEventHandler handler) =>
        element.AddHandler(BackRequestedEvent, handler);

    public static void RemoveBackRequestedHandler(UIElement element, RoutedEventHandler handler) =>
        element.RemoveHandler(BackRequestedEvent, handler);
}

/// <summary>
/// The phone's light or dark appearance and text size. The host reports the appearance to WPF as the system theme, so
/// <c>Application.ThemeMode = ThemeMode.System</c> (Fluent) follows it; an app with its own theme dictionaries reads
/// <see cref="IsDark"/> and handles <see cref="Changed"/> (raised on the UI thread). The text size is not applied by
/// the host (WPF font sizes are absolute): an app that wants to follow it multiplies its font sizes by
/// <see cref="FontScale"/>.
/// </summary>
public static class PlatformTheme
{
    private static readonly Source s_source = new();
    private static IDisposable? s_registration;

    /// <summary>Whether the system appearance is dark.</summary>
    public static bool IsDark { get; private set; }

    /// <summary>
    /// The user's text size relative to the default, 1.0 at the default size (Android font scale; iOS Dynamic Type,
    /// as the scaling of the 17-point body text).
    /// </summary>
    public static double FontScale { get; private set; } = 1.0;

    /// <summary>
    /// Whether the user asked for more contrast (iOS Increase Contrast; Android high-contrast text, or a raised contrast
    /// level on Android 14 and later). <c>SystemParameters.HighContrast</c> reports the same value; the host restyles
    /// nothing, so apps choose their own high-contrast colours.
    /// </summary>
    public static bool HighContrast { get; private set; }

    /// <summary>The system appearance, <see cref="FontScale"/> or <see cref="HighContrast"/> changed.</summary>
    public static event EventHandler? Changed;

    internal static void Register() => s_registration ??= PortableWpfServiceRegistry.RegisterSystemThemeSource(s_source);

    // Called by the platform head at start and on every appearance change; repeated values raise nothing.
    internal static void Set(bool isDark, bool known = true)
    {
        if (s_source.Known && known && IsDark == isDark)
            return;
        IsDark = isDark;
        s_source.Known = known;
        s_source.Raise();
        Changed?.Invoke(null, EventArgs.Empty);
    }

    // Called by the platform head at start and on every text size change; repeated values raise nothing.
    internal static void SetFontScale(double scale)
    {
        if (!(scale > 0) || Math.Abs(scale - FontScale) < 0.001)
            return;
        FontScale = scale;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    // Called by the platform head at start and on every contrast change; repeated values raise nothing.
    internal static void SetHighContrast(bool highContrast)
    {
        if (highContrast == HighContrast)
            return;
        HighContrast = highContrast;
        // SystemParameters.HighContrast reads this off Windows.
        AppContext.SetData("LibreWPF.HighContrast", highContrast);
        Changed?.Invoke(null, EventArgs.Empty);
    }

    private sealed class Source : IPortableSystemThemeSource
    {
        public bool Known;

        public PortableWpfServiceKey ServiceKey => PortableWpfServiceKey.PresentationFramework;

        public bool TryGetSystemTheme(out PortableSystemTheme theme)
        {
            theme = !Known ? PortableSystemTheme.Unknown : IsDark ? PortableSystemTheme.Dark : PortableSystemTheme.Light;
            return Known;
        }

        public event EventHandler? SystemThemeChanged;

        public void Raise() => SystemThemeChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// Where the platform overlaps a window on a phone: the system areas (status bar, home indicator, cutouts, navigation bar)
/// and the soft keyboard. The host sets the read-only values on every window it shows, in device-independent units of
/// the window; it keeps the window's content clear of both unless the window opts out, for example to draw edge to edge
/// and pad its own content with <see cref="GetSafeAreaInsets"/>.
/// </summary>
public static class PlatformInsets
{
    internal static readonly DependencyPropertyKey SafeAreaInsetsPropertyKey = DependencyProperty.RegisterAttachedReadOnly(
        "SafeAreaInsets", typeof(Thickness), typeof(PlatformInsets), new PropertyMetadata(default(Thickness)));

    /// <summary>The system areas over the window's edges. Read-only; set by the host.</summary>
    public static readonly DependencyProperty SafeAreaInsetsProperty = SafeAreaInsetsPropertyKey.DependencyProperty;

    public static Thickness GetSafeAreaInsets(Window window) => (Thickness)window.GetValue(SafeAreaInsetsProperty);

    internal static readonly DependencyPropertyKey InputPaneOccludedRectPropertyKey = DependencyProperty.RegisterAttachedReadOnly(
        "InputPaneOccludedRect", typeof(Rect), typeof(PlatformInsets), new PropertyMetadata(Rect.Empty));

    /// <summary>The part of the window the soft keyboard covers; <see cref="Rect.Empty"/> when it is hidden. Read-only; set by the host.</summary>
    public static readonly DependencyProperty InputPaneOccludedRectProperty = InputPaneOccludedRectPropertyKey.DependencyProperty;

    public static Rect GetInputPaneOccludedRect(Window window) => (Rect)window.GetValue(InputPaneOccludedRectProperty);

    /// <summary>Whether the host keeps the window's content out of the safe area (default true). False draws edge to edge.</summary>
    public static readonly DependencyProperty AppliesSafeAreaProperty = DependencyProperty.RegisterAttached(
        "AppliesSafeArea", typeof(bool), typeof(PlatformInsets), new PropertyMetadata(true, OnPreferenceChanged));

    public static bool GetAppliesSafeArea(Window window) => (bool)window.GetValue(AppliesSafeAreaProperty);

    public static void SetAppliesSafeArea(Window window, bool value) => window.SetValue(AppliesSafeAreaProperty, value);

    /// <summary>Whether the host shrinks the window's layout area above the soft keyboard (default true).</summary>
    public static readonly DependencyProperty AvoidsInputPaneProperty = DependencyProperty.RegisterAttached(
        "AvoidsInputPane", typeof(bool), typeof(PlatformInsets), new PropertyMetadata(true, OnPreferenceChanged));

    public static bool GetAvoidsInputPane(Window window) => (bool)window.GetValue(AvoidsInputPaneProperty);

    public static void SetAvoidsInputPane(Window window, bool value) => window.SetValue(AvoidsInputPaneProperty, value);

    private static void OnPreferenceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Window window)
            LibreWpfWindowRouter.HostOf(window)?.OnInsetsPreferenceChanged(window);
    }
}

/// <summary>
/// The phone app's background state, raised by the LibreWPF.Sdk entry points (iOS scene, Android activity). WPF itself has
/// no such notion: <see cref="Window.Activated"/> and <see cref="Window.Deactivated"/> follow interruptions, these events
/// follow the app leaving and coming back to the screen. They also carry the links the app is opened with and the
/// system's low-memory warnings.
/// </summary>
public static class AppLifecycle
{
    /// <summary>Whether the app is in the background (not on screen).</summary>
    public static bool IsInBackground { get; private set; }

    /// <summary>
    /// The app left the screen. Save state here: the system may end the process at any time afterwards without another
    /// callback (iOS suspends it within seconds; Android may kill a stopped process). Frames are paused. Work that has to
    /// finish asynchronously takes a deferral (<see cref="EnteredBackgroundEventArgs.GetDeferral"/>): until it is completed
    /// the dispatcher keeps running (no frames), so awaited continuations run, and iOS grants its background time.
    /// </summary>
    public static event EventHandler<EnteredBackgroundEventArgs>? EnteredBackground;

    /// <summary>The app is coming back to the screen; frames resume right after.</summary>
    public static event EventHandler? LeavingBackground;

    internal static void RaiseEnteredBackground()
    {
        if (IsInBackground) return;
        IsInBackground = true;
        var args = new EnteredBackgroundEventArgs();
        try
        {
            EnteredBackground?.Invoke(null, args);
        }
        finally
        {
            args.Close();
        }
        LibreWpfSurfaceHost.DrainDispatcher();
    }

    // ---- Background deferrals ----
    // Set by the phone head. BeginPlatformBackgroundWork starts the platform's grace period (iOS beginBackgroundTask) and
    // returns how to read its deadline (on the main thread; null while the platform reports none) and how to end it; the
    // callback it is given runs on the main thread when the system is about to end the grace period. PostToMainThread
    // queues an action on the main thread from any thread. With no frames in the background nothing runs the dispatcher,
    // so while deferrals are held every operation posted to it (an awaited continuation, a BeginInvoke) wakes the main
    // thread to run it.
    internal static Func<Action, (Func<DateTimeOffset?> Deadline, Action End)>? BeginPlatformBackgroundWork;
    internal static Action<Action>? PostToMainThread;

    private static readonly object s_deferralGate = new();
    private static int s_deferrals, s_deferralGeneration;
    private static Action? s_endPlatformWork;
    private static Func<DateTimeOffset?>? s_deferralDeadline;
    private static DateTimeOffset? s_lastDeadline;
    private static CancellationTokenSource? s_deferralExpiring;
    private static Dispatcher? s_deferralDispatcher;
    private static int s_wakePosted;
    private static bool s_pumpingDeferredWork;

    /// <summary>Whether background work holds a deferral (the dispatcher keeps running without frames).</summary>
    internal static bool HasBackgroundDeferrals
    {
        get { lock (s_deferralGate) return s_deferrals > 0; }
    }

    internal static BackgroundDeferral BeginDeferral()
    {
        BackgroundDeferral deferral;
        lock (s_deferralGate)
        {
            if (s_deferrals++ == 0)
            {
                s_deferralGeneration++;
                s_deferralExpiring = new CancellationTokenSource();
                (s_deferralDeadline, s_endPlatformWork) = BeginPlatformBackgroundWork?.Invoke(OnPlatformBackgroundExpiring) ?? (null, null);
                s_deferralDispatcher = Dispatcher.CurrentDispatcher;
                s_deferralDispatcher.Hooks.OperationPosted += OnDeferredOperationPosted;
            }
            deferral = new BackgroundDeferral(s_deferralGeneration, s_deferralExpiring!.Token);
        }
        return deferral;
    }

    internal static void CompleteDeferral(int generation)
    {
        Action? end = null;
        lock (s_deferralGate)
        {
            if (generation != s_deferralGeneration || s_deferrals == 0) return;
            if (--s_deferrals == 0) end = ReleaseDeferralsLocked();
        }
        end?.Invoke();
    }

    // The system is ending the grace period: tell the outstanding work (its token), let the cancellations run, then end it
    // (iOS ends an app that keeps a background task past its expiration). Deferrals still held complete as no-ops.
    private static void OnPlatformBackgroundExpiring()
    {
        CancellationTokenSource? expiring;
        lock (s_deferralGate) expiring = s_deferrals > 0 ? s_deferralExpiring : null;
        if (expiring == null) return;
        expiring.Cancel();
        LibreWpfSurfaceHost.DrainDispatcher();
        Action? end;
        lock (s_deferralGate)
        {
            if (s_deferralExpiring != expiring) return;
            s_deferrals = 0;
            end = ReleaseDeferralsLocked();
        }
        end?.Invoke();
    }

    private static Action? ReleaseDeferralsLocked()
    {
        Action? end = s_endPlatformWork;
        s_endPlatformWork = null;
        s_deferralDeadline = null;
        s_lastDeadline = null;
        // Not disposed: the expiration handler may still cancel it, and the work may still hold its token (a source with no
        // timer owns nothing to release).
        s_deferralExpiring = null;
        s_deferralGeneration++;
        if (s_deferralDispatcher != null) s_deferralDispatcher.Hooks.OperationPosted -= OnDeferredOperationPosted;
        s_deferralDispatcher = null;
        return end;
    }

    // Read on the UI thread it asks the platform (iOS reports its deadline only once the app is fully in the background);
    // elsewhere it gives the last value read.
    internal static DateTimeOffset? GetDeferralDeadline(int generation)
    {
        Func<DateTimeOffset?>? query;
        lock (s_deferralGate)
        {
            if (generation != s_deferralGeneration) return null;
            query = s_deferralDispatcher?.CheckAccess() == true ? s_deferralDeadline : null;
            if (query == null) return s_lastDeadline;
        }
        DateTimeOffset? deadline = query();
        lock (s_deferralGate)
        {
            if (generation != s_deferralGeneration) return null;
            if (deadline != null) s_lastDeadline = deadline;
            return s_lastDeadline;
        }
    }

    // Any thread. One wake at a time; the pump's own marker operation (PumpDispatcher) does not wake it again.
    private static void OnDeferredOperationPosted(object? sender, DispatcherHookEventArgs e)
    {
        if (s_pumpingDeferredWork && s_deferralDispatcher?.CheckAccess() == true) return;
        if (Interlocked.Exchange(ref s_wakePosted, 1) == 0) PostToMainThread?.Invoke(PumpDeferredWork);
    }

    private static void PumpDeferredWork()
    {
        Volatile.Write(ref s_wakePosted, 0);
        if (!HasBackgroundDeferrals) return;
        s_pumpingDeferredWork = true;
        try
        {
            LibreWpfSurfaceHost.DrainDispatcher();
        }
        finally
        {
            s_pumpingDeferredWork = false;
        }
    }

    internal static void RaiseLeavingBackground()
    {
        if (!IsInBackground) return;
        IsInBackground = false;
        LeavingBackground?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// The link (custom scheme, iOS universal link or Android app link) that started the app, if any; set before
    /// <c>Application.Startup</c>, so <c>OnStartup</c> can open the right page. The app declares the schemes it handles
    /// (iOS <c>CFBundleURLTypes</c>, Android an <c>[IntentFilter]</c> on its partial
    /// <c>LibreWPF.Hosting.LibreWpfActivity</c>) and the web domains it opens: on iOS the associated-domains entitlement
    /// (<c>applinks:</c>) and the site's <c>apple-app-site-association</c> file, on Android an <c>https</c>
    /// <c>[IntentFilter(AutoVerify = true)]</c> and the site's <c>assetlinks.json</c>.
    /// </summary>
    public static Uri? LaunchUri { get; private set; }

    /// <summary>A link opened the app while it was already running (it may be coming back from the background).</summary>
    public static event EventHandler<UriActivatedEventArgs>? UriActivated;

    /// <summary>
    /// The system is short of memory (iOS memory warning, Android <c>onTrimMemory</c> at a running-low level or
    /// <c>onLowMemory</c>): drop caches and anything that can be rebuilt, or the process may be ended.
    /// </summary>
    public static event EventHandler? MemoryPressure;

    /// <summary>
    /// Opens a document the app was given (<see cref="LaunchUri"/>, <see cref="UriActivated"/>) for reading. It takes the
    /// access the platform needs: an iOS document opened in place is security-scoped (it is copied while access is held),
    /// and an Android <c>content://</c> URI is read through the content resolver. A plain file URL opens as a file. The app
    /// declares the document types it opens (iOS <c>CFBundleDocumentTypes</c>, Android an <c>[IntentFilter]</c> with a
    /// MIME type on its partial <c>LibreWpfActivity</c>).
    /// </summary>
    public static System.IO.Stream OpenRead(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (PlatformOpenRead?.Invoke(uri) is { } stream) return stream;
        if (uri.IsFile) return System.IO.File.OpenRead(uri.LocalPath);
        throw new NotSupportedException($"Cannot open '{uri}' for reading.");
    }

    // Set by the phone head before Application.Startup: opens the URIs that need platform access, else returns null.
    internal static Func<Uri, System.IO.Stream?>? PlatformOpenRead;

    // Before Run: the cold-start link. After: a warm one.
    internal static void SetLaunchUri(Uri uri) => LaunchUri = uri;

    internal static void RaiseUriActivated(Uri uri)
    {
        UriActivated?.Invoke(null, new UriActivatedEventArgs(uri));
        LibreWpfSurfaceHost.PumpDispatcher();
    }

    internal static void RaiseMemoryPressure()
    {
        MemoryPressure?.Invoke(null, EventArgs.Empty);
        LibreWpfSurfaceHost.DrainDispatcher();
    }

    internal static bool TryParseUri(string? text, out Uri uri) => Uri.TryCreate(text, UriKind.Absolute, out uri!);
}

/// <summary>What <see cref="AppLifecycle.EnteredBackground"/> carries: a way to finish saving asynchronously.</summary>
public sealed class EnteredBackgroundEventArgs : EventArgs
{
    private bool _closed;

    internal EnteredBackgroundEventArgs() { }

    /// <summary>
    /// Keeps the app running until the returned deferral is completed (or disposed), so asynchronous saving can finish:
    /// operations posted to the dispatcher (awaited continuations) keep running without frames and, on iOS, the app asks
    /// for background time. A <see cref="DispatcherTimer"/> does not tick in the background; use <c>Task.Delay</c>. Call it from the
    /// handler, before awaiting. The deferral's <see cref="BackgroundDeferral.Deadline"/> says when the system ends that time
    /// (iOS; Android has none and may still end a stopped process), and its
    /// <see cref="BackgroundDeferral.ExpiringToken"/> is cancelled just before.
    /// </summary>
    public BackgroundDeferral GetDeferral()
    {
        if (_closed)
            throw new InvalidOperationException("Take the deferral in the EnteredBackground handler, before it returns or awaits.");
        return AppLifecycle.BeginDeferral();
    }

    internal void Close() => _closed = true;
}

/// <summary>Background work in progress (<see cref="EnteredBackgroundEventArgs.GetDeferral"/>). Complete it when done.</summary>
public sealed class BackgroundDeferral : IDisposable
{
    private readonly int _generation;
    private int _completed;

    internal BackgroundDeferral(int generation, CancellationToken expiringToken)
    {
        _generation = generation;
        ExpiringToken = expiringToken;
    }

    /// <summary>
    /// When the system ends the app's background time, as iOS reports it (read on the UI thread). Null where the platform
    /// gives no deadline (Android), while iOS has not reported one yet (it does so once the app is fully in the background,
    /// shortly after <see cref="AppLifecycle.EnteredBackground"/>), and after the deferral is completed.
    /// </summary>
    public DateTimeOffset? Deadline => _completed == 0 ? AppLifecycle.GetDeferralDeadline(_generation) : null;

    /// <summary>Cancelled when the system is about to end the background time; stop and leave things consistent.</summary>
    public CancellationToken ExpiringToken { get; }

    /// <summary>The work is done (it may be called from any thread, more than once).</summary>
    public void Complete()
    {
        if (Interlocked.Exchange(ref _completed, 1) == 0) AppLifecycle.CompleteDeferral(_generation);
    }

    public void Dispose() => Complete();
}

/// <summary>The link an <see cref="AppLifecycle.UriActivated"/> carries.</summary>
public sealed class UriActivatedEventArgs(Uri uri) : EventArgs
{
    public Uri Uri { get; } = uri;
}

/// <summary>A command of the platform's edit menu.</summary>
internal enum EditAction { Cut, Copy, Paste, SelectAll }

/// <summary>
/// The platform edit menu to show (<see cref="LibreWpfSurfaceHost.EditMenu"/>): the text it is about, in surface pixels, and
/// which commands the focused element accepts. Paste is offered only when the platform clipboard also holds text.
/// </summary>
internal sealed record EditMenuRequest(Rect Target, bool CanCut, bool CanCopy, bool CanPaste, bool CanSelectAll);

// ---- Touch to mouse ----------------------------------------------------------------------------------------------------
// The first finger down (the head reports it through PointerDown/PointerMove/PointerUp) is also the left mouse button, as
// Windows promotes a touch to the mouse, and WPF keeps the mouse away from a touch that a manipulation takes:
// - A touch taken by the manipulation of any element but a ScrollViewer (a pinch-zoomed picture) presses nothing; if the
//   manipulation is cancelled, the press is replayed from where the touch began and the rest of the touch is the mouse.
// - A touch in a ScrollViewer presses at once, so Buttons and the caret respond under the finger. When the ScrollViewer
//   starts scrolling with it, the press is withdrawn without a click (the capture is released, the release lands where the
//   press began) and the rest of the touch only scrolls. A touch that stops a coasting ScrollViewer presses nothing, as
//   WPF completes that manipulation instead of cancelling it.
// - A press a Thumb takes (a Slider's, a ScrollBar's) keeps the drag: the touch leaves its manipulation.
// Every finger is a WPF TouchDevice too. PresentationFramework's PortableTouchScreen keeps the devices and these rules for
// desktop touch screens as well; this host drives it a step at a time, as its touch text selection and the popups it
// draws come between a touch and its press.
internal sealed unsafe partial class LibreWpfSurfaceHost : IPortableTouchMouse
{
    // Every finger and the mouse its first one makes, kept by PresentationFramework's PortableTouchScreen.
    private IPortableTouchScreen _touch = null!;

    private void CreateTouchScreen(IPortableWindowActivationServiceRegistrar input) =>
        _touch = (input as IPortableTouchInputService)?.CreateTouchScreen(this) ??
            throw new PlatformNotSupportedException("The source provider does not support touch input.");

    bool IPortableTouchMouse.Send(PortableTouchMouseKind kind, double x, double y) => kind switch
    {
        PortableTouchMouseKind.Down => Send(KindMouseDown, x, y, ButtonLeft),
        PortableTouchMouseKind.Up => Send(KindMouseUp, x, y, ButtonLeft),
        PortableTouchMouseKind.Leave => Send(KindMouseLeave, 0, 0, 0),
        _ => Send(KindMouseMove, x, y, 0),
    };

    // The press was the beginning of a pan. It focused what it hit; a pan focuses nothing, or scrolling a page of text boxes
    // or an editor would open the keyboard.
    void IPortableTouchMouse.PressWithdrawn()
    {
        _touchMoved = true;
        if (_touchDown && !ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, _focusBeforeTouch))
            System.Windows.Input.Keyboard.Focus(_focusBeforeTouch);
    }

    /// <summary>A finger touched down: <paramref name="id"/> is the platform's identity of that finger.</summary>
    public void TouchDown(long id, double x, double y)
    {
        _needsRender = true;
        // A finger is a touch of the source under it where it touches down (a popup's, in its units) for the rest of it.
        HostedPopup? popup = PopupAt(x, y);
        if (popup != null)
            _touchPopups[id] = popup;
        else
            _touchPopups.Remove(id);
        Point local = TouchPoint(id, x, y);
        // Decides the first finger's press before the head's PointerDown for it.
        _touch.Down(id, popup?.Source ?? ActiveSource, local.X, local.Y, x, y);
    }

    public void TouchMove(long id, double x, double y)
    {
        _needsRender = true;
        Point local = TouchPoint(id, x, y);
        _touch.Move(id, local.X, local.Y);
    }

    /// <summary>The finger lifted, or the platform cancelled it (then at its last position).</summary>
    public void TouchUp(long id, double x, double y)
    {
        _needsRender = true;
        Point point = TouchPoint(id, x, y);
        _touchPopups.Remove(id);
        _touch.Up(id, point.X, point.Y);
    }

    private readonly Dictionary<long, HostedPopup> _touchPopups = [];

    // The finger's position in the units of the source it touches.
    private Point TouchPoint(long id, double x, double y) =>
        ToSource(_touchPopups.GetValueOrDefault(id), x, y);

    // Called by PointerDown after the touch text selection passed on the touch: false when the press is withheld.
    private bool PromotePress(double x, double y, out bool handled) => _touch.PromotePress(x, y, out handled);

    // The touch text selection took the touch (a selection handle, a long press): it leaves any manipulation, and a press
    // withheld for that manipulation is not replayed.
    private void TouchTakenBySelection() => _touch.TakenByHost();

    private void WithdrawFlick(double x, double y) => _touch.WithdrawFlick(x, y, TouchSlop * PixelsPerUnit);

    // True when the mouse does not follow the touch (withheld, or withdrawn by a pan).
    private bool MouseHeldBack => _touch.IsMouseHeldBack;

    private void EndPromotion(bool up) => _touch.EndPromotion(up);
}

/// <summary>The modifier keys held during an event of a hardware keyboard or mouse, as WPF's portable input counts them.</summary>
[Flags]
internal enum HardwareModifiers { None = 0, Shift = 1, Control = 2, Alt = 4, Windows = 8 }

// ---- Hardware keyboard and mouse ---------------------------------------------------------------------------------------
// A keyboard, mouse or trackpad connected to a phone or tablet works as on the desktop: keys go down and up with their
// modifiers, and the pointer hovers, has several buttons and a wheel. It is no touch: no pan, no long press.
internal sealed unsafe partial class LibreWpfSurfaceHost
{
    // What a ScrollViewer moves for one notch of a wheel, in device-independent units. WPF scrolls by whole notches whatever the
    // delta is, so the small steps of a trackpad add up to one first.
    internal const double WheelNotch = 48;

    private double _wheel;

    /// <summary>
    /// Presses a key by its WPF name. If nothing handles it, <paramref name="text"/> is what the key types (with Alt, an access
    /// key). True when WPF handled any of it: the platform must not type it then.
    /// </summary>
    public bool KeyDown(string key, HardwareModifiers modifiers, string? text = null)
    {
        HideEditMenu();
        // Send tells whether WPF took the event in, the event whether something handled it.
        var down = new PortableWindowInputEvent(KindKeyDown, key: key, modifiers: (int)modifiers);
        Send(down);
        bool handled = down.Handled;
        if (!handled)
        {
            foreach (char c in text ?? "")
            {
                var typed = new PortableWindowInputEvent(KindTextInput, character: c, modifiers: (int)modifiers);
                Send(typed);
                handled |= typed.Handled;
            }
        }
        return handled;
    }

    public void KeyUp(string key, HardwareModifiers modifiers) =>
        Send(new PortableWindowInputEvent(KindKeyUp, key: key, modifiers: (int)modifiers));

    public void MouseMove(double x, double y, HardwareModifiers modifiers) => Send(KindMouseMove, x, y, 0, modifiers);

    /// <summary><paramref name="button"/>: 1 left, 2 right, 3 middle, 4 and 5 the extra ones.</summary>
    public void MouseButton(double x, double y, int button, bool down, HardwareModifiers modifiers)
    {
        if (down) HideEditMenu();
        Send(KindMouseMove, x, y, 0, modifiers);
        Send(down ? KindMouseDown : KindMouseUp, x, y, button, modifiers);
    }

    /// <summary>Turns the wheel by <paramref name="notches"/>, positive away from the user (the content moves down).</summary>
    public void MouseWheel(double x, double y, double notches, HardwareModifiers modifiers)
    {
        if (notches * _wheel < 0) _wheel = 0;
        _wheel += notches;
        // A little less than a notch counts: thirds of one do not add up to exactly 1.
        double whole = Math.Truncate(_wheel + Math.Sign(_wheel) * 0.001);
        if (whole == 0) return;
        _wheel -= whole;
        HideEditMenu();
        // One event for each notch: WPF scrolls the same for any delta.
        for (int i = 0; i < Math.Min(Math.Abs(whole), 20); i++)
            Send(KindMouseWheel, x, y, 0, modifiers, Math.Sign(whole));
    }

    public void MouseLeave() => Send(KindMouseLeave, 0, 0, 0);
}

// ---- Touch text selection ----------------------------------------------------------------------------------------------
// What a phone's text field does and a desktop TextBox does not: a long press selects the word under the finger and opens the
// edit menu (Cut, Copy, Paste, Select All); two handles at the ends of a TextBox selection drag its ends; tapping the caret
// of the box being edited opens the menu with Paste. The host decides and the platform head shows its native menu
// (iOS UIEditMenuInteraction, Android floating ActionMode) and runs the chosen command through ExecuteEdit, which runs
// WPF's own ApplicationCommands, so the clipboard is WPF's (the head registers the platform clipboard behind it).
internal sealed unsafe partial class LibreWpfSurfaceHost
{
    private const double LongPressSeconds = 0.5;
    // In device-independent units, scaled to pixels by the device scale.
    private const double TouchSlop = 8, HandleRadius = 7, HandleHitRadius = 24;

    private bool _touchDown, _touchMoved, _longPressed, _pressHeld;
    private double _touchX, _touchY;
    private long _touchTimestamp;
    // The press was held long enough in the last frame: a long press unless the input that waited meanwhile says otherwise.
    private bool _longPressDue;
    // 1 or 2 while the start or the end handle of the selection is dragged.
    private int _draggedHandle;
    private IInputElement? _focusBeforeTouch;
    private int _caretBeforeTouch = -1;
    private SelectionHandles? _handles;
    private bool _editMenuChanged;

    /// <summary>The edit menu to show; null when none is (the head hides its menu).</summary>
    public EditMenuRequest? EditMenu { get; private set; }

    private double PixelsPerUnit => _deviceScale <= 0 ? 1 : _deviceScale;

    /// <summary>
    /// Runs the touch text selection after the dispatcher ran: a press held long enough becomes a long press, and the
    /// handles follow the focused TextBox's selection. Returns true when <see cref="EditMenu"/> changed: the head then shows,
    /// moves or hides its menu.
    /// </summary>
    public bool UpdateTextSelection()
    {
        // The dispatcher may just have been busy for longer than a long press takes. The moves or the release of a swipe or a
        // tap made in that time are read before the next frame, so only that one decides.
        bool due = _touchDown && !_touchMoved && !_longPressed && !_pressHeld && _touch.IsPressed &&
            System.Diagnostics.Stopwatch.GetElapsedTime(_touchTimestamp).TotalSeconds >= LongPressSeconds;
        if (due && _longPressDue)
        {
            _longPressDue = false;
            LongPress();
        }
        else
            _longPressDue = due;
        UpdateHandles();
        UpdateCompositionUnderline();
        bool changed = _editMenuChanged;
        _editMenuChanged = false;
        return changed;
    }

    /// <summary>Runs an edit menu command on the focused element, as its keyboard shortcut would.</summary>
    public void ExecuteEdit(EditAction action)
    {
        if (System.Windows.Input.Keyboard.FocusedElement is not IInputElement target)
            return;
        System.Windows.Input.RoutedUICommand command = action switch
        {
            EditAction.Cut => System.Windows.Input.ApplicationCommands.Cut,
            EditAction.Copy => System.Windows.Input.ApplicationCommands.Copy,
            EditAction.Paste => System.Windows.Input.ApplicationCommands.Paste,
            _ => System.Windows.Input.ApplicationCommands.SelectAll,
        };
        if (command.CanExecute(null, target))
            command.Execute(null, target);
        _needsRender = true;
        // Select All leaves a selection to act on, as a phone's text field does; the other commands close the menu.
        if (action == EditAction.SelectAll)
            ShowEditMenu();
        else
            HideEditMenu();
    }

    /// <summary>
    /// The platform closed the menu it showed for <paramref name="menu"/> by itself (a tap elsewhere, the back gesture): forget
    /// it without hiding it again. A newer menu (Select All opens one) stays.
    /// </summary>
    public void DismissEditMenu(EditMenuRequest menu)
    {
        if (ReferenceEquals(EditMenu, menu))
            EditMenu = null;
    }

    private bool BeginTouch(double x, double y)
    {
        HideEditMenu();
        _draggedHandle = HitHandle(x, y);
        if (_draggedHandle != 0)
        {
            _needsRender = true;
            return true;
        }
        _touchDown = true;
        _touchMoved = _longPressed = _pressHeld = _longPressDue = false;
        _touchX = x;
        _touchY = y;
        _touchTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        _focusBeforeTouch = System.Windows.Input.Keyboard.FocusedElement;
        _caretBeforeTouch = EditableText.Of(_focusBeforeTouch) is { SelectionLength: 0 } text ? text.SelectionStart : -1;
        return false;
    }

    // True when the touch selection consumed the move (a handle drag, the rest of a long press).
    private bool MoveTouch(double x, double y)
    {
        if (_draggedHandle != 0)
        {
            DragHandle(x, y);
            return true;
        }
        if (_longPressed)
            return true;
        if (_touchDown && !_touchMoved &&
            Math.Abs(x - _touchX) + Math.Abs(y - _touchY) > TouchSlop * PixelsPerUnit)
            _touchMoved = true;
        return false;
    }

    private bool EndTouch(double x, double y, out bool tappedCaret)
    {
        tappedCaret = false;
        if (_draggedHandle != 0)
        {
            _draggedHandle = 0;
            ShowEditMenu();
            return true;
        }
        bool tap = _touchDown && !_touchMoved && !_longPressed;
        _touchDown = false;
        if (_longPressed)
            return true;
        _textTapped |= tap && _textTarget is FrameworkElement target && ElementBounds(target).Contains(x, y);
        // A tap on the caret of the box being edited (WPF leaves the caret where it was): the head shows Paste there.
        tappedCaret = tap && _caretBeforeTouch >= 0 &&
            ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, _focusBeforeTouch) &&
            _focusBeforeTouch is FrameworkElement edited && ElementBounds(edited).Contains(x, y) &&
            EditableText.Of(_focusBeforeTouch) is { SelectionLength: 0 } text && text.SelectionStart == _caretBeforeTouch;
        return false;
    }

    private void CancelTouch()
    {
        _touchDown = _longPressed = false;
        _draggedHandle = 0;
    }

    // The finger stayed down. On an element with a context menu that is its right click, and in the text being edited it selects
    // the word there and opens the edit menu: WPF's press ends where it began, and the rest of the touch goes nowhere. Anywhere
    // else the press goes on: a RepeatButton repeats, a Thumb can still be dragged.
    private void LongPress()
    {
        bool opensMenu = HasContextMenuAt(_touchX, _touchY);
        FrameworkElement? focused = System.Windows.Input.Keyboard.FocusedElement is FrameworkElement element &&
            element is TextBox or PasswordBox or RichTextBox && ElementBounds(element).Contains(_touchX, _touchY) ? element : null;
        if (!opensMenu && focused == null)
        {
            _pressHeld = true;
            return;
        }
        _longPressed = true;
        TouchTakenBySelection();
        // As on Windows, the press ends without a click (its capture goes first, so a Button under the finger is not clicked)
        // and the menu opens.
        if (opensMenu)
        {
            System.Windows.Input.Mouse.Capture(null);
            Send(KindMouseUp, _touchX, _touchY, ButtonLeft);
            Send(KindMouseDown, _touchX, _touchY, ButtonRight);
            Send(KindMouseUp, _touchX, _touchY, ButtonRight);
            return;
        }
        Send(KindMouseUp, _touchX, _touchY, ButtonLeft);
        if (EditableText.Of(focused!) is { } text && ToElement(focused!, _touchX, _touchY) is { } point)
            SelectWordAt(text, point);
        ShowEditMenu();
    }

    private static void SelectWordAt(EditableText box, Point point)
    {
        string text = box.Text;
        int index = box.IndexFromPoint(point);
        if (text.Length == 0 || index < 0)
            return;
        index = Math.Min(index, text.Length - 1);
        if (!IsWordCharacter(text[index]) && index > 0 && IsWordCharacter(text[index - 1]))
            index--;
        if (!IsWordCharacter(text[index]))
        {
            // Punctuation selects itself; between words only the caret moves.
            if (!char.IsWhiteSpace(text[index]))
                box.Select(index, 1);
            return;
        }
        int start = index, end = index + 1;
        while (start > 0 && IsWordCharacter(text[start - 1]))
            start--;
        while (end < text.Length && IsWordCharacter(text[end]))
            end++;
        box.Select(start, end - start);
    }

    private static bool IsWordCharacter(char c) =>
        char.IsLetterOrDigit(c) || c == '_' || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark
            or System.Globalization.UnicodeCategory.SpacingCombiningMark;

    private void ShowEditMenu()
    {
        if (System.Windows.Input.Keyboard.FocusedElement is not FrameworkElement focused)
            return;
        EditMenuRequest? menu = focused switch
        {
            TextBox { IsEnabled: true } box => new EditMenuRequest(SelectionBounds(new TextBoxText(box)),
                CanCut: box.SelectionLength > 0 && !box.IsReadOnly, CanCopy: box.SelectionLength > 0, CanPaste: !box.IsReadOnly,
                CanSelectAll: box.Text.Length > 0 && box.SelectionLength < box.Text.Length),
            PasswordBox { IsEnabled: true } password => new EditMenuRequest(ElementBounds(password),
                CanCut: false, CanCopy: false, CanPaste: true, CanSelectAll: password.Password.Length > 0),
            RichTextBox { IsEnabled: true } rich => new EditMenuRequest(
                EditableText.Of(rich) is { } paragraph ? SelectionBounds(paragraph) : ElementBounds(rich),
                CanCut: !rich.Selection.IsEmpty && !rich.IsReadOnly, CanCopy: !rich.Selection.IsEmpty, CanPaste: !rich.IsReadOnly,
                CanSelectAll: true),
            _ => null,
        };
        if (menu == null)
            return;
        EditMenu = menu;
        _editMenuChanged = true;
    }

    private void HideEditMenu()
    {
        if (EditMenu == null)
            return;
        EditMenu = null;
        _editMenuChanged = true;
    }

    // The selected text (or the caret), in surface pixels; the element itself when its text has no layout yet.
    private Rect SelectionBounds(EditableText box)
    {
        Rect start = box.EdgeRect(box.SelectionStart);
        Rect end = box.SelectionLength > 0 ? box.EdgeRect(box.SelectionStart + box.SelectionLength) : start;
        if (start.IsEmpty || end.IsEmpty)
            return ElementBounds(box.Element);
        start.Union(end);
        return ToSurface(box.Element, start) ?? ElementBounds(box.Element);
    }

    private Rect ElementBounds(FrameworkElement element) =>
        ToSurface(element, new Rect(element.RenderSize)) ?? Rect.Empty;

    // Every source has units of its scale; a placed window's and a popup's have an origin of their own too.
    private HostedPopup? PopupOf(Visual root) => _popups.Find(popup => ReferenceEquals(popup.Source.RootVisual, root));

    private static Visual? SurfaceRoot(Visual visual)
    {
        DependencyObject top = visual;
        while (VisualTreeHelper.GetParent(top) is { } parent)
            top = parent;
        return top as Visual;
    }

    private Rect? ToSurface(Visual visual, Rect local)
    {
        if (SurfaceRoot(visual) is not { } root)
            return null;
        try
        {
            Rect rect = ReferenceEquals(root, visual) ? local : visual.TransformToAncestor(root).TransformBounds(local);
            return PopupOf(root) is { } hosted
                ? new Rect(hosted.X + rect.X * hosted.Scale, hosted.Y + rect.Y * hosted.Scale, rect.Width * hosted.Scale, rect.Height * hosted.Scale)
                : new Rect(rect.X * PixelsPerUnit, rect.Y * PixelsPerUnit, rect.Width * PixelsPerUnit, rect.Height * PixelsPerUnit);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private Point? ToElement(Visual visual, double x, double y)
    {
        if (SurfaceRoot(visual) is not { } root)
            return null;
        try
        {
            Point point = ToSource(PopupOf(root), x, y);
            return ReferenceEquals(root, visual) ? point : root.TransformToDescendant(visual)?.Transform(point);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // The handles belong to the focused text box while it has a selection (in a RichTextBox, within one paragraph).
    private void UpdateHandles()
    {
        EditableText? box = EditableText.Of(System.Windows.Input.Keyboard.FocusedElement);
        if (box is not { SelectionLength: > 0, Element.IsVisible: true })
        {
            RemoveHandles();
            return;
        }
        if (!ReferenceEquals(_handles?.AdornedElement, box.Element))
        {
            RemoveHandles();
            if (System.Windows.Documents.AdornerLayer.GetAdornerLayer(box.Element) is not { } layer)
                return;
            _handles = new SelectionHandles(box.Element, HandleRadius);
            layer.Add(_handles);
        }
        if (_handles!.Refresh(box))
            _needsRender = true;
    }

    private void RemoveHandles()
    {
        if (_handles == null)
            return;
        System.Windows.Documents.AdornerLayer.GetAdornerLayer(_handles.AdornedElement)?.Remove(_handles);
        _handles = null;
        _needsRender = true;
    }

    // 1 for the start handle, 2 for the end handle, 0 for neither: the nearer one within reach of the finger.
    private int HitHandle(double x, double y)
    {
        if (_handles == null)
            return 0;
        double reach = HandleHitRadius * PixelsPerUnit, best = double.MaxValue;
        int hit = 0;
        for (int handle = 1; handle <= 2; handle++)
        {
            if (ToSurface(_handles.AdornedElement, new Rect(_handles.Knob(handle), new Size(0, 0))) is not { } knob)
                continue;
            double distance = Math.Sqrt((knob.X - x) * (knob.X - x) + (knob.Y - y) * (knob.Y - y));
            if (distance <= reach && distance < best)
            {
                best = distance;
                hit = handle;
            }
        }
        return hit;
    }

    // The finger holds the knob below the text: aim at the line above it. Moving one end past the other swaps the handles.
    private void DragHandle(double x, double y)
    {
        if (EditableText.Of(_handles?.AdornedElement as IInputElement) is not { } box || ToElement(box.Element, x, y) is not { } point)
            return;
        Rect line = _handles!.Edge(_draggedHandle);
        point.Y -= HandleRadius + line.Height / 2;
        int caret = box.CaretIndexAt(point);
        int anchor = _draggedHandle == 1 ? box.SelectionStart + box.SelectionLength : box.SelectionStart;
        if (caret < 0 || caret == anchor)
            return;
        box.Select(Math.Min(caret, anchor), Math.Abs(caret - anchor));
        _draggedHandle = caret < anchor ? 1 : 2;
        _needsRender = true;
    }

    private int _compositionStart, _compositionLength;
    private CompositionUnderline? _underline;

    /// <summary>
    /// The text the input method is composing, as offsets in <see cref="TextDocument"/> (iOS marked text, the Android
    /// composing region); a length of 0 when it composes nothing. It is underlined, as the platform's own text views do.
    /// </summary>
    public void SetComposition(int start, int length)
    {
        _compositionStart = Math.Max(0, start);
        _compositionLength = Math.Max(0, length);
    }

    private void UpdateCompositionUnderline()
    {
        EditableText? box = _compositionLength > 0 ? EditableText.Of(_textTarget) : null;
        if (box is not { Element.IsVisible: true } || _compositionStart + _compositionLength > box.Text.Length)
        {
            RemoveCompositionUnderline();
            return;
        }
        if (!ReferenceEquals(_underline?.AdornedElement, box.Element))
        {
            RemoveCompositionUnderline();
            if (System.Windows.Documents.AdornerLayer.GetAdornerLayer(box.Element) is not { } layer)
                return;
            _underline = new CompositionUnderline(box.Element);
            layer.Add(_underline);
        }
        if (_underline!.Refresh(box, _compositionStart, _compositionLength))
            _needsRender = true;
    }

    private void RemoveCompositionUnderline()
    {
        if (_underline == null)
            return;
        System.Windows.Documents.AdornerLayer.GetAdornerLayer(_underline.AdornedElement)?.Remove(_underline);
        _underline = null;
        _needsRender = true;
    }

    // A line under the composing text, one segment per line it covers, in the text's foreground.
    private sealed class CompositionUnderline : System.Windows.Documents.Adorner
    {
        private Rect[] _segments = [];
        private Brush? _brush;

        public CompositionUnderline(FrameworkElement box) : base(box) => IsHitTestVisible = false;

        // Re-reads where the composed characters are; true when the line moved (the adorner then redraws).
        public bool Refresh(EditableText box, int start, int length)
        {
            var segments = new List<Rect>();
            Rect from = box.EdgeRect(start);
            for (int i = start + 1; i <= start + length; i++)
            {
                Rect to = box.EdgeRect(i);
                // Characters on one line share its top; a wrap starts a new segment on the next line.
                if (!from.IsEmpty && !to.IsEmpty && Math.Abs(to.Top - from.Top) < 0.5 && to.X > from.X)
                {
                    if (segments.Count > 0 && Math.Abs(segments[^1].Top - from.Top) < 0.5 && Math.Abs(segments[^1].Right - from.X) < 0.5)
                        segments[^1] = new Rect(segments[^1].TopLeft, new Point(to.X, from.Bottom));
                    else
                        segments.Add(new Rect(from.TopLeft, new Point(to.X, from.Bottom)));
                }
                from = to;
            }
            Brush? brush = (box.Element as Control)?.Foreground;
            if (System.Linq.Enumerable.SequenceEqual(segments, _segments) && ReferenceEquals(brush, _brush))
                return false;
            _segments = [.. segments];
            _brush = brush;
            InvalidateVisual();
            return true;
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            var pen = new Pen(_brush ?? SystemColors.ControlTextBrush, 1);
            foreach (Rect segment in _segments)
                drawingContext.DrawLine(pen, new Point(segment.Left, segment.Bottom - 0.5), new Point(segment.Right, segment.Bottom - 0.5));
        }
    }

    // Two handles in the text box's adorner layer: a line at each end of the selection with a round knob below it, in the
    // selection colour. They take no input themselves: the host hit-tests the knobs before WPF sees the touch.
    private sealed class SelectionHandles : System.Windows.Documents.Adorner
    {
        private readonly double _radius;
        private Rect _start = Rect.Empty, _end = Rect.Empty;
        private Brush _brush = SystemColors.HighlightBrush;

        public SelectionHandles(FrameworkElement box, double radius) : base(box)
        {
            _radius = radius;
            IsHitTestVisible = false;
        }

        public Rect Edge(int handle) => handle == 1 ? _start : _end;

        public Point Knob(int handle)
        {
            Rect edge = Edge(handle);
            return new Point(edge.X, edge.Bottom + _radius);
        }

        // Re-reads the ends of the selection; true when they moved (the adorner then redraws).
        public bool Refresh(EditableText box)
        {
            Rect start = box.EdgeRect(box.SelectionStart);
            Rect end = box.EdgeRect(box.SelectionStart + box.SelectionLength);
            Brush brush = box.SelectionBrush ?? SystemColors.HighlightBrush;
            if (start == _start && end == _end && ReferenceEquals(brush, _brush))
                return false;
            _start = start;
            _end = end;
            _brush = brush;
            InvalidateVisual();
            return true;
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            Brush brush = _brush;
            var pen = new Pen(brush, 2);
            foreach (Rect edge in new[] { _start, _end })
            {
                if (edge.IsEmpty)
                    continue;
                drawingContext.DrawLine(pen, edge.TopLeft, edge.BottomLeft);
                drawingContext.DrawEllipse(brush, null, new Point(edge.X, edge.Bottom + _radius), _radius, _radius);
            }
        }
    }

    // The text the touch selection and the keyboard work on, with its selection as character offsets: a TextBox's text, or
    // the paragraph of a RichTextBox that holds the whole selection (a selection across paragraphs has none: the menu
    // still works on it, without handles or a keyboard document).
    private abstract class EditableText
    {
        public abstract FrameworkElement Element { get; }
        public abstract string Text { get; }
        public abstract int SelectionStart { get; }
        public abstract int SelectionLength { get; }
        public abstract Brush? SelectionBrush { get; }

        public abstract void Select(int start, int length);

        /// <summary>
        /// Replaces the selection with <paramref name="text"/> at once and puts the caret after it, or returns false to
        /// have the text typed instead.
        /// </summary>
        public virtual bool ReplaceSelection(string text) => false;

        // The character under a point in element coordinates, or -1.
        public abstract int IndexFromPoint(Point point);

        // The caret position nearest to a point in element coordinates, or -1.
        public abstract int CaretIndexAt(Point point);

        // The caret line before the character at index (after the last one at Text.Length), in element coordinates.
        public abstract Rect EdgeRect(int index);

        public static EditableText? Of(IInputElement? element) => element switch
        {
            TextBox box => new TextBoxText(box),
            RichTextBox rich => RichParagraphText.Of(rich),
            _ => null,
        };
    }

    private sealed class TextBoxText(TextBox box) : EditableText
    {
        public override FrameworkElement Element => box;
        public override string Text => box.Text;
        public override int SelectionStart => box.SelectionStart;
        public override int SelectionLength => box.SelectionLength;
        public override Brush? SelectionBrush => box.SelectionBrush;

        public override void Select(int start, int length) => box.Select(start, length);

        public override int IndexFromPoint(Point point) => box.GetCharacterIndexFromPoint(point, snapToText: true);

        // Before or after the character under the point.
        public override int CaretIndexAt(Point point)
        {
            int index = box.GetCharacterIndexFromPoint(point, snapToText: true);
            if (index < 0)
                return -1;
            Rect leading = box.GetRectFromCharacterIndex(index);
            Rect trailing = box.GetRectFromCharacterIndex(index, trailingEdge: true);
            if (!leading.IsEmpty && !trailing.IsEmpty && point.X > (leading.X + trailing.X) / 2)
                index++;
            return Math.Min(index, box.Text.Length);
        }

        public override Rect EdgeRect(int index) => box.GetRectFromCharacterIndex(index);
    }

    // A paragraph of a RichTextBox as plain text: an offset counts the characters of its runs from the paragraph start.
    private sealed class RichParagraphText : EditableText
    {
        private readonly RichTextBox _box;
        private readonly System.Windows.Documents.Paragraph _paragraph;

        private RichParagraphText(RichTextBox box, System.Windows.Documents.Paragraph paragraph)
        {
            _box = box;
            _paragraph = paragraph;
        }

        public static RichParagraphText? Of(RichTextBox box)
        {
            return ParagraphOf(box.Selection.Start) is { } paragraph && ReferenceEquals(ParagraphOf(box.Selection.End), paragraph)
                ? new RichParagraphText(box, paragraph)
                : null;
        }

        // The paragraph a selection end is in; a caret placed at a line's end can sit just outside the paragraph's
        // content (TextPointer.Paragraph is then null), so its nearest insertion position decides.
        private static System.Windows.Documents.Paragraph? ParagraphOf(System.Windows.Documents.TextPointer position) =>
            position.Paragraph ?? position.GetInsertionPosition(System.Windows.Documents.LogicalDirection.Backward)?.Paragraph;

        public override FrameworkElement Element => _box;
        public override string Text => new System.Windows.Documents.TextRange(_paragraph.ContentStart, _paragraph.ContentEnd).Text;
        public override int SelectionStart => OffsetOf(_box.Selection.Start);
        public override int SelectionLength => OffsetOf(_box.Selection.End) - OffsetOf(_box.Selection.Start);
        public override Brush? SelectionBrush => _box.SelectionBrush;

        public override void Select(int start, int length) =>
            _box.Selection.Select(PositionAt(start), PositionAt(start + length));

        // A rich text box applies typed text later, at background priority (TextEditorTyping.ScheduleInput), so the
        // keyboard's next edit, which counts on the text it just set, would find the old text. Line breaks are still
        // typed, as Enter splits the paragraph.
        public override bool ReplaceSelection(string text)
        {
            if (_box.IsReadOnly || !_box.IsEnabled || text.IndexOfAny(['\r', '\n']) >= 0)
                return false;
            _box.Selection.Text = text;
            _box.Selection.Select(_box.Selection.End, _box.Selection.End);
            return true;
        }

        public override int IndexFromPoint(Point point) => CaretIndexAt(point);

        // RichTextBox snaps a point to the nearest insertion position already.
        public override int CaretIndexAt(Point point) =>
            _box.GetPositionFromPoint(point, snapToText: true) is { } position && ReferenceEquals(position.Paragraph, _paragraph)
                ? OffsetOf(position)
                : -1;

        public override Rect EdgeRect(int index) => PositionAt(index).GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward);

        private int OffsetOf(System.Windows.Documents.TextPointer position) =>
            new System.Windows.Documents.TextRange(_paragraph.ContentStart, position).Text.Length;

        // The position offset characters into the paragraph, counted as OffsetOf counts them (TextRange text, where a
        // LineBreak is "\r\n"); an offset inside an element's text (between \r and \n) maps to the insertion position after it.
        private System.Windows.Documents.TextPointer PositionAt(int offset)
        {
            System.Windows.Documents.TextPointer position = _paragraph.ContentStart;
            int consumed = 0;
            while (offset > consumed && position.CompareTo(_paragraph.ContentEnd) < 0)
            {
                if (position.GetPointerContext(System.Windows.Documents.LogicalDirection.Forward) ==
                    System.Windows.Documents.TextPointerContext.Text)
                {
                    int run = position.GetTextRunLength(System.Windows.Documents.LogicalDirection.Forward);
                    if (offset - consumed <= run)
                        return position.GetPositionAtOffset(offset - consumed) ?? _paragraph.ContentEnd;
                    consumed += run;
                    position = position.GetPositionAtOffset(run)!;
                }
                else
                {
                    position = position.GetNextContextPosition(System.Windows.Documents.LogicalDirection.Forward) ?? _paragraph.ContentEnd;
                    consumed = Math.Max(consumed, OffsetOf(position));
                }
            }
            // A step over an element can stop inside it (between a LineBreak's start and end): move to where a caret can be.
            return position.GetInsertionPosition(System.Windows.Documents.LogicalDirection.Forward);
        }
    }

    /// <summary>
    /// Opens the Hyperlinks of pages (a Frame, a NavigationWindow) that leave the application with <paramref name="open"/>, which
    /// returns false for an address that the platform cannot open.
    /// </summary>
    public static void UsePlatformLauncher(Func<Uri, bool> open)
    {
        if (PortableWpfServiceRegistry.TryGetLauncherService(PortableWpfServiceKey.PresentationFramework, out var launcher))
            launcher.Register(request => open(request.Uri));
    }

    /// <summary>
    /// Puts the platform clipboard behind WPF's <see cref="Clipboard"/> (text only): <paramref name="getText"/> reads it,
    /// <paramref name="setText"/> writes it (null clears it). The head calls <see cref="PlatformClipboardChanged"/> when another
    /// app changed it.
    /// </summary>
    public static void UsePlatformClipboard(Func<string?> getText, Action<string?> setText)
    {
        if (PortableWpfServiceRegistry.TryGetClipboardService(PortableWpfServiceKey.PresentationCore, out var clipboard))
            clipboard.Register(getText, setText);
    }

    private static Action<string>? s_setCursor;
    private static string? s_cursor;

    /// <summary>
    /// Shows the mouse cursor WPF asks for (<see cref="FrameworkElement.Cursor"/>, <see cref="Mouse.OverrideCursor"/>) where
    /// the platform has one, a browser page for example: <paramref name="setCursor"/> gets the name of a
    /// <see cref="Cursors"/> member ("Arrow", "IBeam", "Hand", "SizeWE", ...), each time it changes. A phone has none.
    /// </summary>
    public static void UsePlatformCursor(Action<string> setCursor) => s_setCursor = setCursor;

    internal static void RequestCursor(IPortablePresentationSourceHost source)
    {
        string cursor = source.RequestedCursorName ?? source.RequestedCursor?.ToString() ?? "Arrow";
        if (s_setCursor == null || cursor == s_cursor)
            return;
        s_cursor = cursor;
        s_setCursor(cursor);
    }

    /// <summary>The platform clipboard changed outside the app: WPF reads it again on its next paste.</summary>
    public static void PlatformClipboardChanged()
    {
        if (PortableWpfServiceRegistry.TryGetClipboardService(PortableWpfServiceKey.PresentationCore, out var clipboard))
            clipboard.PlatformClipboardChanged();
    }
}

// ---- Popups ------------------------------------------------------------------------------------------------------------
// A phone has no windows to put a Popup in (a ComboBox drop-down, a ContextMenu, a ToolTip, a Popup of the app's own), so
// every popup is drawn on its owner's surface, above the window, as the desktop host draws owner-surface popups: each is a
// portable PresentationSource of its own that WPF lays out, positions and sizes through the portable popup service, and
// the host replays its root on the frame's popup layer and routes the pointer to the topmost one under it.
//
// Units: a popup's source is in device-independent units and carries the device scale, as the source of its window does. The
// host applies the scale when it draws the popup and takes it out of the pointer positions it gives it. The popup placement
// WPF computes (positions, the screen and its work area) is in pixels.
internal sealed class HostedPopup(LibreWpfSurfaceHost owner, object ownerSource, IPortablePresentationSourceHost source, bool transparent)
{
    public LibreWpfSurfaceHost Owner { get; } = owner;
    /// <summary>The source of the window (or the plain content) that the popup belongs to.</summary>
    public object OwnerSource { get; } = ownerSource;
    public IPortablePresentationSourceHost Source { get; } = source;
    public bool Transparent { get; } = transparent;
    // The window, when this is a placed window and not a popup.
    public Window? Window { get; init; }
    // Position in the owner's pixels; size in the popup source's own units (Scale pixels each).
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double Scale { get; set; }
    public bool Visible { get; set; }
    public bool HitTestable { get; set; } = true;
    public EventHandler? RenderRequested { get; set; }

    public bool Contains(double x, double y) =>
        x >= X && y >= Y && x < X + Width * Scale && y < Y + Height * Scale;

    public Point ToLocal(double x, double y) => new((x - X) / Scale, (y - Y) / Scale);
}

internal sealed unsafe partial class LibreWpfSurfaceHost
{
    // Shown order: the last one is on top.
    private readonly List<HostedPopup> _popups = [];
    private readonly List<WpfOverlayRoot> _popupOverlays = [];

    internal IReadOnlyList<HostedPopup> Popups => _popups;

    internal bool OwnsSource(object? source) =>
        ReferenceEquals(source, _contentSource) || _windowSources.Values.Any(window => ReferenceEquals(source, window)) ||
        PlacedWindowOf(source) != null;

    // A popup of a window that is covered or hidden waits until its window is on top again.
    internal bool IsShown(HostedPopup popup) => popup.Visible &&
        (ReferenceEquals(popup.OwnerSource, ActiveSource) || (PlacedWindowOf(popup.OwnerSource) is { } placed && IsShown(placed)));

    internal double PopupDeviceScale => PixelsPerUnit;

    internal void AddPopup(HostedPopup popup)
    {
        _popups.Add(popup);
        _needsRender = true;
    }

    internal void RemovePopup(HostedPopup popup)
    {
        _popups.Remove(popup);
        foreach (var (id, touched) in _touchPopups)
        {
            if (ReferenceEquals(touched, popup))
                _touchPopups.Remove(id);
        }
        _needsRender = true;
    }

    internal void BringPopupToFront(HostedPopup popup)
    {
        if (_popups.Remove(popup))
            _popups.Add(popup);
        _needsRender = true;
    }

    // The topmost visible popup that takes the pointer at (x, y), in the surface's pixels; a transparent popup takes it only
    // where its content is.
    private HostedPopup? PopupAt(double x, double y)
    {
        for (int i = _popups.Count - 1; i >= 0; i--)
        {
            HostedPopup popup = _popups[i];
            if (!IsShown(popup) || !popup.HitTestable || !popup.Contains(x, y))
                continue;
            if (popup.Transparent)
            {
                Point local = popup.ToLocal(x, y);
                if (!popup.Source.TryHitTestInput(local.X, local.Y, out bool isHit) || !isHit)
                    continue;
            }
            return popup;
        }
        return null;
    }

    // Lays out the visible popups and lists them for the frame's popup layer, bottom first.
    private List<WpfOverlayRoot> CollectPopupOverlays()
    {
        _popupOverlays.Clear();
        foreach (HostedPopup popup in _popups.ToArray())
        {
            if (!IsShown(popup) || popup.Source.RootVisual is not UIElement root)
                continue;
            root.UpdateLayout();
            if (popup.Window is { } window)
                FitToContent(window, popup);
            _popupOverlays.Add(new WpfOverlayRoot(root, popup.X, popup.Y, popup.Width, popup.Height, popup.Scale));
        }
        return _popupOverlays;
    }

    /// <summary>
    /// Where WPF may place a popup: the surface, and as its work area the part the system bars, the cutouts and the keyboard
    /// leave, in pixels.
    /// </summary>
    internal PortablePopupPlacementBounds PopupPlacementBounds()
    {
        double scale = PixelsPerUnit;
        double left = _safeArea.Left * scale, top = _safeArea.Top * scale;
        double right = _safeArea.Right * scale, bottom = Math.Max(_safeArea.Bottom, _inputPaneHeight) * scale;
        double width = Math.Max(1, _pixelWidth - left - right), height = Math.Max(1, _pixelHeight - top - bottom);
        left = Math.Min(left, _pixelWidth - width);
        top = Math.Min(top, _pixelHeight - height);
        return new PortablePopupPlacementBounds(PortablePopupPlacementBoundsKind.NativeScreen,
            new PortableRect(0, 0, _pixelWidth, _pixelHeight), new PortableRect(left, top, width, height));
    }

    // Whether press and hold at (x, y) on the surface's source opens a context menu: an element under it has one, and no text
    // editor (whose press and hold selects a word) and no element whose style turns press and hold off (a Thumb) comes first.
    private bool HasContextMenuAt(double x, double y)
    {
        HostedPopup? hosted = PopupAt(x, y);
        if ((hosted?.Source.RootVisual ?? ActiveSource.RootVisual) is not Visual root)
            return false;
        Point point = ToSource(hosted, x, y);
        for (DependencyObject? element = VisualTreeHelper.HitTest(root, point)?.VisualHit; element != null;
             element = VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element))
        {
            if (element is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox ||
                !System.Windows.Input.Stylus.GetIsPressAndHoldEnabled(element))
                return false;
            if (element is FrameworkElement { ContextMenu: not null })
                return true;
        }
        return false;
    }
}

// ---- Placed windows ----------------------------------------------------------------------------------------------------
// A window the application puts somewhere itself: one that says where it goes (Left and Top), or that must not take the
// activation (ShowActivated=false), such as an editor's completion list, a floated docking pane or the drop targets shown
// while one is dragged. It is neither a page nor a dialog, so it does not fill the surface or dim the window below: it is
// drawn over it like a popup, on a portable PresentationSource of its own, at its position and size, and takes the pointer
// where it is. While a page or a card covers its window it waits, as a popup does. A window larger than the surface (a desktop
// window on a phone) stays a page or a card.
//
// Units: as on Windows, Left, Top, the size and the content are in device-independent units, and a point WPF calls a screen
// point (Visual.PointToScreen) is in pixels, here the surface's. Its source carries the device scale, like every other.
internal sealed unsafe partial class LibreWpfSurfaceHost
{
    private const double DefaultWindowWidth = 640, DefaultWindowHeight = 480;

    // From the first time the window is shown until it is closed.
    private readonly Dictionary<Window, HostedPopup> _placed = new();
    // The placed window that is active; null while the window filling the surface is.
    private Window? _activePlaced;
    // The placed window that follows the pointer (Window.DragMove), and where in it the pointer holds it, in pixels.
    private Window? _moving;
    private double _movingX, _movingY, _pointerX, _pointerY;

    /// <summary>The window that has the keyboard: an active placed window, else the one that fills the surface.</summary>
    internal Window? FocusWindow =>
        _activePlaced != null && _placed.TryGetValue(_activePlaced, out HostedPopup? placed) && IsShown(placed) ? _activePlaced : ActiveWindow;

    internal HostedPopup? PlacedWindowOf(object? source) =>
        source == null ? null : _popups.Find(popup => popup.Window != null && ReferenceEquals(popup.Source, source));

    // WPF multiplies a popup's screen position by the device scale of its owner's source, but a screen point is in pixels already.
    internal int ToSurface(int position) => (int)Math.Round(position / PixelsPerUnit);

    private bool IsPlacedByApplication(Window window)
    {
        if (_windows.Count == 0 || _windowSources.ContainsKey(window) || window.WindowState != WindowState.Normal)
            return false;
        bool positioned = window.WindowStartupLocation == WindowStartupLocation.Manual && !double.IsNaN(window.Left) && !double.IsNaN(window.Top);
        if (window.ShowActivated && !positioned)
            return false;
        double scale = PixelsPerUnit;
        return !(Math.Max(window.Width, window.MinWidth) * scale > _pixelWidth) &&
            !(Math.Max(window.Height, window.MinHeight) * scale > _pixelHeight);
    }

    private void PlaceWindow(Window window)
    {
        if (!_placed.TryGetValue(window, out HostedPopup? placed))
        {
            // Hidden on another surface and shown again on this one.
            foreach (LibreWpfSurfaceHost host in LibreWpfWindowRouter.Hosts)
            {
                if (host != this)
                    host.ReleaseWindow(window);
            }
            IPortablePresentationSourceHost source = PortablePresentationSourceHost.Create();
            source.RenderRequested += (_, _) => _needsRender = true;
            source.CursorRequested += (_, _) => RequestCursor(source);
            placed = new HostedPopup(this, ActiveSource, source, window.AllowsTransparency) { Window = window };
            _placed.Add(window, placed);
            AddPopup(placed);
        }
        // Visible first: the layout reports the size of a window that sizes to its content (ResizePlacedWindow).
        placed.Visible = true;
        double scale = PixelsPerUnit;
        placed.Width = Math.Min(double.IsNaN(window.Width) ? DefaultWindowWidth : window.Width, _pixelWidth / scale);
        placed.Height = Math.Min(double.IsNaN(window.Height) ? DefaultWindowHeight : window.Height, _pixelHeight / scale);
        UpdatePlacement(window, placed);
        if (placed.Source.RootVisual == null)
            placed.Source.RootVisual = window;
        window.UpdateLayout();
        FitToContent(window, placed);
        BringPopupToFront(placed);
        if (window.ShowActivated)
            ActivateWindow(window);
    }

    private bool HidePlacedWindow(Window window)
    {
        if (!_placed.TryGetValue(window, out HostedPopup? placed))
            return false;
        placed.Visible = false;
        _needsRender = true;
        if (ReferenceEquals(_moving, window))
            _moving = null;
        if (ReferenceEquals(_activePlaced, window))
            _activePlaced = null;
        LibreWpfWindowRouter.UpdateActivation();
        return true;
    }

    private void ReleasePlacedWindow(Window window)
    {
        if (!_placed.Remove(window, out HostedPopup? placed))
            return;
        RemovePopup(placed);
        placed.Source.RootVisual = null;
        LibreWpfPopupService.DestroyPopupsOf(this, placed.Source);
        placed.Source.Dispose();
    }

    // Puts the window where it asks to be, with a part of its top edge always on the surface: there is no other way to reach it.
    // The system takes the touches in its own areas (a drag from the status bar opens the notifications), so that part stays
    // out of them unless the window opted out of the safe area. A transparent window is an overlay that has to cover what is
    // below it to the pixel (the drop targets of a docking manager): it stays where it is put.
    private void UpdatePlacement(Window window, HostedPopup placed)
    {
        double scale = placed.Scale = PixelsPerUnit;
        double width = placed.Width * scale, reachable = Math.Min(48 * scale, width);
        double left = double.IsNaN(window.Left) ? 0 : window.Left * scale, top = double.IsNaN(window.Top) ? 0 : window.Top * scale;
        Thickness safe = placed.Transparent || !PlatformInsets.GetAppliesSafeArea(window) ? default : new Thickness(
            Math.Max(_safeArea.Left, _systemGestures.Left), Math.Max(_safeArea.Top, _systemGestures.Top),
            Math.Max(_safeArea.Right, _systemGestures.Right), Math.Max(_safeArea.Bottom, _systemGestures.Bottom));
        double minLeft = safe.Left * scale + reachable - width, minTop = safe.Top * scale;
        placed.X = (int)Math.Round(Math.Clamp(left, minLeft, Math.Max(minLeft, _pixelWidth - safe.Right * scale - reachable)));
        placed.Y = (int)Math.Round(Math.Clamp(top, minTop,
            Math.Max(minTop, _pixelHeight - safe.Bottom * scale - Math.Min(24, placed.Height) * scale)));
        placed.Source.SetDeviceScale(scale, scale);
        if (placed.Source is IPortableDesktopGeometryHost geometry)
            geometry.SetDesktopTransform(new PortableDesktopTransform(placed.X, placed.Y, scale, scale));
        else
            placed.Source.SetClientOrigin(placed.X / scale, placed.Y / scale);
        // A window that sizes to its content has the whole surface to do so; what it takes is known after its layout.
        placed.Source.SetClientSize(
            SizesToContent(window, SizeToContent.Width) ? _pixelWidth / scale : placed.Width,
            SizesToContent(window, SizeToContent.Height) ? _pixelHeight / scale : placed.Height);
        _needsRender = true;
    }

    private static bool SizesToContent(Window window, SizeToContent dimension) =>
        window.SizeToContent == dimension || window.SizeToContent == SizeToContent.WidthAndHeight;

    // After a layout: the pointer reaches what is beside the window's content, so its size is not only for the drawing.
    private static void FitToContent(Window window, HostedPopup placed)
    {
        if (SizesToContent(window, SizeToContent.Width) && window.ActualWidth > 0)
            placed.Width = window.ActualWidth;
        if (SizesToContent(window, SizeToContent.Height) && window.ActualHeight > 0)
            placed.Height = window.ActualHeight;
    }

    internal void ResizePlacedWindow(Window window, double width, double height)
    {
        if (!_placed.TryGetValue(window, out HostedPopup? placed) || !double.IsFinite(width) || !double.IsFinite(height))
            return;
        placed.Width = Math.Max(1, width);
        placed.Height = Math.Max(1, height);
        UpdatePlacement(window, placed);
    }

    internal void OnPlacedWindowMoved(Window window)
    {
        if (_placed.TryGetValue(window, out HostedPopup? placed))
            UpdatePlacement(window, placed);
    }

    internal void ActivateWindow(Window window)
    {
        if (_placed.TryGetValue(window, out HostedPopup? placed))
        {
            _activePlaced = window;
            BringPopupToFront(placed);
        }
        else if (ReferenceEquals(window, ActiveWindow))
            _activePlaced = null;
        else
            return;
        LibreWpfWindowRouter.UpdateActivation();
    }

    // A press activates the window it lands in. One on a popup leaves the activation as it is.
    private void ActivateUnderPointer(HostedPopup? target)
    {
        Window? window = target == null ? ActiveWindow : target.Window;
        if (window != null && !ReferenceEquals(window, FocusWindow))
            ActivateWindow(window);
    }

    internal bool BeginMove(Window window)
    {
        if (!_placed.TryGetValue(window, out HostedPopup? placed))
            return false;
        _moving = window;
        _movingX = _pointerX - placed.X;
        _movingY = _pointerY - placed.Y;
        return true;
    }

    // Moves the window being dragged with the pointer. The release ends the move and still reaches WPF, which saw the press.
    private bool MovePlacedWindow(int kind, double x, double y)
    {
        if (kind == KindMouseLeave)
            return false;
        (_pointerX, _pointerY) = (x, y);
        if (_moving is not { } window)
            return false;
        if (kind == KindMouseUp)
            _moving = null;
        if (kind != KindMouseMove)
            return false;
        window.Left = (x - _movingX) / PixelsPerUnit;
        window.Top = (y - _movingY) / PixelsPerUnit;
        return true;
    }
}

/// <summary>
/// LibreWPF's portable popup service for the surface hosts (see "Popups" above). Registered with the first host; a popup
/// belongs to the host whose source owns it.
/// </summary>
internal sealed class LibreWpfPopupService : IPortablePopupServiceRegistrar
{
    private static readonly LibreWpfPopupService s_instance = new();
    private static readonly List<LibreWpfSurfaceHost> s_hosts = [];
    private static IDisposable? s_registration;
    private readonly Dictionary<object, HostedPopup> _popups = new(ReferenceEqualityComparer.Instance);

    internal static void Attach(LibreWpfSurfaceHost host)
    {
        s_hosts.Add(host);
        s_registration ??= PortableWpfServiceRegistry.RegisterPopupService(s_instance);
    }

    internal static void Detach(LibreWpfSurfaceHost host)
    {
        foreach (HostedPopup popup in host.Popups.ToArray())
            s_instance.TryDestroyPopup(popup.Source);
        s_hosts.Remove(host);
    }

    internal static void DestroyPopupsOf(LibreWpfSurfaceHost host, object ownerSource)
    {
        foreach (HostedPopup popup in host.Popups.Where(popup => ReferenceEquals(popup.OwnerSource, ownerSource)).ToArray())
            s_instance.TryDestroyPopup(popup.Source);
    }

    public PortableWpfServiceKey ServiceKey => PortableWpfServiceKey.PresentationFramework;

    public bool TryCreatePopup(PortablePopupCreateRequest request, out object? presentationSource)
    {
        presentationSource = null;
        LibreWpfSurfaceHost? owner = s_hosts.Find(host => host.OwnsSource(request.OwnerPresentationSource));
        if (owner == null)
            return false;
        IPortablePresentationSourceHost source = PortablePresentationSourceHost.Create();
        var popup = new HostedPopup(owner, request.OwnerPresentationSource, source, request.IsTransparent)
        {
            X = owner.ToSurface(request.PopupScreenDeviceX),
            Y = owner.ToSurface(request.PopupScreenDeviceY),
        };
        popup.RenderRequested = (_, _) => owner.InvalidateRender();
        source.RenderRequested += popup.RenderRequested;
        source.CursorRequested += (_, _) => LibreWpfSurfaceHost.RequestCursor(source);
        _popups.Add(source, popup);
        owner.AddPopup(popup);
        UpdateGeometry(popup);
        presentationSource = source;
        return true;
    }

    public bool TrySetPopupPosition(object presentationSource, int x, int y)
    {
        if (!_popups.TryGetValue(presentationSource, out HostedPopup? popup))
            return false;
        popup.X = popup.Owner.ToSurface(x);
        popup.Y = popup.Owner.ToSurface(y);
        UpdateGeometry(popup);
        popup.Owner.InvalidateRender();
        return true;
    }

    public bool TrySetPopupSize(object presentationSource, int width, int height)
    {
        if (!_popups.TryGetValue(presentationSource, out HostedPopup? popup))
            return false;
        popup.Width = Math.Max(1, width);
        popup.Height = Math.Max(1, height);
        popup.Source.SetClientSize(popup.Width, popup.Height);
        popup.Owner.InvalidateRender();
        return true;
    }

    public bool TryShowPopup(object presentationSource)
    {
        if (!_popups.TryGetValue(presentationSource, out HostedPopup? popup))
            return false;
        UpdateGeometry(popup);
        popup.Visible = true;
        popup.Owner.BringPopupToFront(popup);
        return true;
    }

    public bool TryHidePopup(object presentationSource)
    {
        if (!_popups.TryGetValue(presentationSource, out HostedPopup? popup))
            return false;
        popup.Visible = false;
        popup.Owner.InvalidateRender();
        return true;
    }

    public bool TrySetPopupHitTestable(object presentationSource, bool hitTestable)
    {
        if (!_popups.TryGetValue(presentationSource, out HostedPopup? popup))
            return false;
        popup.HitTestable = hitTestable;
        return true;
    }

    public bool TryGetPopupPlacementBounds(object presentationSource, PortableRect targetBounds,
        out PortablePopupPlacementBounds bounds)
    {
        bounds = default;
        if (!_popups.TryGetValue(presentationSource, out HostedPopup? popup))
            return false;
        bounds = popup.Owner.PopupPlacementBounds();
        return true;
    }

    public bool TryDestroyPopup(object presentationSource)
    {
        if (!_popups.Remove(presentationSource, out HostedPopup? popup))
            return false;
        popup.Source.RenderRequested -= popup.RenderRequested;
        popup.Owner.RemovePopup(popup);
        popup.Source.Dispose();
        return true;
    }

    public void Clear()
    {
        foreach (object source in new List<object>(_popups.Keys))
            TryDestroyPopup(source);
    }

    // The popup's scale (see "Popups" above) and its place on the owner's surface, as the source's device scale and desktop
    // transform: WPF converts the popup's size and position with them, and PointToScreen inside the popup lands on the surface.
    private static void UpdateGeometry(HostedPopup popup)
    {
        double scale = popup.Owner.PopupDeviceScale;
        if (popup.Scale != scale)
        {
            popup.Scale = scale;
            popup.Source.SetDeviceScale(scale, scale);
        }
        if (popup.Source is IPortableDesktopGeometryHost geometry)
            geometry.SetDesktopTransform(new PortableDesktopTransform(popup.X, popup.Y, scale, scale));
        else
            popup.Source.SetClientOrigin(popup.X / scale, popup.Y / scale);
    }

    // The surface has another device scale: so have the popups that are open. (The host does the same for placed windows.)
    internal static void UpdateScale(LibreWpfSurfaceHost host)
    {
        foreach (HostedPopup popup in host.Popups)
        {
            if (popup.Window == null)
                UpdateGeometry(popup);
        }
    }

    // The Popup that owns this popup root.
    internal static System.Windows.Controls.Primitives.Popup? FindPopup(Visual root)
    {
        var pending = new Queue<(DependencyObject Element, int Depth)>();
        pending.Enqueue((root, 0));
        while (pending.Count > 0)
        {
            var (element, depth) = pending.Dequeue();
            if (element is FrameworkElement { Parent: System.Windows.Controls.Primitives.Popup popup })
                return popup;
            if (depth >= 4)
                continue;
            int count = VisualTreeHelper.GetChildrenCount(element);
            for (int i = 0; i < count; i++)
                pending.Enqueue((VisualTreeHelper.GetChild(element, i), depth + 1));
        }
        return null;
    }
}
