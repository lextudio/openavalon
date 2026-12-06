using System.Windows;
using System.Windows.Controls;

namespace XsgIos.Ui;

public partial class MainView : UserControl
{
    public MainView() => InitializeComponent();

    public int Clicks { get; private set; }

    public Button TapButton => ClickButton;

    public TextBlock CountLabel => CountText;

    private void OnClick(object sender, RoutedEventArgs e)
    {
        Clicks++;
        CountText.Text = "Clicks: " + Clicks;
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        Clicks = 0;
        CountText.Text = "Clicks: 0";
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
