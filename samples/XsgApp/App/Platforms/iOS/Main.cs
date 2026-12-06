using CoreAnimation;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using ProGPU.Backend;
using ProGPU.Backend.Dawn;
using Silk.NET.WebGPU;
using UIKit;
using LibreWPF.Hosting;
using XsgApp.Ui;

// ProGPU's native renderer and text engine are linked statically into the app (progpu_native_dawn.xcframework).
// ProGPU.Backend.Native maps only "progpu_native_dawn" to the main program on iOS (NativeDawnAdapter); its text and
// geometry entry points import "progpu_native", which must resolve there too.
System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(
    typeof(ProGPU.Backend.Native.NativeDawnAdapter).Assembly,
    static (name, _, _) => name is "progpu_native" or "progpu_native_dawn"
        ? System.Runtime.InteropServices.NativeLibrary.GetMainProgramHandle()
        : 0);
UIApplication.Main(args, null, typeof(AppDelegate));

[Register("AppDelegate")]
sealed class AppDelegate : UIApplicationDelegate
{
    public override UISceneConfiguration GetConfiguration(UIApplication application, UISceneSession session, UISceneConnectionOptions options) =>
        new("Default", session.Role) { DelegateClass = new Class(typeof(SceneDelegate)) };
}

[Register("SceneDelegate")]
sealed class SceneDelegate : UIResponder, IUIWindowSceneDelegate
{
    [Export("window")]
    public UIWindow? Window { get; set; }

    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions options)
    {
        if (scene is not UIWindowScene windowScene) return;
        Window = new UIWindow(windowScene) { RootViewController = new WpfViewController() };
        Window.MakeKeyAndVisible();
    }
}

/// <summary>One CAMetalLayer, one Dawn device, one WPF PresentationSource; a CADisplayLink drives dispatcher, layout and frames.</summary>
sealed unsafe class WpfViewController : UIViewController
{
    private MetalView? _view;
    private DawnGpuContext? _dawn;
    private LibreWpfSurfaceHost? _host;
    private MainView? _content;
    private CADisplayLink? _displayLink;

    public override void LoadView() => View = _view = new MetalView(this);

