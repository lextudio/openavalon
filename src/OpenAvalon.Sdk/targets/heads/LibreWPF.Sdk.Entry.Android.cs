// The Android entry point LibreWPF.Sdk compiles into an Android head (LibreWPF.Sdk.SingleProject.targets; turn off with
// LibreWpfGenerateEntryPoint=false and write your own): one Activity with a SurfaceView, one Dawn device (Vulkan) and one
// LibreWpfSurfaceHost. Its [Activity] attribute (label, icon, Java name) is generated from the project's properties next to
// LibreWpfEntry.CreateApplication; Run raises Startup and shows the main window, and Choreographer then pumps the
// dispatcher and renders. Where Android shows several windows (split screen, freeform windows, a large screen), a WPF window
// marked PlatformWindows.OpensNewScene opens in an activity of its own (LibreWpfWindowActivity, a task of its own).
#nullable enable
using System;
using Android.App;
using Android.OS;
using Android.Runtime;
using Android.Views;
using ProGPU.Backend;
using ProGPU.Backend.Dawn;
using Silk.NET.WebGPU;
using TextureView = Silk.NET.WebGPU.TextureView;
using SurfaceTexture = Silk.NET.WebGPU.SurfaceTexture;

namespace LibreWPF.Hosting;

/// <summary>The application's activity: it starts WPF and runs the application (its attributes are generated).</summary>
internal sealed partial class LibreWpfActivity : LibreWpfSurfaceActivity
{
}

/// <summary>
/// An activity for one WPF window marked <see cref="PlatformWindows.OpensNewSceneProperty"/>, opened as a task of its own where
/// Android shows several windows. It has its own surface, Dawn device and WPF host; closing the window finishes the activity,
/// and finishing it (the user closed the window or its task) closes the window. Its attributes are generated with the
/// application activity's theme.
/// </summary>
internal sealed partial class LibreWpfWindowActivity : LibreWpfSurfaceActivity
{
    private protected override bool IsApplicationActivity => false;
}

/// <summary>One SurfaceView, one Dawn device, one WPF PresentationSource; Choreographer drives dispatcher, layout and frames.</summary>
internal abstract unsafe class LibreWpfSurfaceActivity : Activity, ISurfaceHolderCallback, Choreographer.IFrameCallback, View.IOnTouchListener
{
    private const string Tag = "LibreWPF";
    private const string WindowExtra = "org.librewpf.window";
    private LibreWpfSurfaceView? _view;
    private nint _nativeWindow;
    // One Dawn device and one WPF host for the application's activity: a recreated activity (a configuration change the
    // activity does not handle, such as a locale switch) attaches its new surface to them instead of starting WPF a second time.
    private static DawnGpuContext? s_dawn;
    private static LibreWpfSurfaceHost? s_host;
    // A window activity's own device and host, and the window it was opened for.
    private DawnGpuContext? _windowDawn;
    private LibreWpfSurfaceHost? _windowHost;
    private System.Windows.Window? _window;
    private bool _closed;
    // A second instance of the application activity, in a task of its own, serving as a window activity; and whether its
    // window came from PlatformWindows.NewWindowRequested (WPF has not shown it yet).
    private bool _extraInstance, _windowGiven;
    // The application activity that runs WPF, while it lives.
    private static LibreWpfSurfaceActivity? s_application;

    private protected virtual bool IsApplicationActivity => !_extraInstance;

    internal LibreWpfSurfaceHost? Host => IsApplicationActivity ? s_host : _windowHost;

    private DawnGpuContext? Dawn => IsApplicationActivity ? s_dawn : _windowDawn;
    private uint _width, _height;
    private bool _frameScheduled;
    private bool _stopped;
    private bool _resumed;
    // This activity has taken over the process's WPF host (Start, or Adopt after a recreation).
    private bool _attached;
    // A SurfaceView shows black until its first buffer: cover it with the window background until a frame is presented.
    private bool _covered;

    // ProGPU's text, geometry and document entry points import "progpu_native", while the C++ engine ships as
    // libprogpu_native_dawn.so. ProGPU.Backend.Native maps that name itself, from its module initializer; do not set a
    // resolver for that assembly here: only one is allowed, and a second one makes the module initializer throw.

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
#if LIBREWPF_MAUI_ESSENTIALS
        // MAUI Essentials (permissions, share, launcher, ...) needs the current activity (LibreWpfUseMauiEssentials).
        Microsoft.Maui.ApplicationModel.Platform.Init(this, savedInstanceState);
#endif
        // Documents arrive as content:// URIs; the intent grants this activity read access to them.
        AppLifecycle.PlatformOpenRead ??= static uri => uri.Scheme == "content"
            ? Android.App.Application.Context.ContentResolver!.OpenInputStream(Android.Net.Uri.Parse(uri.OriginalString)!)
                ?? throw new System.IO.FileNotFoundException("The content provider returned no stream.", uri.OriginalString)
            : null;
        // AppLifecycle deferrals: Android gives no background time to ask for; work posted to the dispatcher still runs
        // (no frames) while they are held. A stopped process can still be ended.
        AppLifecycle.PostToMainThread ??= static action => new Handler(Looper.MainLooper!).Post(action);
        if (IsApplicationActivity && s_application != null)
        {
            // A second instance of the application activity in a task of its own (a launcher's "New window" for an app that
            // declares multiple instances, or any intent with FLAG_ACTIVITY_MULTIPLE_TASK) while WPF runs in the first one: it
            // becomes a window activity for the window the app gives it (PlatformWindows.NewWindowRequested), or goes again.
            _extraInstance = true;
            _window = PlatformWindows.RequestNewWindow();
            if (_window == null)
            {
                FinishWindowActivity();
                return;
            }
            _windowGiven = true;
            s_windowActivities.Add(this);
        }
        else if (IsApplicationActivity)
        {
            s_application = this;
            // Cold start from a link or a document (an [IntentFilter] the app adds to its partial LibreWpfActivity): read in OnStartup.
            if (AppLifecycle.TryParseUri(Intent?.DataString, out Uri launchUri)) AppLifecycle.SetLaunchUri(launchUri);
            LibreWpfWindowRouter.OpenSurface ??= OpenWindowActivity;
        }
        else if ((_window = ClaimWindow(Intent)) == null)
        {
            // Nobody asked for it: a task restored from Recents after the process ended, or the window closed meanwhile.
            Finish();
            return;
        }
        else
        {
            s_windowActivities.Add(this);
        }
        _view = new LibreWpfSurfaceView(this);
        _view.Holder!.AddCallback(this);
        _view.SetOnTouchListener(this);
        SetContentView(_view);
        CoverSurface();
        // The host moves the WPF layout above the keyboard (PlatformInsets); the window should neither pan nor resize the surface.
        Window!.SetSoftInputMode(SoftInput.AdjustNothing);
        // The back gesture closes the WPF window first (Closing can cancel it); the activity ends when no window is left.
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, new BackCallback(this));
    }

    [Obsolete("Android 13 and later use the OnBackInvokedDispatcher callback registered in OnCreate.")]
    public override void OnBackPressed() => HandleBack();

    // Outside of the input event, which must not wait for a dialog (a Closing handler may ask whether to save).
    private void HandleBack() => _handler.Post(GoBack);

    private void GoBack()
    {
        if (Host is not { } host || !s_running) { Finish(); return; }
        // A page that handles PlatformNavigation.BackRequested keeps its window.
        if (host.RequestBack()) { LibreWpfSurfaceHost.PumpDispatcher(); return; }
        if (host.RequestClose() && host.ActiveWindow == null)
            Finish();
    }

    // A link opened the running app; the activity is single-top, so it is delivered here instead of a second activity.
    protected override void OnNewIntent(Android.Content.Intent? intent)
    {
        base.OnNewIntent(intent);
#if LIBREWPF_MAUI_ESSENTIALS
        Microsoft.Maui.ApplicationModel.Platform.OnNewIntent(intent);
#endif
        if (Host == null || !AppLifecycle.TryParseUri(intent?.DataString, out Uri uri)) return;
        if (s_running) AppLifecycle.RaiseUriActivated(uri);
        else AppLifecycle.SetLaunchUri(uri);
    }

    public override void OnTrimMemory(Android.Content.TrimMemory level)
    {
        base.OnTrimMemory(level);
        // Running low while in the foreground, or the process is on the kill list in the background.
        if (Host is { } host && level is Android.Content.TrimMemory.RunningLow or Android.Content.TrimMemory.RunningCritical
                or Android.Content.TrimMemory.Complete)
        {
            host.TrimCaches();
            // Every activity hears it; the application hears it once.
            if (IsApplicationActivity) AppLifecycle.RaiseMemoryPressure();
        }
    }

    public override void OnLowMemory()
    {
        base.OnLowMemory();
        if (Host is not { } host) return;
        host.TrimCaches();
        if (IsApplicationActivity) AppLifecycle.RaiseMemoryPressure();
    }

