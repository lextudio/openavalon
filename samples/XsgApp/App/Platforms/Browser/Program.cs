using System.Runtime.InteropServices.JavaScript;
using ProGPU.Backend;
using ProGPU.Browser;
using Silk.NET.WebGPU;
using LibreWPF.Hosting;
using XsgApp.Ui;

namespace XsgBrowser;

/// <summary>One canvas, the browser's WebGPU device behind a WgpuContext, one WPF PresentationSource.</summary>
public static partial class Program
{
    private static LibreWpfSurfaceHost? s_host;
    private static System.Windows.FrameworkElement? s_content;
    private static string? s_clipboard;
    private static System.Windows.Rect? s_caret;

    public static async Task Main()
    {
        await JSHost.ImportAsync("xsg-input", "../xsg-input.js");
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
                return;
            }
            using var gpu = BrowserGpuContext.Create(capabilities);
            WgpuContext context = gpu.Context;

            System.Windows.Media.ProGPU.ProGpuWpfNativeMediaServices.Initialize();
            // No system fonts in a browser: fetch the served font into the virtual file system and register it.
            using (var http = new HttpClient { BaseAddress = new Uri(BaseUri()) })
            {
                Directory.CreateDirectory("/fonts");
                File.WriteAllBytes("/fonts/Inter-Regular.ttf", await http.GetByteArrayAsync("fonts/Inter-Regular.ttf"));
                File.WriteAllBytes("/fonts/LibreWPF.FluentSymbols.ttf", await http.GetByteArrayAsync("fonts/LibreWPF.FluentSymbols.ttf"));
            }
            System.Windows.Media.ApplicationFonts.AddFile("/fonts/Inter-Regular.ttf");
            System.Windows.Media.ApplicationFonts.AddFile("/fonts/LibreWPF.FluentSymbols.ttf");
            // ?fonts=a.ttf,b.ttc: more files served from wwwroot/fonts, for the scripts Inter lacks. WPF's font fallback
            // finds them by family name (Chinese, Japanese and Korean text: a Noto Sans CJK or Hiragino Sans GB file).
            foreach (string font in ExtraFonts(Query()))
            {
                using var http = new HttpClient { BaseAddress = new Uri(BaseUri()) };
                File.WriteAllBytes("/fonts/" + font, await http.GetByteArrayAsync("fonts/" + Uri.EscapeDataString(font)));
                System.Windows.Media.ApplicationFonts.AddFile("/fonts/" + font);
            }
            var (w, h, scale) = Metrics();
            // The host takes the application's windows, as on a phone: a window is what tells it which element changed
            // (a host given a bare element redraws that element only when it is resized) and what follows the system theme.
            // It comes before the application, which reads what the host sets up (the page owns the event loop).
            s_host = new LibreWpfSurfaceHost(context, context.SwapChainFormat);
            s_host.Resize(w, h, scale);
            var application = new System.Windows.Application();
            MainView.EnsureTheme();
            // ?probe=input shows text boxes, a list and a drop-down instead of the sample's view (InputProbe.cs).
            s_content = Query().Contains("probe=input", StringComparison.Ordinal) ? InputProbe.Build() : new MainView();
            System.Windows.Documents.TextElement.SetFontFamily(s_content, new System.Windows.Media.FontFamily("Inter"));
            // The page owns the event loop: Run shows the window and returns.
            application.Run(new System.Windows.Window { Title = "XSG", Content = s_content });
            // One surface: it has the keyboard, and the page is in front until the browser says otherwise (Active).
            LibreWpfWindowRouter.SetKeyHost(s_host);
            s_host.SetActive(true);
            // The page's clipboard: WPF's copy writes it; a paste event hands its text over before WPF pastes (Paste).
            LibreWpfSurfaceHost.UsePlatformClipboard(() => s_clipboard, text =>
            {
                s_clipboard = text;
                SetClipboard(text ?? "");
            });
            Console.WriteLine($"[XsgBrowser] started: {w}x{h} @{scale} format={context.SwapChainFormat} adapter={capabilities.AdapterName}");
            Install("#progpu-canvas");

