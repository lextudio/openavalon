#if IOS || ANDROID
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace XsgApp;

/// <summary>
/// XSG_TEXT=1 (iOS: SIMCTL_CHILD_XSG_TEXT=1; Android: adb shell setprop debug.mono.env XSG_TEXT=1): a card with a text box, a
/// number box (InputScope Number), a password box and a rich text box, to type into with the platform keyboard. Each change is logged.
/// </summary>
internal static class TextProbe
{
    public static void Show(Window owner)
    {
        var name = new TextBox { Margin = new Thickness(0, 4, 0, 8) };
        var amount = new TextBox { Margin = new Thickness(0, 4, 0, 8), InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.Number) } } };
        var secret = new PasswordBox { Margin = new Thickness(0, 4, 0, 8) };
        name.TextChanged += (_, _) => Console.WriteLine("[Xsg] name=" + name.Text);
        amount.TextChanged += (_, _) => Console.WriteLine("[Xsg] amount=" + amount.Text);
        secret.PasswordChanged += (_, _) => Console.WriteLine("[Xsg] password length=" + secret.Password.Length);
        var notes = new RichTextBox { Margin = new Thickness(0, 4, 0, 0), Height = 64 };
        notes.Document.Blocks.Clear();
        // A LineBreak inside the paragraph: offsets after it count it as "\r\n", as TextRange.Text does.
        var paragraph = new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("Rich text"));
        paragraph.Inlines.Add(new System.Windows.Documents.LineBreak());
        paragraph.Inlines.Add(new System.Windows.Documents.Run("keeps paragraphs"));
        notes.Document.Blocks.Add(paragraph);
        notes.TextChanged += (_, _) => Console.WriteLine("[Xsg] notes=[" +
            new System.Windows.Documents.TextRange(notes.Document.ContentStart, notes.Document.ContentEnd).Text.TrimEnd('\r', '\n') +
            "] caret=" + new System.Windows.Documents.TextRange(notes.Document.ContentStart, notes.CaretPosition).Text.Length);
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Console.WriteLine("[Xsg] name Enter"); };

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Text input", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(new TextBlock { Text = "Name" });
        panel.Children.Add(name);
        panel.Children.Add(new TextBlock { Text = "Amount" });
        panel.Children.Add(amount);
        panel.Children.Add(new TextBlock { Text = "Password" });
        panel.Children.Add(secret);
        panel.Children.Add(new TextBlock { Text = "Notes" });
        panel.Children.Add(notes);
        new Window { Title = "Text input", Owner = owner, Width = 340, SizeToContent = SizeToContent.Height, Content = panel }.Show();
    }
}
#endif
