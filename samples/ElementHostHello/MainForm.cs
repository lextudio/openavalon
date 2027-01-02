using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using Wpf = System.Windows.Controls;

namespace ElementHostHello;

/// <summary>Windows Forms on the left, the same kinds of controls of WPF on the right.</summary>
public sealed class MainForm : Form
{
    private readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 28, Text = "Ready", TextAlign = ContentAlignment.MiddleLeft };
    private int _clicks;

    public MainForm()
    {
        Text = "ElementHost";
        ClientSize = new Size(640, 360);

        var left = new Panel { Dock = DockStyle.Left, Width = 200 };
        left.Controls.Add(new TextBox { Location = new Point(12, 12), Width = 170, Text = "Windows Forms" });
        var button = new Button { Location = new Point(12, 48), Width = 170, Text = "&Forms button" };
        button.Click += (_, _) => Report("Forms button");
        left.Controls.Add(button);

        Controls.Add(Host = new ElementHost { Dock = DockStyle.Fill, BackColor = Color.AliceBlue, Child = CreateContent() });
        Controls.Add(left);
        Controls.Add(_status);
    }

    public ElementHost Host { get; }

    public Wpf.Button WpfButton { get; private set; } = null!;

    public Wpf.ListBox WpfList { get; private set; } = null!;

    public Wpf.TextBox WpfText { get; private set; } = null!;

    public string Status => _status.Text;

    private System.Windows.UIElement CreateContent()
    {
        var panel = new Wpf.StackPanel();
        WpfButton = new Wpf.Button { Content = "_WPF button", ToolTip = "A tool tip of WPF", Padding = new System.Windows.Thickness(8, 4, 8, 4) };
        WpfButton.Click += (_, _) => Report("WPF button");
        var copy = new Wpf.MenuItem { Header = "_Say hello" };
        copy.Click += (_, _) => Report("WPF menu");
        WpfButton.ContextMenu = new Wpf.ContextMenu { Items = { copy, new Wpf.MenuItem { Header = "More", Items = { new Wpf.MenuItem { Header = "Nested" } } } } };
        panel.Children.Add(WpfButton);

        WpfText = new Wpf.TextBox { Text = "WPF", Margin = new System.Windows.Thickness(0, 8, 0, 8) };
        panel.Children.Add(WpfText);

        var combo = new Wpf.ComboBox { SelectedIndex = 0 };
        WpfList = new Wpf.ListBox { Height = 120, Margin = new System.Windows.Thickness(0, 8, 0, 0) };
        for (int i = 1; i <= 30; i++)
        {
            combo.Items.Add("Choice " + i);
            WpfList.Items.Add("Item " + i);
        }

        WpfList.SelectionChanged += (_, _) => Report("WPF " + WpfList.SelectedItem);
        panel.Children.Add(combo);
        panel.Children.Add(WpfList);
        // As with Microsoft, the host takes the margin of its child away.
        return new Wpf.Border { Padding = new System.Windows.Thickness(12), Child = panel };
    }

    private void Report(string what) => _status.Text = $"{what}, {++_clicks}";
}
