using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace FramePacing;

/// <summary>An animated window must draw once for each refresh of its display, and a window at rest must not draw. See README.md.</summary>
internal static class Program
{
    // A busy machine loses some refreshes. A timer instead of the display's beat reaches 52% at 120 Hz.
    // The software renderer of linux.sh loses more.
    private static readonly double LeastShare = OperatingSystem.IsMacOS() ? 0.8 : 0.65;
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Watched = TimeSpan.FromSeconds(3);
    private static readonly FrameLog s_log = new();
    private static int s_failures;

    [STAThread]
    private static int Main()
    {
        if (Display.All().Count == 0)
        {
            Console.WriteLine("SKIP: only macOS and Wayland follow the display so far.");
            return 0;
        }

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Startup += async (_, _) =>
        {
            try
            {
                await Run();
            }
            catch (Exception exception)
            {
                Check("no exception", false, exception.ToString());
            }

            application.Shutdown();
        };
        application.Run();
        Console.WriteLine(s_failures == 0 ? "ALL PASSED" : $"{s_failures} FAILED");
        return s_failures;
    }

    private static async Task Run()
    {
        foreach (var display in Display.All())
        {
            var window = Show(display, animated: true);
            await Task.Delay(Settle);
            Follows($"one animated window on a {display.Hertz:0} Hz display", await s_log.Watch(Watched), display.Hertz);
            window.Close();
        }

        var fastest = Display.All().MaxBy(display => display.Hertz)!;
        var animated = Show(fastest, animated: true);
        var resting = Show(fastest, animated: false);
        await Task.Delay(Settle);
        var frames = await s_log.Watch(Watched);
        Check("a window at rest draws nothing while another one is animated", frames.Select(frame => frame.Window).Distinct().Count() == 1,
            string.Join(", ", frames.GroupBy(frame => frame.Window).Select(window => $"{window.Count()} frames")));
        resting.Close();

        // A dialog blocks its caller, not the animation of the window below it.
        var dialog = new Window { Width = 200, Height = 120, Owner = animated, Content = new TextBlock { Text = "Dialog" }, ShowActivated = false };
        dialog.ContentRendered += async (_, _) =>
        {
            await Task.Delay(Settle);
            Follows("an animated window under a modal dialog", await s_log.Watch(Watched), fastest.Hertz);
            dialog.Close();
        };
        dialog.ShowDialog();

        await Dialogs.Run(animated, s_log, Check);

        ((Rectangle)animated.Content).RenderTransform.BeginAnimation(RotateTransform.AngleProperty, null);
        await Task.Delay(Settle);
        frames = await s_log.Watch(TimeSpan.FromSeconds(1.5));
        Check("nothing is drawn after the animation has ended", frames.Count == 0, $"{frames.Count} frames");
        animated.Close();
    }

    private static Window Show(Display display, bool animated)
    {
        var shape = new Rectangle
        {
            Width = 120, Height = 120, Fill = Brushes.SteelBlue, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(),
        };
        var window = new Window
        {
            Title = "Frame pacing", Width = 360, Height = 260, Content = shape, ShowActivated = false,
            Left = display.Left + (display.Width - 360) / 2 + (animated ? 0 : 380), Top = display.Top + (display.Height - 260) / 2,
        };
        window.Show();
        if (animated)
        {
            shape.RenderTransform.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromSeconds(3)) { RepeatBehavior = RepeatBehavior.Forever });
        }

        return window;
    }

    /// <summary>One window's frames against the rate that the system gives for the display.</summary>
    private static void Follows(string name, List<Frame> frames, double hertz)
    {
        var window = frames.GroupBy(frame => frame.Window).OrderByDescending(group => group.Count()).FirstOrDefault()?.ToList() ?? [];
        var seconds = window.Count < 2 ? Watched.TotalSeconds : Stopwatch.GetElapsedTime(window[0].Time, window[^1].Time).TotalSeconds;
        var rate = Math.Max(0, window.Count - 1) / seconds;
        var known = window.Where(frame => frame.Period > 0).ToList();
        var measured = known.Count == 0 ? 0 : (double)Stopwatch.Frequency / known[^1].Period;
        var shared = known.Zip(known.Skip(1)).Count(pair => pair.First.Refresh == pair.Second.Refresh);
        var facts = $"{rate:0} frames per second, display {measured:0.#} Hz, {shared} sharing a refresh";
        Check(name + ": the display gives the beat", known.Count > window.Count * 0.9 && Math.Abs(measured - hertz) < hertz * 0.05, facts);
        Check(name + ": nearly every refresh gets a frame", rate >= hertz * LeastShare, facts);
        Check(name + ": no refresh gets two", shared <= window.Count * 0.02 && rate <= hertz * 1.05, facts);
    }

    private static void Check(string name, bool passed, string facts)
    {
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name} -> {facts}");
        s_failures += passed ? 0 : 1;
    }
}
