using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LibreWPF.Hosting;
using ProGPU.Backend;
using Silk.NET.WebGPU;

namespace SurfaceHost;

/// <summary>An element that draws its own text, reduced to what the host does with it.</summary>
internal sealed class Editor : FrameworkElement, LeXtudio.UI.Text.Core.ICoreTextCompositionTarget
{
    private string _text = "";

    /// <summary>For each call, the text at that time and the length.</summary>
    public string Seen { get; set; } = "";

    public void SetComposition(int length) => Seen += $"{(Seen.Length > 0 ? " " : "")}{_text}:{length}";

    protected override void OnTextInput(System.Windows.Input.TextCompositionEventArgs e)
    {
        _text += e.Text;
        e.Handled = true;
    }

    protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Back || _text.Length == 0) return;
        _text = _text[..^1];
        e.Handled = true;
    }
}

internal static class Program
{
    private const uint Width = 640, Height = 240;

    [STAThread]
    private static int Main()
    {
        int failures = 0;
        void Check(bool condition, string what)
        {
            Console.WriteLine($"SURFACEHOST {(condition ? "PASS" : "FAIL")} {what}");
            if (!condition) failures++;
        }

        System.Windows.Media.ProGPU.ProGpuWpfNativeMediaServices.Initialize();
        using var context = new WgpuContext();
        context.Initialize(null);
        // As the heads do: the host comes before the application and takes its windows.
        using var host = new LibreWpfSurfaceHost(context, TextureFormat.Rgba8Unorm);
        host.Resize(Width, Height, 1);
        LibreWpfWindowRouter.SetKeyHost(host);
        host.SetActive(true);
        _ = new Application();

        string? hit = null;
        var canvas = new Canvas { Background = Brushes.White };
        canvas.MouseLeftButtonDown += (_, _) => hit ??= "canvas";
        // A disk with a bite, and a square under two round clips that lie over each other.
        var shape = new System.Windows.Shapes.Path
        {
            Fill = Brushes.SteelBlue,
            Data = new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(new Point(100, 100), 80, 80), new EllipseGeometry(new Point(160, 100), 50, 50)),
        };
        shape.MouseLeftButtonDown += (_, _) => hit ??= "shape";
        var square = new Border { Width = 200, Height = 200, Background = Brushes.Red, Clip = new EllipseGeometry(new Point(140, 100), 90, 90) };
        square.MouseLeftButtonDown += (_, _) => hit ??= "square";
        var clip = new Border { Child = square, Width = 200, Height = 200, Clip = new EllipseGeometry(new Point(60, 100), 90, 90) };
        Canvas.SetLeft(clip, 300);
        canvas.Children.Add(shape);
        canvas.Children.Add(clip);

        new Window { Content = canvas }.Show();
        using var texture = new GpuTexture(context, Width, Height, TextureFormat.Rgba8Unorm,
            TextureUsage.RenderAttachment | TextureUsage.CopySrc | TextureUsage.TextureBinding, "SurfaceHost");

        // A page cannot wait for the GPU, which the index needs for combined shapes and clips; input does not ask it.
        Check(!host.Target.Compositor.Options.EnableGpuHitTesting, "no GPU hit-test index is built");
        Check(host.Target.Compositor.Options.EnableIncrementalScenePages, "a frame compiles only what changed");

        Render();
        Click(60, 100, "shape");
        Click(140, 100, "canvas");
        Click(400, 100, "square");
        Click(320, 100, "canvas");
        Click(470, 100, "canvas");
        Click(600, 200, "canvas");

        Check(Pixel(400, 100) == (255, 0, 0), "the clipped square is drawn");
        Check(Pixel(320, 100) == (255, 255, 255), "nothing is drawn outside of the clips");
        square.Background = Brushes.Lime;
        Render();
        Check(Pixel(400, 100) == (0, 255, 0), "a changed element is drawn again");

        // A finger can be lifted further than its last reported move, and a drag ends where it was lifted.
        Point released = default;
        canvas.MouseLeftButtonUp += (_, e) => released = e.GetPosition(canvas);
        host.PointerDown(600, 200);
        host.PointerMove(580, 190);
        host.PointerUp(500, 150);
        LibreWpfSurfaceHost.PumpDispatcher();
        Check(released == new Point(500, 150), $"the button goes up where the finger was lifted, at 500,150 (got {released})");

