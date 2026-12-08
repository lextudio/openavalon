#if IOS || ANDROID
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace XsgApp;

/// <summary>
/// XSG_TOUCH=1 (iOS: SIMCTL_CHILD_XSG_TOUCH=1; Android: adb shell setprop debug.mono.env XSG_TOUCH=1): a card with a tile that
/// takes manipulations (drag, pinch, rotate with two fingers) and a panning list of buttons (PanningMode VerticalOnly: a tap
/// clicks a row, a drag scrolls without clicking); touch, manipulation, click and scroll events are logged. Until a package
/// carries them, it needs LibreWPF cd58cb162 (its PresentationCore and SDK files) and 9ed80456d (SDK files) patched into the
/// private package folder.
/// </summary>
internal static class TouchProbe
{
    public static void Show(Window owner)
    {
        var tile = new Border
        {
            Width = 120, Height = 120, CornerRadius = new CornerRadius(16), IsManipulationEnabled = true,
            Background = new SolidColorBrush(Color.FromRgb(0x5B, 0x3C, 0xF5)),
            RenderTransform = new MatrixTransform(), Child = new TextBlock
            {
                Text = "Pinch me", Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var canvas = new Canvas { Height = 250, ClipToBounds = true, Background = Brushes.Transparent };
        Canvas.SetLeft(tile, 90);
        Canvas.SetTop(tile, 140);
        canvas.Children.Add(tile);
        canvas.TouchDown += (_, e) => Console.WriteLine($"[Xsg] TouchDown id={e.TouchDevice.Id} at={e.GetTouchPoint(canvas).Position}");
        canvas.TouchUp += (_, e) => Console.WriteLine($"[Xsg] TouchUp id={e.TouchDevice.Id}");
        tile.ManipulationStarting += (_, e) => { e.ManipulationContainer = canvas; Console.WriteLine("[Xsg] ManipulationStarting"); };
        tile.ManipulationDelta += (_, e) =>
        {
            var transform = (MatrixTransform)tile.RenderTransform;
            Matrix m = transform.Matrix;
            Point center = e.ManipulationOrigin;
            m.RotateAt(e.DeltaManipulation.Rotation, center.X, center.Y);
            m.ScaleAt(e.DeltaManipulation.Scale.X, e.DeltaManipulation.Scale.Y, center.X, center.Y);
            m.Translate(e.DeltaManipulation.Translation.X, e.DeltaManipulation.Translation.Y);
            transform.Matrix = m;
            Console.WriteLine($"[Xsg] ManipulationDelta manipulators={e.Manipulators.Count()} scale={e.CumulativeManipulation.Scale.X:0.00} " +
                $"rotation={e.CumulativeManipulation.Rotation:0} translation={e.CumulativeManipulation.Translation.X:0},{e.CumulativeManipulation.Translation.Y:0}");
        };
        tile.ManipulationCompleted += (_, e) => Console.WriteLine($"[Xsg] ManipulationCompleted scale={e.TotalManipulation.Scale.X:0.00}");

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Touch", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(canvas);
        var rows = new StackPanel();
        for (int i = 0; i < 40; i++)
        {
            var row = new System.Windows.Controls.Button { Content = "Row " + i, Height = 30 };
            int n = i;
            row.Click += (_, _) => Console.WriteLine($"[Xsg] Click row {n}");
            rows.Children.Add(row);
        }
        var list = new ScrollViewer { Height = 150, PanningMode = PanningMode.VerticalOnly, Content = rows };
        list.ScrollChanged += (_, e) =>
        {
            if (e.VerticalChange != 0)
                Console.WriteLine($"[Xsg] List offset={list.VerticalOffset:0}");
        };
        // The ScrollViewer handles its manipulation events itself: listen to handled ones too.
        list.AddHandler(UIElement.ManipulationInertiaStartingEvent, new EventHandler<ManipulationInertiaStartingEventArgs>((_, e) =>
            Console.WriteLine($"[Xsg] List inertia velocity={e.InitialVelocities.LinearVelocity.Y:0.000}")), handledEventsToo: true);
        panel.Children.Add(list);
        new Window { Title = "Touch", Owner = owner, Width = 340, SizeToContent = SizeToContent.Height, Content = panel }.Show();
    }
}
#endif
