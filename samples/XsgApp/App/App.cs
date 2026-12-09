using System.Windows;
using XsgApp.Ui;

namespace XsgApp;

/// <summary>
/// The application, written as on the desktop: OnStartup shows the main window. On iOS and Android, LibreWPF.Sdk generates
/// the platform entry point (UIKit scene or Activity, GPU surface, frame clock, touch) and runs this class
/// (LibreWpfApplication in Xsg.csproj); the desktop head keeps its own Program for the check and capture modes.
/// </summary>
public sealed class App : System.Windows.Application
{
    protected override void OnExit(ExitEventArgs e)
    {
        Console.WriteLine("[Xsg] Application.Exit");
        base.OnExit(e);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Console.WriteLine("[Xsg] Application.Startup");
#if IOS || ANDROID
        // XSG_THEMEMODE=1 (iOS: SIMCTL_CHILD_XSG_THEMEMODE=1; Android: adb shell setprop debug.mono.env XSG_THEMEMODE=1): use
        // WPF's in-box Fluent through ThemeMode.System instead of the sample's own dictionary, and log the background it resolves.
        if (Environment.GetEnvironmentVariable("XSG_THEMEMODE") == "1")
        {
#pragma warning disable WPF0001
            ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
            LogThemeMode();
            LibreWPF.Hosting.PlatformTheme.Changed += (_, _) =>
                Dispatcher.BeginInvoke(LogThemeMode, System.Windows.Threading.DispatcherPriority.Background);
        }
        else
        {
            MainView.EnsureTheme();
            // The sample merges its own compiled Fluent dictionary instead of using ThemeMode: follow the phone's appearance by hand.
            ApplyPlatformTheme();
            LibreWPF.Hosting.PlatformTheme.Changed += (_, _) => ApplyPlatformTheme();
        }
#else
        MainView.EnsureTheme();
#endif
        var view = new MainView();
        // Runs after MainView's own handler: logs the count the page shows (the device checks read it).
        view.TapButton.Click += (_, _) => Console.WriteLine($"[Xsg] clicks={view.Clicks}");
        MainWindow = new System.Windows.Window { Title = "XSG", Content = view };
        // A phone's back gesture or the app ending closes the window through WPF, as a desktop close button does.
        MainWindow.Closing += (_, _) => Console.WriteLine("[Xsg] Window.Closing");
        MainWindow.Closed += (_, _) => Console.WriteLine("[Xsg] Window.Closed");
        // Foreground and background, as the device checks read them.
        MainWindow.Activated += (_, _) => Console.WriteLine("[Xsg] Window.Activated");
        MainWindow.Deactivated += (_, _) => Console.WriteLine("[Xsg] Window.Deactivated");
        Activated += (_, _) => Console.WriteLine("[Xsg] Application.Activated");
        Deactivated += (_, _) => Console.WriteLine("[Xsg] Application.Deactivated");
#if IOS || ANDROID
        LibreWPF.Hosting.AppLifecycle.EnteredBackground += (_, _) => Console.WriteLine("[Xsg] AppLifecycle.EnteredBackground");
        LibreWPF.Hosting.AppLifecycle.LeavingBackground += (_, _) => Console.WriteLine("[Xsg] AppLifecycle.LeavingBackground");
        InsetsProbe.Attach(MainWindow);
        // Links (xsg://...) and low-memory warnings, as the device checks read them. A link-started iOS app has no console,
        // so these lines also go to Documents/xsg-events.log in the app's data container.
        if (LibreWPF.Hosting.AppLifecycle.LaunchUri is { } launchUri)
        {
            LogEvent("LaunchUri " + launchUri);
            LogDocument(launchUri);
        }
        LibreWPF.Hosting.AppLifecycle.UriActivated += (_, e) =>
        {
            LogEvent("UriActivated " + e.Uri);
            LogDocument(e.Uri);
        };
        LibreWPF.Hosting.AppLifecycle.MemoryPressure += (_, _) => LogEvent("MemoryPressure");
        // XSG_BACK=1 (Android: adb shell setprop debug.mono.env XSG_BACK=1): the page handles the first back gesture itself
        // (PlatformNavigation.BackRequested), so only the second one closes the window.
        if (Environment.GetEnvironmentVariable("XSG_BACK") == "1")
        {
            int backs = 0;
            LibreWPF.Hosting.PlatformNavigation.AddBackRequestedHandler(view, (_, e) =>
            {
                e.Handled = ++backs == 1;
                Console.WriteLine($"[Xsg] BackRequested #{backs} handled={e.Handled}");
            });
        }
#endif
#if IOS || ANDROID
        MainWindow.FontSize = SystemFonts.MessageFontSize * LibreWPF.Hosting.PlatformTheme.FontScale;
#endif
        MainWindow.Show();
        // XSG_DIALOG=1 (iOS: SIMCTL_CHILD_XSG_DIALOG=1; Android: adb shell setprop debug.mono.env XSG_DIALOG=1) shows a small
        // owned window two seconds in: on a phone it floats as a card over the main window.
        if (Environment.GetEnvironmentVariable("XSG_DIALOG") == "1")
        {
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) => { timer.Stop(); ShowAbout(MainWindow); };
            timer.Start();
        }
#if IOS || ANDROID
        // XSG_ESSENTIALS=1 (iOS: SIMCTL_CHILD_XSG_ESSENTIALS=1; Android: adb shell setprop debug.mono.env XSG_ESSENTIALS=1): a card
        // with MAUI Essentials probes (EssentialsProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_ESSENTIALS") == "1")
            EssentialsProbe.Show(MainWindow);
        // XSG_TEXT=1: a card with text, number and password boxes for the platform keyboard (TextProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_TEXT") == "1")
            TextProbe.Show(MainWindow);
        // XSG_TOUCH=1: a tile to drag, pinch and rotate and a panning list of buttons, logging touch, manipulation, click and
        // scroll events (TouchProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_TOUCH") == "1")
            TouchProbe.Show(MainWindow);
        // XSG_ANIM=1: a turning square, a fade-in and an indeterminate progress bar, logging the animation clock (AnimationProbe.cs).
        // XSG_ANIM=page shows them as a page of their own instead of a floating window over the main page.
        if (Environment.GetEnvironmentVariable("XSG_ANIM") is "1" or "page")
            AnimationProbe.Show(MainWindow, asPage: Environment.GetEnvironmentVariable("XSG_ANIM") == "page");
        // XSG_POPUP=1: a ComboBox, a Popup and a ContextMenu, logging where each popup's content goes (PopupProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_POPUP") == "1")
            PopupProbe.Show(MainWindow);
        // XSG_CACHE=1: the same text drawn directly and under a BitmapCache, to compare their sharpness (CacheProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_CACHE") == "1")
            CacheProbe.Show(MainWindow);
        // XSG_SHADER=1: ShaderEffects sampling a VisualBrush, an ImageBrush and their own input (ShaderProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_SHADER") == "1")
            ShaderProbe.Show(MainWindow);
        // XSG_GLYPHS=1: a GlyphRun built from a GlyphTypeface, drawn as an image and a brush (GlyphProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_GLYPHS") == "1")
            GlyphProbe.Show(MainWindow);
        // XSG_SCENES=1: opens a window in a scene of its own on an iPad (ScenesProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_SCENES") == "1")
            ScenesProbe.Schedule();
        // XSG_SEAMS=1: borders whose triangulated backgrounds show uncovered or doubly covered pixels (SeamsProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_SEAMS") == "1")
            SeamsProbe.Show();
#if IOS
        // XSG_UNIVERSALLINK=1: hands the scene delegate a universal-link activity (UniversalLinkProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_UNIVERSALLINK") == "1")
            UniversalLinkProbe.Schedule();
#endif
        // XSG_DEFERRAL=<seconds>: saves asynchronously under a background deferral when the app leaves the screen (DeferralProbe.cs).
        if (double.TryParse(Environment.GetEnvironmentVariable("XSG_DEFERRAL"), System.Globalization.CultureInfo.InvariantCulture, out double deferralSeconds))
            DeferralProbe.Attach(deferralSeconds);
#endif
    }