        // A code editor shows itself what an input method composes; the host tells it how much, after each change.
        var editor = new Editor { Width = 100, Height = 40, Focusable = true };
        var other = new TextBox { Width = 100 };
        canvas.Children.Add(editor);
        canvas.Children.Add(other);
        editor.Focus();
        host.ReplaceComposition("", "ni");
        host.ReplaceComposition("ni", "nih");
        host.ReplaceComposition("nih", "\u4f60\u597d");
        host.SetCompositionBeforeCaret(0);
        CheckEditor("ni:2 nih:3 \u4f60\u597d:2 \u4f60\u597d:0", "the editor learns the length of the composition, and that it ended");
        host.ReplaceComposition("", "a");
        host.ReplaceComposition("a", "");
        CheckEditor("\u4f60\u597da:1 \u4f60\u597d:0", "a dropped composition has no length");
        host.ReplaceComposition("", "b");
        other.Focus();
        host.UpdateTextInput();
        host.SetCompositionBeforeCaret(0);
        CheckEditor("\u4f60\u597db:1 \u4f60\u597db:0", "a composition ends once when the focus leaves");

        // A dialog is a card without a title bar, so the card shows the title.
        var content = new Border { Width = 200, Height = 60, Background = Brushes.Orange };
        var dialog = new Window { Owner = Application.Current.MainWindow, Title = "Save?", Content = content, SizeToContent = SizeToContent.WidthAndHeight };
        dialog.Show();
        Render();
        TextBlock? title = Descendants(dialog).OfType<TextBlock>().FirstOrDefault(text => text.Text == "Save?");
        Check(title is { IsVisible: true, ActualHeight: > 10 }, "the card of a dialog shows its title");
        double top = content.TranslatePoint(default, title ?? (UIElement)dialog).Y;
        Check(top >= title?.ActualHeight && top + title.Margin.Top <= 32, $"above its content, not higher than 32 (content at {top})");
        dialog.Title = "";
        Render();
        Check(title is { IsVisible: false }, "a dialog without a title has no room for one");
        dialog.Close();

        ScaledSurface();

        Console.WriteLine(failures == 0 ? "SURFACEHOST ALL PASSED" : $"SURFACEHOST {failures} FAILED");
        return failures;