#if LIBREWPF_MAUI_ESSENTIALS
    // MAUI Essentials completes permission requests, WebAuthenticator and app actions from these callbacks.
    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Android.Content.PM.Permission[] grantResults)
    {
        Microsoft.Maui.ApplicationModel.Platform.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
    }
#endif

    // The document picker of a file dialog has closed.
    protected override void OnActivityResult(int requestCode, Result resultCode, Android.Content.Intent? data)
    {
        if (requestCode == LibreWpfFileDialogs.RequestCode) LibreWpfFileDialogs.OnResult(resultCode, data);
        else base.OnActivityResult(requestCode, resultCode, data);
    }

    protected override void OnDestroy()
    {
        _view?.StopAccessibility();
        // A window activity takes its window with it (it cannot hand it to a recreated activity).
        if (ReferenceEquals(s_front, this)) s_front = null;
        // A recreated application activity is created after this one is destroyed, and takes over again.
        if (ReferenceEquals(s_application, this)) s_application = null;
        if (!IsApplicationActivity)
        {
            s_windowActivities.Remove(this);
            CloseWindowActivity();
            base.OnDestroy();
            return;
        }
        // The activity is going away for good (back, Finish, swipe from recents): WPF sees its windows close and the app end.
        if (IsFinishing && s_host != null)
        {
            s_ending = true;
            try { s_host.CloseAll(); }
            catch (Exception e) { Android.Util.Log.Error(Tag, "close failed: " + e); }
            // The process ends below: take the window activities' tasks out of Recents with it.
            foreach (LibreWpfSurfaceActivity window in s_windowActivities.ToArray()) window.FinishAndRemoveTask();
            // A file the app saved as it closed.
            LibreWpfFileDialogs.Flush();
            base.OnDestroy();
            // The WPF application has ended and cannot run again in this process: end the process, so the next launch
            // starts WPF afresh (Android would otherwise keep the process cached and start only a new activity).
            Process.KillProcess(Process.MyPid());
            return;
        }
        base.OnDestroy();
    }

    private sealed class BackCallback(LibreWpfSurfaceActivity owner) : Java.Lang.Object, Android.Window.IOnBackInvokedCallback
    {
        public void OnBackInvoked() => owner.HandleBack();
    }

    public void SurfaceCreated(ISurfaceHolder holder) { }

    public void SurfaceChanged(ISurfaceHolder holder, Android.Graphics.Format format, int width, int height)
    {
        _width = (uint)Math.Max(1, width);
        _height = (uint)Math.Max(1, height);
        try
        {
            if (Dawn == null)
            {
                if (IsApplicationActivity) Start(holder.Surface!);
                else StartWindow(holder.Surface!);
            }
            else if (_nativeWindow == 0) AttachSurface(holder.Surface!);
            if (IsApplicationActivity && !s_running)
            {
                // Not from here, inside Android's layout of the window: it would not show a dialog that OnStartup opens.
                if (!s_runPosted) _handler.Post(Run);
                s_runPosted = true;
                return;
            }
            if (!_attached) Adopt();
        }
        catch (Exception e)
        {
            Android.Util.Log.Error(Tag, "start failed: " + e);
            throw;
        }
        ScheduleFrame();
    }

    private readonly Handler _handler = new(Looper.MainLooper!);
    private static bool s_runPosted, s_running;

    // The platform owns the loop: Run raises Startup, shows the main window and returns; Choreographer keeps it going.
    private static void Run()
    {
        s_running = true;
        try
        {
            LibreWpfEntry.CreateApplication().Run();
        }
        catch (Exception e)
        {
            Android.Util.Log.Error(Tag, "start failed: " + e);
            throw;
        }
        s_application?.FinishStart();
        s_application?.ScheduleFrame();
    }

    // After Run, or when OnStartup opens a dialog.
    private void FinishStart()
    {
        if (_attached || s_host == null) return;
        _attached = true;
        // The activity was resumed before its surface existed.
        s_host.SetActive(_resumed);
        ApplySystemBarIcons();
    }

    // The window's surface goes away when the activity leaves the screen (home, another app, the lock screen) while the
    // activity lives on: release the swapchain and the native window, keep the Dawn device and every WPF object.
    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        CancelFrame();
        CoverSurface();
        if (Dawn is not { } dawn || _nativeWindow == 0) return;
        dawn.Context.DetachExternalNativePresentationSurface();
        ANativeWindowRelease(_nativeWindow);
        _nativeWindow = 0;
    }

    // The first surface of an activity that found WPF already running (it was recreated): follow this activity's
    // configuration and resumed state.
    private void Adopt()
    {
        _attached = true;
        if (Host is not { } host) return;
        UpdateTheme(Resources!.Configuration!);
        ApplyInsets();
        host.SetActive(_resumed);
        ApplySystemBarIcons();
    }

    // A new surface for the same activity: attach it to the existing Dawn device and redraw the whole frame.
    private void AttachSurface(Android.Views.Surface surface)
    {
        _nativeWindow = ANativeWindowFromSurface(JNIEnv.Handle, surface.Handle);
        if (_nativeWindow == 0) throw new InvalidOperationException("ANativeWindow_fromSurface returned null.");
        try
        {
            using var source = DawnNativeWindowSource.CreateAndroid(_nativeWindow);
            Dawn!.AttachNativePresentation(source, _width, _height);
        }
        catch
        {
            // Leave no half-attached window behind: the next SurfaceChanged tries again.
            ANativeWindowRelease(_nativeWindow);
            _nativeWindow = 0;
            throw;
        }
        Host?.InvalidateRender();
    }

    // Not visible: no dispatcher pump and no GPU work until the activity is started again. Leaving the screen is the app's
    // last reliable moment to save state (AppLifecycle.EnteredBackground). With window activities the app is in the background
    // once none of its activities is visible.
    private static int s_started;

    protected override void OnStop()
    {
        _stopped = true;
        CancelFrame();
        if (s_started > 0 && --s_started == 0 && s_running) AppLifecycle.RaiseEnteredBackground();
        base.OnStop();
    }

    protected override void OnStart()
    {
        base.OnStart();
        _stopped = false;
        if (s_started++ == 0) AppLifecycle.RaiseLeavingBackground();
        ScheduleFrame();
    }

    // Resumed: the window on top is the active WPF window. Paused (multi-window focus elsewhere, a dialog over the activity,
    // on the way to the background) deactivates it.
    protected override void OnResume()
    {
        base.OnResume();
        _resumed = true;
        s_front = this;
        Host?.SetActive(true);
        // Another app may have copied while this one was away (Android tells only the app in front).
        if (s_host != null) CheckClipboard();
        // Contrast is no configuration change: the user may have switched it in Settings while away.
        UpdateHighContrast();
#if LIBREWPF_MAUI_ESSENTIALS
        Microsoft.Maui.ApplicationModel.Platform.OnResume(this);
#endif
    }

    protected override void OnPause()
    {
        _resumed = false;
        Host?.SetActive(false);
        base.OnPause();
    }

    // Side by side, Android 10 and later keep every visible activity resumed; the one the user works in is the top resumed
    // one, and its window is the active WPF window (as is the one touched last, in OnTouch).
    public override void OnTopResumedActivityChanged(bool isTopResumedActivity)
    {
        base.OnTopResumedActivityChanged(isTopResumedActivity);
        if (isTopResumedActivity) s_front = this;
        if (isTopResumedActivity && Host is { } host)
        {
            LibreWpfWindowRouter.SetKeyHost(host);
            LibreWpfSurfaceHost.PumpDispatcher();
        }
    }

    private void Start(Android.Views.Surface surface)
    {
        _nativeWindow = ANativeWindowFromSurface(JNIEnv.Handle, surface.Handle);
        if (_nativeWindow == 0) throw new InvalidOperationException("ANativeWindow_fromSurface returned null.");
        using var source = DawnNativeWindowSource.CreateAndroid(_nativeWindow);
        s_dawn = DawnGpuContext.CreateNativePresentation(source);
        s_dawn.AttachNativePresentation(source, _width, _height);
        WgpuContext context = s_dawn.Context;

        System.Windows.Media.ProGPU.ProGpuWpfNativeMediaServices.Initialize();
        LibreWpfAndroidMediaService.EnsureRegistered();
        LibreWpfAndroidWebViewService.EnsureRegistered();
        OpenAvalonAndroidWebViewBackendFactory.EnsureRegistered();
        RegisterFonts();
        LibreWpfSurfaceHost.NestedLoop ??= RunNestedLoop;
        // The surface view of the activity that shows the host, also after Android has recreated it.
        s_host = new LibreWpfSurfaceHost(context, context.SwapChainFormat) { NativeView = static () => s_application?._view?.Handle ?? 0 };
        LibreWpfFileDialogs.EnsureRegistered();
        LibreWpfPrintService.EnsureRegistered();
        UseClipboard();
        LibreWpfSurfaceHost.UsePlatformLauncher(static uri =>
            uri.IsAbsoluteUri && LibreWpfAndroidWebViewService.OpenExternally(Android.Net.Uri.Parse(uri.AbsoluteUri)!));
        // Before Run, so an app that starts with ThemeMode.System gets the right colours on its first frame.
        UpdateTheme(Resources!.Configuration!);
        s_host.Resize(_width, _height, Resources!.DisplayMetrics!.Density);
        ApplyInsets();
    }

    // A window activity's first surface: its own Dawn device and host (WPF already runs), showing the window it was opened for.
    private void StartWindow(Android.Views.Surface surface)
    {
        if (_window == null || _closed) return;
        _nativeWindow = ANativeWindowFromSurface(JNIEnv.Handle, surface.Handle);
        if (_nativeWindow == 0) throw new InvalidOperationException("ANativeWindow_fromSurface returned null.");
        using var source = DawnNativeWindowSource.CreateAndroid(_nativeWindow);
        _windowDawn = DawnGpuContext.CreateNativePresentation(source);
        _windowDawn.AttachNativePresentation(source, _width, _height);
        WgpuContext context = _windowDawn.Context;
        var host = new LibreWpfSurfaceHost(context, context.SwapChainFormat) { NativeView = () => _view?.Handle ?? 0 };
        _windowHost = host;
        // Its window closed (by the app, or as its owner went): the activity and its task go too.
        host.Emptied += (_, _) =>
        {
            if (!_closed) FinishWindowActivity();
        };
        UpdateTheme(Resources!.Configuration!);
        host.Resize(_width, _height, Resources!.DisplayMetrics!.Density);
        ApplyInsets();
        Title = _window.Title;
        // A window the app gave this activity has not been shown by WPF yet.
        if (_windowGiven) LibreWpfWindowRouter.ShowOn(host, _window);
        else host.ShowWindow(_window);
        host.SetActive(_resumed);
        if (_resumed) LibreWpfWindowRouter.SetKeyHost(host);
        ApplySystemBarIcons();
        _attached = true;
    }

    // A window activity finishes; a second application-activity instance takes its task out of Recents too (the generated
    // LibreWpfWindowActivity does that by itself, AutoRemoveFromRecents).
    private void FinishWindowActivity()
    {
        if (_extraInstance && IsTaskRoot) FinishAndRemoveTask();
        else Finish();
    }

    private void CloseWindowActivity()
    {
        if (_closed) return;
        _closed = true;
        CancelFrame();
        try
        {
            _windowHost?.CloseWindows();
            LibreWpfSurfaceHost.PumpDispatcher();
            _windowHost?.Dispose();
        }
        catch (Exception e) { Android.Util.Log.Error(Tag, "close failed: " + e); }
        _windowHost = null;
        if (_nativeWindow != 0)
        {
            _windowDawn?.Context.DetachExternalNativePresentationSurface();
            ANativeWindowRelease(_nativeWindow);
            _nativeWindow = 0;
        }
        _windowDawn?.Dispose();
        _windowDawn = null;
    }

    // Windows waiting for the activity started for them, by the id in the intent.
    private static readonly System.Collections.Generic.Dictionary<string, System.Windows.Window> s_requested = new();
    private static int s_nextWindow;
    // The window activities alive, and the activity the user works in (the top resumed one).
    private static readonly System.Collections.Generic.List<LibreWpfSurfaceActivity> s_windowActivities = new();
    private static LibreWpfSurfaceActivity? s_front;

    internal static LibreWpfSurfaceActivity? Front => s_front ?? s_application;

    // PlatformWindows.OpensNewScene: start a window activity as a task of its own, next to the one in front (or as another
    // freeform window when the one in front is freeform), where Android
    // shows several windows: in split screen or a freeform window, on a device with freeform windows, or on a large screen
    // (600 dp and wider, where Android 12L and later open it side by side). On a phone in full screen the window is shown over
    // the application's activity as before.
    private static bool OpenWindowActivity(System.Windows.Window window)
    {
        if (s_front is not { } front || front.IsFinishing) return false;
        bool multiWindow = front.IsInMultiWindowMode
            || front.PackageManager!.HasSystemFeature(Android.Content.PM.PackageManager.FeatureFreeformWindowManagement)
            || front.Resources!.Configuration!.SmallestScreenWidthDp >= 600;
        if (!multiWindow) return false;
        string id = (++s_nextWindow).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var intent = new Android.Content.Intent(front, typeof(LibreWpfWindowActivity));
        intent.PutExtra(WindowExtra, id);
        var flags = Android.Content.ActivityFlags.NewDocument | Android.Content.ActivityFlags.MultipleTask;
        // From a freeform window, Android (API 35) put a launch-adjacent task in split screen's side stage, off screen, and
        // hid the freeform window; without the flag the task opens as another freeform window. The windowing mode is not
        // public API, but Configuration.toString() has printed it ("mWindowingMode=freeform") since Android 9.
        if (!front.Resources!.Configuration!.ToString().Contains("mWindowingMode=freeform", StringComparison.Ordinal))
            flags |= Android.Content.ActivityFlags.LaunchAdjacent;
        intent.AddFlags(flags);
        s_requested[id] = window;
        int handOver = LibreWpfWindowRouter.BeginHandOver();
        try
        {
            front.StartActivity(intent);
        }
        catch (Exception e)
        {
            Android.Util.Log.Error(Tag, "window activity refused: " + e);
            s_requested.Remove(id);
            LibreWpfWindowRouter.EndHandOver(handOver);
            return false;
        }
        var main = new Handler(Looper.MainLooper!);
        // The user is moved to the new activity: keep WPF's activation meanwhile (no Application.Deactivated/Activated pair).
        main.PostDelayed(() =>
        {
            LibreWpfWindowRouter.EndHandOver(handOver);
            LibreWpfSurfaceHost.PumpDispatcher();
        }, 3000);
        // No activity came for the window (Android refused it without an error): show it in place after all.
        main.PostDelayed(() =>
        {
            if (!s_requested.Remove(id)) return;
            if (LibreWpfWindowRouter.TakePending(window)) LibreWpfWindowRouter.ShowInPlace(window);
            LibreWpfSurfaceHost.PumpDispatcher();
        }, 10000);
        return true;
    }

    private static System.Windows.Window? ClaimWindow(Android.Content.Intent? intent)
    {
        if (intent?.GetStringExtra(WindowExtra) is not { } id || !s_requested.Remove(id, out System.Windows.Window? window))
            return null;
        return LibreWpfWindowRouter.TakePending(window) ? window : null;
    }

    // The SDK packs the app's and LibreWPF's fonts as assets; WPF reads fonts from files, so copy them out and register them.
    private void RegisterFonts()
    {
        foreach (string name in LibreWpfEntry.Fonts)
        {
            string path = System.IO.Path.Combine(FilesDir!.AbsolutePath, name);
            if (!System.IO.File.Exists(path))
            {
                using var asset = Assets!.Open(name);
                using var file = System.IO.File.Create(path);
                asset.CopyTo(file);
            }
            System.Windows.Media.ApplicationFonts.AddFile(path);
        }
    }

    private void ApplyInsets()
    {
        if (Host is not { } host || _view?.RootWindowInsets is not { } insets || !OperatingSystem.IsAndroidVersionAtLeast(30)) return;
        var bars = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
        // The soft keyboard reports as the IME inset over the bottom of the window.
        var ime = insets.GetInsets(WindowInsets.Type.Ime());
        // Insets are in pixels; the padding sits under the device-scale transform, so give it in dp.
        double d = Resources!.DisplayMetrics!.Density;
        host.SetSafeArea(bars.Left / d, bars.Top / d, bars.Right / d, bars.Bottom / d);
        // Reaches a little further than the bars.
        var gestures = insets.GetInsets(WindowInsets.Type.MandatorySystemGestures());
        host.SetSystemGestures(gestures.Left / d, gestures.Top / d, gestures.Right / d, gestures.Bottom / d);
        host.SetInputPane(ime.Bottom / d);
    }

    // A dark-mode or text size switch arrives here instead of recreating the activity (ConfigChanges.UiMode and FontScale in
    // the generated [Activity]).
    public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        UpdateTheme(newConfig);
    }

    // Light or dark and the text size: WPF's system theme and PlatformTheme follow the configuration; the bar icons follow the new page background.
    private void UpdateTheme(Android.Content.Res.Configuration configuration)
    {
        if (Host is not { } host) return;
        var night = configuration.UiMode & Android.Content.Res.UiMode.NightMask;
        PlatformTheme.Set(night == Android.Content.Res.UiMode.NightYes, known: night != Android.Content.Res.UiMode.NightUndefined);
        PlatformTheme.SetFontScale(configuration.FontScale);
        UpdateHighContrast();
        LibreWpfSurfaceHost.PumpDispatcher();
        // Every brush may have changed: redraw the whole frame.
        host.InvalidateRender();
        ApplySystemBarIcons();
    }

    // High-contrast text (Settings > Accessibility; a secure setting with no public getter), or on Android 14 and later a
    // contrast level above the default (0 is the default, 1 the highest).
    private void UpdateHighContrast()
    {
        if (Host == null) return;
        bool high = Android.Provider.Settings.Secure.GetInt(ContentResolver, "high_text_contrast_enabled", 0) == 1;
        if (!high && OperatingSystem.IsAndroidVersionAtLeast(34)
            && GetSystemService(UiModeService) is Android.App.UiModeManager uiMode)
            high = uiMode.Contrast > 0;
        PlatformTheme.SetHighContrast(high);
    }

    // The page runs under the system bars: dark icons over a light page, light ones over a dark page (the host decides from the background).
    private void ApplySystemBarIcons()
    {
        if (Host is not { } host || !OperatingSystem.IsAndroidVersionAtLeast(30) || Window?.InsetsController is not { } bars) return;
        const int light = (int)(WindowInsetsControllerAppearance.LightStatusBars | WindowInsetsControllerAppearance.LightNavigationBars);
        bars.SetSystemBarsAppearance(host.PrefersDarkSystemBarIcons ? light : 0, light);
    }

    private void CoverSurface()
    {
        if (_view == null || _covered) return;
        var value = new Android.Util.TypedValue();
        // The theme's window background (LibreWpfTheme: light or dark with the system); only a plain colour can cover it.
        if (Theme!.ResolveAttribute(Android.Resource.Attribute.WindowBackground, value, true) &&
            value.Type >= Android.Util.DataType.FirstColorInt && value.Type <= Android.Util.DataType.LastColorInt)
        {
            _view.SetBackgroundColor(new Android.Graphics.Color(value.Data));
            _covered = true;
        }
    }

    // Window.ShowDialog and MessageBox.Show: the main thread handles its messages here until the dialog has ended.
    private static void RunNestedLoop(Func<bool> keepRunning)
    {
        // A Closing handler that asks the user something, while there is no window left to show it in.
        if (s_ending) throw new InvalidOperationException("The activity has ended: there is no screen for a dialog.");
        while (keepRunning())
        {
            nint type = JNIEnv.FindClass("org/librewpf/ModalLoop"); // android/java/org/librewpf/ModalLoop.java
            nint loop = JNIEnv.NewObject(type, JNIEnv.GetMethodID(type, "<init>", "()V"));
            bool isEnding = false;
            void EndLoop()
            {
                if (isEnding || keepRunning()) return;
                isEnding = true;
                JNIEnv.CallVoidMethod(loop, JNIEnv.GetMethodID(type, "exit", "()V"));
            }

            // A dialog opened by this one has a loop of its own, inside of this one: only the innermost may end.
            Action? outer = s_endLoop;
            if (outer != null) LibreWpfSurfaceHost.Pumped -= outer;
            LibreWpfSurfaceHost.Pumped += s_endLoop = EndLoop;
            try
            {
                // The caller may be inside a frame, which schedules the next one only when it is done.
                s_application?.FinishStart();
                s_application?.ScheduleFrame();
                foreach (LibreWpfSurfaceActivity window in s_windowActivities) window.ScheduleFrame();
                JNIEnv.CallVoidMethod(loop, JNIEnv.GetMethodID(type, "run", "()V"));
            }
            finally
            {
                LibreWpfSurfaceHost.Pumped -= EndLoop;
                s_endLoop = outer;
                if (outer != null) LibreWpfSurfaceHost.Pumped += outer;
                JNIEnv.DeleteLocalRef(loop);
                JNIEnv.DeleteGlobalRef(type);
            }
        }
    }

    private static Action? s_endLoop;
    private static bool s_ending;

    private void ScheduleFrame()
    {
        if (_frameScheduled || _stopped || _nativeWindow == 0 || !s_running) return;
        _frameScheduled = true;
        Choreographer.Instance!.PostFrameCallback(this);
    }

    private void CancelFrame()
    {
        if (!_frameScheduled) return;
        _frameScheduled = false;
        Choreographer.Instance!.RemoveFrameCallback(this);
    }

    public void DoFrame(long frameTimeNanos)
    {
        if (!_frameScheduled) return;
        _frameScheduled = false;
        HandleInput();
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
        if (Host is not { } host || Dawn is not { } dawn) return;
        WgpuContext context = dawn.Context;
        host.Resize(_width, _height, Resources!.DisplayMetrics!.Density);
        ApplyInsets();
        LibreWpfSurfaceHost.PumpDispatcher();
        // A text box or an editor gained or lost keyboard focus: show, reconfigure or hide the keyboard.
        if (host.UpdateTextInput()) _view?.SetTextInput(host.TextInput);
        else
        {
            if (host.TextTapped) _view?.EndUnseenComposition();
            _view?.SyncTextDocument();
        }
        // A long press, a handle drag or Select All opened, moved or closed the edit menu.
        if (host.UpdateTextSelection()) _view?.SetEditMenu(host.EditMenu);
        _view?.UpdateAccessibility(host);
        // Every vsync pumps the dispatcher (timers, bindings, input); the GPU frame runs only when WPF changed something.
        if (!host.NeedsRender) return;
        if (!context.TryReconfigureIfNeeded(_width, _height)) return;

        var surfaceTexture = new SurfaceTexture();
        context.Api.SurfaceGetCurrentTexture(context.Surface, &surfaceTexture);
        if (surfaceTexture.Status != SurfaceGetCurrentTextureStatus.Success)
        {
            if (surfaceTexture.Texture != null) context.Api.TextureRelease(surfaceTexture.Texture);
            host.InvalidateRender();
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
            host.Render(view);
            context.Api.SurfacePresent(context.Surface);
            // The surface has a frame now: let it show through.
            if (_covered)
            {
                _view?.SetBackgroundColor(Android.Graphics.Color.Transparent);
                _covered = false;
                // The first frame of the first surface is not shown before another one is presented (seen on the emulator, API 35):
                // a page that does not change, such as a dialog opened by OnStartup, would stay black.
                host.InvalidateRender();
            }
        }
        finally
        {
            if (view != null) context.Api.TextureViewRelease(view);
            context.Api.TextureRelease(surfaceTexture.Texture);
        }
    }

    // The pointer that drives the mouse: the first finger down while no other is (-1 when none).
    private int _primaryPointer = -1;

    // WPF gets input at the start of the next frame, which shows its effect. Android waits until an input event is handled, and
    // reports the application as not responding after five seconds: a handler that opens a dialog must not run inside of it.
    private readonly System.Collections.Generic.Queue<InputEvent> _input = new();

    internal void HandleInput()
    {
        while (_input.TryDequeue(out InputEvent? input))
        {
            if (input is MotionEvent touch)
            {
                if (touch.GetToolType(0) == MotionEventToolType.Mouse) HandleMouse(touch);
                else if (touch.ActionMasked <= MotionEventActions.PointerUp) HandleTouch(touch);
                touch.Recycle();
            }
            else if (input is KeyEvent key && Host is { } host)
            {
                if (key.Action == KeyEventActions.Down && !KeyEvent.IsModifierKey(key.KeyCode)) _view?.EndUnseenComposition();
                LibreWpfInputConnection.TrySendKey(host, key);
            }
        }
    }

    internal void PostKey(KeyEvent e) => _input.Enqueue(e);

    internal void PostMotion(MotionEvent e) => _input.Enqueue(MotionEvent.Obtain(e)!);

    // A mouse or trackpad. A press comes as a touch, the rest as generic motion; the buttons held are in each event.
    private MotionEventButtonState _mouseButtons;

    private static readonly (MotionEventButtonState Android, int Wpf)[] s_mouseButtons =
    [
        (MotionEventButtonState.Primary, 1), (MotionEventButtonState.Secondary, 2), (MotionEventButtonState.Tertiary, 3),
        (MotionEventButtonState.Back, 4), (MotionEventButtonState.Forward, 5),
    ];

    private void HandleMouse(MotionEvent e)
    {
        if (Host is not { } host) return;
        double x = e.GetX(), y = e.GetY();
        HardwareModifiers modifiers = LibreWpfInputConnection.GetModifiers(e.MetaState);
        MotionEventButtonState buttons = e.ActionMasked switch
        {
            // Not every source names the button of a press.
            MotionEventActions.Down when e.ButtonState == 0 => MotionEventButtonState.Primary,
            MotionEventActions.Up or MotionEventActions.Cancel => 0,
            MotionEventActions.Move when e.ButtonState == 0 => _mouseButtons,
            _ => e.ButtonState,
        };
        MotionEventButtonState changed = buttons ^ _mouseButtons;
        _mouseButtons = buttons;
        if (e.ActionMasked == MotionEventActions.Down)
        {
            LibreWpfWindowRouter.SetKeyHost(host);
            if (_view is { IsFocused: false } view) view.RequestFocus();
        }
        foreach ((MotionEventButtonState android, int wpf) in s_mouseButtons)
        {
            if ((changed & android) != 0) host.MouseButton(x, y, wpf, (buttons & android) != 0, modifiers);
        }
        switch (e.ActionMasked)
        {
            case MotionEventActions.Move or MotionEventActions.HoverEnter or MotionEventActions.HoverMove when changed == 0:
                host.MouseMove(x, y, modifiers);
                break;
            case MotionEventActions.Scroll:
                host.MouseWheel(x, y, e.GetAxisValue(Axis.Vscroll), modifiers);
                break;
            // The pointer also stops hovering when a button goes down, which follows at once.
            case MotionEventActions.HoverExit when buttons == 0 && (_view == null || x < 0 || y < 0 || x >= _view.Width || y >= _view.Height):
                host.MouseLeave();
                break;
        }
    }

    public bool OnTouch(View? v, MotionEvent? e)
    {
        if (Host == null || e == null) return false;
        _input.Enqueue(MotionEvent.Obtain(e)!); // Android uses the event itself again
        return true;
    }

    // MotionEvent coordinates are already in surface pixels. Every pointer is a WPF touch device; the first one is also
    // the mouse.
    private void HandleTouch(MotionEvent e)
    {
        if (Host is not { } host) return;
        int index = e.ActionIndex;
        int id = e.GetPointerId(index);
        double x = e.GetX(index), y = e.GetY(index);
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down or MotionEventActions.PointerDown:
                // Side by side, the window touched is the one the user works in.
                LibreWpfWindowRouter.SetKeyHost(host);
                // Keys go to WPF again after a web page had them.
                if (_view is { IsFocused: false } view) view.RequestFocus();
                host.TouchDown(id, x, y);
                if (_primaryPointer < 0)
                {
                    _primaryPointer = id;
                    host.PointerDown(x, y);
                }
                break;
            case MotionEventActions.Move:
                for (int i = 0; i < e.PointerCount; i++)
                    host.TouchMove(e.GetPointerId(i), e.GetX(i), e.GetY(i));
                if (_primaryPointer >= 0 && e.FindPointerIndex(_primaryPointer) is int primary and >= 0)
                    host.PointerMove(e.GetX(primary), e.GetY(primary));
                break;
            case MotionEventActions.Up or MotionEventActions.PointerUp:
                host.TouchUp(id, x, y);
                if (id == _primaryPointer)
                {
                    _primaryPointer = -1;
                    host.PointerUp(x, y);
                    host.PointerLeave();
                }
                break;
            case MotionEventActions.Cancel:
                for (int i = 0; i < e.PointerCount; i++)
                    host.TouchUp(e.GetPointerId(i), e.GetX(i), e.GetY(i));
                if (_primaryPointer >= 0)
                {
                    _primaryPointer = -1;
                    host.PointerCancel();
                }
                break;
        }
    }

    // The system clipboard behind WPF's Clipboard (text). The clip's timestamp tells when another app copied; reading it,
    // unlike the clip itself, shows no "pasted from your clipboard" notice. The text is read only when WPF pastes.
    private static long s_clipTimestamp;

    private static Android.Content.ClipboardManager Clipboard =>
        (Android.Content.ClipboardManager)Application.Context.GetSystemService(Android.Content.Context.ClipboardService)!;

    private static long ClipTimestamp() => Clipboard.PrimaryClipDescription?.Timestamp ?? 0;

    private static void UseClipboard()
    {
        s_clipTimestamp = ClipTimestamp();
        LibreWpfSurfaceHost.UsePlatformClipboard(
            static () => Clipboard.PrimaryClip is { ItemCount: > 0 } clip
                ? clip.GetItemAt(0)?.CoerceToText(Application.Context)?.ToString()
                : null,
            static text =>
            {
                if (text == null) Clipboard.ClearPrimaryClip();
                else Clipboard.PrimaryClip = Android.Content.ClipData.NewPlainText("text", text);
                // The app's own copy is not a change from outside: WPF keeps its richer copy of it.
                s_clipTimestamp = ClipTimestamp();
            });
    }

    private static void CheckClipboard()
    {
        long timestamp = ClipTimestamp();
        if (timestamp == s_clipTimestamp) return;
        s_clipTimestamp = timestamp;
        LibreWpfSurfaceHost.PlatformClipboardChanged();
    }

    internal static bool ClipboardHasText() =>
        Clipboard.PrimaryClipDescription is { } description &&
        (description.HasMimeType(Android.Content.ClipDescription.MimetypeTextPlain) ||
         description.HasMimeType(Android.Content.ClipDescription.MimetypeTextHtml));

    [System.Runtime.InteropServices.DllImport("android", EntryPoint = "ANativeWindow_fromSurface")]
    private static extern nint ANativeWindowFromSurface(nint environment, nint surface);

    [System.Runtime.InteropServices.DllImport("android", EntryPoint = "ANativeWindow_release")]
    private static extern void ANativeWindowRelease(nint window);
}

