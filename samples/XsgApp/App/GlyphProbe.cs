using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace XsgApp;

/// <summary>
/// XSG_GLYPHS=1 (iOS: SIMCTL_CHILD_XSG_GLYPHS=1; Android: adb shell setprop debug.mono.env XSG_GLYPHS=1; desktop: the window's
/// content): a GlyphRun built by app code from a GlyphTypeface, drawn as a DrawingImage and through a DrawingBrush. Such a run
/// carries no ProGPU font of its own (text layout attaches one to the runs it positions), so ProGPU.Wpf resolves its font from
/// the GlyphTypeface's URI and family names.
/// </summary>
internal static class GlyphProbe
{
    public static void Show(Window owner)
    {
#if IOS
        ObjCRuntime.Runtime.MarshalManagedException += (_, e) => Console.WriteLine("[Xsg] managed exception: " + e.Exception);
#endif
        new Window { Title = "GlyphRun", Owner = owner, Width = 340, SizeToContent = SizeToContent.Height, Content = CreatePanel() }.Show();
    }

    public static FrameworkElement CreatePanel()
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "App-built GlyphRun", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        foreach (var family in new[] { "Segoe UI", "Courier New" })
        {
            var typeface = new Typeface(new FontFamily(family), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            if (!typeface.TryGetGlyphTypeface(out var glyphTypeface))
            {
                panel.Children.Add(new TextBlock { Text = family + ": no GlyphTypeface" });
                continue;
            }
            Console.WriteLine($"[Xsg] glyphs {family}: uri={glyphTypeface.FontUri}");
            var drawing = new GlyphRunDrawing(Brushes.Black, CreateRun(glyphTypeface, family + " glyphs", 22));
            panel.Children.Add(new TextBlock { Text = family + " (DrawingImage)" });
            panel.Children.Add(new Image { Source = new DrawingImage(drawing), Height = 32, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) });
            panel.Children.Add(new TextBlock { Text = family + " (DrawingBrush)" });
            panel.Children.Add(new Border { Height = 32, Margin = new Thickness(0, 0, 0, 8), Background = new DrawingBrush(drawing) { Stretch = Stretch.Uniform, AlignmentX = AlignmentX.Left } });
        }
        return panel;
    }

    private static GlyphRun CreateRun(GlyphTypeface typeface, string text, double size)
    {
        var indices = new ushort[text.Length];
        var advances = new double[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            typeface.CharacterToGlyphMap.TryGetValue(text[i], out indices[i]);
            advances[i] = typeface.AdvanceWidths[indices[i]] * size;
        }
        return new GlyphRun(typeface, 0, false, size, 1.0f, indices, new Point(0, size), advances,
            null, null, null, null, null, null);
    }
}
