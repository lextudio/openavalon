// Copied from LibreWPF's ProGPU.Wpf.Sdk.PortableBootstrap.fs; OpenAvalon.Sdk links it into WPF executables in this language and
// defines its PROGPU_WPF_ constants. Type and module names are contracts with PresentationFramework, System.Windows.Forms
// and the F# XAML tool, so they keep the old names.
// The F# form of ProGPU.Wpf.Sdk.PortableBootstrap.cs (keep the two in step). F# has no module initializer attribute, and an executable with an explicit
// [<EntryPoint>] initializes the files of its assembly only when something in them is first used: so the start is a function, `ensure ()`, that is
// idempotent. The classes the XAML generator emits for F# call it before they build their tree. A program that creates its windows in code does not have
// to: the module initializers of PresentationFramework and System.Windows.Forms, which run before the program's first object of either, look for the type
// at the end of this file by name in the entry assembly and call it, as they do for Visual Basic.
namespace ProGpu.Wpf.Sdk

module PortableBootstrap =

    [<Sealed; AllowNullLiteral>]
    type internal Marker() = class end

#if PROGPU_WPF_USE_LIBREWINFORMS || PROGPU_WPF_BOOTSTRAP_WPF
    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    let private initializeWindowsForms (enableNativeModalSessions: bool) : unit =
#if PROGPU_WPF_USE_CANONICAL_LIBREWINFORMS
        if enableNativeModalSessions then
            LibreWinForms.ProGPU.ProGpuPlatform.Register(enableNativeModalSessions = true)
        else
            LibreWinForms.ProGPU.ProGpuPlatform.Register()
#else
        ignore enableNativeModalSessions
#endif
#if PROGPU_WPF_BOOTSTRAP_WPF && PROGPU_WPF_USE_LIBREWINFORMS
        System.Windows.Forms.Integration.WindowsFormsHost.EnableWindowsFormsInterop()
#endif
#endif

#if PROGPU_WPF_USE_CANONICAL_LIBREWINFORMS && !PROGPU_WPF_BOOTSTRAP_WPF
    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    let private initializeFormsOnly () : unit =
        let args = System.Environment.GetCommandLineArgs()
        let startup = LibreWinForms.ProGPU.ProGpuStartupOptions.ParseArguments(System.ReadOnlySpan<string>(args, 1, args.Length - 1))
        initializeWindowsForms startup.EnableNativeModalSessions
#endif

#if PROGPU_WPF_BOOTSTRAP_WPF
    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    let private readWpfStartupOptions () : bool =
        let args = System.Environment.GetCommandLineArgs()
        System.Windows.Media.ProGPU.ProGpuWpfStartupOptions.ParseArguments(System.ReadOnlySpan<string>(args, 1, args.Length - 1)).EnableNativeModalSessions

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    let private initializeWpf (enableNativeModalSessions: bool) : unit =
#if PROGPU_WPF_NATIVE_MIL
        let architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
        if architecture <> System.Runtime.InteropServices.Architecture.X64 && architecture <> System.Runtime.InteropServices.Architecture.Arm64 then
            raise (System.PlatformNotSupportedException("LibreWPF NativeMilWgpu requires an x64 or ARM64 desktop process and its matching ProGPU native payload."))
        System.Windows.Media.ProGPU.ProGpuWpfNativeMediaServices.Initialize()
#endif
#if PROGPU_WPF_USE_LIBREWINFORMS
        initializeWindowsForms enableNativeModalSessions
#endif
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(typeof<System.Windows.Application>.Module.ModuleHandle)
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(typeof<System.Windows.Clipboard>.Module.ModuleHandle)
#if PROGPU_WPF_NATIVE_MIL
        let registered =
            System.Windows.Media.ProGPU.WpfPortableWindowActivation.TryRegisterPresentationFrameworkActivation(fun window ->
                let options = System.Windows.Media.ProGPU.ProGpuWpfWindowOptions()
                options.RendererMode <- System.Windows.Media.ProGPU.ProGpuWpfRendererMode.NativeMilWgpu
                options.EnableNativeModalSessions <- enableNativeModalSessions
#if PROGPU_WPF_NATIVE_MIL_HIT_TESTING
                options.EnableNativeMilHitTesting <- true
#endif
                new System.Windows.Media.ProGPU.ProGpuWpfWindowHost(System.Windows.Media.ProGPU.WpfPortableWindowActivation.CreateHostOptions(window, options)))
        if not registered then
            raise (System.InvalidOperationException("LibreWPF NativeMilWgpu requires the source-built typed WPF activation service."))
