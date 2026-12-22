// Linked into a UseWPF executable by OpenAvalon.Sdk. It registers the portable window host before any WPF code runs.
// With UseWindowsForms as well (OPENAVALON_BOOTSTRAP_WINFORMS) it first registers the Windows Forms host, through the
// Forms startup file, and afterwards turns on WindowsFormsHost interop, in the order the old LibreWPF SDK used.
namespace OpenAvalon.Sdk
{

internal static class OpenAvalonWpfBootstrap
{
#if OPENAVALON_BOOTSTRAP_NATIVEAOT
    private static bool s_waitingForPresentationFramework;
#endif

    [global::System.Runtime.CompilerServices.ModuleInitializer]
#if OPENAVALON_BOOTSTRAP_NATIVEAOT
    // PresentationFramework's module initializer calls this type by name (see the end of this file).
    [global::System.Diagnostics.CodeAnalysis.DynamicDependency(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods, typeof(global::ProGPU.Wpf.Sdk.ProGpuWpfSdkPortableBootstrapVisualBasic))]
#endif
    internal static void Initialize()
    {
        // An executable can also be loaded by a test or server host: only the entry assembly owns desktop startup.
        // A null entry assembly (an unmanaged host) also means this executable is the app.
        if (global::System.Reflection.Assembly.GetEntryAssembly() is { } entryAssembly &&
            entryAssembly != typeof(OpenAvalonWpfBootstrap).Assembly)
            return;

        Start();
    }

    // The start belongs to the thread that runs the program: the Windows Forms platform is bound to the thread that registers
    // it. There is no lock, because a lock can deadlock: another thread (a startup hook's, for example) can be inside
    // PresentationFramework's module initializer, which this start waits for.
    private static void Start()
    {
        // On Windows the real MIL draws the window, unless UseWindowsMil says otherwise. MIL has no DirectWrite face for a
        // portable font, so it draws glyph runs as outline geometry from this provider.
        if (UseWindowsMil())
        {
            RegisterGlyphOutlines();
#if OPENAVALON_BOOTSTRAP_WINFORMS
            InitializeWindowsForms();
#endif
            return;
        }

#if OPENAVALON_BOOTSTRAP_WINFORMS
        InitializeWindowsForms();
#endif
#if OPENAVALON_BOOTSTRAP_NATIVEAOT
        s_waitingForPresentationFramework = !InitializeWpf();
#else
        InitializeWpf();
#endif
    }

    // A feature flag can draw a Windows app with the managed ProGPU renderer that macOS and Linux use, instead of the real
    // MIL: for comparing the two, and for measuring frames the way the other platforms do (MIL traces its frames to ETW only).
    // The project property OpenAvalonWindowsManagedRenderer sets the AppContext switch; the environment variable, 1 or 0,
    // wins over it, so a built app can be switched without a rebuild. Keep the .vb and .fs bootstraps in step.
    internal const string ManagedRendererSwitch = "OpenAvalon.Windows.UseManagedRenderer";
    internal const string ManagedRendererVariable = "OPENAVALON_WINDOWS_MANAGED_RENDERER";

    private static bool UseWindowsMil()
    {
        if (!global::System.OperatingSystem.IsWindows())
            return false;
        switch (global::System.Environment.GetEnvironmentVariable(ManagedRendererVariable))
        {
            case "1": return false;
            case "0": return true;
        }
        return !(global::System.AppContext.TryGetSwitch(ManagedRendererSwitch, out bool managed) && managed);
    }

#if OPENAVALON_BOOTSTRAP_NATIVEAOT
    // NativeAOT runs the module initializers in its own order, and this one can come before PresentationFramework's, whose
    // window activation service the WPF host registers with. Then the WPF part waits, and PresentationFramework's module
    // initializer, once its services are registered, finishes it through the type at the end of this file.
    internal static void FinishStart()
    {
        if (s_waitingForPresentationFramework)
            s_waitingForPresentationFramework = !InitializeWpf();
    }
#endif

#if OPENAVALON_BOOTSTRAP_WINFORMS
    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void InitializeWindowsForms()
    {
        OpenAvalonWinFormsBootstrap.Initialize();
        EnableWindowsFormsInterop();
    }

    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void EnableWindowsFormsInterop()
        => global::System.Windows.Forms.Integration.WindowsFormsHost.EnableWindowsFormsInterop();
#endif

    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void RegisterGlyphOutlines()
        => global::System.Windows.Media.ProGPU.ProGpuWpfGlyphOutlines.Register();

    // Keep the WPF type references out of Initialize, so the early return resolves none of them.
    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool InitializeWpf()
    {
        global::System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(
            typeof(global::System.Windows.Application).Module.ModuleHandle);
        // Not registered yet: only under NativeAOT (see FinishStart).
        if (!global::ProGPU.Wpf.Interop.PortableWpfServiceRegistry.TryGetWindowActivationService(
                global::ProGPU.Wpf.Interop.PortableWpfServiceKey.PresentationFramework, out _))
            return false;

        bool enableNativeModalSessions = global::System.Windows.Media.ProGPU.ProGpuWpfStartupOptions.ParseArguments(
            global::System.MemoryExtensions.AsSpan(global::System.Environment.GetCommandLineArgs(), 1)).EnableNativeModalSessions;

        global::System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(
            typeof(global::System.Windows.Clipboard).Module.ModuleHandle);

        if (enableNativeModalSessions)
        {
            bool registered = global::System.Windows.Media.ProGPU.WpfPortableWindowActivation.TryRegisterPresentationFrameworkActivation(
                window => new global::System.Windows.Media.ProGPU.ProGpuWpfWindowHost(
                    global::System.Windows.Media.ProGPU.WpfPortableWindowActivation.CreateHostOptions(
                        window,
                        new global::System.Windows.Media.ProGPU.ProGpuWpfWindowOptions
                        {
                            EnableNativeModalSessions = true
                        })));
            if (!registered)
                throw new global::System.InvalidOperationException(
                    "Native modal sessions require the source-built typed WPF activation service.");
        }
        else
        {
            global::System.Windows.Media.ProGPU.WpfPortableWindowActivation.TryRegisterPresentationFrameworkActivation();
        }

        global::System.Windows.Media.ProGPU.WpfPortableWindowActivation.TryRegisterPresentationCoreClipboardService();
        return true;
    }
}
}

#if OPENAVALON_BOOTSTRAP_NATIVEAOT
namespace ProGPU.Wpf.Sdk
{
    /// <summary>
    /// The type the module initializers of PresentationFramework and System.Windows.Forms call by name in the entry assembly
    /// (made for Visual Basic, which has no module initializer). In C# it finishes the start when NativeAOT ran this
    /// assembly's module initializer before PresentationFramework's.
    /// </summary>
    // Only with PublishAot: under the JIT the call would run this assembly's module initializer on whichever thread uses WPF
    // first. Internal: the lookup uses GetType and GetMethod(Public | Static), and the app gets no public API.
    internal static class ProGpuWpfSdkPortableBootstrapVisualBasic
    {
        public static void Initialize() => global::OpenAvalon.Sdk.OpenAvalonWpfBootstrap.FinishStart();
    }
}
#endif
