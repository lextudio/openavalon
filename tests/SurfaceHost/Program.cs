using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LibreWPF.Hosting;
using ProGPU.Backend;
using Silk.NET.WebGPU;

namespace SurfaceHost;

internal static class Program
{
    private const uint Width = 640, Height = 240;

    [STAThread]
    private static int Main()
    {
        int failures = 0;
        void Check(bool condition, string what)
        {
            Console.WriteLine($"SURFACEHOST {(condition ? "PASS" : "FAIL")} {what}");
            if (!condition) failures++;
        }

        System.Windows.Media.ProGPU.ProGpuWpfNativeMediaServices.Initialize();
        using var context = new WgpuContext();
        context.Initialize(null);
        // As the heads do: the host comes before the application and takes its windows.
        using var host = new LibreWpfSurfaceHost(context, TextureFormat.Rgba8Unorm);
        host.Resize(Width, Height, 1);
        LibreWpfWindowRouter.SetKeyHost(host);
        host.SetActive(true);
        _ = new Application();

        string? hit = null;
        var canvas = new Canvas { Background = Brushes.White };
        canvas.MouseLeftButtonDown += (_, _) => hit ??= "canvas";
        // A disk with a bite, and a square under two round clips that lie over each other.
        var shape = new System.Windows.Shapes.Path
        {
            Fill = Brushes.SteelBlue,
            Data = new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(new Point(100, 100), 80, 80), new EllipseGeometry(new Point(160, 100), 50, 50)),
        };
        shape.MouseLeftButtonDown += (_, _) => hit ??= "shape";
        var square = new Border { Width = 200, Height = 200, Background = Brushes.Red, Clip = new EllipseGeometry(new Point(140, 100), 90, 90) };
        square.MouseLeftButtonDown += (_, _) => hit ??= "square";
        var clip = new Border { Child = square, Width = 200, Height = 200, Clip = new EllipseGeometry(new Point(60, 100), 90, 90) };
        Canvas.SetLeft(clip, 300);
        canvas.Children.Add(shape);
        canvas.Children.Add(clip);

        new Window { Content = canvas }.Show();
        using var texture = new GpuTexture(context, Width, Height, TextureFormat.Rgba8Unorm,
            TextureUsage.RenderAttachment | TextureUsage.CopySrc | TextureUsage.TextureBinding, "SurfaceHost");

        // A page cannot wait for the GPU, which the index needs for combined shapes and clips; input does not ask it.
        Check(!host.Target.Compositor.Options.EnableGpuHitTesting, "no GPU hit-test index is built");
        Check(host.Target.Compositor.Options.EnableIncrementalScenePages, "a frame compiles only what changed");

        Render();
        Click(60, 100, "shape");
        Click(140, 100, "canvas");
        Click(400, 100, "square");
        Click(320, 100, "canvas");
        Click(470, 100, "canvas");
        Click(600, 200, "canvas");

        Check(Pixel(400, 100) == (255, 0, 0), "the clipped square is drawn");
        Check(Pixel(320, 100) == (255, 255, 255), "nothing is drawn outside of the clips");
        square.Background = Brushes.Lime;
        Render();
        Check(Pixel(400, 100) == (0, 255, 0), "a changed element is drawn again");

        // A finger can be lifted further than its last reported move, and a drag ends where it was lifted.
        Point released = default;
        canvas.MouseLeftButtonUp += (_, e) => released = e.GetPosition(canvas);
        host.PointerDown(600, 200);
        host.PointerMove(580, 190);
        host.PointerUp(500, 150);
        LibreWpfSurfaceHost.PumpDispatcher();
        Check(released == new Point(500, 150), $"the button goes up where the finger was lifted, at 500,150 (got {released})");

        Console.WriteLine(failures == 0 ? "SURFACEHOST ALL PASSED" : $"SURFACEHOST {failures} FAILED");
        return failures;

        // What a head does for each frame of the display.
        unsafe void Render()
        {
            LibreWpfSurfaceHost.PumpDispatcher();
            if (host.NeedsRender) host.Render(texture.ViewPtr);
        }

        void Click(double x, double y, string expected)
        {
            hit = null;
            host.PointerDown(x, y);
            LibreWpfSurfaceHost.PumpDispatcher();
            host.PointerUp(x, y);
            LibreWpfSurfaceHost.PumpDispatcher();
            Check(hit == expected, $"a click at {x},{y} reaches the {expected} (got {hit ?? "nothing"})");
        }

        (byte, byte, byte) Pixel(int x, int y)
        {
            byte[] pixels = texture.ReadPixels();
            int i = (y * (int)Width + x) * 4;
            return (pixels[i], pixels[i + 1], pixels[i + 2]);
        }
    }
}
