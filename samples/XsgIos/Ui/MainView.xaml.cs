using System.Windows;
using System.Windows.Controls;

namespace XsgIos.Ui;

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

    /// <summary>
    /// Loads the XSG theme assemblies (their module initializers register the compiled dictionaries), then merges Fluent (light)
    /// into Application.Resources, as WPF's ThemeMode does. Aero2 stays the system theme underneath.
    /// </summary>
    public static void EnsureTheme()
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(XsgAot.Theme.Marker).TypeHandle);
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(XsgIos.FluentTheme.Marker).TypeHandle);
        if (Application.Current is { } app && app.Resources.MergedDictionaries.Count == 0)
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/XsgIos.FluentTheme;component/Themes/Fluent.Light.xaml", UriKind.Absolute)
            });
        }
    }
}