#if IOS || ANDROID
    private void LogThemeMode() =>
        Console.WriteLine($"[Xsg] ThemeMode.System dark={LibreWPF.Hosting.PlatformTheme.IsDark} ApplicationBackgroundBrush={TryFindResource("ApplicationBackgroundBrush")}");

    private void ApplyPlatformTheme()
    {
        bool dark = LibreWPF.Hosting.PlatformTheme.IsDark;
        Console.WriteLine($"[Xsg] PlatformTheme {(dark ? "dark" : "light")} FontScale={LibreWPF.Hosting.PlatformTheme.FontScale:0.##} HighContrast={LibreWPF.Hosting.PlatformTheme.HighContrast} SystemParameters.HighContrast={SystemParameters.HighContrast}");
        // Follow the phone's text size: text without its own FontSize inherits the window's.
        if (MainWindow != null)
            MainWindow.FontSize = SystemFonts.MessageFontSize * LibreWPF.Hosting.PlatformTheme.FontScale;
        Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/XsgApp.FluentTheme;component/Themes/Fluent.{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute)
        };
    }
#endif

#if IOS || ANDROID
    // A document (file:// on iOS, content:// on Android) rather than an xsg:// link: log its first line.
    private static void LogDocument(Uri uri)
    {
        if (uri.Scheme is not ("file" or "content")) return;
        try
        {
            using var reader = new StreamReader(LibreWPF.Hosting.AppLifecycle.OpenRead(uri));
            LogEvent("document first line: " + reader.ReadLine());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LogEvent("document not readable: " + e.GetType().Name + " " + e.Message);
        }
    }

    internal static void LogEvent(string text)
    {
        Console.WriteLine("[Xsg] " + text);
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "xsg-events.log");
            File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {text}{Environment.NewLine}");
        }
        catch (IOException) { }
    }
#endif

    private static void ShowAbout(System.Windows.Window owner)
    {
        var ok = new System.Windows.Controls.Button { Content = "OK", IsDefault = true, Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(24, 6, 24, 6), HorizontalAlignment = HorizontalAlignment.Right };
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = "About XSG", FontSize = 20, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = "A WPF window with an owner and a width, shown over the main window.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(ok);
        var dialog = new System.Windows.Window { Title = "About", Owner = owner, Width = 320, SizeToContent = SizeToContent.Height, Content = panel };
        dialog.Closed += (_, _) => Console.WriteLine("[Xsg] About closed");
        if (OperatingSystem.IsIOS())
        {
            ok.Click += (_, _) => dialog.DialogResult = true;
            Console.WriteLine("[Xsg] ShowDialog returned " + dialog.ShowDialog());
        }
        else
        {
            // ShowDialog cannot block on Android: show it and react to Closed.
            ok.Click += (_, _) => dialog.Close();
            dialog.Show();
        }
    }
}
