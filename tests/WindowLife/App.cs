using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace WindowLife;

/// <summary>
/// Shows, covers, hides and closes windows, and checks the events, the focus and the animations of the ones below. The desktop
/// runs the same checks, so that a phone or a browser is held to what the desktop does.
/// </summary>
public sealed class App : Application
{
    private int _failures;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
#if DEVFLOW
        LeXtudio.DevFlow.Agent.Wpf.WpfAgentServiceExtensions.AddWpfDevFlowAgent(
            this, new Microsoft.Maui.DevFlow.Agent.Core.AgentOptions { Port = 9355 });
#endif
        var turn = new RotateTransform();
        var square = new Rectangle { Width = 60, Height = 60, Margin = new Thickness(40), Fill = Brushes.SteelBlue, RenderTransform = turn };
        var box = new TextBox { Name = "MainBox", Text = "main", Width = 200, Margin = new Thickness(8) };
        var open = new Button { Name = "OpenDialog", Content = "Open dialog", Padding = new Thickness(24, 12, 24, 12) };
        var page = new StackPanel { Margin = new Thickness(32), Children = { box, open, square } };
        var main = new Window { Title = "WindowLife", Width = 480, Height = 400, Content = page };
        var events = new Events(main, page, box);

        int steps = 0;
        double last = -1;
        turn.Changed += (_, _) => { if (turn.Angle != last) { last = turn.Angle; steps++; } };
        turn.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(3)) { RepeatBehavior = RepeatBehavior.Forever });

        // For a finger or a mouse, once the checks are done.
        int taps = 0;
        open.Click += (_, _) =>
        {
            var text = new TextBox { Name = "DialogBox", Width = 160 };
            var close = new Button { Name = "CloseDialog", Content = "Close", Padding = new Thickness(24, 12, 24, 12) };
            var dialog = new Window { Owner = main, Width = 260, Height = 200, Content = new StackPanel { Margin = new Thickness(16), Children = { text, close } } };
            close.Click += (_, _) => dialog.Close();
            dialog.SizeChanged += (_, _) => Log($"SIZE dialog {dialog.ActualWidth:0}x{dialog.ActualHeight:0}");
            dialog.Closed += (_, _) => Log($"TAP dialog {++taps} closed, typed '{text.Text}', main: {events}, box '{box.Text}'");
            if (OperatingSystem.IsBrowser()) dialog.Show(); else dialog.ShowDialog();
        };
        box.TextChanged += (_, _) => Log($"TAP main box '{box.Text}'");
        main.SizeChanged += (_, _) => Log($"SIZE main {main.ActualWidth:0}x{main.ActualHeight:0}, windows {Windows.Count}");

        main.ContentRendered += OnRendered;
        MainWindow = main;
        main.Show();

        async void OnRendered(object? sender, EventArgs args)
        {
            main.ContentRendered -= OnRendered;
            try
            {
                await Checks();
            }
            catch (Exception error)
            {
                _failures++;
                Log("FAIL " + error);
            }
            Log(_failures == 0 ? "ALL PASSED" : $"{_failures} FAILED");
            if (Environment.GetEnvironmentVariable("WINDOWLIFE_EXIT") == "1")
                Shutdown(_failures);
        }

        async Task Checks()
        {
            await Task.Delay(1000);
            Check("the first window is loaded once", events.Is(1, 0), events);
            box.Focus();
            await Task.Delay(200);
            Check("the box has the focus", Keyboard.FocusedElement == box, Keyboard.FocusedElement);

            await Cover("a dialog", () => new Window { Owner = main, Width = 240, Height = 160 });
            await Cover("a window over the whole screen", () => new Window());
            await Cover("a dialog sized to its content", () => new Window { Owner = main, SizeToContent = SizeToContent.WidthAndHeight });
            if (!OperatingSystem.IsBrowser())
            {
                await Modal("a click", show => main.Dispatcher.BeginInvoke(DispatcherPriority.Input, show));
                await Modal("CompositionTarget.Rendering", show =>
                {
                    void Rendering(object? sender, EventArgs args) { CompositionTarget.Rendering -= Rendering; show(); }
                    CompositionTarget.Rendering += Rendering;
                });
                await Modal("an animation's Completed", show =>
                {
                    var fade = new DoubleAnimation(1, 0.9, TimeSpan.FromMilliseconds(50));
                    fade.Completed += (_, _) => show();
                    square.BeginAnimation(UIElement.OpacityProperty, fade);
                });
                await Modal("SizeChanged", show =>
                {
                    void Changed(object sender, SizeChangedEventArgs args) { square.SizeChanged -= Changed; show(); }
                    square.SizeChanged += Changed;
                    square.Width = 61;
                });
                await Nested();
            }
            await HideAndShow();
            await OpenPopup();
            await Placed();
            Check("the first window is still loaded once at the end", events.Is(1, 0), events);
        }

        // Windows that say where they go, as an editor's completion list and a floated docking pane do: they keep their size and
        // leave the first window usable, on a phone and in a browser too.
        async Task Placed()
        {
            box.Focus();
            var list = new ListBox { ItemsSource = new[] { "one", "two" } };
            var quiet = new Window { WindowStyle = WindowStyle.None, ShowActivated = false, Left = 60, Top = 80, Width = 160, Height = 120, Content = list };
            var quietEvents = new Events(quiet, list);
            quiet.Show();
            await Task.Delay(500);
            Check("a placed window: it is loaded once and has its size", quietEvents.Is(1, 0) && quiet.ActualWidth == 160 && quiet.ActualHeight == 120, $"{quietEvents}, {quiet.ActualWidth}x{quiet.ActualHeight}");
            Check("a placed window: the first one stays active and keeps the focus", main.IsActive && !quiet.IsActive && Keyboard.FocusedElement == box, $"first {main.IsActive}, placed {quiet.IsActive}, {Keyboard.FocusedElement}");
            Point before = list.PointToScreen(default);
            quiet.Left += 50;
            await Task.Delay(300);
            Check("a placed window: it moves", list.PointToScreen(default).X > before.X, $"{before} to {list.PointToScreen(default)}");
            if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() || OperatingSystem.IsBrowser())
            {
                // As on Windows: windows are in units, points of the screen in pixels, and only the source knows the scale.
                double scale = VisualTreeHelper.GetDpi(main).DpiScaleX;
                Point inWindow = box.TransformToAncestor(main).Transform(default), onScreen = box.PointToScreen(default);
                Check("the first window is in units, the screen in pixels",
                    Math.Abs(onScreen.X - inWindow.X * scale) < 0.5 && Math.Abs(onScreen.Y - inWindow.Y * scale) < 0.5,
                    $"scale {scale}, window {main.ActualWidth:0.#}x{main.ActualHeight:0.#}, the box at {inWindow}, on the screen at {onScreen}");
                Check("a placed window: Left is in units", Math.Abs(list.PointToScreen(default).X - before.X - 50 * scale) < 1, $"{before} to {list.PointToScreen(default)}");
            }

            var text = new TextBox { Text = "pane", Width = 100 };
            var pane = new Window { WindowStyle = WindowStyle.None, Left = 80, Top = 200, Width = 160, Height = 120, Content = text };
            pane.Show();
            await Task.Delay(500);
            text.Focus();
            await Task.Delay(100);
            Check("a placed window that activates: it is active and has the focus", pane.IsActive && !main.IsActive && Keyboard.FocusedElement == text, $"placed {pane.IsActive}, first {main.IsActive}, {Keyboard.FocusedElement}");
            main.Activate();
            await Task.Delay(300);
            Check("a placed window: the first one can be active below it", main.IsActive && !pane.IsActive && pane.IsVisible, $"first {main.IsActive}, placed {pane.IsActive}");
            pane.Activate();
            await Task.Delay(300);
            pane.Close();
            quiet.Close();
            await Task.Delay(500);
            Check("a placed window: closed and unloaded once", quietEvents.Is(1, 1), quietEvents);
            Check("a placed window: the first one is active, and its box has the focus again", main.IsActive && Keyboard.FocusedElement == box, $"active {main.IsActive}, {Keyboard.FocusedElement}");
        }

        // A window over the first one, shown with Show.
        async Task Cover(string what, Func<Window> create)
        {
            box.Focus();
            var text = new TextBox { Text = "top", Width = 120 };
            Window top = create();
            top.Content = new StackPanel { Children = { text } };
            var topEvents = new Events(top, text);
            int closed = 0;
            top.Closed += (_, _) => closed++;
            top.Show();
            await Task.Delay(500);
            Check($"{what}: it is loaded once and active", topEvents.Is(1, 0) && top.IsActive && !main.IsActive, $"{topEvents}, active {top.IsActive}, first {main.IsActive}");
            Check($"{what}: the window below stays loaded", events.Is(1, 0) && main.IsLoaded && main.IsVisible, events);
            text.Focus();
            await Task.Delay(100);
            Check($"{what}: its box gets the focus", Keyboard.FocusedElement == text, Keyboard.FocusedElement);
            double rate = await Rate();
            Check($"{what}: the window below is animated", rate >= 5, $"{rate:0} steps per second");
            top.Close();
            await Task.Delay(500);
            Check($"{what}: closed and unloaded once", closed == 1 && topEvents.Is(1, 1), $"closed {closed}, {topEvents}");
            Check($"{what}: the window below did not notice", events.Is(1, 0), events);
            Check($"{what}: the window below is active, and its box has the focus again", main.IsActive && Keyboard.FocusedElement == box, $"active {main.IsActive}, {Keyboard.FocusedElement}");
        }

        async Task Modal(string from, Action<Action> start)
        {
            var done = new TaskCompletionSource();
            double rate = 0;
            bool loaded = false;
            start(() =>
            {
                var dialog = new Window { Owner = main, Width = 240, Height = 160, Content = new TextBlock { Text = "Dialog" } };
                dialog.ContentRendered += async (_, _) =>
                {
                    await Task.Delay(200);
                    rate = await Rate();
                    loaded = events.Is(1, 0);
                    dialog.Close();
                };
                dialog.ShowDialog();
                done.SetResult();
            });
            bool inTime = await Task.WhenAny(done.Task, Task.Delay(8000)) == done.Task;
            Check($"ShowDialog from {from}: the window below is animated", inTime && rate >= 5, $"{rate:0} steps per second{(inTime ? "" : ", did not close")}");
            await Task.Delay(300);
            Check($"ShowDialog from {from}: the window below stays loaded", loaded && events.Is(1, 0), events);
        }

        async Task Nested()
        {
            var done = new TaskCompletionSource();
            Events? outerEvents = null;
            string during = "";
            _ = main.Dispatcher.BeginInvoke(() =>
            {
                var outer = new Window { Owner = main, Width = 300, Height = 200, Content = new TextBlock { Text = "Outer" } };
                outerEvents = new Events(outer);
                outer.ContentRendered += (_, _) =>
                {
                    var inner = new Window { Owner = outer, Width = 200, Height = 120, Content = new TextBlock { Text = "Inner" } };
                    inner.ContentRendered += async (_, _) => { await Task.Delay(300); during = outerEvents.ToString(); inner.Close(); };
                    inner.ShowDialog();
                    outer.Close();
                };
                outer.ShowDialog();
                done.SetResult();
            });
            bool inTime = await Task.WhenAny(done.Task, Task.Delay(8000)) == done.Task;
            await Task.Delay(300);
            Check("a dialog over a dialog: every window is loaded once", inTime && during == new Counts(1, 0).ToString() && outerEvents!.Is(1, 1) && events.Is(1, 0), $"outer {during}, then {outerEvents}, first {events}");
        }

        async Task HideAndShow()
        {
            var content = new TextBlock { Text = "Again" };
            var window = new Window { Owner = main, Width = 240, Height = 160, Content = content };
            var windowEvents = new Events(window, content);
            window.Show();
            await Task.Delay(300);
            window.Hide();
            await Task.Delay(300);
            Check("a hidden window stays loaded", windowEvents.Is(1, 0) && !window.IsVisible && main.IsActive, $"{windowEvents}, first active {main.IsActive}");
            double before = content.ActualWidth;
            window.Width = 200;
            window.Show();
            await Task.Delay(300);
            Check("a width set while it was hidden is used", content.ActualWidth < before, $"{before:0}, then {content.ActualWidth:0}");
            Check("shown again, it is not loaded again", windowEvents.Is(1, 0) && window.IsVisible && window.IsActive, $"{windowEvents}, active {window.IsActive}");
            window.Close();
            await Task.Delay(300);
            Check("closed, it is unloaded once", windowEvents.Is(1, 1), windowEvents);
            Check("the first window did not notice", events.Is(1, 0), events);
        }

        async Task OpenPopup()
        {
            var child = new Border { Width = 80, Height = 40, Background = Brushes.Orange };
            var popup = new Popup { PlacementTarget = open, StaysOpen = true, Child = child };
            var popupEvents = new Events(child);
            popup.IsOpen = true;
            await Task.Delay(300);
            var dialog = new Window { Owner = main, Width = 240, Height = 160 };
            dialog.Show();
            await Task.Delay(300);
            dialog.Close();
            await Task.Delay(300);
            Check("a popup that stays open outlives a dialog", popup.IsOpen && popupEvents.Is(1, 0) && PresentationSource.FromVisual(child) != null, popupEvents);
            popup.IsOpen = false;
        }

        async Task<double> Rate()
        {
            steps = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(1000);
            return steps / watch.Elapsed.TotalSeconds;
        }
    }

    private void Check(string what, bool passed, object? detail)
    {
        if (!passed) _failures++;
        Log($"{(passed ? "PASS" : "FAIL")} {what} -> {detail ?? "nothing"}");
    }

    private static void Log(string text) => Console.WriteLine("WINDOWLIFE " + text);

    private readonly record struct Counts(int Loaded, int Unloaded)
    {
        public override string ToString() => $"loaded {Loaded}, unloaded {Unloaded}";
    }

    /// <summary>Counts Loaded and Unloaded of elements that must agree with each other.</summary>
    private sealed class Events
    {
        private readonly Counts[] _counts;

        public Events(params FrameworkElement[] elements)
        {
            _counts = new Counts[elements.Length];
            for (int i = 0; i < elements.Length; i++)
            {
                int index = i;
                elements[i].Loaded += (_, _) => _counts[index] = _counts[index] with { Loaded = _counts[index].Loaded + 1 };
                elements[i].Unloaded += (_, _) => _counts[index] = _counts[index] with { Unloaded = _counts[index].Unloaded + 1 };
            }
        }

        public bool Is(int loaded, int unloaded) => _counts.All(count => count == new Counts(loaded, unloaded));

        public override string ToString() => string.Join(" / ", _counts.Distinct());
    }
}
