using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace XsgApp;

/// <summary>
/// Printing (XSG_PRINT=1): a window with a button for each way: the window's own content, a document of several pages, one in
/// landscape, and a picture of the content (RenderTargetBitmap), which is what printing is made of outside Windows.
/// </summary>
internal static class PrintProbe
{
    internal static void Show(Window owner)
    {
        var panel = new StackPanel { Margin = new Thickness(12) };
        var picture = new Image { Height = 200, Margin = new Thickness(0, 12, 0, 0) };
        var sample = new Border
        {
            Background = Brushes.White,
            BorderBrush = Brushes.SteelBlue,
            BorderThickness = new Thickness(2),
            Padding = new Thickness(12),
            Child = new TextBlock { Text = "Invoice 42: äöü 打印", FontSize = 20, Foreground = Brushes.Black },
        };
        panel.Children.Add(sample);
        Add("Picture", () =>
        {
            var bitmap = new RenderTargetBitmap((int)(sample.ActualWidth * 2), (int)(sample.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(sample);
            picture.Source = bitmap;
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            int drawn = 0;
            for (int i = 3; i < pixels.Length; i += 4) drawn += pixels[i] == 0 ? 0 : 1;
            return $"{bitmap.PixelWidth}x{bitmap.PixelHeight}, {drawn} pixels drawn";
        });
        Add("Print visual", () => Print(dialog => dialog.PrintVisual(CreatePage(dialog), "XSG visual")));
        Add("Print document", () => Print(dialog => dialog.PrintDocument(CreateDocument(dialog), "XSG document")));
        Add("Print landscape", () => Print(dialog =>
        {
            dialog.PrintTicket.PageOrientation = System.Printing.PageOrientation.Landscape;
            dialog.PrintVisual(CreatePage(dialog), "XSG landscape");
        }));
        Add("Print two", () => Print(dialog =>
        {
            dialog.PrintVisual(CreatePage(dialog), "XSG first");
            dialog.PrintDocument(CreateDocument(dialog), "XSG second");
        }));
        panel.Children.Add(picture);
        new Window { Title = "Printing", Owner = owner, Width = 360, Height = 520, Content = new ScrollViewer { Content = panel } }.Show();

        void Add(string name, Func<string> action)
        {
            var button = new System.Windows.Controls.Button { Content = name, Margin = new Thickness(0, 12, 0, 0) };
            button.Click += (_, _) =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                try { Log($"{name}: {action()} in {watch.ElapsedMilliseconds} ms"); }
                catch (Exception e) { Log($"{name}: {e}"); }
            };
            panel.Children.Add(button);
        }
    }

    private static string Print(Action<PrintDialog> print)
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return "ShowDialog false";
        print(dialog);
        return $"{dialog.PrintQueue?.Name}, {dialog.PrintableAreaWidth:0}x{dialog.PrintableAreaHeight:0}";
    }

    // Not shown anywhere, so not laid out yet: as many applications do.
    private static Border CreatePage(PrintDialog dialog) => new()
    {
        Width = dialog.PrintableAreaWidth,
        Height = dialog.PrintableAreaHeight,
        Padding = new Thickness(48),
        Child = new Border
        {
            BorderBrush = Brushes.Red,
            BorderThickness = new Thickness(4),
            Child = new TextBlock { Text = "One page", FontSize = 48, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        },
    };

    private static DocumentPaginator CreateDocument(PrintDialog dialog)
    {
        var document = new FlowDocument { PagePadding = new Thickness(72), ColumnWidth = double.PositiveInfinity, FontSize = 16 };
        document.Blocks.Add(new Paragraph(new Run("A document of several pages")) { FontSize = 28, FontWeight = FontWeights.Bold });
        for (int i = 1; i <= 60; i++)
            document.Blocks.Add(new Paragraph(new Run($"Paragraph {i}: printing a flow document gives as many pages as its text needs on the chosen paper.")));
        DocumentPaginator paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
        paginator.PageSize = new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
        return paginator;
    }

    private static void Log(string text) => Console.WriteLine("[Xsg] controls: print " + text);
}
