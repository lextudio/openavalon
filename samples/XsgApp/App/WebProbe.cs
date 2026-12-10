using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button; // Android has one too

namespace XsgApp;

/// <summary>
/// XSG_WEB=&lt;address&gt; (iOS: SIMCTL_CHILD_XSG_WEB=...; desktop: the window's content) shows that page in a WebBrowser with buttons to go back,
/// forward, refresh and stop showing it. XSG_WEB=1 shows a page from a string. XSG_WEB=check:&lt;address&gt; goes through the kinds of navigation,
/// one every second and a half, with the pages /a, /b and /self of a local server at that address. XSG_WEB=script calls functions of a page, and
/// the page calls the application and shows its dialogs. The log shows the events.
/// </summary>
internal static class WebProbe
{
    public static string? Requested => Environment.GetEnvironmentVariable("XSG_WEB") is { Length: > 0 } value ? value : null;

    public static void Show(Window owner) =>
        new Window { Title = "Web", Owner = owner, Width = 350, Height = 560, Content = CreatePanel() }.Show();

    public static FrameworkElement CreatePanel()
    {
        System.Diagnostics.Trace.Listeners.Add(new System.Diagnostics.ConsoleTraceListener()); // the control warns about pages it cannot load
        var browser = new WebBrowser();
        var buttons = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var status = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) };
        var panel = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(status);
        panel.Children.Add(browser);

        void Log(string text)
        {
            status.Text = text;
            Console.WriteLine("[Xsg] web " + text);
        }

        string State() => $"source={browser.Source?.ToString() ?? "null"} back={browser.CanGoBack} forward={browser.CanGoForward}";
        void AddButton(string text, Action action)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 4, 10, 4) };
            button.Click += (_, _) => action();
            buttons.Children.Add(button);
        }

        AddButton("Back", browser.GoBack);
        AddButton("Forward", browser.GoForward);
        AddButton("Refresh", browser.Refresh);
        AddButton("Hide", () => browser.Visibility = browser.IsVisible ? Visibility.Hidden : Visibility.Visible);

        bool cancelNext = false;
        browser.Navigating += (_, e) =>
        {
            e.Cancel = cancelNext;
            cancelNext = false;
            Log($"navigating {e.Uri?.ToString() ?? "null"} cancel={e.Cancel}");
        };
        browser.Navigated += (_, e) => Log($"navigated {e.Uri?.ToString() ?? "null"}");
        browser.LoadCompleted += (_, e) => Log($"completed {e.Uri?.ToString() ?? "null"} {State()}");

        const string Text = "<!doctype html><meta name=viewport content='width=device-width'><h1>Text ü 中文</h1><p>A page from a string.</p>";
        string request = Requested ?? "1";
        bool isStarted = false;
        panel.Loaded += (_, _) =>
        {
            if (isStarted) // on a phone also after a dialog over this window has closed
                return;
            isStarted = true;
            if (request == "script")
                CheckScripts();
            else if (request == "1")
                browser.NavigateToString(Text);
            else if (request.StartsWith("check:", StringComparison.Ordinal))
                Check(request["check:".Length..].TrimEnd('/'));
            else
                browser.Source = new Uri(request);
        };
        return panel;

        void CheckScripts()
        {
            browser.ObjectForScripting = new ScriptTarget(browser, Log);
            browser.LoadCompleted += (_, _) =>
            {
                Call("add", 1, 2.5);
                Call("add", "ü ", "中文 </script>");
                Call("add", 1, 2);
                Call("kind", true);
                Call("kind", [null]);
                Call("kind", DBNull.Value);
                Call("nothing");
                Call("nullValue");
                Call("anObject");
                Call("fails");
                Call("missing");
                Call("eval", "document.title");
                Call("frameAnswer"); // a frame must not reach the application
                Call("useApplication");
                Log("title " + browser.InvokeScript("eval", "document.title"));
                Call("dialogs");
                Log("scripts done");
            };
            browser.NavigateToString("""
                <!doctype html><title>Scripts</title><meta name=viewport content='width=device-width'><h1>Scripts</h1><pre id=log></pre><script>
                function add(a, b) { return a + b; }
                function kind(a) { return a === null ? "null" : typeof a; }
                function nothing() { }
                function nullValue() { return null; }
                function anObject() { return {}; }
                function fails() { throw new Error("on purpose"); }
                function attempt(action) { try { return String(action()); } catch (e) { return "error: " + e.message; } }
                function useApplication() {
                    const x = window.external, results = [
                        attempt(() => x.Greet("ü")), attempt(() => x.greet("case")), attempt(() => x.Sum(1, 2)), attempt(() => x.Sum(1)), attempt(() => x.Sum("a", 1)),
                        attempt(() => x.Name), attempt(() => { x.Name = "new"; return x.Name; }), attempt(() => x.Missing), attempt(() => x.Missing()),
                        attempt(() => x.Fail()), attempt(() => x.Pick(1)), attempt(() => x.Pick("1")), attempt(() => "Greet" in x), attempt(() => x.Greet({})),
                        attempt(() => x.CallBack())];
                    document.getElementById("log").textContent = results.join("\n");
                    document.title = "changed";
                    return results.join(" | ");
                }
                function dialogs() { alert("An alert ü"); return confirm("A question?") + " " + prompt("A prompt", "x"); }
                window.external.Greet("while loading");
                function frameAnswer() { return window.fromFrame; }
                </script>
                <iframe srcdoc="<script>parent.fromFrame = 'frame got ' + prompt('LibreWPF.window.external', JSON.stringify(['call', 'Greet', ['s', 'frame']]))</script>"></iframe>
                """);

            void Call(string function, params object?[] arguments)
            {
                try
                {
                    object? result = browser.InvokeScript(function, arguments);
                    Log($"{function} = {(result is null ? "null" : $"{result} ({result.GetType().Name})")}");
                }
                catch (Exception e)
                {
                    Log($"{function} threw {e.GetType().Name} 0x{e.HResult:X8} {e.Message}");
                }
            }
        }

        void Check(string server)
        {
            string file = Path.Combine(Path.GetTempPath(), "xsg page ü.html");
            File.WriteAllText(file, "<h1>File</h1>");
            var steps = new Queue<(string Name, Action Run)>(
            [
                ("string", () => browser.NavigateToString(Text)),
                ("refreshed string", browser.Refresh),
                ("page", () => browser.Navigate(new Uri(server + "/a"))),
                ("second page", () => browser.Navigate(server + "/b")),
                ("back", browser.GoBack),
                ("forward", browser.GoForward),
                ("refresh", browser.Refresh),
                ("refresh without cache", () => browser.Refresh(noCache: true)),
                ("cancelled", () => { cancelNext = true; browser.Navigate(server + "/a"); }),
                ("post with header", () => browser.Navigate(new Uri(server + "/b"), null, Encoding.UTF8.GetBytes("x=1"), "X-Test: yes\r\n")),
                ("script of the page", () => browser.Navigate(server + "/self")),
                ("page, replaced at once by a string", () => { browser.Navigate(server + "/a"); browser.NavigateToString(Text); }),
                ("string, replaced at once by a page", () => { browser.NavigateToString(Text); browser.Navigate(server + "/a"); }),
                ("not found", () => browser.Navigate(server + "/missing")),
                ("no server", () => browser.Navigate("http://localhost:8799/")),
                ("file", () => browser.Navigate(new Uri(file))),
                ("null", () => browser.Source = null),
                ("hidden", () => browser.Visibility = Visibility.Collapsed),
                ("visible", () => { browser.Visibility = Visibility.Visible; browser.Navigate(server + "/a"); }),
                ("removed", () => panel.Children.Remove(browser)),
                ("added", () => panel.Children.Add(browser)),
            ]);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += (_, _) =>
            {
                Log("state " + State());
                if (steps.TryDequeue(out var step))
                {
                    Log("== " + step.Name);
                    step.Run();
                    return;
                }
                timer.Stop();
                Log("done");
            };
            timer.Start();
        }
    }

    /// <summary>What the page sees as window.external.</summary>
    [System.Runtime.InteropServices.ComVisible(true)]
    public sealed class ScriptTarget(WebBrowser browser, Action<string> log)
    {
        public string Name { get; set; } = "name";

        public string Greet(string name)
        {
            log("greet " + name);
            return "Hello " + name;
        }

        public double Sum(double a, double b = 10) => a + b;

        public string Pick(string value) => "string " + value;

        public string Pick(int value) => "int " + value;

        public void Fail() => throw new InvalidOperationException("of the application");

        public object CallBack() => browser.InvokeScript("add", 1, 1);
    }
}