            while (true)
            {
                // Not back through the dispatcher's synchronization context, which the host installs: its queue runs
                // only when a frame pumps it, so the loop would wait for itself.
                await NextAnimationFrameAsync(true).ConfigureAwait(false);
                RenderFrame(context);
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("[XsgBrowser] failed: " + e);
            SetStatus(e.ToString());
        }
    }

    private static unsafe void RenderFrame(WgpuContext context)
    {
        if (s_host == null) return;
        var (w, h, scale) = Metrics();
        s_host.Resize(w, h, scale);
        LibreWpfSurfaceHost.PumpDispatcher();
        // The hidden text area follows the caret, so that an input method opens its candidates there.
        s_host.UpdateTextInput();
        // Keeps the underline of the text being composed where that text is.
        s_host.UpdateTextSelection();
        System.Windows.Rect? caret = s_host.TextInputCaretRect();
        if (caret != s_caret)
        {
            s_caret = caret;
            // Device pixels to the page's CSS pixels.
            if (caret is { } r) SetCaret(r.X / scale, r.Y / scale, r.Height / scale);
        }
        if (!context.TryReconfigureIfNeeded(w, h)) return;
        var surfaceTexture = new SurfaceTexture();
        context.Api.SurfaceGetCurrentTexture(context.Surface, &surfaceTexture);
        if (surfaceTexture.Status != SurfaceGetCurrentTextureStatus.Success)
        {
            if (surfaceTexture.Texture != null) context.Api.TextureRelease(surfaceTexture.Texture);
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
        }
        finally
        {
            if (view != null) context.Api.TextureViewRelease(view);
            context.Api.TextureRelease(surfaceTexture.Texture);
        }
    }

    // ---- Input, called by xsg-input.js. Coordinates are device pixels.

    /// <summary>A touch or a pen. kind: 0 down, 1 move, 2 up, 3 leave.</summary>
    [JSExport]
    public static void Pointer(int kind, double x, double y)
    {
        if (s_host == null) return;
        switch (kind)
        {
            case 0: s_host.PointerDown(x, y); break;
            case 1: s_host.PointerMove(x, y); break;
            case 2: s_host.PointerUp(x, y); break;
            case 3: s_host.PointerLeave(); break;
        }
    }

    /// <summary>A mouse. kind: 0 move, 1 button down, 2 button up, 3 leave. button: 1 left, 2 right, 3 middle.</summary>
    [JSExport]
    public static void Mouse(int kind, double x, double y, int button, int modifiers)
    {
        if (s_host == null) return;
        var keys = (HardwareModifiers)modifiers;
        switch (kind)
        {
            case 0: s_host.MouseMove(x, y, keys); break;
            case 1: s_host.MouseButton(x, y, button, down: true, keys); break;
            case 2: s_host.MouseButton(x, y, button, down: false, keys); break;
            case 3: s_host.MouseLeave(); break;
        }
    }

    [JSExport]
    public static void Wheel(double x, double y, double notches, int modifiers) =>
        s_host?.MouseWheel(x, y, notches, (HardwareModifiers)modifiers);

    /// <summary>A key by its WPF name; text is what it types when nothing handles the key.</summary>
    [JSExport]
    public static void Key(bool down, string name, int modifiers, string? text)
    {
        if (s_host == null) return;
        if (down) s_host.KeyDown(name, (HardwareModifiers)modifiers, text);
        else s_host.KeyUp(name, (HardwareModifiers)modifiers);
    }

    /// <summary>Text without a key: an emoji picker, dictation, a virtual keyboard.</summary>
    [JSExport]
    public static void Text(string text) => s_host?.InsertText(text);

    /// <summary>
    /// The input method changed the text it is composing, which ends at the caret. The composed text is in the box and
    /// underlined until the input method commits it (last).
    /// </summary>
    [JSExport]
    public static void Compose(string oldText, string newText, bool last)
    {
        if (s_host == null) return;
        s_host.ReplaceComposition(oldText, newText);
        if (!last && s_host.TextDocument() is { } document)
            s_host.SetComposition(document.SelectionStart - newText.Length, newText.Length);
        else
            s_host.SetComposition(0, 0);
    }

    /// <summary>The browser's paste event: its text becomes WPF's clipboard, then WPF pastes with its own shortcut.</summary>
    [JSExport]
    public static void Paste(string text)
    {
        if (s_host == null) return;
        s_clipboard = text;
        LibreWpfSurfaceHost.PlatformClipboardChanged();
        s_host.KeyDown("V", HardwareModifiers.Control);
        s_host.KeyUp("V", HardwareModifiers.Control);
    }

    [JSExport]
    public static void Active(bool active) => s_host?.SetActive(active);

    [JSExport]
    public static void Theme(bool dark) => PlatformTheme.Set(dark);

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

    [JSImport("install", "xsg-input")]
    private static partial void Install(string selector);

    [JSImport("baseUri", "xsg-input")]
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

    [JSImport("query", "xsg-input")]
    private static partial string Query();

    [JSImport("setCaret", "xsg-input")]
    private static partial void SetCaret(double x, double y, double height);

    [JSImport("setClipboard", "xsg-input")]
    private static partial void SetClipboard(string text);

    [JSImport("setStatus", "xsg-input")]
    private static partial void SetStatus(string text);
}