/// <summary>
/// The SurfaceView is also the text editor the soft keyboard talks to: its InputConnection turns committed and composing
/// text into WPF text and delete-key input for the focused element, and hardware keys go the same way.
/// </summary>
internal sealed partial class LibreWpfSurfaceView : SurfaceView
{
    private readonly LibreWpfSurfaceActivity _owner;
    private TextInputOptions? _textInput;

    public LibreWpfSurfaceView(LibreWpfSurfaceActivity owner) : base(owner)
    {
        _owner = owner;
        Focusable = true;
        FocusableInTouchMode = true;
    }

    private Android.Views.InputMethods.InputMethodManager Ime =>
        (Android.Views.InputMethods.InputMethodManager)Context!.GetSystemService(Android.Content.Context.InputMethodService)!;

    internal void SetTextInput(TextInputOptions? options)
    {
        _textInput = options;
        if (options == null)
        {
            Ime.HideSoftInputFromWindow(WindowToken, Android.Views.InputMethods.HideSoftInputFlags.None);
            return;
        }
        RequestFocus();
        // A new editor configuration (another field, a password box): the keyboard reconnects and reads it.
        Restart();
        Ime.ShowSoftInput(this, Android.Views.InputMethods.ShowFlags.Implicit);
    }

    // All WPF elements are this one view, so an input method takes the new connection for the same text and puts what it was
    // composing there. Without a connection in between, it ends the composition first.
    private void Restart()
    {
        if (_connection is { IsComposing: true })
        {
            _connection = null;
            _disconnected = true;
            Ime.RestartInput(this);
            _disconnected = false;
        }
        Ime.RestartInput(this);
    }

