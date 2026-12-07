#if IOS || ANDROID
using System.Windows;
using System.Windows.Controls;
using LibreWPF.Hosting;
// Android's global usings bring Android.Widget.Button and Android.App.Application in too.
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;

namespace XsgApp;

/// <summary>
/// XSG_SCENES=1 (iOS: SIMCTL_CHILD_XSG_SCENES=1): three seconds in, opens a second window marked
/// <see cref="PlatformWindows.OpensNewSceneProperty"/>. On an iPad (Info.plist allows multiple scenes) it opens in a scene of
/// its own; elsewhere it is shown over the main window. The window counts taps, has a text box for the keyboard, opens
/// another such window and closes itself. Its activation and closing are logged.
/// </summary>
internal static class ScenesProbe
{
    private static int s_count;

    public static void Schedule()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) => { timer.Stop(); Open(); };
        timer.Start();
    }

    private static void Open()
    {
        string name = "Scene window " + ++s_count;
        int taps = 0;
        var count = new TextBlock { Text = "Taps: 0", FontSize = 18, Margin = new Thickness(0, 0, 0, 12) };
        var tap = new Button { Content = "Tap", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 0, 8) };
        tap.Click += (_, _) =>
        {
            count.Text = "Taps: " + ++taps;
            Console.WriteLine($"[Xsg] {name} taps={taps}");
        };
        var note = new TextBox { Margin = new Thickness(0, 0, 0, 8) };
        note.TextChanged += (_, _) => Console.WriteLine($"[Xsg] {name} text={note.Text}");
        var another = new Button { Content = "Open another window", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 0, 8) };
        another.Click += (_, _) => Open();
        var close = new Button { Content = "Close", Padding = new Thickness(12, 6, 12, 6) };

        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = name, FontSize = 28, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(count);
        panel.Children.Add(tap);
        panel.Children.Add(note);
        panel.Children.Add(another);
        panel.Children.Add(close);

        var window = new Window { Title = name, Content = panel };
        window.SetResourceReference(Control.BackgroundProperty, "ApplicationBackgroundBrush");
        if (Application.Current?.MainWindow is { } main)
            window.FontSize = main.FontSize;
        PlatformWindows.SetOpensNewScene(window, true);
        close.Click += (_, _) => window.Close();
        window.Activated += (_, _) => Console.WriteLine($"[Xsg] {name} Activated");
        window.Deactivated += (_, _) => Console.WriteLine($"[Xsg] {name} Deactivated");
        window.Closed += (_, _) => Console.WriteLine($"[Xsg] {name} Closed");
        Console.WriteLine($"[Xsg] {name} Show");
        window.Show();
    }
}
#endif
