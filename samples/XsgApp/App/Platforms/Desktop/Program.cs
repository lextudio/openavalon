using System.Windows;
using XsgApp.Ui;

namespace XsgDesktop;

/// <summary>
/// The desktop head: ordinary WPF. LibreWPF's own window host (Silk on macOS/Linux, Win32 on Windows) owns the surface and
/// input, so the SDK's phone host (LibreWpfSurfaceHost) is not involved. Run with "check" to click the button once rendered and exit 0 when it counts;
/// on macOS, XSG_CAPTURE=&lt;png&gt; saves the window after the first frames (README screenshot) and exits, with 1 when there is
/// nothing to save (the screen must be on and unlocked).
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        MainView.EnsureTheme();
        var view = new MainView();
        var window = new Window { Title = "XSG", Width = 420, Height = 860, Content = view };
        // XSG_SHADER=1: the ShaderEffect probe the phones open from App.cs, as this window's content.
        if (Environment.GetEnvironmentVariable("XSG_SHADER") is { Length: > 0 })
            window.Content = XsgApp.ShaderProbe.CreateContent();
        // XSG_GLYPHS=1: the GlyphRun probe, as this window's content.
        if (Environment.GetEnvironmentVariable("XSG_GLYPHS") == "1")
            window.Content = XsgApp.GlyphProbe.CreatePanel();
        // XSG_MEDIA=1 or a file path: the sound and video probe, as this window's content.
        if (XsgApp.MediaProbe.Requested != null)
            window.Content = XsgApp.MediaProbe.CreatePanel();
        // XSG_WEB=1 or an address: a WebBrowser as the window's content (WebProbe.cs).
        if (XsgApp.WebProbe.Requested != null)
            window.Content = XsgApp.WebProbe.CreatePanel();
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
        if (OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("XSG_CAPTURE") is { Length: > 0 } capturePath)
        {
            window.ContentRendered += (_, _) =>
            {
                // Tap once (as in the mobile screenshots), let the GPU present a few frames, then save this process's own window.
                view.TapButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    System.IO.File.Delete(capturePath);
                    Console.WriteLine("capture=" + XsgAot.MacWindowCapture.Save(capturePath, window.Title));
                    exitCode = System.IO.File.Exists(capturePath) ? exitCode : 1;
                    window.Close();
                };
                timer.Start();
            };
        }
        // XSG_ANIM=1 (XSG_LOG_FILE=<path> keeps its lines, since a GUI process loses Console output): the animation probe the
        // phones open from App.cs.
        if (Environment.GetEnvironmentVariable("XSG_ANIM") == "1")
        {
            EventHandler? showProbe = null;
            showProbe = (_, _) => { window.ContentRendered -= showProbe; XsgApp.AnimationProbe.Show(window); };
            window.ContentRendered += showProbe;
        }
        // XSG_PRINT=1: the printing probe, as on the phones.
        if (Environment.GetEnvironmentVariable("XSG_PRINT") is { Length: > 0 })
        {
            EventHandler? showPrinting = null;
            showPrinting = (_, _) => { window.ContentRendered -= showPrinting; XsgApp.PrintProbe.Show(window); };
            window.ContentRendered += showPrinting;
        }
        // XSG_POPUP=1: the popup probe, as on the phones.
        if (Environment.GetEnvironmentVariable("XSG_POPUP") == "1")
        {
            EventHandler? showPopups = null;
            showPopups = (_, _) => { window.ContentRendered -= showPopups; XsgApp.PopupProbe.Show(window); };
            window.ContentRendered += showPopups;
        }
        app.Run(window);
        return exitCode;
    }
}
