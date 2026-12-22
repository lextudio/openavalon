using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FramePacing;

/// <summary>
/// Opens a modal dialog from every kind of code that an application may open one from. Where the dialog was opened decides what
/// waits below it: a queue, a render pass or a timer of the framework. The window below must stay alive in each case.
/// </summary>
internal static class Dialogs
{
    // Far below the display's rate: these checks look for a standstill. Program.Follows measures the rate.
    private const double Alive = 20;
    private static readonly TimeSpan Watched = TimeSpan.FromSeconds(1);

    public static async Task Run(Window owner, FrameLog log, Action<string, bool, string> check)
    {
        var dispatcher = owner.Dispatcher;
        foreach (var priority in new[] { DispatcherPriority.Send, DispatcherPriority.Render, DispatcherPriority.Input, DispatcherPriority.Background })
            await Open($"BeginInvoke({priority})", show => dispatcher.BeginInvoke(priority, show));

        await Open("a DispatcherTimer", show =>
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            timer.Tick += (_, _) => { timer.Stop(); show(); };
            timer.Start();
        });
        await Open("CompositionTarget.Rendering", show =>
        {
            void Rendering(object? sender, EventArgs e) { CompositionTarget.Rendering -= Rendering; show(); }
            CompositionTarget.Rendering += Rendering;
        });
        await Open("an animation's Completed", show =>
        {
            var animation = new DoubleAnimation(1, 0.9, TimeSpan.FromMilliseconds(50));
            animation.Completed += (_, _) => show();
            owner.Content.As<UIElement>().BeginAnimation(UIElement.OpacityProperty, animation);
        });
        await Open("SizeChanged, during layout", show =>
        {
            var shape = owner.Content.As<Rectangle>();
            void Changed(object? sender, SizeChangedEventArgs e) { shape.SizeChanged -= Changed; show(); }
            shape.SizeChanged += Changed;
            shape.Width = shape.Width == 120 ? 121 : 120;
        });
        await Open("another thread", show => Task.Run(() => dispatcher.Invoke(show)));
        await Open("a dialog", show =>
        {
            var outer = Dialog(owner);
            outer.ContentRendered += (_, _) => { show(); outer.Close(); };
            outer.ShowDialog();
        });

        await Popup(owner, log, check);

        // All of it must leave the window as it was.
        var after = await Rate(log);
        check("the window is still animated after all dialogs", after >= Alive, $"{after:0} frames per second");

        async Task Open(string from, Action<Action> start)
        {
            var closed = new TaskCompletionSource();
            double below = 0;
            string missing = "";
            start(() =>
            {
                var dialog = Dialog(owner);
                dialog.ContentRendered += async (_, _) =>
                {
                    below = await Rate(log);
                    missing = await Work(dispatcher);
                    dialog.Close();
                };
                dialog.ShowDialog();
                closed.SetResult();
            });
            var inTime = await Task.WhenAny(closed.Task, Task.Delay(TimeSpan.FromSeconds(8))) == closed.Task;
            check($"dialog from {from}: the window below is animated", inTime && below >= Alive, $"{below:0} frames per second{(inTime ? "" : ", did not close")}");
            check($"dialog from {from}: dispatcher work runs", inTime && missing == "", missing == "" ? "all of it" : "missing: " + missing);
        }
    }

    /// <summary>Names the kinds of dispatcher work that did not run within half a second.</summary>
    private static async Task<string> Work(Dispatcher dispatcher)
    {
        var pending = new HashSet<string>();
        foreach (var priority in new[] { DispatcherPriority.Render, DispatcherPriority.Input, DispatcherPriority.Background, DispatcherPriority.ApplicationIdle })
        {
            pending.Add(priority.ToString());
            _ = dispatcher.BeginInvoke(priority, () => pending.Remove(priority.ToString()));
        }

        pending.Add("timer");
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) => { timer.Stop(); pending.Remove("timer"); };
        timer.Start();
        pending.Add("another thread");
        _ = Task.Run(() => dispatcher.Invoke(() => pending.Remove("another thread")));
        await Task.Delay(500);
        return string.Join(", ", pending);
    }

    private static async Task Popup(Window owner, FrameLog log, Action<string, bool, string> check)
    {
        var popup = new Popup
        {
            PlacementTarget = owner, Placement = PlacementMode.Center, StaysOpen = true,
            Child = new Border { Width = 80, Height = 40, Background = Brushes.Orange, Child = new TextBlock { Text = "Popup" } },
        };
        popup.IsOpen = true;
        await Task.Delay(300);
        var rate = await Rate(log);
        check("an open popup: the window below is animated", popup.IsOpen && rate >= Alive, $"{rate:0} frames per second");
        popup.IsOpen = false;
    }

    private static Window Dialog(Window owner) =>
        new() { Width = 200, Height = 120, Owner = owner, Content = new TextBlock { Text = "Dialog" }, ShowActivated = false };

    /// <summary>The rate of the busiest window. Only the owner is animated; a window at rest cannot reach <see cref="Alive"/>.</summary>
    private static async Task<double> Rate(FrameLog log)
    {
        var frames = await log.Watch(Watched);
        return frames.GroupBy(frame => frame.Window).Select(window => window.Count() / Watched.TotalSeconds).DefaultIfEmpty().Max();
    }

    private static T As<T>(this object value) => (T)value;
}
