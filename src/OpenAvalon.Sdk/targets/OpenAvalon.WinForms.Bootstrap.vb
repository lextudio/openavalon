' The Visual Basic form of OpenAvalon.WinForms.Bootstrap.cs (keep the two in step; copied from LibreWinForms.Sdk).
' Visual Basic has no module initializer, so the module initializer of System.Windows.Forms, which runs before the
' program's first Windows Forms object, looks for this type by name in the entry assembly and calls Initialize. The
' name is the one that LibreWPF.Sdk uses for the same purpose: it is a contract with PortableModuleInitializer.cs.
Option Strict On
Option Explicit On

' Global: the root namespace of the project must not become part of the name.
Namespace Global.ProGPU.Wpf.Sdk

    <Global.System.ComponentModel.EditorBrowsable(Global.System.ComponentModel.EditorBrowsableState.Never)>
    Friend NotInheritable Class ProGpuWpfSdkPortableBootstrapVisualBasic

        Private Shared s_initialized As Integer

        Private Sub New()
        End Sub

        Public Shared Sub Initialize()
            If Global.System.Threading.Interlocked.Exchange(s_initialized, 1) <> 0 Then Return

            Try
                RequireDrawingAbi()
            Catch [error] As Global.System.Exception When TypeOf [error] Is Global.System.TypeLoadException OrElse
                                                          TypeOf [error] Is Global.System.MissingMethodException OrElse
                                                          TypeOf [error] Is Global.System.IO.FileNotFoundException OrElse
                                                          TypeOf [error] Is Global.System.IO.FileLoadException
                Throw New Global.System.InvalidOperationException("LibreWinForms requires the aligned ProGPU System.Drawing.Common assembly. An already-loaded Microsoft System.Drawing.Common cannot be replaced in that load context. Remove the conflicting dependency and restart the process.", [error])
            End Try
            RegisterBackend()
        End Sub

        <Global.System.Runtime.CompilerServices.MethodImpl(Global.System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>
        Private Shared Sub RequireDrawingAbi()
            Dim registered As Boolean = Global.ProGPU.SystemDrawing.NativeFontInteropServices.IsRegistered
        End Sub

        <Global.System.Runtime.CompilerServices.MethodImpl(Global.System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>
        Private Shared Sub RegisterBackend()
            If Global.LibreWinForms.ProGPU.ProGpuStartupOptions.FromCommandLine().EnableNativeModalSessions Then
                Global.LibreWinForms.ProGPU.ProGpuPlatform.Register(enableNativeModalSessions:=True)
            Else
                Global.LibreWinForms.ProGPU.ProGpuPlatform.Register()
            End If
        End Sub
    End Class
End Namespace
