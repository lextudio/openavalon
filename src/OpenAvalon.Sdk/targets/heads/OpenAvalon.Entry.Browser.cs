// Compiled into the -browser head of an OpenAvalon.Sdk single project (OpenAvalon.Heads.targets; OpenAvalonGenerateEntryPoint=false
// keeps the project's own entry point). Generalized from the XsgApp sample's Platforms/Browser/Program.cs.
// No implicit usings: a project may turn them off, and WPF removes System.IO from them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using ProGPU.Backend;
using ProGPU.Browser;
using Silk.NET.WebGPU;

namespace LibreWPF.Hosting;

/// <summary>
/// The browser entry point: one canvas (#progpu-canvas), the browser's WebGPU device behind a WgpuContext, and one
/// LibreWpfSurfaceHost that shows the application's windows, as on a phone. It runs the project's Application
/// (OpenAvalonApplication, default $(RootNamespace).App; its OnStartup or StartupUri shows the main window), then renders a
/// frame on each animation frame. openavalon-input.js forwards the page's pointer, mouse, wheel, key, paste, focus,
/// on-screen keyboard and color scheme events to the exports below.
/// </summary>
public static partial class LibreWpfBrowserEntry
{
    private static LibreWpfSurfaceHost? s_host;
    private static double s_scale = 1;
    private static BrowserTextInput? s_textInput;
    private static readonly PageClipboard s_clipboard = new();