    private bool _disconnected;

    // The caret of an element whose text the keyboard does not see (a code editor) was moved: what was being composed stays
    // where it is. Otherwise the keyboard would replace that many characters before the new caret.
    internal void EndUnseenComposition()
    {
        if (_connection is { IsComposingUnseen: true }) Restart();
    }

    public override bool OnCheckIsTextEditor() => _textInput != null;

    private LibreWpfInputConnection? _connection;

    // A change the keyboard did not make (a tap moving the caret, a button clearing the box) is reported to it.
    internal void SyncTextDocument() => _connection?.Sync();

    // ---- Edit menu: the floating text toolbar (a floating ActionMode) with the standard Cut, Copy, Paste and Select All
    // the focused element accepts; the chosen one runs as the WPF command.
    private ActionMode? _actionMode;
    private EditMenuRequest? _editMenu;

    internal void SetEditMenu(EditMenuRequest? menu)
    {
        _editMenu = menu;
        if (menu == null)
        {
            ActionMode? shown = _actionMode;
            _actionMode = null;
            shown?.Finish();
            return;
        }
        if (_actionMode != null)
        {
            _actionMode.Invalidate();
            _actionMode.InvalidateContentRect();
            return;
        }
        _actionMode = StartActionMode(new EditMenuCallback(this), ActionModeType.Floating);
    }

