// Linked into a UseWPF executable by OpenAvalon.Sdk. It registers the portable window host before any WPF code runs.
// With UseWindowsForms as well (OPENAVALON_BOOTSTRAP_WINFORMS) it first registers the Windows Forms host, through the
// Forms startup file, and afterwards turns on WindowsFormsHost interop, in the order the old LibreWPF SDK used.
namespace OpenAvalon.Sdk
{

internal static class OpenAvalonWpfBootstrap
{
    private static readonly global::System.Threading.Lock s_lock = new();
    private static bool s_started;
    private static bool s_starting;
#if OPENAVALON_BOOTSTRAP_WINFORMS
    private static bool s_windowsFormsStarted;
#endif

    [global::System.Runtime.CompilerServices.ModuleInitializer]
    // PresentationFramework's module initializer calls this type by name (see the end of this file).
    [global::System.Diagnostics.CodeAnalysis.DynamicDependency(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods, typeof(global::ProGPU.Wpf.Sdk.ProGpuWpfSdkPortableBootstrapVisualBasic))]
    internal static void Initialize()
    {
        // An executable can also be loaded by a test or server host: only the entry assembly owns desktop startup.
        // A null entry assembly (an unmanaged host) also means this executable is the app.
        if (global::System.Reflection.Assembly.GetEntryAssembly() is { } entryAssembly &&
            entryAssembly != typeof(OpenAvalonWpfBootstrap).Assembly)
            return;

        Start();
    }

    // Under the JIT this module initializer runs first and starts everything (running PresentationFramework's module
    // initializer itself). NativeAOT runs the module initializers in its own order, and this one can come before
    // PresentationFramework's, whose window activation service the WPF host registers with: then the WPF part waits, and
    // PresentationFramework's module initializer, once its services are registered, calls Start again through the type
    // at the end of this file. Start does each part once.
    internal static void Start()
    {
        lock (s_lock)
        {
            // starting: a part can run PresentationFramework's module initializer, which calls Start again.
            if (s_started || s_starting)
                return;

            s_starting = true;
            try
            {
                // On Windows the real MIL draws the window. MIL has no DirectWrite face for a portable font, so it draws
                // glyph runs as outline geometry from this provider.
                if (global::System.OperatingSystem.IsWindows())
                {
                    RegisterGlyphOutlines();
#if OPENAVALON_BOOTSTRAP_WINFORMS
                    InitializeWindowsForms();
#endif
                    s_started = true;
                    return;
                }

#if OPENAVALON_BOOTSTRAP_WINFORMS
                if (!s_windowsFormsStarted)
                {
                    InitializeWindowsForms();
                    s_windowsFormsStarted = true;
                }
#endif
                s_started = InitializeWpf();
            }
            finally
            {
                s_starting = false;
            }
        }
    }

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
        // Not registered yet (NativeAOT, see Start): PresentationFramework's module initializer calls Start again.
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

namespace ProGPU.Wpf.Sdk
{
    /// <summary>
    /// The type the module initializers of PresentationFramework and System.Windows.Forms call by name in the entry assembly
    /// (made for Visual Basic, which has no module initializer). In C# it finishes the start when NativeAOT ran this
    /// assembly's module initializer before PresentationFramework's.
    /// </summary>
    // Internal: the lookup uses GetType and GetMethod(Public | Static), and the app gets no public API.
    internal static class ProGpuWpfSdkPortableBootstrapVisualBasic
    {
        public static void Initialize() => global::OpenAvalon.Sdk.OpenAvalonWpfBootstrap.Start();
    }
}
