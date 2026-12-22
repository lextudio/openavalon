Imports System.Runtime.InteropServices

Class MainWindow
    Public Sub New()
        InitializeComponent()
        Info.Text = $"{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})"
        ' A smoke run can ask the window to close itself once it has rendered.
        Dim delay = Environment.GetEnvironmentVariable("VBWPFXSGHELLO_EXIT_AFTER_MS")
        Dim ms As Integer
        If delay IsNot Nothing AndAlso Integer.TryParse(delay, ms) Then
            AddHandler ContentRendered,
                Async Sub(sender, e)
                    Console.WriteLine($"VBWPFXSGHELLO rendered {ActualWidth}x{ActualHeight}")
                    Await Task.Delay(ms)
                    Close()
                End Sub
        End If
    End Sub
End Class