    private sealed class EditMenuCallback(LibreWpfSurfaceView view) : ActionMode.Callback2
    {
        public override bool OnCreateActionMode(ActionMode? mode, IMenu? menu) => true;

        public override bool OnPrepareActionMode(ActionMode? mode, IMenu? menu)
        {
            if (menu == null || view._editMenu is not { } edit) return false;
            menu.Clear();
            if (edit.CanCut) menu.Add(0, Android.Resource.Id.Cut, 0, Android.Resource.String.Cut);
            if (edit.CanCopy) menu.Add(0, Android.Resource.Id.Copy, 1, Android.Resource.String.Copy);
            if (edit.CanPaste && LibreWpfSurfaceActivity.ClipboardHasText()) menu.Add(0, Android.Resource.Id.Paste, 2, Android.Resource.String.Paste);
            if (edit.CanSelectAll) menu.Add(0, Android.Resource.Id.SelectAll, 3, Android.Resource.String.SelectAll);
            return true;
        }

        public override bool OnActionItemClicked(ActionMode? mode, IMenuItem? item)
        {
            if (view._owner.Host is not { } host || item == null) return false;
            EditAction? action = item.ItemId switch
            {
                Android.Resource.Id.Cut => EditAction.Cut,
                Android.Resource.Id.Copy => EditAction.Copy,
                Android.Resource.Id.Paste => EditAction.Paste,
                Android.Resource.Id.SelectAll => EditAction.SelectAll,
                _ => null,
            };
            if (action == null) return false;
            host.ExecuteEdit(action.Value);
            LibreWpfSurfaceHost.PumpDispatcher();
            return true;
        }