    public static async Task Main()
    {
        await JSHost.ImportAsync("openavalon-input", "../openavalon-input.js");
        await JSHost.ImportAsync("openavalon-dialogs", "../openavalon-dialogs.js");
        await JSHost.ImportAsync("openavalon-files", "../openavalon-files.js");
        try
        {
            var capabilities = await BrowserGpuRuntime.InitializeAsync(new BrowserAppHostOptions
            {
                CanvasSelector = "#progpu-canvas",
                ExecutionMode = BrowserExecutionMode.Auto,
                GpuProfile = BrowserGpuProfile.Full
            });
            if (!capabilities.IsSupported)
            {
                SetStatus("WebGPU is unavailable: " + string.Join("; ", capabilities.Diagnostics));
                Loaded();
                return;
            }
            using var gpu = BrowserGpuContext.Create(capabilities);
            WgpuContext context = gpu.Context;

            System.Windows.Media.ProGPU.ProGpuWpfNativeMediaServices.Initialize();
            // No system fonts in a browser: the SDK serves the app's fonts and LibreWPF's under fonts/ (LibreWpfEntry.Fonts);
            // fetch each into the virtual file system and register it. ?fonts=a.ttf,b.ttc adds more files from fonts/, for
            // the scripts the served fonts lack (WPF's font fallback finds them by family name).
            Directory.CreateDirectory("/fonts");
            using (var http = new HttpClient { BaseAddress = new Uri(BaseUri()) })
            {
                foreach (string font in LibreWpfEntry.Fonts.Concat(ExtraFonts(Query())).Distinct(StringComparer.Ordinal))
                {
                    File.WriteAllBytes("/fonts/" + font, await http.GetByteArrayAsync("fonts/" + Uri.EscapeDataString(font)));
                    System.Windows.Media.ApplicationFonts.AddFile("/fonts/" + font);
                }
            }
            var (w, h, scale) = Metrics();
            // Before the host, which uses the loop for Dispatcher.PushFrame too.
            string whyNoDialogs = WhyNoDialogs();
            if (whyNoDialogs.Length == 0)
                LibreWpfSurfaceHost.NestedLoop = keepRunning => RunNestedLoop(context, keepRunning);
            // The host takes the application's windows, as on a phone, and comes before the application, which reads what
            // the host sets up. The page owns the event loop: Run shows the main window and returns.
            s_host = new LibreWpfSurfaceHost(context, context.SwapChainFormat);
            // After the host: PushFrame returns at once then, and only a dialog fails.
            if (whyNoDialogs.Length > 0)
                LibreWpfSurfaceHost.NestedLoop = _ => throw new PlatformNotSupportedException(
                    "Window.ShowDialog cannot wait in this page. " + whyNoDialogs + " Call Show() and handle Closed instead.");
            s_host.Resize(w, h, scale);
            s_scale = scale;
            // One surface: it has the keyboard, and the page is in front until the browser says otherwise (Active).
            LibreWpfWindowRouter.SetKeyHost(s_host);
            s_host.SetActive(true);
            // The page's clipboard: WPF's copy writes it; a paste event hands its contents over before WPF pastes (Paste), and a
            // menu's Paste reads it (ReadClipboardBeforePaste). What it holds before that is unknown: empty text keeps Paste enabled.
            if (whyNoDialogs.Length == 0)
                System.Windows.EventManager.RegisterClassHandler(typeof(System.Windows.Window), System.Windows.Input.CommandManager.PreviewExecutedEvent,
                    new System.Windows.Input.ExecutedRoutedEventHandler((_, e) => ReadClipboardBeforePaste(context, e.Command)), true);
            System.Windows.Media.ProGPU.Platform.WpfHostClipboard.Use(s_clipboard);
            LibreWpfFileDialogs.EnsureRegistered();
            // WPF's mouse cursor becomes the canvas's CSS cursor.
            LibreWpfSurfaceHost.UsePlatformCursor(SetCursor);
            Console.WriteLine($"[OpenAvalon] browser started: {w}x{h} @{scale} format={context.SwapChainFormat} adapter={capabilities.AdapterName}");
            Install("#progpu-canvas", typeof(LibreWpfBrowserEntry).Assembly.GetName().Name + ".dll");
            // The input method and text without a key, through TextCore's hidden textarea (OpenAvalon.BrowserTextInput.cs).
            // Not awaited: its continuation is queued to the dispatcher, which only the frames below run.
            _ = StartTextInputAsync(s_host);
            // After the page's input: a dialog in OnStartup waits here for its answer, and draws its own frames.
            LibreWpfEntry.CreateApplication().Run();

            while (true)
            {
                // Not back through the dispatcher's synchronization context, which the host installs: its queue runs
                // only when a frame pumps it, so the loop would wait for itself.
                s_loopDraws = true;
                await NextAnimationFrameAsync(true).ConfigureAwait(false);
                s_loopDraws = false;
                RenderFrame(context);
                ShowPage();
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("[OpenAvalon] browser start failed: " + e);
            Loaded();
            SetStatus(e.ToString());
        }
    }

    /// <summary>What input goes to: the main window (the host shows the application's windows on the one canvas).</summary>
    private static System.Windows.UIElement? Root => System.Windows.Application.Current?.MainWindow;

    private static async Task StartTextInputAsync(LibreWpfSurfaceHost host)
    {
        try
        {
            s_textInput = await BrowserTextInput.CreateAsync(host, "#progpu-canvas");
            if (s_textInput == null) Console.Error.WriteLine("[OpenAvalon] no text input: TextCore found no canvas.");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("[OpenAvalon] no text input: " + e);
        }
    }

    // Takes the page's "Loading" cover away: at the first picture, which may be a dialog's, or after the first frame without one.
    private static void ShowPage()
    {
        if (s_shown) return;
        s_shown = true;
        Loaded();
    }

    private static bool s_shown;

    // The loop in Main waits for its next frame. Not while a dialog opened by one of its frames holds that frame up.
    private static bool s_loopDraws;

    // Window.ShowDialog, MessageBox.Show and Dispatcher.PushFrame: the call waits here, suspended, while the page goes on.
    private static void RunNestedLoop(WgpuContext context, Func<bool> keepRunning)
    {
        if (!keepRunning()) return;
        string? why = CannotWait() switch
        {
            1 => "from a JavaScript function that .NET called",
            2 => "from the callback of a System.Threading.Timer, or from code after an await of Task.Delay without the dispatcher",
            _ => null,
        };
        if (why != null)
            throw new InvalidOperationException($"Window.ShowDialog, MessageBox.Show and Dispatcher.PushFrame cannot wait in a call {why}. Use Dispatcher.BeginInvoke.");
        do
        {
            WaitForFrame();
            if (!s_loopDraws) RenderFrame(context);
        }
        while (keepRunning());
    }

    [DllImport("openavalon_wait", EntryPoint = "openavalon_wait_for_frame")] // heads/browser/openavalon_wait.c
    private static extern void WaitForFrame();

    [DllImport("openavalon_wait", EntryPoint = "openavalon_cannot_wait")]
    private static extern int CannotWait();

    [JSImport("whyNot", "openavalon-dialogs")]
    private static partial string WhyNoDialogs();

    private static unsafe void RenderFrame(WgpuContext context)
    {
        if (s_host == null) return;
        var (w, h, scale) = Metrics();
        s_host.Resize(w, h, scale);
        s_scale = scale;
        LibreWpfSurfaceHost.PumpDispatcher();
        // The hidden text area follows the caret, so that an input method opens its candidates there.
        s_host.UpdateTextInput();
        // Keeps the underline of the text being composed where that text is.
        s_host.UpdateTextSelection();
        s_textInput?.Update(s_host.TextInputCaretRect(), scale);
        // Every frame pumps the dispatcher; the GPU frame runs only when WPF changed something, as in the phone heads. The
        // canvas keeps its picture meanwhile; a new size clears it, and Resize above asks for a frame then.
        if (!s_host.NeedsRender) return;
        if (!context.TryReconfigureIfNeeded(w, h)) return;
        var surfaceTexture = new SurfaceTexture();
        context.Api.SurfaceGetCurrentTexture(context.Surface, &surfaceTexture);
        if (surfaceTexture.Status != SurfaceGetCurrentTextureStatus.Success)
        {
            if (surfaceTexture.Texture != null) context.Api.TextureRelease(surfaceTexture.Texture);
            s_host.InvalidateRender();
            return;
        }
        var viewDescriptor = new TextureViewDescriptor
        {
            Format = context.SwapChainFormat,
            Dimension = TextureViewDimension.Dimension2D,
            MipLevelCount = 1,
            ArrayLayerCount = 1,
            Aspect = TextureAspect.All
        };
        TextureView* view = context.Api.TextureCreateView(surfaceTexture.Texture, &viewDescriptor);
        try
        {
            s_host.Render(view);
            context.Api.SurfacePresent(context.Surface);
            ShowPage();
        }
        finally
        {
            if (view != null) context.Api.TextureViewRelease(view);
            context.Api.TextureRelease(surfaceTexture.Texture);
        }
    }

    // ---- Input, called by openavalon-input.js. Coordinates are device pixels.

    /// <summary>
    /// Runs what the page reports. On the desktop input is a dispatcher operation, so an exception of an application's
    /// handler reaches <c>Application.DispatcherUnhandledException</c>; here it would go to the browser's console only.
    /// One that nobody handles still does.
    /// </summary>
    internal static void Handle(Action input)
    {
        // The page's calls come without a synchronization context: an await would go on outside the dispatcher.
        var context = new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher);
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Send, (Delegate)new Action(() =>
        {
            // An await in a handler goes on at the usual priority, not at this call's.
            SynchronizationContext.SetSynchronizationContext(context);
            input();
        }));
    }

    /// <summary>The focused element and the elements under a point (device pixels), innermost first: a diagnostic.</summary>
    [JSExport]
    public static string DescribeAt(double x, double y)
    {
        var parts = new List<string> { "focus=" + System.Windows.Input.Keyboard.FocusedElement?.GetType().Name };
        var hit = Root?.InputHitTest(new System.Windows.Point(x / s_scale, y / s_scale)) as System.Windows.DependencyObject;
        for (System.Windows.DependencyObject? node = hit; node != null && parts.Count < 40; node = EditableParent(node))
            parts.Add(node.GetType().Name);
        return string.Join(" > ", parts);
    }

    private static System.Windows.DependencyObject? EditableParent(System.Windows.DependencyObject node) =>
        (node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(node) : null)
        ?? System.Windows.LogicalTreeHelper.GetParent(node)
        ?? (node as System.Windows.FrameworkElement)?.TemplatedParent;

    /// <summary>
    /// Whether a tap at this point (device pixels) lands on a text box that takes typing. The page asks while the finger
    /// lifts, since a phone's browser shows its keyboard only for a focus given during the tap, and WPF focuses the box
    /// in a later frame. It goes by the point only, so a tap beside a focused box hides the keyboard.
    /// </summary>
    [JSExport]
    public static bool IsEditableAt(double x, double y)
    {
        var hit = Root?.InputHitTest(new System.Windows.Point(x / s_scale, y / s_scale)) as System.Windows.DependencyObject;
        for (System.Windows.DependencyObject? node = hit; node != null; node = EditableParent(node))
        {
            if (Editable(node) is bool editable)
                return editable;
        }
        return false;

        static bool? Editable(System.Windows.DependencyObject? node) => node switch
        {
            System.Windows.Controls.Primitives.TextBoxBase box => box.IsEnabled && !box.IsReadOnly,
            System.Windows.Controls.PasswordBox password => password.IsEnabled,
            System.Windows.UIElement element when LibreWpfSurfaceHost.IsCustomEditor(element) => true,
            _ => null,
        };
    }

    /// <summary>A finger or a pen, by the page's pointer id. kind: 0 down, 1 move, 2 up, 3 cancel.</summary>
    [JSExport]
    public static void Pointer(int kind, int id, double x, double y, bool primary) => Handle(() =>
    {
        if (s_host == null) return;
        // As the phone heads: every finger is a touch (pans, flicks, long presses), and the first one is also the pointer.
        switch (kind)
        {
            case 0: s_textInput?.EndComposition(); s_textInput?.Focus(); s_host.TouchDown(id, x, y); break;
            case 1: s_host.TouchMove(id, x, y); break;
            case 2 or 3: s_host.TouchUp(id, x, y); break;
        }
        if (!primary) return;
        switch (kind)
        {
            case 0: s_host.PointerDown(x, y); break;
            case 1: s_host.PointerMove(x, y); break;
            case 2: s_host.PointerUp(x, y); s_host.PointerLeave(); break;
            case 3: s_host.PointerCancel(); break;
        }
    });

    /// <summary>A mouse. kind: 0 move, 1 button down, 2 button up, 3 leave. button: 1 left, 2 right, 3 middle.</summary>
    [JSExport]
    public static void Mouse(int kind, double x, double y, int button, int modifiers) => Handle(() =>
    {
        if (s_host == null) return;
        var keys = (HardwareModifiers)modifiers;
        switch (kind)
        {
            case 0: s_host.MouseMove(x, y, keys); break;
            case 1: s_textInput?.EndComposition(); s_textInput?.Focus(); s_host.MouseButton(x, y, button, down: true, keys); break;
            case 2: s_host.MouseButton(x, y, button, down: false, keys); break;
            case 3: s_host.MouseLeave(); break;
        }
    });

    [JSExport]
    public static void Wheel(double x, double y, double notches, int modifiers) =>
        Handle(() => s_host?.MouseWheel(x, y, notches, (HardwareModifiers)modifiers));

    /// <summary>A key by its WPF name; text is what it types when nothing handles the key.</summary>
    [JSExport]
    public static void Key(bool down, string name, int modifiers, string? text) => Handle(() =>
    {
        if (s_host == null) return;
        if (down) s_host.KeyDown(name, (HardwareModifiers)modifiers, text);
        else s_host.KeyUp(name, (HardwareModifiers)modifiers);
    });

    /// <summary>The browser's paste event: what it carries becomes WPF's clipboard, then WPF pastes with its own shortcut.</summary>
    [JSExport]
    public static void Paste(string text, string html, byte[] png) => Handle(() =>
    {
        if (s_host == null) return;
        s_clipboard.SetFromPage(text, html, png);
        s_pasting = true;
        try { s_host.KeyDown("V", HardwareModifiers.Control); }
        finally { s_pasting = false; }
        s_host.KeyUp("V", HardwareModifiers.Control);
    });

    // The clipboard has been read for the paste that runs now, or is being read.
    private static bool s_pasting;

    private sealed class PageClipboard : System.Windows.Media.ProGPU.Platform.IWpfHostClipboard
    {
        private const string Text = "text/plain;charset=utf-8", Html = "text/html", Png = "image/png";
        private System.Collections.Generic.Dictionary<string, byte[]> _data = new() { [Text] = [] };

        public long Version { get; private set; }

        public System.Collections.Generic.IReadOnlyCollection<string> GetTypes() => _data.Keys;

        public byte[]? Read(string type) => _data.GetValueOrDefault(type);

        public void Write(System.Collections.Generic.IReadOnlyDictionary<string, byte[]> data)
        {
            _data = new(data);
            Version++;
            SetClipboard(Decode(Text), Decode(Html), _data.GetValueOrDefault(Png));
        }

        internal void SetFromPage(string text, string html, byte[] png)
        {
            // The text WPF copied itself is no news: what it copied may have more than the page takes.
            if (text.Length > 0 && text == Decode(Text)) return;
            _data = new() { [Text] = System.Text.Encoding.UTF8.GetBytes(text) };
            if (html.Length > 0) _data[Html] = System.Text.Encoding.UTF8.GetBytes(html);
            if (png.Length > 0)
            {
                _data[Png] = png;
                if (text.Length == 0) _data.Remove(Text);
            }

            Version++;
        }

        private string? Decode(string type) =>
            _data.TryGetValue(type, out byte[]? bytes) ? System.Text.Encoding.UTF8.GetString(bytes) : null;
    }

    // Paste of a menu, a button or code: the browser sends no paste event, so the page asks for the contents, and the command waits for it.
    private static void ReadClipboardBeforePaste(WgpuContext context, System.Windows.Input.ICommand command)
    {
        if (command != System.Windows.Input.ApplicationCommands.Paste || s_pasting || CannotWait() != 0) return;
        s_pasting = true;
        try
        {
            Task<JSObject?> read = ReadClipboard();
            RunNestedLoop(context, () => !read.IsCompleted);
            if (!read.IsCompletedSuccessfully || read.Result is not { } page) return;
            using (page)
                s_clipboard.SetFromPage(
                    page.GetPropertyAsString("text") ?? "", page.GetPropertyAsString("html") ?? "", page.GetPropertyAsByteArray("png") ?? []);
        }
        finally { s_pasting = false; }
    }

    [JSExport]
    public static void Active(bool active) => Handle(() =>
    {
        s_host?.SetActive(active);
        if (active) s_textInput?.Focus();
    });

    /// <summary>The height (CSS pixels, the host's points) the on-screen keyboard covers at the bottom of the page; 0 when hidden.</summary>
    [JSExport]
    public static void InputPane(double height) => Handle(() => s_host?.SetInputPane(height));

    [JSExport]
    public static void Theme(bool dark) => Handle(() => PlatformTheme.Set(dark));

    private static unsafe (uint Width, uint Height, double Scale) Metrics()
    {
        Span<byte> bytes = stackalloc byte[16];
        fixed (byte* p = bytes) WriteCanvasMetrics((nint)p);
        uint w = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        uint h = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        double s = BitConverter.UInt64BitsToDouble(System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]));
        return (Math.Max(1u, w), Math.Max(1u, h), double.IsFinite(s) && s > 0 ? s : 1);
    }

    [JSImport("nextAnimationFrame", "progpu-browser")]
    private static partial Task<double> NextAnimationFrameAsync(bool vsync);

    [JSImport("writeCanvasMetrics", "progpu-browser")]
    private static partial void WriteCanvasMetrics(nint destination);

    [JSImport("install", "openavalon-input")]
    private static partial void Install(string selector, string assembly);

    [JSImport("baseUri", "openavalon-input")]
    private static partial string BaseUri();

    private static IEnumerable<string> ExtraFonts(string query)
    {
        foreach (string pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!pair.StartsWith("fonts=", StringComparison.Ordinal)) continue;
            foreach (string name in Uri.UnescapeDataString(pair[6..]).Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                // A file name only: it is also a path in the virtual file system.
                if (name == Path.GetFileName(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                    yield return name;
            }
        }
    }

    [JSImport("query", "openavalon-input")]
    private static partial string Query();

    [JSImport("setCursor", "openavalon-input")]
    private static partial void SetCursor(string cursor);

    [JSImport("setClipboard", "openavalon-input")]
    private static partial void SetClipboard(string? text, string? html, byte[]? png);

    [JSImport("readClipboard", "openavalon-input")]
    private static partial Task<JSObject?> ReadClipboard();

    [JSImport("loaded", "openavalon-input")]
    private static partial void Loaded();

    [JSImport("setStatus", "openavalon-input")]
    private static partial void SetStatus(string text);
}
