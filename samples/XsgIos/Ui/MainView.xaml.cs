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

    /// <summary>Makes sure the XSG theme assembly is loaded, so its module initializer registers the Aero2 dictionary.</summary>
    public static void EnsureTheme() => System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(XsgAot.Theme.Marker).TypeHandle);
}