        // Closed by the system (a tap outside, back), not because the host closed it.
        public override void OnDestroyActionMode(ActionMode? mode)
        {
            if (mode == null || view._actionMode?.Handle != mode.Handle) return;
            view._actionMode = null;
            if (view._editMenu is { } menu) view._owner.Host?.DismissEditMenu(menu);
        }

        // Where the toolbar points: the selection, in the view's pixels.
        public override void OnGetContentRect(ActionMode? mode, View? owner, Android.Graphics.Rect? outRect)
        {
            if (outRect == null || view._editMenu is not { } edit) return;
            System.Windows.Rect r = edit.Target;
            outRect.Set((int)r.Left, (int)r.Top, (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom));
        }
    }

    public override Android.Views.InputMethods.IInputConnection? OnCreateInputConnection(Android.Views.InputMethods.EditorInfo? outAttrs)
    {
        if (_disconnected || _textInput is not { } options || outAttrs == null || _owner.Host is not { } host)
            return null;
        var type = options.Scope switch
        {
            TextInputScope.Number => Android.Text.InputTypes.ClassNumber | Android.Text.InputTypes.NumberFlagDecimal | Android.Text.InputTypes.NumberFlagSigned,
            TextInputScope.Phone => Android.Text.InputTypes.ClassPhone,
            TextInputScope.Email => Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationEmailAddress,
            TextInputScope.Url => Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationUri,
            TextInputScope.Code => Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagNoSuggestions,
            _ => Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagCapSentences,
        };
        // Autocorrection needs the text around the caret, which the keyboard sees only in a TextBox (TextDocument).
        TextDocumentState? document = options.Password ? null : host.TextDocument();
        if (document != null && options.Scope == TextInputScope.Text)
            type |= Android.Text.InputTypes.TextFlagAutoCorrect;
        if (options.Password)
            type = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword;
        if (options.Multiline && (type & Android.Text.InputTypes.MaskClass) == Android.Text.InputTypes.ClassText)
            type |= Android.Text.InputTypes.TextFlagMultiLine;
        outAttrs.InputType = type;
        var action = options.Multiline ? Android.Views.InputMethods.ImeAction.None : Android.Views.InputMethods.ImeAction.Done;
        outAttrs.ImeOptions = (Android.Views.InputMethods.ImeFlags)(int)action | Android.Views.InputMethods.ImeFlags.NoExtractUi;
        outAttrs.InitialSelStart = document?.SelectionStart ?? -1;
        outAttrs.InitialSelEnd = document?.SelectionEnd ?? -1;
        return _connection = new LibreWpfInputConnection(this, host, _owner.HandleInput);
    }