        // On a phone the device scale belongs to the window's source, as on the desktop: nothing in the visual tree shows it.
        void ScaledSurface()
        {
            const double Scale = 2;
            host.Resize(Width, Height, Scale);
            var grid = new Grid { Background = Brushes.White };
            foreach (double width in new double[] { 100, 10, 210 })
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
            var left = new Border { Background = Brushes.Red };
            var splitter = new GridSplitter
            {
                Width = 10, Background = Brushes.Blue, HorizontalAlignment = HorizontalAlignment.Center, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            };
            Grid.SetColumn(splitter, 1);
            var combo = new ComboBox { Width = 80, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            combo.Items.Add(new ComboBoxItem { Content = "one", Height = 20 });
            Grid.SetColumn(combo, 2);
            var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, PlacementTarget = combo };
            menu.Items.Add(new MenuItem { Header = "one" });
            grid.Children.Add(left);
            grid.Children.Add(splitter);
            grid.Children.Add(combo);
            var box = new TextBox { Text = "text", Width = 80, Height = 20, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            Grid.SetColumn(box, 2);
            grid.Children.Add(box);
            var window = new Window { Content = grid };
            window.Show();
            Render();

            Check(window.ActualWidth == Width / Scale && window.ActualHeight == Height / Scale,
                $"at scale 2 the window is measured in units (got {window.ActualWidth}x{window.ActualHeight})");
            Point inWindow = splitter.TransformToAncestor(window).Transform(default);
            Check(inWindow == new Point(100, 0), $"the splitter is 100 units from the edge of the window (got {inWindow})");
            Check(splitter.PointToScreen(default) == new Point(200, 0), $"and 200 pixels from the edge of the surface (got {splitter.PointToScreen(default)})");
            Matrix toDevice = PresentationSource.FromVisual(window)!.CompositionTarget!.TransformToDevice;
            Check(toDevice.M11 == Scale && VisualTreeHelper.GetDpi(window).DpiScaleX == Scale, $"the source has the device scale (got {toDevice.M11})");
            Check(Pixel(190, 100) == (255, 0, 0) && Pixel(210, 100) == (0, 0, 255) && Pixel(230, 100) == (255, 255, 255), "it is drawn at the device scale");

            // The finger moves 100 pixels, which is 50 units.
            Drag(210, 100, 310, 100);
            Check(left.ActualWidth == 150, $"the splitter follows the finger (the column is {left.ActualWidth} wide, expected 150)");
            Check(Pixel(290, 100) == (255, 0, 0) && Pixel(310, 100) == (0, 0, 255), "and is drawn under it");
            Drag(310, 100, 210, 100);

            combo.IsDropDownOpen = true;
            Render();
            CheckPopup(host.Popups.Single(popup => popup.Visible), "the drop-down");
            combo.IsDropDownOpen = false;
            Render();
            menu.IsOpen = true;
            Render();
            CheckPopup(host.Popups.Single(popup => popup.Visible), "the context menu");
            menu.IsOpen = false;
            combo.VerticalAlignment = VerticalAlignment.Bottom;
            combo.IsDropDownOpen = true;
            Render();
            HostedPopup above = host.Popups.Single(popup => popup.Visible);
            Check(Math.Abs(above.Y + above.Height * above.Scale - 200) <= 4, $"a drop-down without room below ends above its box, at 200 (got {above.Y + above.Height * above.Scale})");
            combo.IsDropDownOpen = false;
            Render();

            // The platform is told in pixels where the caret is.
            Drag(620, 20, 620, 20);
            host.UpdateTextInput();
            Check(box.IsKeyboardFocused && host.TextInputCaretRect() is { X: > 480 and < 640, Y: >= 0 and < 20, Height: > 15 and < 40 },
                $"a tap gives the text box the caret (got {host.TextInputCaretRect()})");
            box.SelectAll();
            Render();

            // As on Windows, Left and Top are in units and a point on the screen is in pixels.
            var placed = new Window
            {
                WindowStyle = WindowStyle.None, ShowActivated = false, Left = 120, Top = 40, Width = 60, Height = 50, Background = Brushes.Lime,
            };
            placed.Show();
            Render();
            Check(placed.PointToScreen(default) == new Point(240, 80), $"a placed window is at its Left and Top (got {placed.PointToScreen(default)})");
            Check(Pixel(238, 100) != (0, 255, 0) && Pixel(242, 100) == (0, 255, 0) && Pixel(358, 178) == (0, 255, 0) && Pixel(362, 178) != (0, 255, 0),
                "and drawn there at its size");
            placed.MouseLeftButtonDown += (_, _) => placed.DragMove();
            Drag(260, 100, 360, 120);
            Check(placed.Left == 170 && placed.Top == 50 && Pixel(342, 110) == (0, 255, 0) && Pixel(338, 110) != (0, 255, 0),
                $"a window that is dragged by 100,20 pixels moves by 50,10 units (got {placed.Left},{placed.Top})");
            placed.Close();

            var dialog = new Window { Owner = window, Width = 100, Height = 60, Background = Brushes.Lime, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            dialog.Show();
            Render();
            Check(Pixel(320, 120) == (0, 255, 0) && Pixel(222, 120) == (0, 255, 0) && Pixel(218, 120) != (0, 255, 0), "a dialog is centred at its size");
            Check(Pixel(100, 120) is ( > 100 and < 200, 0, 0) && Pixel(210, 20) is (0, 0, > 100 and < 200), "over the dimmed window, which is where it was");
            dialog.Close();

            // The scale changes while a window is shown: a page is zoomed, or a window goes to another display.
            host.Resize(Width, Height, 1);
            Render();
            Check(window.ActualWidth == Width && Pixel(90, 100) == (255, 0, 0) && Pixel(105, 100) == (0, 0, 255), "another device scale is taken over");
            window.Close();
        }

        void CheckPopup(HostedPopup popup, string what)
        {
            var root = (FrameworkElement)popup.Source.RootVisual!;
            Check(popup.Scale == 2 && Math.Abs(popup.X - 220) <= 4 && Math.Abs(popup.Y - 40) <= 4,
                $"{what} is below its box, at 220,40 (got {popup.X},{popup.Y} at scale {popup.Scale})");
            Check(Math.Abs(popup.Width - root.ActualWidth) <= 1 && popup.Width is > 20 and < 200, $"and has its size in units (got {popup.Width}x{popup.Height})");
        }

        void Drag(double x, double y, double toX, double toY)
        {
            host.PointerDown(x, y);
            LibreWpfSurfaceHost.PumpDispatcher();
            for (int i = 1; i <= 4; i++)
            {
                host.PointerMove(x + (toX - x) * i / 4, y + (toY - y) * i / 4);
                Render();
            }
            host.PointerUp(toX, toY);
            Render();
        }

        // What a head does for each frame of the display.
        void CheckEditor(string expected, string what)
        {
            Check(editor.Seen == expected, $"{what} (got {editor.Seen})");
            editor.Seen = "";
        }

        static IEnumerable<DependencyObject> Descendants(DependencyObject parent) =>
            Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => VisualTreeHelper.GetChild(parent, i))
                .SelectMany(child => Descendants(child).Prepend(child));

        unsafe void Render()
        {
            LibreWpfSurfaceHost.PumpDispatcher();
            if (host.NeedsRender) host.Render(texture.ViewPtr);
        }

        void Click(double x, double y, string expected)
        {
            hit = null;
            host.PointerDown(x, y);
            LibreWpfSurfaceHost.PumpDispatcher();
            host.PointerUp(x, y);
            LibreWpfSurfaceHost.PumpDispatcher();
            Check(hit == expected, $"a click at {x},{y} reaches the {expected} (got {hit ?? "nothing"})");
        }

        (byte, byte, byte) Pixel(int x, int y)
        {
            byte[] pixels = texture.ReadPixels();
            int i = (y * (int)Width + x) * 4;
            return (pixels[i], pixels[i + 1], pixels[i + 2]);
        }
    }
}
