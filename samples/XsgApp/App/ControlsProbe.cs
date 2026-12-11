using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
// The Android SDK has controls of these names too.
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using DatePicker = System.Windows.Controls.DatePicker;
using GridView = System.Windows.Controls.GridView;
using ListView = System.Windows.Controls.ListView;
using ToggleButton = System.Windows.Controls.Primitives.ToggleButton;

namespace XsgApp;

/// <summary>
/// The controls that the main page does not use, to be tried by touch (XSG_CONTROLS=1 to 4, a page of controls each),
/// a page for a hardware keyboard and mouse (5) and one for a screen reader (6). Logs what they report.
/// </summary>
internal static class ControlsProbe
{
    internal static void Show(Window owner, string page)
    {
        FrameworkElement content = page switch
        {
            "2" => Data(),
            "3" => Text(),
            "4" => Commands(),
            "5" => Keyboard(),
            "6" => Accessible(),
            _ => Pickers(),
        };
        var window = new Window { Title = "Controls", Owner = owner, Width = 360, Height = 620, Content = content };
        window.Show();
    }

    // For VoiceOver and TalkBack: names, values and states, a page that scrolls, a live region, and actions on what is out of sight.
    private static ScrollViewer Accessible()
    {
        var panel = new StackPanel { Margin = new Thickness(12) };
        var heading = new TextBlock { Text = "Heading", FontSize = 20 };
        System.Windows.Automation.AutomationProperties.SetHeadingLevel(heading, System.Windows.Automation.AutomationHeadingLevel.Level1);
        var name = new TextBox { Text = "Ada" };
        System.Windows.Automation.AutomationProperties.SetName(name, "Your name");
        name.TextChanged += (_, _) => Log($"name '{name.Text}'");
        var password = new PasswordBox { Password = "secret" };
        System.Windows.Automation.AutomationProperties.SetName(password, "Password");
        var slider = new Slider { Maximum = 200, Value = 50 };
        System.Windows.Automation.AutomationProperties.SetName(slider, "Speed");
        var status = new TextBlock { Text = "Speed 50" };
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        slider.ValueChanged += (_, e) =>
        {
            status.Text = $"Speed {e.NewValue:0}";
            Log(status.Text);
            // WPF leaves this event of a live region to the application.
            System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(status)?
                .RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
        };
        var combo = new ComboBox { ItemsSource = new[] { "Red", "Green", "Blue" }, SelectedIndex = 0 };
        System.Windows.Automation.AutomationProperties.SetName(combo, "Colour");
        combo.SelectionChanged += (_, _) => Log($"combo {combo.SelectedItem}");
        var expander = new Expander { Header = "More", Content = new TextBlock { Text = "Hidden text" } };
        expander.Expanded += (_, _) => Log("expanded");
        expander.Collapsed += (_, _) => Log("collapsed");
        var disabled = new Button { Content = "Disabled", IsEnabled = false };
        var help = new Button { Content = new StackPanel { Children = { new TextBlock { Text = "Two" }, new TextBlock { Text = "lines" } } } };
        System.Windows.Automation.AutomationProperties.SetHelpText(help, "Shows a message");
        help.Click += (_, _) => { Log("message"); MessageBox.Show(Window.GetWindow(help)!, "Body", "Caption"); };
        var rows = new ListBox { Height = 90, ItemsSource = new[] { new Row { Name = "Alpha", Count = 1 }, new Row { Name = "Beta", Count = 2 }, new Row { Name = "Gamma", Count = 3 }, new Row { Name = "Delta", Count = 4 } } };
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Name"));
        rows.ItemTemplate = new DataTemplate { VisualTree = text };
        rows.SelectionChanged += (_, _) => Log($"row {(rows.SelectedItem as Row)?.Name}");
        var last = new Button { Content = "Last", Margin = new Thickness(0, 500, 0, 0) };
        last.Click += (_, _) => Log("last");
        foreach (UIElement element in new UIElement[] { heading, name, password, slider, status, combo, expander, disabled, help, rows, last })
            panel.Children.Add(element);
        return new ScrollViewer { Content = panel, PanningMode = PanningMode.VerticalOnly };
    }