    // Hardware keyboards (and adb shell input text) arrive as key events rather than through the InputConnection.
    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (_owner.Host != null && e != null && LibreWpfInputConnection.CanSendKey(e))
        {
            _owner.PostKey(e);
            return true;
        }
        return base.OnKeyDown(keyCode, e);
    }

    public override bool OnKeyUp(Keycode keyCode, KeyEvent? e)
    {
        if (_owner.Host != null && e != null && LibreWpfInputConnection.CanSendKey(e))
        {
            _owner.PostKey(e);
            return true;
        }
        return base.OnKeyUp(keyCode, e);
    }

    // A mouse that hovers, its wheel and its other buttons.
    public override bool OnGenericMotionEvent(MotionEvent? e)
    {
        if (_owner.Host == null || e == null || e.GetToolType(0) != MotionEventToolType.Mouse) return base.OnGenericMotionEvent(e);
        _owner.PostMotion(e);
        return true;
    }
}

/// <summary>
/// The keyboard's editing commands, applied to the focused WPF element. The keyboard's view of the text is not kept: the
/// composing text (a word being typed, a CJK reading) is replaced by deleting what was last composed and typing the new text.
/// </summary>
// With a TextBox, the keyboard sees its text and selection (LibreWpfSurfaceHost.TextDocument): it reads the words around
// the caret, replaces them for autocorrection and suggestions, and composes over a region of the text. A password or a
// rich text box has no such document: the keyboard then sees only the text it is composing, which ends at the WPF caret.
internal sealed class LibreWpfInputConnection(View view, LibreWpfSurfaceHost surfaceHost, Action handleInput) : Android.Views.InputMethods.BaseInputConnection(view, false)
{
    // Keys that came before the keyboard's own command still wait for the next frame: they go first.
    private LibreWpfSurfaceHost Host
    {
        get
        {
            handleInput();
            return surfaceHost;
        }
    }

    private string _composing = "";
    private int _composeStart = -1, _composeLength;

    internal bool IsComposingUnseen => _composing.Length > 0;
    internal bool IsComposing => IsComposingUnseen || _composeStart >= 0;
    private TextDocumentState? _known;

    private Android.Views.InputMethods.InputMethodManager Ime =>
        (Android.Views.InputMethods.InputMethodManager)view.Context!.GetSystemService(Android.Content.Context.InputMethodService)!;

    // Called every frame: tells the keyboard where the selection and the composing region are now, once per frame as an
    // EditText does after a batch of edits. A change the keyboard did not make also ends its composition.
    internal void Sync()
    {
        // The composing region is underlined, as an EditText does.
        Host.SetComposition(_composeStart, _composeStart < 0 ? 0 : _composeLength);
        TextDocumentState? document = Host.TextDocument();
        if (document == null) return;
        if (document != _known)
        {
            _composeStart = -1;
            _known = document;
            _pending = true;
        }
        if (!_pending) return;
        _pending = false;
        int composeEnd = _composeStart < 0 ? -1 : _composeStart + _composeLength;
        Ime.UpdateSelection(view, document.SelectionStart, document.SelectionEnd, _composeStart, composeEnd);
    }

    private bool _pending;

    // The keyboard changed the text, the selection or the composing region: report it on the next frame.
    private void Report(TextDocumentState? document = null)
    {
        _known = document ?? Host.TextDocument();
        _pending = true;
    }

    // What new text replaces: the composing region, else the selection.
    private (int Start, int Length) Target(TextDocumentState document) =>
        _composeStart >= 0 ? (_composeStart, _composeLength) : (document.SelectionStart, document.SelectionLength);

    // The composing text ends at the WPF caret: retype only what changed after the common prefix.
    private void ReplaceComposing(string text) => Host.ReplaceComposition(_composing, text);

    public override bool CommitText(Java.Lang.ICharSequence? text, int newCursorPosition)
    {
        string value = text?.ToString() ?? "";
        if (Host.TextDocument() is { } document)
        {
            var (start, length) = Target(document);
            Host.ReplaceTextRange(start, length, value);
            _composeStart = -1;
            Report();
            return true;
        }
        ReplaceComposing(value);
        _composing = "";
        return true;
    }

    public override bool SetComposingText(Java.Lang.ICharSequence? text, int newCursorPosition)
    {
        string value = text?.ToString() ?? "";
        if (Host.TextDocument() is { } document)
        {
            var (start, length) = Target(document);
            Host.ReplaceTextRange(start, length, value);
            _composeStart = value.Length == 0 ? -1 : start;
            _composeLength = value.Length;
            Report();
            return true;
        }
        ReplaceComposing(value);
        _composing = value;
        return true;
    }

    // The keyboard composes over a word already in the text (to correct or complete it).
    public override bool SetComposingRegion(int start, int end)
    {
        if (Host.TextDocument() is not { } document) return true;
        int from = Math.Clamp(Math.Min(start, end), 0, document.Text.Length);
        int to = Math.Clamp(Math.Max(start, end), from, document.Text.Length);
        _composeStart = from == to ? -1 : from;
        _composeLength = to - from;
        Report(document);
        return true;
    }

    public override bool FinishComposingText()
    {
        _composing = "";
        _composeStart = -1;
        Report();
        return true;
    }

    public override bool DeleteSurroundingText(int beforeLength, int afterLength)
    {
        _composing = "";
        if (Host.TextDocument() is { } document)
        {
            int afterEnd = Math.Min(document.Text.Length, document.SelectionEnd + Math.Max(0, afterLength));
            Host.ReplaceTextRange(document.SelectionEnd, afterEnd - document.SelectionEnd, "");
            int beforeStart = Math.Max(0, document.SelectionStart - Math.Max(0, beforeLength));
            Host.ReplaceTextRange(beforeStart, document.SelectionStart - beforeStart, "");
            _composeStart = -1;
            Report();
            return true;
        }
        for (int i = 0; i < beforeLength; i++) Host.DeleteBackward();
        for (int i = 0; i < afterLength; i++) Host.SendKey("Delete");
        return true;
    }

