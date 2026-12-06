using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;
using ProGPU.Backend;
using ProGPU.Backend.Dawn;
using Silk.NET.WebGPU;
using TextureView = Silk.NET.WebGPU.TextureView;
using SurfaceTexture = Silk.NET.WebGPU.SurfaceTexture;
using LibreWPF.Hosting;
using XsgApp.Ui;

namespace XsgAndroid;

/// <summary>One SurfaceView, one Dawn device, one WPF PresentationSource; Choreographer drives dispatcher, layout and frames.</summary>
[Activity(Label = "XSG", Icon = "@mipmap/icon", MainLauncher = true, Theme = "@android:style/Theme.Material.Light.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.Density)]
public sealed unsafe class MainActivity : Activity, ISurfaceHolderCallback, Choreographer.IFrameCallback, View.IOnTouchListener
{
    private const string Tag = "XsgAndroid";
    private SurfaceView? _view;
    private nint _nativeWindow;
    private DawnGpuContext? _dawn;
    private LibreWpfSurfaceHost? _host;
    private MainView? _content;
    private uint _width, _height;
    private bool _frameScheduled;

    static MainActivity()
    {
        // ProGPU's text, geometry and document entry points import "progpu_native"; on Android the C++ engine ships as
        // libprogpu_native_dawn.so, so resolve both names to it.
        System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(
            typeof(ProGPU.Backend.Native.NativeDawnAdapter).Assembly,
            static (name, assembly, path) => name is "progpu_native"
                ? System.Runtime.InteropServices.NativeLibrary.Load("libprogpu_native_dawn.so")
                : 0);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _view = new SurfaceView(this);
        _view.Holder!.AddCallback(this);
        _view.SetOnTouchListener(this);
        SetContentView(_view);
    }

    public void SurfaceCreated(ISurfaceHolder holder) { }

    public void SurfaceChanged(ISurfaceHolder holder, Android.Graphics.Format format, int width, int height)
    {
        _width = (uint)Math.Max(1, width);
        _height = (uint)Math.Max(1, height);
        try
        {
            if (_dawn == null) Start(holder.Surface!);
        }
        catch (Exception e)
        {
            Android.Util.Log.Error(Tag, "start failed: " + e);
            throw;
        }
        ScheduleFrame();
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        // Spike: no surface re-attach; the activity is recreated instead.
        _frameScheduled = false;
    }

    private void Start(Android.Views.Surface surface)
    {
        _nativeWindow = ANativeWindowFromSurface(JNIEnv.Handle, surface.Handle);
        if (_nativeWindow == 0) throw new InvalidOperationException("ANativeWindow_fromSurface returned null.");
        using var source = DawnNativeWindowSource.CreateAndroid(_nativeWindow);
        _dawn = DawnGpuContext.CreateNativePresentation(source);
        _dawn.AttachNativePresentation(source, _width, _height);
        WgpuContext context = _dawn.Context;

        System.Windows.Media.ProGPU.ProGpuWpfNativeMediaServices.Initialize();
        RegisterSymbolFont();
        var app = new System.Windows.Application();
        app.Startup += (_, _) => Android.Util.Log.Info(Tag, "Application.Startup");
        MainView.EnsureTheme();
        double scale = Resources!.DisplayMetrics!.Density;
        _host = new LibreWpfSurfaceHost(context, context.SwapChainFormat);
        _content = new MainView();
        // As on the desktop: Run shows the main window. The platform owns the loop, so Run returns once the app has started
        // (LibreWpfSurfaceHost tells PresentationFramework so) and every frame below keeps the dispatcher going.
        app.Run(new System.Windows.Window { Title = "XSG", Content = _content });
        ApplySystemBarIcons();
        _host.Resize(_width, _height, scale);
        ApplyInsets();
        Android.Util.Log.Info(Tag, $"started: {_width}x{_height} @{scale} format={context.SwapChainFormat}");
    }

    // LibreWPF looks for its symbol font next to the app; on Android it ships as an asset, so copy it out and register it.
    private void RegisterSymbolFont()
    {
        string path = System.IO.Path.Combine(FilesDir!.AbsolutePath, "LibreWPF.FluentSymbols.ttf");
        if (!System.IO.File.Exists(path))
        {
            using var asset = Assets!.Open("LibreWPF.FluentSymbols.ttf");
            using var file = System.IO.File.Create(path);
            asset.CopyTo(file);
        }
        System.Windows.Media.ApplicationFonts.AddFile(path);
    }

    private void ApplyInsets()
    {
        if (_host == null || _view?.RootWindowInsets is not { } insets) return;
        var bars = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
        // Insets are in pixels; the padding sits under the device-scale transform, so give it in dp.
        double d = Resources!.DisplayMetrics!.Density;
        _host.SetSafeArea(bars.Left / d, bars.Top / d, bars.Right / d, bars.Bottom / d);
    }

    private void ScheduleFrame()
    {
        if (_frameScheduled) return;
        _frameScheduled = true;
        Choreographer.Instance!.PostFrameCallback(this);
    }

    public void DoFrame(long frameTimeNanos)
    {
        if (!_frameScheduled) return;
        _frameScheduled = false;
        try
        {
            RenderFrame();
        }
        catch (Exception e)
        {
            Android.Util.Log.Error(Tag, "frame failed: " + e);
        }
        ScheduleFrame();
    }

    private void RenderFrame()
    {
        if (_host == null || _dawn == null) return;
        WgpuContext context = _dawn.Context;
        _host.Resize(_width, _height, Resources!.DisplayMetrics!.Density);
        ApplyInsets();
        LibreWpfSurfaceHost.PumpDispatcher();
        // Every vsync pumps the dispatcher (timers, bindings, input); the GPU frame runs only when WPF changed something.
        if (!_host.NeedsRender) return;
        if (!context.TryReconfigureIfNeeded(_width, _height)) return;

        var surfaceTexture = new SurfaceTexture();
        context.Api.SurfaceGetCurrentTexture(context.Surface, &surfaceTexture);
        if (surfaceTexture.Status != SurfaceGetCurrentTextureStatus.Success)
        {
            if (surfaceTexture.Texture != null) context.Api.TextureRelease(surfaceTexture.Texture);
            _host.InvalidateRender();
            if (surfaceTexture.Status is SurfaceGetCurrentTextureStatus.Outdated or SurfaceGetCurrentTextureStatus.Lost)
                context.TryConfigureSwapChain(_width, _height, refreshCapabilities: true);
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

    // MotionEvent coordinates are already in surface pixels.
    public bool OnTouch(View? v, MotionEvent? e)
    {
        if (_host == null || e == null) return false;
        double x = e.GetX(), y = e.GetY();
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down: _host.PointerDown(x, y); break;
            case MotionEventActions.Move: _host.PointerMove(x, y); break;
            case MotionEventActions.Up:
                _host.PointerUp(x, y);
                _host.PointerLeave();
                Android.Util.Log.Info(Tag, $"tap ({x:0},{y:0}) clicks={_content?.Clicks}");
                break;
            case MotionEventActions.Cancel: _host.PointerLeave(); break;
        }
        return true;
    }

    [System.Runtime.InteropServices.DllImport("android", EntryPoint = "ANativeWindow_fromSurface")]
    private static extern nint ANativeWindowFromSurface(nint environment, nint surface);

    // The page runs under the system bars: dark icons over a light page, light ones over a dark page (the host decides from the background).
    private void ApplySystemBarIcons()
    {
        if (_host == null || !OperatingSystem.IsAndroidVersionAtLeast(30) || Window?.InsetsController is not { } bars) return;
        const int light = (int)(Android.Views.WindowInsetsControllerAppearance.LightStatusBars |
                                Android.Views.WindowInsetsControllerAppearance.LightNavigationBars);
        bars.SetSystemBarsAppearance(_host.PrefersDarkSystemBarIcons ? light : 0, light);
    }
}
