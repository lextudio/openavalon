#if IOS || ANDROID
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace XsgApp;

/// <summary>
/// XSG_SEAMS=1 (iOS: SIMCTL_CHILD_XSG_SEAMS=1, or devicectl --environment-variables; Android: adb shell setprop
/// debug.mono.env XSG_SEAMS=1): a full-screen window of borders whose backgrounds ProGPU triangulates (rounded on two
/// corners only, with a gradient border brush, so Border takes its geometry path). Each background is half-transparent
/// white on black, so the interior is a flat 50% grey: a pixel no triangle covered shows black and a pixel two triangles
/// covered shows lighter grey, which a scan of a screenshot for isolated non-grey pixels inside the grey finds.
/// </summary>
internal static class SeamsProbe
{
    public static void Show()
    {
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(Create(320, new CornerRadius(48, 0, 48, 0)));
        panel.Children.Add(Create(25, new CornerRadius(4, 0, 4, 0)));
        panel.Children.Add(Create(60, new CornerRadius(0, 30, 0, 30)));
        var window = new Window { Title = "Seams", Background = Brushes.Black, Content = panel };
        window.Show();
    }

    private static Border Create(double height, CornerRadius radius) => new()
    {
        Height = height,
        Margin = new Thickness(0, 0, 0, 24),
        CornerRadius = radius,
        BorderThickness = new Thickness(2),
        BorderBrush = new LinearGradientBrush(Color.FromArgb(0x80, 0x80, 0xC0, 0xFF), Color.FromArgb(0x80, 0xFF, 0x80, 0x40), 90),
        Background = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)),
    };
}
#endif
