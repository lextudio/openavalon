// Linked into a UseWindowsForms executable by OpenAvalon.Sdk. It registers the OpenAvalon Windows Forms host before any
// Windows Forms code runs. Visual Basic and F# get OpenAvalon.WinForms.Bootstrap.vb and .fs instead (keep them in step).
// With UseWPF as well (OPENAVALON_BOOTSTRAP_WPF), OpenAvalon.Wpf.Bootstrap.cs calls Initialize itself, first, so the Forms
// host is registered before the WPF one and only once.
namespace OpenAvalon.Sdk;

internal static class OpenAvalonWinFormsBootstrap
{
#if !OPENAVALON_BOOTSTRAP_WPF
    [global::System.Runtime.CompilerServices.ModuleInitializer]
#endif
    internal static void Initialize()
    {
        try
        {
            RequireDrawingAbi();
        }
        catch (global::System.Exception error) when (error is global::System.TypeLoadException or global::System.MissingMethodException or global::System.IO.FileNotFoundException or global::System.IO.FileLoadException)
        {
            throw new global::System.InvalidOperationException("OpenAvalon Windows Forms requires its own System.Drawing.Common. An already-loaded Microsoft System.Drawing.Common cannot be replaced in that load context. Remove the conflicting dependency and restart the process.", error);
        }
        RegisterBackend();
    }

    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void RequireDrawingAbi()
    {
        _ = global::ProGPU.SystemDrawing.NativeFontInteropServices.IsRegistered;
    }

    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void RegisterBackend()
    {
        var startup = global::LibreWinForms.ProGPU.ProGpuStartupOptions.ParseArguments(global::System.MemoryExtensions.AsSpan(global::System.Environment.GetCommandLineArgs(), 1));
        if (startup.EnableNativeModalSessions)
            global::LibreWinForms.ProGPU.ProGpuPlatform.Register(enableNativeModalSessions: true);
        else
            global::LibreWinForms.ProGPU.ProGpuPlatform.Register();
    }
}
