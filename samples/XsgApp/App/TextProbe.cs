#if IOS || ANDROID
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace XsgApp;

/// <summary>
/// XSG_TEXT=1 (iOS: SIMCTL_CHILD_XSG_TEXT=1; Android: adb shell setprop debug.mono.env XSG_TEXT=1): a card with a text box, a
/// number box (InputScope Number) and a password box, to type into with the platform keyboard. Each change is logged.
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
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Console.WriteLine("[Xsg] name Enter"); };

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Text input", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(new TextBlock { Text = "Name" });
        panel.Children.Add(name);
        panel.Children.Add(new TextBlock { Text = "Amount" });
        panel.Children.Add(amount);
        panel.Children.Add(new TextBlock { Text = "Password" });
        panel.Children.Add(secret);
        new Window { Title = "Text input", Owner = owner, Width = 340, SizeToContent = SizeToContent.Height, Content = panel }.Show();
    }
}
#endif