    // Tab goes from one to the next; Ctrl+S, Alt+F and F5 work everywhere.
    private static DockPanel Keyboard()
    {
        var panel = new DockPanel { LastChildFill = true };
        var file = new MenuItem { Header = "_File" };
        var close = new MenuItem { Header = "_Close" };
        close.Click += (_, _) => Log("menu close");
        file.Items.Add(close);
        var menu = new Menu { Items = { file } };
        DockPanel.SetDock(menu, Dock.Top);
        var top = new StackPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(top, Dock.Top);
        var box = new TextBox();
        box.TextChanged += (_, _) => Log($"text '{box.Text}'");
        var button = new Button { Content = "_Press", Margin = new Thickness(0, 12, 0, 0) };
        var tip = new ToolTip { Content = "A tool tip" };
        tip.Opened += (_, _) => Log("tool tip opened");
        tip.Closed += (_, _) => Log("tool tip closed");
        button.ToolTip = tip;
        button.Click += (_, _) => Log("button");
        button.MouseEnter += (_, _) => Log("enter");
        button.MouseLeave += (_, _) => Log("leave");
        button.ContextMenu = new ContextMenu { Items = { new MenuItem { Header = "Context" } } };
        button.ContextMenuOpening += (_, _) => Log("context menu");
        var check = new CheckBox { Content = "Check", Margin = new Thickness(0, 12, 0, 0) };
        check.Click += (_, _) => Log($"check {check.IsChecked}");
        top.Children.Add(box);
        top.Children.Add(button);
        top.Children.Add(check);
        var list = new ListBox { ItemsSource = new[] { "Apple", "Banana", "Cherry" }.Concat(Enumerable.Range(1, 40).Select(i => $"Item {i}")).ToArray() };
        list.SelectionChanged += (_, _) => Log($"list {list.SelectedItem}");
        panel.Children.Add(menu);
        panel.Children.Add(top);
        panel.Children.Add(list);
        // On the window, which has the focus until something in it gets it.
        panel.Loaded += (_, _) =>
        {
            Window window = Window.GetWindow(panel)!;
            var save = new System.Windows.Input.CommandBinding(System.Windows.Input.ApplicationCommands.Save, (_, _) => Log("save"));
            window.CommandBindings.Add(save);
            window.PreviewKeyDown += (_, e) => Log($"key {(e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key)} {System.Windows.Input.Keyboard.Modifiers}{(e.IsRepeat ? " repeat" : "")}");
            window.GotKeyboardFocus += (_, e) => Log($"focus {e.NewFocus.GetType().Name}");
            window.PreviewMouseWheel += (_, e) => Log($"wheel {e.Delta}");
            window.PreviewMouseDown += (_, e) => Log($"mouse {e.ChangedButton} {e.ClickCount} {System.Windows.Input.Keyboard.Modifiers}");
        };
        return panel;
    }

    private static StackPanel Pickers()
    {
        var panel = new StackPanel { Margin = new Thickness(12) };
        var date = new DatePicker { SelectedDate = new DateTime(2026, 12, 11) };
        date.SelectedDateChanged += (_, _) => Log($"date {date.SelectedDate:yyyy-MM-dd}");
        date.CalendarOpened += (_, _) => Log("calendar opened");
        date.CalendarClosed += (_, _) => Log("calendar closed");
        var slider = new Slider { Maximum = 100, Value = 20, Margin = new Thickness(0, 12, 0, 0) };
        slider.ValueChanged += (_, e) => Log($"slider {e.NewValue:0}");
        var toggle = new ToggleButton { Content = "Toggle", Margin = new Thickness(0, 12, 0, 0) };
        toggle.Click += (_, _) => Log($"toggle {toggle.IsChecked}");
        int ticks = 0;
        var repeat = new RepeatButton { Content = "Repeat", Margin = new Thickness(0, 12, 0, 0) };
        repeat.Click += (_, _) => Log($"repeat {++ticks}");
        var expander = new Expander { Header = "Expander", Margin = new Thickness(0, 12, 0, 0), Content = new TextBlock { Text = "Inside" } };
        expander.Expanded += (_, _) => Log("expanded");
        expander.Collapsed += (_, _) => Log("collapsed");
        var combo = new ComboBox { IsEditable = true, Margin = new Thickness(0, 12, 0, 0), ItemsSource = new[] { "One", "Two", "Three" } };
        combo.SelectionChanged += (_, _) => Log($"editable combo {combo.SelectedItem}");
        foreach (UIElement child in new UIElement[] { date, slider, toggle, repeat, expander, combo }) panel.Children.Add(child);
        return panel;
    }

    private static TabControl Data()
    {
        var rows = new ObservableCollection<Row>(Enumerable.Range(1, 40).Select(i => new Row { Name = "Item " + i, Count = i, Done = i % 3 == 0 }));
        var grid = new DataGrid { ItemsSource = rows };
        grid.SelectionChanged += (_, _) => Log($"grid row {(grid.SelectedItem as Row)?.Name}");
        grid.Sorting += (_, e) => Log($"grid sorting {e.Column.Header}");
        grid.BeginningEdit += (_, e) => Log($"grid edit {e.Column.Header}");
        grid.CellEditEnding += (_, e) => Log($"grid edit ends {e.EditAction}");
        var tree = new TreeView();
        foreach (string name in new[] { "Fruit", "Trees" })
        {
            var node = new TreeViewItem { Header = name };
            for (int i = 1; i <= 3; i++) node.Items.Add(new TreeViewItem { Header = $"{name} {i}" });
            node.Expanded += (_, _) => Log($"tree expanded {name}");
            tree.Items.Add(node);
        }
        tree.SelectedItemChanged += (_, e) => Log($"tree {(e.NewValue as TreeViewItem)?.Header}");
        var view = new GridView();
        view.Columns.Add(new GridViewColumn { Header = "Name", Width = 160, DisplayMemberBinding = new System.Windows.Data.Binding("Name") });
        view.Columns.Add(new GridViewColumn { Header = "Count", DisplayMemberBinding = new System.Windows.Data.Binding("Count") });
        var list = new ListView { ItemsSource = rows, View = view, SelectionMode = SelectionMode.Multiple };
        list.SelectionChanged += (_, _) => Log($"list {list.SelectedItems.Count}");
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Grid", Content = grid });
        tabs.Items.Add(new TabItem { Header = "Tree", Content = tree });
        tabs.Items.Add(new TabItem { Header = "List", Content = list });
        tabs.SelectionChanged += (_, e) => { if (e.Source == tabs) Log($"tab {tabs.SelectedIndex}"); };
        return tabs;
    }

