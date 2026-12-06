#if IOS || ANDROID
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;

namespace XsgApp;

/// <summary>
/// Spike: calls MAUI Essentials from WPF buttons on the LibreWPF phone heads, with no MAUI host. iOS needs no init; on Android
/// LibreWPF.Sdk's generated activity calls Platform.Init and forwards the activity callbacks when Essentials is referenced.
/// Each button logs "[Xsg] essentials ..." so the run can be checked from the console.
/// </summary>
internal static class EssentialsProbe
{
    public static void Show(Window owner)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "MAUI Essentials", FontSize = 20, FontWeight = FontWeights.SemiBold });
        Add(panel, "Location permission", async () =>
        {
            var before = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            var after = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
            return $"permission {before} -> {after}";
        });
        Add(panel, "Share text", async () =>
        {
            await Share.Default.RequestAsync(new ShareTextRequest { Text = "Hello from LibreWPF", Title = "Share" });
            return "share returned";
        });
        Add(panel, "Open URL", async () =>
        {
            bool ok = await Launcher.Default.OpenAsync(new Uri("https://github.com/lextudio"));
            return $"launcher {ok}";
        });
        var close = new Button { Content = "Close", Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(close);
        var window = new Window { Title = "Essentials", Owner = owner, Width = 320, SizeToContent = SizeToContent.Height, Content = panel };
        close.Click += (_, _) => window.Close();
        window.Show();
    }

    private static void Add(StackPanel panel, string label, Func<Task<string>> action)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        button.Click += async (_, _) =>
        {
            Console.WriteLine($"[Xsg] essentials {label}: start");
            try { Console.WriteLine($"[Xsg] essentials {label}: " + await action()); }
            catch (Exception e) { Console.WriteLine($"[Xsg] essentials {label}: FAILED {e}"); }
        };
        panel.Children.Add(button);
    }
}
#endif
