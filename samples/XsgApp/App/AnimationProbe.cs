using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
// Android's global usings bring Android.Widget.ProgressBar too.
using ProgressBar = System.Windows.Controls.ProgressBar;

namespace XsgApp;

/// <summary>
/// XSG_ANIM=1 (iOS: SIMCTL_CHILD_XSG_ANIM=1; Android: adb shell setprop debug.mono.env XSG_ANIM=1): a card with a square that turns
/// for ever (a DoubleAnimation on a RotateTransform), a bar that fades in once (a Storyboard whose Completed is logged) and an
/// indeterminate ProgressBar (the theme's own Storyboard, started by its Indeterminate visual state). The angle and the progress
/// bar's visual state are logged once a second, so a stalled animation clock or a state that never starts shows. The desktop head
/// opens it too (Platforms/Desktop/Program.cs). With XSG_ANIM=page it is a page of its own (a window with no owner and no size),
/// not a floating window over the main page, so no backdrop draws the main page through a VisualBrush.
/// </summary>
internal static class AnimationProbe
{
    public static void Show(Window owner, bool asPage = false)
    {
        var rotation = new RotateTransform();
        var square = new Border
        {
            Width = 60, Height = 60, Margin = new Thickness(0, 0, 0, 16), HorizontalAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.FromRgb(0x5B, 0x3C, 0xF5)), RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = rotation,
        };
        rotation.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(2)) { RepeatBehavior = RepeatBehavior.Forever });

        var bar = new Border { Height = 12, Background = Brushes.SeaGreen, Opacity = 0, Margin = new Thickness(0, 0, 0, 16) };
        var fade = new Storyboard();
        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.5));
        Storyboard.SetTarget(fadeIn, bar);
        Storyboard.SetTargetProperty(fadeIn, new PropertyPath(UIElement.OpacityProperty));
        fade.Children.Add(fadeIn);
        long started = Environment.TickCount64;
        fade.Completed += (_, _) => Log($"[Xsg] Fade completed after {Environment.TickCount64 - started} ms, opacity={bar.Opacity:0.00}");

        var progress = new ProgressBar { IsIndeterminate = true, Height = 6 };

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        int ticks = 0;
        timer.Tick += (_, _) =>
        {
            Log($"[Xsg] Angle={rotation.Angle:0} bar opacity={bar.Opacity:0.00} {DescribeProgress(progress)}");
            if (++ticks == 6)
                timer.Stop();
        };

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Animation", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(square);
        panel.Children.Add(bar);
        panel.Children.Add(progress);
        var window = asPage
            ? new Window { Title = "Animation", Content = panel }
            : new Window { Title = "Animation", Owner = owner, Width = 300, SizeToContent = SizeToContent.Height, Content = panel };
        window.Loaded += (_, _) =>
        {
            started = Environment.TickCount64;
            fade.Begin();
            timer.Start();
        };
        window.Show();
    }

    // The desktop head loses Console output, so XSG_LOG_FILE names a file that gets the same lines.
    static void Log(string line)
    {
        Console.WriteLine(line);
        if (Environment.GetEnvironmentVariable("XSG_LOG_FILE") is { Length: > 0 } path)
            System.IO.File.AppendAllText(path, line + Environment.NewLine);
    }

    // The Fluent template slides a quarter-width "Animation" rectangle from its Indeterminate visual state.
    static string DescribeProgress(ProgressBar progress)
    {
        if (progress.Template?.FindName("Animation", progress) is not FrameworkElement animation)
            return "progress: no Animation part";
        var scale = (animation.RenderTransform as TransformGroup)?.Children[0] as ScaleTransform;
        var root = progress.Template.FindName("TemplateRoot", progress) as FrameworkElement;
        // An unnamed group or state (an XSG theme that lost x:Name) shows as "" and leaves no current state.
        string state = "no groups";
        if (root != null)
            foreach (VisualStateGroup group in VisualStateManager.GetVisualStateGroups(root))
                state = $"'{group.Name}'.{group.CurrentState?.Name ?? "(none)"}";
        return $"progress state={state} scaleX={scale?.ScaleX:0.00} origin={animation.RenderTransformOrigin.X:0.00} width={animation.ActualWidth:0}";
    }
}