    // The page runs under the status bar: dark text over a light page, light over a dark one (the host decides from the background).
    public override UIStatusBarStyle PreferredStatusBarStyle() =>
        _host?.PrefersDarkSystemBarIcons == false ? UIStatusBarStyle.LightContent : UIStatusBarStyle.DarkContent;

    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        if (_host != null) return;
        try
        {
            Start();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("[XsgIos] start failed: " + e);
            throw;
        }
    }

    private void Start()
    {
        var (pw, ph, scale) = _view!.DrawableMetrics();
        using var source = DawnNativeWindowSource.CreateMetalLayer(_view.MetalLayerHandle);
        _dawn = DawnGpuContext.CreateNativePresentation(source);
        _dawn.AttachNativePresentation(source, pw, ph);
        WgpuContext context = _dawn.Context;

        System.Windows.Media.ProGPU.ProGpuWpfNativeMediaServices.Initialize();
        var app = new System.Windows.Application();
        app.Startup += (_, _) => Console.WriteLine("[XsgIos] Application.Startup");
        MainView.EnsureTheme();
        _host = new LibreWpfSurfaceHost(context, context.SwapChainFormat);
        _content = new MainView();
        // As on the desktop: Run shows the main window. The platform owns the loop, so Run returns once the app has started
        // (LibreWpfSurfaceHost tells PresentationFramework so) and every frame below keeps the dispatcher going.
        app.Run(new System.Windows.Window { Title = "XSG", Content = _content });
        SetNeedsStatusBarAppearanceUpdate();
        _host.Resize(pw, ph, scale);
        var insets = _view.SafeAreaInsets;
        _host.SetSafeArea(insets.Left, insets.Top, insets.Right, insets.Bottom);
        Console.WriteLine($"[XsgIos] started: {pw}x{ph} @{scale} format={context.SwapChainFormat}");

        _displayLink = CADisplayLink.Create(RenderFrame);
        _displayLink.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
    }

    private void RenderFrame()
    {
        if (_host == null || _dawn == null) return;
        WgpuContext context = _dawn.Context;
        var (pw, ph, scale) = _view!.DrawableMetrics();
        _host.Resize(pw, ph, scale);
        LibreWpfSurfaceHost.PumpDispatcher();
        // Every vsync pumps the dispatcher (timers, bindings, input); the GPU frame runs only when WPF changed something.
        if (!_host.NeedsRender) return;
        if (!context.TryReconfigureIfNeeded(pw, ph)) return;

        var surfaceTexture = new SurfaceTexture();
        context.Api.SurfaceGetCurrentTexture(context.Surface, &surfaceTexture);
        if (surfaceTexture.Status != SurfaceGetCurrentTextureStatus.Success)
        {
            if (surfaceTexture.Texture != null) context.Api.TextureRelease(surfaceTexture.Texture);
            _host.InvalidateRender();
            if (surfaceTexture.Status is SurfaceGetCurrentTextureStatus.Outdated or SurfaceGetCurrentTextureStatus.Lost)
                context.TryConfigureSwapChain(pw, ph, refreshCapabilities: true);
            return;
        }
        var viewDescriptor = new TextureViewDescriptor
        {
            Format = context.SwapChainFormat,
            Dimension = TextureViewDimension.Dimension2D,
            MipLevelCount = 1,
            ArrayLayerCount = 1,
            Aspect = TextureAspect.All
        };
        TextureView* view = context.Api.TextureCreateView(surfaceTexture.Texture, &viewDescriptor);
        try
        {
            _host.Render(view);
            context.Api.SurfacePresent(context.Surface);
        }
        finally
        {
            if (view != null) context.Api.TextureViewRelease(view);
            context.Api.TextureRelease(surfaceTexture.Texture);
        }
    }

    // Touches arrive in points; the WPF source is sized in pixels.
    internal void OnTouch(UITouch touch, UITouchPhase phase)
    {
        if (_host == null) return;
        CGPoint p = touch.LocationInView(_view);
        double scale = _view!.ContentScaleFactor;
        double x = p.X * scale, y = p.Y * scale;
        switch (phase)
        {
            case UITouchPhase.Began: _host.PointerDown(x, y); break;
            case UITouchPhase.Moved: _host.PointerMove(x, y); break;
            case UITouchPhase.Ended: _host.PointerUp(x, y); _host.PointerLeave(); break;
            case UITouchPhase.Cancelled: _host.PointerLeave(); break;
        }
        if (phase == UITouchPhase.Ended) Console.WriteLine($"[XsgIos] tap ({x:0},{y:0}) clicks={_content?.Clicks}");
    }
}

sealed class MetalView : UIView
{
    private readonly WpfViewController _owner;
    private readonly CAMetalLayer _layer = new() { FramebufferOnly = true, Opaque = true, MaximumDrawableCount = 3 };

    public MetalView(WpfViewController owner)
    {
        _owner = owner;
        BackgroundColor = UIColor.White;
        Layer.AddSublayer(_layer);
    }

    public nint MetalLayerHandle => _layer.Handle;

    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        // A plain UIView renders at scale 1; draw at the screen's native scale instead.
        if (Window?.Screen is { } screen) ContentScaleFactor = screen.NativeScale;
        _layer.Frame = Bounds;
        _layer.ContentsScale = ContentScaleFactor;
        _layer.DrawableSize = new CGSize(Bounds.Width * ContentScaleFactor, Bounds.Height * ContentScaleFactor);
    }

    public (uint Width, uint Height, double Scale) DrawableMetrics()
    {
        double scale = ContentScaleFactor;
        return ((uint)Math.Max(1, Math.Ceiling(Bounds.Width * scale)), (uint)Math.Max(1, Math.Ceiling(Bounds.Height * scale)), scale);
    }

    public override void TouchesBegan(NSSet touches, UIEvent? evt) => Dispatch(touches, UITouchPhase.Began);
    public override void TouchesMoved(NSSet touches, UIEvent? evt) => Dispatch(touches, UITouchPhase.Moved);
    public override void TouchesEnded(NSSet touches, UIEvent? evt) => Dispatch(touches, UITouchPhase.Ended);
    public override void TouchesCancelled(NSSet touches, UIEvent? evt) => Dispatch(touches, UITouchPhase.Cancelled);

    private void Dispatch(NSSet touches, UITouchPhase phase)
    {
        foreach (UITouch touch in touches.ToArray<UITouch>()) _owner.OnTouch(touch, phase);
    }
}
