#if IOS || ANDROID
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace XsgApp;

/// <summary>
/// XSG_CACHE=1 (iOS: SIMCTL_CHILD_XSG_CACHE=1; Android: adb shell setprop debug.mono.env XSG_CACHE=1): the same text and
/// outline drawn directly and under a BitmapCache, one above the other. WPF renders a cache at the device DPI, so both
/// should be equally sharp; a cache rendered at 1x and scaled up shows as softer text in the second row.
/// </summary>
internal static class CacheProbe
{
    public static void Show(Window owner)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "BitmapCache", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(Sample("Direct", null));
        panel.Children.Add(Sample("BitmapCache", new BitmapCache()));
        panel.Children.Add(Sample("RenderAtScale 0.2", new BitmapCache { RenderAtScale = 0.2 }));
        new Window { Title = "BitmapCache", Owner = owner, Width = 340, SizeToContent = SizeToContent.Height, Content = panel }.Show();
    }

    private static Border Sample(string label, CacheMode? cache) => new()
    {
        CacheMode = cache,
        Margin = new Thickness(0, 0, 0, 8),
        Padding = new Thickness(10, 6, 10, 6),
        BorderThickness = new Thickness(1),
        BorderBrush = Brushes.Gray,
        Child = new TextBlock { Text = label + ": The quick brown fox", FontSize = 14 },
    };
}
#endif
