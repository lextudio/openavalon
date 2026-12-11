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
        MainView.EnsureTheme();
#if IOS || ANDROID
        LogPlatformTheme();
        LibreWPF.Hosting.PlatformTheme.Changed += (_, _) =>
            Dispatcher.BeginInvoke(ApplyPlatformTheme, System.Windows.Threading.DispatcherPriority.Background);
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
        // XSG_DIALOG=startup shows a message box before there is any window.
        if (Environment.GetEnvironmentVariable("XSG_DIALOG") == "startup")
        {
            ShutdownMode mode = ShutdownMode;
            ShutdownMode = ShutdownMode.OnExplicitShutdown; // the message box is a window here, and the last one that closes
            Console.WriteLine("[Xsg] startup: " + MessageBox.Show("Before the main window", "XSG", MessageBoxButton.YesNo));
            ShutdownMode = mode;
        }
        MainWindow.Show();
        // XSG_DIALOG=1 (iOS: SIMCTL_CHILD_XSG_DIALOG=1; Android: adb shell setprop debug.mono.env XSG_DIALOG=1) shows a small
        // owned dialog two seconds in: on a phone it floats as a card over the main window.
        if (Environment.GetEnvironmentVariable("XSG_DIALOG") == "1")
        {
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) => { timer.Stop(); ShowAbout(MainWindow); };
            timer.Start();
        }
        // XSG_FILE=open, openmany, save or folder: a file dialog two seconds in (FileProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_FILE") is { Length: > 0 } fileMode)
            FileProbe.Start(MainWindow, fileMode);
        // XSG_NAV=1 or the address of a web page: a Frame with pages and links (NavigationProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_NAV") is { Length: > 0 } address)
            NavigationProbe.Show(MainWindow, address);
        // XSG_CONTROLS=1 to 4: controls to try by touch; 5: a hardware keyboard and mouse; 6: a screen reader (ControlsProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_CONTROLS") is { Length: > 0 } controls)
            ControlsProbe.Show(MainWindow, controls);
        // XSG_PRINT=1: printing (PrintProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_PRINT") is { Length: > 0 })
            PrintProbe.Show(MainWindow);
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
        if (Environment.GetEnvironmentVariable("XSG_SHADER") is { Length: > 0 })
            ShaderProbe.Show(MainWindow);
        // XSG_GLYPHS=1: a GlyphRun built from a GlyphTypeface, drawn as an image and a brush (GlyphProbe.cs).
        if (Environment.GetEnvironmentVariable("XSG_GLYPHS") == "1")
            GlyphProbe.Show(MainWindow);
        // XSG_MEDIA=1 or a file path: a MediaElement playing a tone or that sound or video file (MediaProbe.cs).
        if (MediaProbe.Requested != null)
            MediaProbe.Show(MainWindow);
        // XSG_WEB=1 or an address: a WebBrowser (WebProbe.cs).
        if (WebProbe.Requested != null)
            WebProbe.Show(MainWindow);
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
    private void LogPlatformTheme() =>
        Console.WriteLine($"[Xsg] PlatformTheme {(LibreWPF.Hosting.PlatformTheme.IsDark ? "dark" : "light")} ApplicationBackgroundBrush={TryFindResource("ApplicationBackgroundBrush")} FontScale={LibreWPF.Hosting.PlatformTheme.FontScale:0.##} HighContrast={LibreWPF.Hosting.PlatformTheme.HighContrast} SystemParameters.HighContrast={SystemParameters.HighContrast}");

    // ThemeMode.System follows the phone's appearance by itself; the text size is the app's to apply.
    private void ApplyPlatformTheme()
    {
        LogPlatformTheme();
        // Follow the phone's text size: text without its own FontSize inherits the window's.
        if (MainWindow != null)
            MainWindow.FontSize = SystemFonts.MessageFontSize * LibreWPF.Hosting.PlatformTheme.FontScale;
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
        if (OperatingSystem.IsBrowser())
        {
            // ShowDialog cannot block in a browser: show it and react to Closed.
            ok.Click += (_, _) => dialog.Close();
            dialog.Show();
            return;
        }
        ok.Click += (_, _) => dialog.DialogResult = true;
        // A dialog over the dialog, and one from the code that closes it (Back on Android closes it too).
        var ask = new System.Windows.Controls.Button { Content = "Ask", Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(24, 6, 24, 6), HorizontalAlignment = HorizontalAlignment.Right };
        ask.Click += (_, _) => Console.WriteLine("[Xsg] MessageBox returned " + MessageBox.Show(dialog, "A message box over the dialog?", "XSG", MessageBoxButton.YesNoCancel, MessageBoxImage.Question));
        panel.Children.Add(ask);
        dialog.Closing += (_, e) =>
        {
            MessageBoxResult result = MessageBox.Show(dialog, "Close the dialog?", "XSG", MessageBoxButton.OKCancel);
            Console.WriteLine("[Xsg] closing: " + result);
            e.Cancel = result != MessageBoxResult.OK;
        };
        Console.WriteLine("[Xsg] ShowDialog returned " + (dialog.ShowDialog()?.ToString() ?? "null"));
    }
}
