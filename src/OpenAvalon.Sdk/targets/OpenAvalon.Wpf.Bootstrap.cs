// Linked into a UseWPF executable by OpenAvalon.Sdk. It registers the portable window host before any WPF code runs.
namespace OpenAvalon.Sdk;

internal static class OpenAvalonWpfBootstrap
{
    [global::System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Initialize()
    {
        // An executable can also be loaded by a test or server host: only the entry assembly owns desktop startup.
        // NativeAOT has no entry assembly (GetEntryAssembly() is null): the one executable is the app.
        if (global::System.Reflection.Assembly.GetEntryAssembly() is { } entryAssembly &&
            entryAssembly != typeof(OpenAvalonWpfBootstrap).Assembly)
            return;

        // On Windows the real MIL draws the window. MIL has no DirectWrite face for a portable font, so it draws glyph
        // runs as outline geometry from this provider.
        if (global::System.OperatingSystem.IsWindows())
        {
            RegisterGlyphOutlines();
            return;
        }

        InitializeWpf();
    }

    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void RegisterGlyphOutlines()
        => global::System.Windows.Media.ProGPU.ProGpuWpfGlyphOutlines.Register();

    // Keep the WPF type references out of Initialize, so the early return resolves none of them.
    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void InitializeWpf()
    {
        bool enableNativeModalSessions = global::System.Windows.Media.ProGPU.ProGpuWpfStartupOptions.ParseArguments(
            global::System.MemoryExtensions.AsSpan(global::System.Environment.GetCommandLineArgs(), 1)).EnableNativeModalSessions;

        global::System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(
            typeof(global::System.Windows.Application).Module.ModuleHandle);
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
    }
}