    // Android 14: a suggestion replaces a word in place. The base class would edit its own (empty) editable instead.
    public override bool ReplaceText(int start, int end, Java.Lang.ICharSequence text, int newCursorPosition, Android.Views.InputMethods.TextAttribute? textAttribute)
    {
        if (Host.TextDocument() is not { } document) return base.ReplaceText(start, end, text, newCursorPosition, textAttribute);
        int from = Math.Clamp(Math.Min(start, end), 0, document.Text.Length);
        int to = Math.Clamp(Math.Max(start, end), from, document.Text.Length);
        Host.ReplaceTextRange(from, to - from, text?.ToString() ?? "");
        _composeStart = -1;
        Report();
        return true;
    }

    public override bool SetSelection(int start, int end)
    {
        if (Host.TextDocument() == null) return true;
        Host.SelectTextRange(Math.Min(start, end), Math.Abs(end - start));
        Report();
        return true;
    }

    public override Java.Lang.ICharSequence? GetTextBeforeCursorFormatted(int n, Android.Views.InputMethods.GetTextFlags flags)
    {
        if (Host.TextDocument() is not { } document) return base.GetTextBeforeCursorFormatted(n, flags);
        int start = Math.Max(0, document.SelectionStart - Math.Max(0, n));
        return new Java.Lang.String(document.Text[start..document.SelectionStart]);
    }

    public override Java.Lang.ICharSequence? GetTextAfterCursorFormatted(int n, Android.Views.InputMethods.GetTextFlags flags)
    {
        if (Host.TextDocument() is not { } document) return base.GetTextAfterCursorFormatted(n, flags);
        int end = Math.Min(document.Text.Length, document.SelectionEnd + Math.Max(0, n));
        return new Java.Lang.String(document.Text[document.SelectionEnd..end]);
    }

    public override Java.Lang.ICharSequence? GetSelectedTextFormatted(Android.Views.InputMethods.GetTextFlags flags)
    {
        if (Host.TextDocument() is not { } document) return base.GetSelectedTextFormatted(flags);
        return document.SelectionLength == 0 ? null : new Java.Lang.String(document.Text.Substring(document.SelectionStart, document.SelectionLength));
    }

    public override Android.Views.InputMethods.ExtractedText? GetExtractedText(Android.Views.InputMethods.ExtractedTextRequest? request, Android.Views.InputMethods.GetTextFlags flags)
    {
        if (Host.TextDocument() is not { } document) return base.GetExtractedText(request, flags);
        return new Android.Views.InputMethods.ExtractedText
        {
            Text = new Java.Lang.String(document.Text),
            StartOffset = 0,
            PartialStartOffset = -1,
            PartialEndOffset = -1,
            SelectionStart = document.SelectionStart,
            SelectionEnd = document.SelectionEnd,
        };
    }

    public override bool PerformEditorAction(Android.Views.InputMethods.ImeAction actionCode)
    {
        _composing = "";
        _composeStart = -1;
        Host.SendKey("Enter");
        Report();
        return true;
    }

    public override bool SendKeyEvent(KeyEvent? e)
    {
        if (e != null && e.Action == KeyEventActions.Down)
        {
            // A modifier alone leaves the text being composed.
            if (!KeyEvent.IsModifierKey(e.KeyCode))
            {
                _composing = "";
                _composeStart = -1;
            }
            TrySendKey(Host, e);
            // An input method's key is a whole stroke; its lift is not sent.
            if (GetKeyName(e.KeyCode) is { } name) Host.KeyUp(name, GetModifiers((MetaKeyStates)e.MetaState));
            Report();
        }
        return true;
    }

    // Keys with the Meta key are the system's, as are Back and the volume keys.
    internal static bool CanSendKey(KeyEvent e) => !e.IsMetaPressed && (GetKeyName(e.KeyCode) != null || e.UnicodeChar > 0);

    // Android repeats a key that is held.
    internal static void TrySendKey(LibreWpfSurfaceHost host, KeyEvent e)
    {
        string? name = GetKeyName(e.KeyCode);
        HardwareModifiers modifiers = GetModifiers(e.MetaState);
        if (e.Action == KeyEventActions.Up)
        {
            if (name != null) host.KeyUp(name, modifiers);
            return;
        }
        bool alt = (modifiers & HardwareModifiers.Alt) != 0;
        // With Alt a key is an access key, unless it types something else there (some keyboards).
        int plain = e.GetUnicodeChar(MetaKeyStates.None), unicode = e.UnicodeChar;
        bool accessKey = alt && (unicode <= 0 || unicode == plain);
        if (accessKey) unicode = plain;
        else if (alt && unicode > 0) modifiers &= ~HardwareModifiers.Alt;
        string? text = unicode < ' ' || (modifiers & HardwareModifiers.Control) != 0 ? null : char.ConvertFromUtf32(unicode);
        if (name != null) host.KeyDown(name, modifiers, text);
        else if (text != null) host.InsertText(text);
    }

    internal static HardwareModifiers GetModifiers(MetaKeyStates states)
    {
        HardwareModifiers modifiers = HardwareModifiers.None;
        if ((states & MetaKeyStates.ShiftOn) != 0) modifiers |= HardwareModifiers.Shift;
        if ((states & MetaKeyStates.CtrlOn) != 0) modifiers |= HardwareModifiers.Control;
        if ((states & MetaKeyStates.AltOn) != 0) modifiers |= HardwareModifiers.Alt;
        return modifiers;
    }

    private static string? GetKeyName(Keycode code) => code switch
    {
        >= Keycode.A and <= Keycode.Z => ((char)('A' + (code - Keycode.A))).ToString(),
        >= Keycode.Num0 and <= Keycode.Num9 => "D" + (code - Keycode.Num0),
        >= Keycode.Numpad0 and <= Keycode.Numpad9 => "NumPad" + (code - Keycode.Numpad0),
        >= Keycode.F1 and <= Keycode.F12 => "F" + (code - Keycode.F1 + 1),
        Keycode.Del => "Back",
        Keycode.ForwardDel => "Delete",
        Keycode.Enter or Keycode.NumpadEnter => "Enter",
        Keycode.Escape => "Escape",
        Keycode.Tab => "Tab",
        Keycode.Space => "Space",
        Keycode.DpadLeft => "Left",
        Keycode.DpadRight => "Right",
        Keycode.DpadUp => "Up",
        Keycode.DpadDown => "Down",
        Keycode.MoveHome => "Home",
        Keycode.MoveEnd => "End",
        Keycode.PageUp => "PageUp",
        Keycode.PageDown => "PageDown",
        Keycode.Insert => "Insert",
        Keycode.Minus => "OemMinus",
        Keycode.Equals => "OemPlus",
        Keycode.LeftBracket => "OemOpenBrackets",
        Keycode.RightBracket => "OemCloseBrackets",
        Keycode.Backslash => "OemPipe",
        Keycode.Semicolon => "OemSemicolon",
        Keycode.Apostrophe => "OemQuotes",
        Keycode.Grave => "OemTilde",
        Keycode.Comma => "OemComma",
        Keycode.Period => "OemPeriod",
        Keycode.Slash => "OemQuestion",
        Keycode.NumpadDivide => "Divide",
        Keycode.NumpadMultiply => "Multiply",
        Keycode.NumpadSubtract => "Subtract",
        Keycode.NumpadAdd => "Add",
        Keycode.NumpadDot => "Decimal",
        Keycode.CtrlLeft => "LeftCtrl",
        Keycode.CtrlRight => "RightCtrl",
        Keycode.ShiftLeft => "LeftShift",
        Keycode.ShiftRight => "RightShift",
        Keycode.AltLeft => "LeftAlt",
        Keycode.AltRight => "RightAlt",
        _ => null,
    };
}
