using System.Windows;
using XsgIos.Ui;

namespace XsgDesktop;

/// <summary>
/// The desktop head: ordinary WPF. LibreWPF's own window host (Silk on macOS/Linux, Win32 on Windows) owns the surface and
/// input, so WpfSurfaceHost is not involved. Run with "check" to click the button once rendered and exit 0 when it counts.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        MainView.EnsureTheme();
        var view = new MainView();
        var window = new Window { Title = "XSG", Width = 375, Height = 320, Content = view };
        int exitCode = 0;
        if (args.Contains("check"))
        {
            window.ContentRendered += (_, _) =>
            {
                view.TapButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                bool ok = view.Clicks == 1 && view.TapButton.Template != null;
                Console.WriteLine($"{(ok ? "PASS" : "FAIL")} clicks={view.Clicks} text='{view.CountLabel.Text}'");
                exitCode = ok ? 0 : 1;
                window.Close();
            };
        }
        app.Run(window);
        return exitCode;
    }
}