    private static StackPanel Text()
    {
        var panel = new StackPanel { Margin = new Thickness(12) };
        var rich = new RichTextBox { Height = 120, IsDocumentEnabled = true };
        var link = new Hyperlink(new Run("a link")) { NavigateUri = new Uri("https://example.com/") };
        link.RequestNavigate += (_, e) => { Log("rich link"); e.Handled = true; };
        rich.Document = new FlowDocument(new Paragraph(new Run("Rich text with ")) { Inlines = { new Bold(new Run("bold words")), new Run(" and "), link } });
        rich.TextChanged += (_, _) => Log("rich text changed");
        rich.SelectionChanged += (_, _) => Log($"rich selection '{rich.Selection.Text}'");
        panel.Children.Add(rich);
        var viewer = new FlowDocumentScrollViewer
        {
            Height = 200, Margin = new Thickness(0, 12, 0, 0),
            Document = new FlowDocument(new Paragraph(new Run(string.Join(" ", Enumerable.Range(1, 300).Select(i => "word" + i)))))
        };
        panel.Children.Add(viewer);
        panel.Children.Add(new TextBox { Margin = new Thickness(0, 12, 0, 0), Text = "Read only text", IsReadOnly = true });
        return panel;
    }

    private static DockPanel Commands()
    {
        var panel = new DockPanel();
        var menu = new Menu();
        var file = new MenuItem { Header = "_File" };
        var recent = new MenuItem { Header = "_Recent" };
        foreach (string name in new[] { "One", "Two" }) recent.Items.Add(Item(name));
        file.Items.Add(Item("Open"));
        file.Items.Add(recent);
        file.Items.Add(new Separator());
        var check = new MenuItem { Header = "Checked", IsCheckable = true };
        check.Click += (_, _) => Log($"menu check {check.IsChecked}");
        file.Items.Add(check);
        menu.Items.Add(file);
        menu.Items.Add(Item("Help"));
        DockPanel.SetDock(menu, Dock.Top);
        panel.Children.Add(menu);
        var bar = new ToolBar();
        for (int i = 1; i <= 8; i++)
        {
            string name = "Tool " + i;
            var button = new Button { Content = name };
            button.Click += (_, _) => Log(name);
            bar.Items.Add(button);
        }
        DockPanel.SetDock(bar, Dock.Top);
        panel.Children.Add(bar);
        var split = new Grid();
        split.ColumnDefinitions.Add(new ColumnDefinition());
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        split.ColumnDefinitions.Add(new ColumnDefinition());
        var splitter = new GridSplitter { Width = 16, HorizontalAlignment = HorizontalAlignment.Center, Background = System.Windows.Media.Brushes.Gray };
        splitter.DragCompleted += (_, _) => Log($"splitter {split.ColumnDefinitions[0].ActualWidth:0}");
        Grid.SetColumn(splitter, 1);
        var source = new Border { Background = System.Windows.Media.Brushes.Orange, Margin = new Thickness(12), Child = new TextBlock { Text = "Drag me" } };
        source.MouseMove += (_, e) =>
        {
            if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
                Log("drop result " + DragDrop.DoDragDrop(source, "text", DragDropEffects.Copy));
        };
        var target = new Border { Background = System.Windows.Media.Brushes.LightGreen, Margin = new Thickness(12), AllowDrop = true, Child = new TextBlock { Text = "Drop here" } };
        target.Drop += (_, e) => Log("dropped " + e.Data.GetData(typeof(string)));
        Grid.SetColumn(target, 2);
        split.Children.Add(source);
        split.Children.Add(splitter);
        split.Children.Add(target);
        panel.Children.Add(split);
        return panel;
    }

    private static MenuItem Item(string name)
    {
        var item = new MenuItem { Header = name };
        item.Click += (_, _) => Log("menu " + name);
        return item;
    }

    private static void Log(string message) => Console.WriteLine("[Xsg] controls: " + message);

    public sealed class Row
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
        public bool Done { get; set; }
    }
}
