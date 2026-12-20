using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PhoneHello;

/// <summary>The application, written as on the desktop: OnStartup shows the main window.</summary>
public sealed class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        int clicks = 0;
        var label = new TextBlock { Text = "Hello from OpenAvalon", FontSize = 22, Margin = new Thickness(0, 0, 0, 16) };
        var button = new Button { Content = "Tap me", Padding = new Thickness(24, 10, 24, 10), HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) =>
        {
            clicks++;
            label.Text = $"Tapped {clicks} time(s)";
            Console.WriteLine($"PHONEHELLO clicks={clicks}");
        };
        var platform = new TextBlock
        {
            Text = OperatingSystem.IsIOS() ? "iOS" : OperatingSystem.IsAndroid() ? "Android" : OperatingSystem.IsBrowser() ? "Browser" : "Desktop",
            Foreground = Brushes.Gray,
            Margin = new Thickness(0, 16, 0, 0),
        };
        var window = new Window
        {
            Title = "PhoneHello",
            Width = 480,
            Height = 320,
            Content = new StackPanel { Margin = new Thickness(32), Children = { label, button, platform } },
        };
        window.ContentRendered += (_, _) =>
        {
            Console.WriteLine($"PHONEHELLO rendered {window.ActualWidth}x{window.ActualHeight}");
            if (Environment.GetEnvironmentVariable("PHONEHELLO_EXIT_AFTER_MS") is { } delay && int.TryParse(delay, out int ms))
            {
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                timer.Tick += (_, _) => { timer.Stop(); Shutdown(); };
                timer.Start();
            }
        };
        MainWindow = window;
        window.Show();
    }
}
