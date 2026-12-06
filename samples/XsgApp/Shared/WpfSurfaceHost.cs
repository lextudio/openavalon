using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.ProGPU;
using System.Windows.Threading;
using ProGPU.Backend;
using ProGPU.Wpf.Interop;
using Silk.NET.WebGPU;
using ProGpuCompositor = global::ProGPU.Scene.Compositor;

namespace XsgApp;

/// <summary>
/// Hosts a WPF element on one GPU surface without a WPF <see cref="Window"/> and without the Silk-bound
/// <c>ProGpuWpfWindowHost</c>: a portable PresentationSource owns layout and input, the public
/// <see cref="ProGpuWpfCompositionTarget"/> renders the visual tree, and the platform (UIKit here, nothing
/// on the macOS check) supplies the surface, the frame clock and the pointer events.
/// </summary>
/// <remarks>
/// The public replay overloads record in pixel coordinates, so the device scale is applied inside WPF
/// with a LayoutTransform just below the root and the source is sized in pixels. Input therefore arrives in pixels too.
/// </remarks>
public sealed unsafe class WpfSurfaceHost : IDisposable
{
    // WpfInputEventKind / WpfMouseButton values, as PortableWindowInputEvent carries them.
    private const int KindMouseMove = 3, KindMouseDown = 4, KindMouseUp = 5, KindMouseLeave = 7;
    private const int ButtonLeft = 1;

    private readonly IPortablePresentationSourceHost _source;
    private readonly IPortableWindowActivationServiceRegistrar _input;
    private readonly ProGpuWpfCompositionTarget _target;
    private readonly Border _root;
    private readonly Border _scaled;
    private readonly ScaleTransform _scale = new();
    private uint _pixelWidth = 1, _pixelHeight = 1;
    private double _deviceScale = 1;
    // Set when WPF asks for a frame (the source's RenderRequested, as the desktop window host uses it), when the surface
    // changes, and on input; Render clears it. The platform clock ticks every vsync, but the GPU work runs only when this is set.
    private bool _needsRender = true;

    public WpfSurfaceHost(WgpuContext context, TextureFormat renderFormat, UIElement content)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(content);
        // What ProGpuWpfWindowHost would do: portable media backend plus text, geometry, document and rasterizer services.
        ProGpuWpfNativeMediaServices.Initialize();
        if (!PortableWpfServiceRegistry.TryGetWindowActivationService(PortableWpfServiceKey.PresentationFramework, out var input))
            throw new InvalidOperationException("PresentationFramework has not registered its portable activation service.");
        _input = input;

        // The scale sits below the source root: WPF hit-tests in the root's own (untransformed) space,
        // so a transform on the root itself would make input points land at scaled-up positions.
        _scaled = new Border { Child = content, LayoutTransform = _scale };
        _root = new Border { Child = _scaled };
        // The safe-area padding sits in _root: paint it with the content's background so the system bars sit on the page.
        if (content is System.Windows.Controls.Control control)
            _root.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(control.Background)) { Source = control });
        _source = PortablePresentationSourceHost.Create();
        _source.RootVisual = _root;
        _source.RenderRequested += (_, _) => _needsRender = true;
        _target = new ProGpuWpfCompositionTarget(
            context, new ProGpuCompositor(context, renderFormat), ownsContext: false, ownsCompositor: true);
    }

    public UIElement Root => _root;

    public object PresentationSource => _source;

    public ProGpuWpfCompositionTarget Target => _target;

    /// <summary>Whether the next tick should render: something changed since the last <see cref="Render"/>.</summary>
    public bool NeedsRender => _needsRender;

    /// <summary>Forces the next tick to render (a new surface, a lost swap chain).</summary>
    public void InvalidateRender() => _needsRender = true;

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
        _scale.ScaleX = _scale.ScaleY = scale;
        _source.SetDeviceScale(1, 1);
        _source.SetClientSize(_pixelWidth, _pixelHeight);
        _needsRender = true;
    }

    /// <summary>Keeps the content out of system areas (status bar, home indicator); in points, like UIKit's safe-area insets.</summary>
    public void SetSafeArea(double left, double top, double right, double bottom)
    {
        var padding = new Thickness(left, top, right, bottom);
        if (_scaled.Padding == padding)
            return;
        _scaled.Padding = padding;
        _needsRender = true;
    }

    /// <summary>Runs the WPF work that is due (input, data binding, layout, render callbacks) without blocking.</summary>
    public static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    /// <summary>Replays the visual tree and renders it into <paramref name="targetView"/> (a surface or offscreen texture).</summary>
    public void Render(TextureView* targetView)
    {
        _needsRender = false;
        _root.UpdateLayout();
        _target.ReplayVisualSubtree(_root, _pixelWidth, _pixelHeight);
        _target.Render(_pixelWidth, _pixelHeight, _pixelWidth, _pixelHeight, 1f, targetView);
    }

    public bool PointerDown(double x, double y) => Send(KindMouseMove, x, y, 0) | Send(KindMouseDown, x, y, ButtonLeft);

    public bool PointerMove(double x, double y) => Send(KindMouseMove, x, y, 0);

    public bool PointerUp(double x, double y) => Send(KindMouseUp, x, y, ButtonLeft);

    public bool PointerLeave() => Send(KindMouseLeave, 0, 0, 0);

    private bool Send(int kind, double x, double y, int button)
    {
        _needsRender = true;
        return _input.TryProcessPresentationSourceInputEvent(_source, new PortableWindowInputEvent(kind, x: x, y: y, button: button));
    }

    public void Dispose()
    {
        _target.Dispose();
        _source.Dispose();
    }
}
