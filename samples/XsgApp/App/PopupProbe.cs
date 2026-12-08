using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
// Android's global usings bring Android.Widget.Button and others with the same names.
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using Popup = System.Windows.Controls.Primitives.Popup;

namespace XsgApp;

/// <summary>
/// XSG_POPUP=1 (iOS: SIMCTL_CHILD_XSG_POPUP=1; Android: adb shell setprop debug.mono.env XSG_POPUP=1): a card with the three kinds
/// of WPF popup a phone app meets: a ComboBox drop-down, a Popup placed under a button (with a button inside it) and a
/// ContextMenu opened from a button. Opening, closing, selection and clicks are logged, with the presentation source and the
/// on-screen bounds of each popup's content, so a popup that opens without showing (or shows without taking input) is visible.
/// The desktop head opens it too (Platforms/Desktop/Program.cs; XSG_LOG_FILE keeps the lines).
/// </summary>
internal static class PopupProbe
{
    public static void Show(Window owner)
    {
        var combo = new ComboBox { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var name in new[] { "Alpha", "Bravo", "Charlie", "Delta", "Echo" })
            combo.Items.Add(name);
        combo.SelectedIndex = 0;
        combo.DropDownOpened += (_, _) => Describe("ComboBox opened", combo.Template?.FindName("PART_Popup", combo) as Popup);
        combo.DropDownClosed += (_, _) => Log($"[Xsg] ComboBox closed, selected={combo.SelectedItem}");
        combo.SelectionChanged += (_, _) => Log($"[Xsg] ComboBox selected {combo.SelectedItem}");

        var popupButton = new Button { Content = "Open popup", Margin = new Thickness(0, 0, 0, 12) };
        var inside = new Button { Content = "Inside the popup", Margin = new Thickness(12) };
        var popup = new Popup
        {
            PlacementTarget = popupButton, Placement = PlacementMode.Bottom, StaysOpen = false,
            Child = new Border
            {
                Background = Brushes.White, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Child = inside,
            },
        };
        popupButton.Click += (_, _) => popup.IsOpen = !popup.IsOpen;
        popup.Opened += (_, _) => Describe("Popup opened", popup);
        popup.Closed += (_, _) => Log("[Xsg] Popup closed");
        inside.Click += (_, _) => { Log("[Xsg] Inside the popup clicked"); popup.IsOpen = false; };

        var menuButton = new Button { Content = "Open menu" };
        var menu = new ContextMenu { PlacementTarget = menuButton, Placement = PlacementMode.Bottom };
        foreach (var name in new[] { "Copy", "Rename", "Delete" })
        {
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => Log($"[Xsg] Menu {name} clicked");
            menu.Items.Add(item);
        }
        menuButton.ContextMenu = menu;
        menuButton.Click += (_, _) => menu.IsOpen = true;
        menu.Opened += (_, _) => Describe("ContextMenu opened", menu);
        menu.Closed += (_, _) => Log("[Xsg] ContextMenu closed");

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Popups", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(combo);
        panel.Children.Add(popupButton);
        panel.Children.Add(menuButton);
        var window = new Window { Title = "Popups", Owner = owner, Width = 300, SizeToContent = SizeToContent.Height, Content = panel };
        window.Loaded += (_, _) => Log("[Xsg] Popup probe shown");
        window.Show();
    }

    // After layout: where the popup's content went (its presentation source and its bounds in screen coordinates).
    static void Describe(string what, UIElement? content)
    {
        if (content is Popup { Child: { } child })
            content = child;
        if (content == null)
        {
            Log($"[Xsg] {what}: no content");
            return;
        }
        content.Dispatcher.BeginInvoke(() =>
        {
            var source = PresentationSource.FromVisual(content);
            string bounds = "not in a source";
            if (source != null && content is FrameworkElement fe && fe.ActualWidth > 0)
            {
                var topLeft = fe.PointToScreen(new Point(0, 0));
                bounds = $"{topLeft.X:0},{topLeft.Y:0} {fe.ActualWidth:0}x{fe.ActualHeight:0}";
            }
            Log($"[Xsg] {what}: source={source?.GetType().Name ?? "null"} visible={content.IsVisible} bounds={bounds}");
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    static void Log(string line)
    {
        Console.WriteLine(line);
        if (Environment.GetEnvironmentVariable("XSG_LOG_FILE") is { Length: > 0 } path)
            System.IO.File.AppendAllText(path, line + Environment.NewLine);
    }
}
