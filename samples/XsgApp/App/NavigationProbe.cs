using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace XsgApp;

/// <summary>
/// Page navigation and links: a Frame with two pages, whose links go to the other page, to a mail address and to a web page
/// (XSG_NAV=1, or the address of the web page). Logs the navigation events and errors.
/// </summary>
internal static class NavigationProbe
{
    internal static void Show(Window owner, string request)
    {
        string address = request == "1" ? "https://example.com/" : request;
        var frame = new Frame { NavigationUIVisibility = System.Windows.Navigation.NavigationUIVisibility.Visible };
        frame.Navigating += (_, e) => Log($"navigating {e.Uri} {e.Content} {e.NavigationMode}");
        frame.Navigated += (_, e) => Log($"navigated {e.Uri} {(e.Content as Page)?.Title ?? e.Content} back={frame.CanGoBack} forward={frame.CanGoForward}");
        frame.NavigationFailed += (_, e) =>
        {
            Log($"failed {e.Uri} {e.Exception.GetType().Name}: {e.Exception.Message}");
            e.Handled = true;
        };
        frame.Navigate(FirstPage());
        var window = new Window { Title = "Navigation", Owner = owner, Width = 340, Height = 480, Content = frame };
        window.Show();

        Page FirstPage() => CreatePage("First",
            Link("Second page", () => frame.Navigate(CreatePage("Second", Link("Back", frame.GoBack)))),
            Link("Mail", "mailto:someone@example.com?subject=LibreWPF"),
            Link("Web page", address));
    }

    private static Page CreatePage(string title, params Hyperlink[] links)
    {
        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 24 });
        foreach (Hyperlink link in links)
            panel.Children.Add(new TextBlock(link) { FontSize = 18, Padding = new Thickness(0, 12, 0, 12) });
        return new Page { Title = title, Content = panel };
    }

    private static Hyperlink Link(string text, Action click)
    {
        var link = new Hyperlink(new Run(text));
        link.Click += (_, _) => click();
        return link;
    }

    private static Hyperlink Link(string text, string address)
    {
        var link = new Hyperlink(new Run(text)) { NavigateUri = new Uri(address) };
        link.Click += (_, _) => Log("click " + address);
        return link;
    }

    private static void Log(string message) => Console.WriteLine("[Xsg] nav: " + message);
}
