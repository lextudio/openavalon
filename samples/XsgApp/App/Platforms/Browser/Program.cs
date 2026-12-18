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
    private static MainView? s_content;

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
            _ = new System.Windows.Application();
            MainView.EnsureTheme();
            s_content = new MainView { FontFamily = new System.Windows.Media.FontFamily("Inter") };
            var (w, h, scale) = Metrics();
            s_host = new LibreWpfSurfaceHost(context, context.SwapChainFormat, s_content);
            s_host.Resize(w, h, scale);
            Console.WriteLine($"[XsgBrowser] started: {w}x{h} @{scale} format={context.SwapChainFormat} adapter={capabilities.AdapterName}");
            Install("#progpu-canvas");

            while (true)
            {
                await NextAnimationFrameAsync(true);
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

    [JSExport]
    public static void Pointer(int kind, double x, double y)
    {
        if (s_host == null) return;
        switch (kind)
        {
            case 0: s_host.PointerDown(x, y); break;
            case 1: s_host.PointerMove(x, y); break;
            case 2: s_host.PointerUp(x, y); Console.WriteLine($"[XsgBrowser] tap ({x:0},{y:0}) clicks={s_content?.Clicks}"); break;
            case 3: s_host.PointerLeave(); break;
        }
    }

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

    [JSImport("setStatus", "xsg-input")]
    private static partial void SetStatus(string text);
}
