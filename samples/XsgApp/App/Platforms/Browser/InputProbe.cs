using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace XsgBrowser;

/// <summary>
/// ?probe=input: text boxes, a list to scroll and a drop-down, to try a keyboard, an input method, the clipboard, the
/// wheel and the right mouse button in a browser. Each change is logged to the console as "[Xsg] ...".
/// </summary>
internal static class InputProbe
{
    public static FrameworkElement Build()
    {
        var name = new TextBox { Margin = new Thickness(0, 4, 0, 8) };
        var notes = new TextBox { Margin = new Thickness(0, 4, 0, 8), AcceptsReturn = true, Height = 72, TextWrapping = TextWrapping.Wrap };
        var secret = new PasswordBox { Margin = new Thickness(0, 4, 0, 8) };
        var rich = new RichTextBox { Margin = new Thickness(0, 4, 0, 8), Height = 64 };
        name.TextChanged += (_, _) => Console.WriteLine($"[Xsg] name=[{name.Text}] caret={name.CaretIndex}");
        name.SelectionChanged += (_, _) => Console.WriteLine($"[Xsg] name selection={name.SelectionStart}+{name.SelectionLength}");
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Console.WriteLine("[Xsg] name Enter"); };
        notes.TextChanged += (_, _) => Console.WriteLine($"[Xsg] notes=[{notes.Text.Replace("\r\n", "\\n")}]");
        secret.PasswordChanged += (_, _) => Console.WriteLine("[Xsg] password length=" + secret.Password.Length);
        rich.TextChanged += (_, _) => Console.WriteLine("[Xsg] rich=[" +
            new System.Windows.Documents.TextRange(rich.Document.ContentStart, rich.Document.ContentEnd).Text.TrimEnd('\r', '\n') + "]");

        var choice = new ComboBox { Margin = new Thickness(0, 4, 0, 8), ItemsSource = new[] { "Alpha", "Beta", "Gamma", "Delta" }, SelectedIndex = 0 };
        choice.SelectionChanged += (_, _) => Console.WriteLine("[Xsg] choice=" + choice.SelectedItem);
        var list = new ListBox { Margin = new Thickness(0, 4, 0, 8), Height = 120 };
        for (int i = 1; i <= 40; i++) list.Items.Add("Item " + i);
        list.SelectionChanged += (_, _) => Console.WriteLine("[Xsg] list=" + list.SelectedItem);
        var scroller = (ScrollViewer?)null;
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (e.VerticalChange != 0) Console.WriteLine($"[Xsg] list offset={e.VerticalOffset:0.#}");
            scroller ??= e.OriginalSource as ScrollViewer;
        }));

        var menu = new ContextMenu();
        foreach (string item in new[] { "First", "Second" })
        {
            var entry = new MenuItem { Header = item };
            entry.Click += (_, _) => Console.WriteLine("[Xsg] menu=" + item);
            menu.Items.Add(entry);
        }
        var target = new Button { Content = "Right-click me", ContextMenu = menu, ToolTip = "A tool tip", Margin = new Thickness(0, 4, 0, 8) };
        target.Click += (_, _) => Console.WriteLine("[Xsg] button click");
        var check = new CheckBox { Content = "Space toggles me", Margin = new Thickness(0, 4, 0, 8) };
        check.Checked += (_, _) => Console.WriteLine("[Xsg] check=True");
        check.Unchecked += (_, _) => Console.WriteLine("[Xsg] check=False");

        var panel = new StackPanel { Margin = new Thickness(20), Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
        void Add(string label, UIElement element)
        {
            panel.Children.Add(new TextBlock { Text = label });
            panel.Children.Add(element);
        }
        panel.Children.Add(new TextBlock { Text = "Input probe", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        Add("Name", name);
        Add("Notes (multi-line)", notes);
        Add("Password", secret);
        Add("Rich text", rich);
        Add("Choice", choice);
        Add("List", list);
        panel.Children.Add(target);
        panel.Children.Add(check);
        // A family no browser has: it shows in a registered font (a ToolTip's default font is such a family too).
        panel.Children.Add(new TextBlock { Text = "Text in a missing family", FontFamily = new System.Windows.Media.FontFamily("Segoe UI") });
        panel.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
            Console.WriteLine("[Xsg] focus=" + e.NewFocus?.GetType().Name)), handledEventsToo: true);
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
    }
}