#else
        if enableNativeModalSessions then
            let registered =
                System.Windows.Media.ProGPU.WpfPortableWindowActivation.TryRegisterPresentationFrameworkActivation(fun window ->
                    let options = System.Windows.Media.ProGPU.ProGpuWpfWindowOptions()
                    options.EnableNativeModalSessions <- enableNativeModalSessions
                    new System.Windows.Media.ProGPU.ProGpuWpfWindowHost(System.Windows.Media.ProGPU.WpfPortableWindowActivation.CreateHostOptions(window, options)))
            if not registered then
                raise (System.InvalidOperationException("Explicit native modal startup requires the source-built typed WPF activation service."))
        else
            System.Windows.Media.ProGPU.WpfPortableWindowActivation.TryRegisterPresentationFrameworkActivation() |> ignore
#endif
        System.Windows.Media.ProGPU.WpfPortableWindowActivation.TryRegisterPresentationCoreClipboardService() |> ignore
#endif

#if PROGPU_WPF_BOOTSTRAP_WPF && !PROGPU_WPF_NATIVE_MIL
    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    let private registerGlyphOutlines () : unit =
        System.Windows.Media.ProGPU.ProGpuWpfGlyphOutlines.Register()

    // The feature flag of OpenAvalon.Wpf.Bootstrap.cs (see UseWindowsMil there): the managed ProGPU renderer instead of the real MIL on
    // Windows. The environment variable, 1 or 0, wins over the AppContext switch.
    let private useWindowsMil () : bool =
        if not (System.OperatingSystem.IsWindows()) then false
        else
            match System.Environment.GetEnvironmentVariable "OPENAVALON_WINDOWS_MANAGED_RENDERER" with
            | "1" -> false
            | "0" -> true
            | _ ->
                let mutable managed = false
                not (System.AppContext.TryGetSwitch("OpenAvalon.Windows.UseManagedRenderer", &managed) && managed)
#endif

    let mutable private started = false
    let mutable private starting = false
    let private startLock = obj ()

    // The module initializers of PresentationFramework and System.Windows.Forms call ensure. Another thread can be inside one of them, waiting for
    // startLock, so finish them before taking the lock: the runtime resolves a cycle of module initializers, but it does not see the lock. On this
    // thread they call ensure again, which then starts everything. (C# has its own module initializer and needs no lock.)
    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    let private runCallingModuleInitializers () : unit =
#if PROGPU_WPF_BOOTSTRAP_WPF
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(typeof<System.Windows.Application>.Module.ModuleHandle)
#endif
#if PROGPU_WPF_USE_CANONICAL_LIBREWINFORMS
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(typeof<System.Windows.Forms.Application>.Module.ModuleHandle)
#endif
        ()

    let private isEntryAssembly () : bool =
        // An executable can also be a project reference of a server or test host: only the entry assembly owns automatic desktop startup.
        // NativeAOT has no entry assembly (GetEntryAssembly() is null): the one executable is the app.
        let entryAssembly = System.Reflection.Assembly.GetEntryAssembly()
        isNull entryAssembly || obj.ReferenceEquals(entryAssembly, typeof<Marker>.Assembly)

    let private initialize () : unit =
        if isEntryAssembly () then
#if PROGPU_WPF_BOOTSTRAP_WPF
            let enableNativeModalSessions = readWpfStartupOptions ()
#if !PROGPU_WPF_NATIVE_MIL
            // On Windows the real MIL draws the window, unless useWindowsMil says otherwise.
            // MIL has no DirectWrite face for a portable font, so it draws glyph runs as outline geometry from this provider.
            if useWindowsMil () then
                registerGlyphOutlines ()
                initializeWindowsForms enableNativeModalSessions
            else
                initializeWpf enableNativeModalSessions
#else
            initializeWpf enableNativeModalSessions
#endif
#elif PROGPU_WPF_USE_CANONICAL_LIBREWINFORMS
            initializeFormsOnly ()
#else
            ()
#endif

    /// Starts the LibreWPF desktop platform once, when this assembly is the entry assembly. Safe to call from anywhere, any number of times.
    let ensure () : unit =
        if not started then
            if isEntryAssembly () then runCallingModuleInitializers ()
            // Under a lock, and the flag is set only once initialize () has succeeded: a failure is raised again on the next call, as the C# module initializer
            // raises it, instead of being swallowed; a second thread waits for the first instead of initializing twice.
            // (starting: initialize () may create a generated class, whose constructor calls ensure again on this thread.)
            lock startLock (fun () ->
                if not started && not starting then
                    starting <- true
                    try
                        initialize ()
                        started <- true
                    finally
                        starting <- false)

namespace ProGPU.Wpf.Sdk

/// The type the module initializers of PresentationFramework and System.Windows.Forms call by name (the name says Visual Basic, the language it was
/// made for; see ProGPU.Wpf.Sdk.PortableBootstrap.vb). They look for a public method, and F# compiles the members of an internal type as internal, so
/// the type is public.
[<Sealed; AllowNullLiteral; System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)>]
type ProGpuWpfSdkPortableBootstrapVisualBasic private () =
    /// A program can load both assemblies, and each of them calls this once: ensure () starts the platform only the first time.
    static member Initialize() : unit = ProGpu.Wpf.Sdk.PortableBootstrap.ensure ()
