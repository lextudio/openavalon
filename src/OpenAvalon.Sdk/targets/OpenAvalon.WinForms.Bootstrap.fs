// The F# form of OpenAvalon.WinForms.Bootstrap.cs (keep the two in step; copied from LibreWinForms.Sdk).
// F# has no module initializer attribute, so the module initializer of System.Windows.Forms, which runs before the
// program's first Windows Forms object, looks for this type by name in the entry assembly and calls Initialize. The
// name, which says Visual Basic, is a contract with PortableModuleInitializer.cs. It looks for a public method, and F#
// compiles the members of an internal type as internal, so the type is public.
namespace ProGPU.Wpf.Sdk

[<Sealed; AllowNullLiteral; System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)>]
type ProGpuWpfSdkPortableBootstrapVisualBasic private () =

    // Not a `let`: that would depend on this file's static initialization, which may not have run yet.
    [<DefaultValue>]
    static val mutable private started: bool

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    static member private RequireDrawingAbi() : unit =
        global.ProGPU.SystemDrawing.NativeFontInteropServices.IsRegistered |> ignore

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    static member private RegisterBackend() : unit =
        if global.LibreWinForms.ProGPU.ProGpuStartupOptions.FromCommandLine().EnableNativeModalSessions then
            global.LibreWinForms.ProGPU.ProGpuPlatform.Register(enableNativeModalSessions = true)
        else
            global.LibreWinForms.ProGPU.ProGpuPlatform.Register()

    static member Initialize() : unit =
        // Started only once this has succeeded, so that a failure is raised again on the next call. No deadlock with
        // the module initializer: a thread outside it gets here only after it has ended.
        lock typeof<ProGpuWpfSdkPortableBootstrapVisualBasic> (fun () ->
            if not ProGpuWpfSdkPortableBootstrapVisualBasic.started then
                try
                    ProGpuWpfSdkPortableBootstrapVisualBasic.RequireDrawingAbi()
                with
                | :? System.TypeLoadException
                | :? System.MissingMethodException
                | :? System.IO.FileNotFoundException
                | :? System.IO.FileLoadException as error ->
                    raise (System.InvalidOperationException("LibreWinForms requires the aligned ProGPU System.Drawing.Common assembly. An already-loaded Microsoft System.Drawing.Common cannot be replaced in that load context. Remove the conflicting dependency and restart the process.", error))
                ProGpuWpfSdkPortableBootstrapVisualBasic.RegisterBackend()
                ProGpuWpfSdkPortableBootstrapVisualBasic.started <- true)

namespace ProGpu.Wpf.Sdk

/// The same name as in LibreWPF.Sdk, so that F# source can move between the two SDKs.
module PortableBootstrap =

    /// Registers the platform backend now instead of before the first Windows Forms object. Only a program that needs
    /// the backend earlier (it draws with System.Drawing first) has to call it. Safe to call any number of times.
    let ensure () : unit =
        // First through the module initializer: the runtime then serializes the threads, and raises a failure again on
        // every call. DialogResult because it loads nothing else.
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(typeof<System.Windows.Forms.DialogResult>.Module.ModuleHandle)
        // Does nothing unless the module initializer could not find this assembly: another process hosts it.
        ProGPU.Wpf.Sdk.ProGpuWpfSdkPortableBootstrapVisualBasic.Initialize()
