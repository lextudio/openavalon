' Copied from LibreWPF's ProGPU.Wpf.Sdk.PortableBootstrap.vb; OpenAvalon.Sdk links it into WPF executables in this language and
' defines its PROGPU_WPF_ constants. Type and module names are contracts with PresentationFramework, System.Windows.Forms
' and the F# XAML tool, so they keep the old names.
' The Visual Basic form of ProGPU.Wpf.Sdk.PortableBootstrap.cs (keep the two in step). Visual Basic has no module initializer, and its entry point can be
' written by the user, generated from Application.xaml or generated for a start-up form. So the module initializers of PresentationFramework and
' System.Windows.Forms, which run before the program's first object of either, look for this type by name in the entry assembly and call Initialize.
' Another host's entry assembly does not contain it.
Option Strict On
Option Explicit On
Option Infer On

' Global: the root namespace of the project must not become part of the name.
Namespace Global.ProGPU.Wpf.Sdk

    <Global.System.ComponentModel.EditorBrowsable(Global.System.ComponentModel.EditorBrowsableState.Never)>
    Friend NotInheritable Class ProGpuWpfSdkPortableBootstrapVisualBasic

        Private Shared s_initialized As Integer

        Private Sub New()
        End Sub

        Public Shared Sub Initialize()
            ' A program can load both assemblies, and each of them calls this once.
            If Global.System.Threading.Interlocked.Exchange(s_initialized, 1) <> 0 Then Return

#If PROGPU_WPF_BOOTSTRAP_WPF Then
            Dim enableNativeModalSessions = Global.System.Windows.Media.ProGPU.ProGpuWpfStartupOptions.FromCommandLine().EnableNativeModalSessions
#If Not PROGPU_WPF_NATIVE_MIL Then
            ' On Windows the real MIL draws the window, unless UseWindowsMil says otherwise.
            ' MIL has no DirectWrite face for a portable font, so it draws glyph runs as outline geometry from this provider.
            If UseWindowsMil() Then
                RegisterGlyphOutlines()
                InitializeWindowsForms(enableNativeModalSessions)
                Return
            End If
#End If
            InitializeWpf(enableNativeModalSessions)
#Else
            InitializeWindowsForms(Global.LibreWinForms.ProGPU.ProGpuStartupOptions.FromCommandLine().EnableNativeModalSessions)
#End If
        End Sub

#If PROGPU_WPF_BOOTSTRAP_WPF AndAlso Not PROGPU_WPF_NATIVE_MIL Then
        ' The feature flag of OpenAvalon.Wpf.Bootstrap.cs (see UseWindowsMil there): the managed ProGPU renderer instead of the
        ' real MIL on Windows. The environment variable, 1 or 0, wins over the AppContext switch.
        Private Shared Function UseWindowsMil() As Boolean
            If Not Global.System.OperatingSystem.IsWindows() Then Return False
            Select Case Global.System.Environment.GetEnvironmentVariable("OPENAVALON_WINDOWS_MANAGED_RENDERER")
                Case "1"
                    Return False
                Case "0"
                    Return True
            End Select
            Dim managed As Boolean
            Return Not (Global.System.AppContext.TryGetSwitch("OpenAvalon.Windows.UseManagedRenderer", managed) AndAlso managed)
        End Function

        <Global.System.Runtime.CompilerServices.MethodImpl(Global.System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>
        Private Shared Sub RegisterGlyphOutlines()
            Global.System.Windows.Media.ProGPU.ProGpuWpfGlyphOutlines.Register()
        End Sub
#End If

        <Global.System.Runtime.CompilerServices.MethodImpl(Global.System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>
        Private Shared Sub InitializeWindowsForms(enableNativeModalSessions As Boolean)
#If PROGPU_WPF_USE_CANONICAL_LIBREWINFORMS Then
            If enableNativeModalSessions Then
                Global.LibreWinForms.ProGPU.ProGpuPlatform.Register(enableNativeModalSessions:=True)
            Else
                Global.LibreWinForms.ProGPU.ProGpuPlatform.Register()
            End If
#End If
#If PROGPU_WPF_BOOTSTRAP_WPF AndAlso PROGPU_WPF_USE_LIBREWINFORMS Then
            Global.System.Windows.Forms.Integration.WindowsFormsHost.EnableWindowsFormsInterop()
#End If
        End Sub

#If PROGPU_WPF_BOOTSTRAP_WPF Then
        <Global.System.Runtime.CompilerServices.MethodImpl(Global.System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>
        Private Shared Sub InitializeWpf(enableNativeModalSessions As Boolean)
#If PROGPU_WPF_NATIVE_MIL Then
            Dim architecture = Global.System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            If architecture <> Global.System.Runtime.InteropServices.Architecture.X64 AndAlso
               architecture <> Global.System.Runtime.InteropServices.Architecture.Arm64 Then
                Throw New Global.System.PlatformNotSupportedException(
                    "LibreWPF NativeMilWgpu requires an x64 or ARM64 desktop process and its matching ProGPU native payload.")
            End If
            Global.System.Windows.Media.ProGPU.ProGpuWpfNativeMediaServices.Initialize()
#End If
            InitializeWindowsForms(enableNativeModalSessions)

            Global.System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(GetType(Global.System.Windows.Clipboard).Module.ModuleHandle)
#If PROGPU_WPF_NATIVE_MIL Then
            RegisterHost(
                Function()
                    Dim options As New Global.System.Windows.Media.ProGPU.ProGpuWpfWindowOptions With {
                        .RendererMode = Global.System.Windows.Media.ProGPU.ProGpuWpfRendererMode.NativeMilWgpu,
                        .EnableNativeModalSessions = enableNativeModalSessions
                    }
#If PROGPU_WPF_NATIVE_MIL_HIT_TESTING Then
                    options.EnableNativeMilHitTesting = True
#End If
                    Return options
                End Function,
                "LibreWPF NativeMilWgpu requires the source-built typed WPF activation service.")
#Else
            If enableNativeModalSessions Then
                RegisterHost(
                    Function() New Global.System.Windows.Media.ProGPU.ProGpuWpfWindowOptions With {.EnableNativeModalSessions = True},
                    "Explicit native modal startup requires the source-built typed WPF activation service.")
            Else
                Global.System.Windows.Media.ProGPU.WpfPortableWindowActivation.TryRegisterPresentationFrameworkActivation()
            End If
#End If
            Global.System.Windows.Media.ProGPU.WpfPortableWindowActivation.TryRegisterPresentationCoreClipboardService()
        End Sub

        Private Shared Sub RegisterHost(createOptions As Global.System.Func(Of Global.System.Windows.Media.ProGPU.ProGpuWpfWindowOptions), failure As String)
            Dim registered = Global.System.Windows.Media.ProGPU.WpfPortableWindowActivation.TryRegisterPresentationFrameworkActivation(
                Function(window) New Global.System.Windows.Media.ProGPU.ProGpuWpfWindowHost(
                    Global.System.Windows.Media.ProGPU.WpfPortableWindowActivation.CreateHostOptions(window, createOptions())))
            If Not registered Then Throw New Global.System.InvalidOperationException(failure)
        End Sub
#End If
    End Class
End Namespace
