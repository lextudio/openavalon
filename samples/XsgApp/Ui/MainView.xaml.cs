using System.Windows;
using System.Windows.Controls;

namespace XsgApp.Ui;

public partial class MainView : UserControl
{
    private static readonly double[] s_activity = [0.45, 0.7, 0.35, 0.9, 0.6, 0.8, 0.5];

    public MainView()
    {
        InitializeComponent();
        PlatformText.Text = OperatingSystem.IsIOS() ? "iOS" : OperatingSystem.IsAndroid() ? "Android"
            : OperatingSystem.IsBrowser() ? "Browser" : OperatingSystem.IsMacOS() ? "macOS"
            : OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux" : "desktop";
        foreach (double level in s_activity)
        {
            Bars.Children.Add(CreateBar(level));
        }
        if (OperatingSystem.IsIOS() || OperatingSystem.IsAndroid())
        {
            // A touch screen shows no scroll bar; the mouse wheel still scrolls on the desktop.
            Scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        }
        ApplyLayout(wide: false, compact: false);
        Scroller.SizeChanged += (_, e) =>
        {
            bool wide = e.NewSize.Width >= WideLayoutWidth;
            ApplyLayout(wide, compact: !wide && e.NewSize.Height < CompactLayoutHeight);
        };
    }

    // The narrowest view that takes the two panes side by side: an unfolded iPhone Duo (867 wide), a phone in landscape
    // (594 on a folded iPhone Duo) or a tablet, but not a phone in portrait (382 to 440).
    private const double WideLayoutWidth = 560;

    // The shortest single column that shows everything (about 740 with a 160 chart); a shorter one, such as a folded iPhone
    // Duo in portrait (644), drops the stat tiles and shortens the chart so the page fits on one screen.
    private const double CompactLayoutHeight = 760;
    private bool? _wide;
    private bool _compact;

    // Side by side, each pane in a column of its own; or one above the other, the chart taking what height is left. The
    // ScrollViewer arranges the panes at least as tall as the view, so the star rows fill it when everything fits, and the
    // page scrolls when it does not.
    private void ApplyLayout(bool wide, bool compact)
    {
        if (_compact != compact)
        {
            _compact = compact;
            StatTiles.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ChartRow.MinHeight = compact ? 96 : 160;
        }
        if (_wide == wide) return;
        _wide = wide;
        Panes.ColumnDefinitions.Clear();
        Panes.RowDefinitions.Clear();
        if (wide)
        {
            Panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            Panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(RightPane, 0);
            Grid.SetColumn(RightPane, 2);
        }
        else
        {
            Panes.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Panes.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(RightPane, 1);
            Grid.SetColumn(RightPane, 0);
        }
    }

    // A bar whose height is a share of the chart: two star rows, so it scales with whatever height the screen leaves.
    private UIElement CreateBar(double level)
    {
        var column = new Grid { Margin = new Thickness(5, 0, 5, 0) };
        column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1 - level, GridUnitType.Star) });
        column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(level, GridUnitType.Star) });
        var bar = new Border { CornerRadius = new CornerRadius(6), Background = (System.Windows.Media.Brush)Resources["BarBrush"] };
        Grid.SetRow(bar, 1);
        column.Children.Add(bar);
        return column;
    }

    public int Clicks { get; private set; }

    public Button TapButton => ClickButton;

    public TextBlock CountLabel => CountText;

    private void OnClick(object sender, RoutedEventArgs e)
    {
        Clicks++;
        CountText.Text = "Clicks: " + Clicks;
        CountBig.Text = Clicks.ToString();
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        Clicks = 0;
        CountText.Text = "Clicks: 0";
        CountBig.Text = "0";
    }

    // System, Light or Dark from the Settings card. The first Checked comes while the view is built, before it has an application.
    private void OnThemeChecked(object sender, RoutedEventArgs e)
    {
        if (Application.Current == null || sender is not FrameworkElement { Tag: string mode })
            return;
#pragma warning disable WPF0001
        Application.Current.ThemeMode = mode switch { "Light" => ThemeMode.Light, "Dark" => ThemeMode.Dark, _ => ThemeMode.System };
#pragma warning restore WPF0001
    }

    /// <summary>
    /// Uses WPF's in-box Fluent, light or dark with the system, on every platform. It is the only theme a phone app ships.
    /// </summary>
    public static void EnsureTheme()
    {
#pragma warning disable WPF0001
        Application.Current.ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
    }
}
