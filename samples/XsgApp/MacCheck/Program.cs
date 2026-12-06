using System.IO;
using System.Windows;
using ProGPU.Backend;
using Silk.NET.WebGPU;
using LibreWPF.Hosting;
using XsgApp.Ui;

// Offscreen run of the exact path the iOS app takes: portable PresentationSource + ProGpuWpfCompositionTarget + source input.
// Usage: XsgApp.MacCheck [output-dir]   (writes before.bmp / after.bmp; exit code 0 = PASS)
const uint Width = 375, Height = 320;
const double Scale = 2;
string outDir = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
Directory.CreateDirectory(outDir);

System.Windows.Media.ProGPU.ProGpuWpfNativeMediaServices.Initialize();
var app = new Application();
MainView.EnsureTheme();

var context = new WgpuContext();
context.Initialize(null);
var view = new MainView();
using var host = new LibreWpfSurfaceHost(context, TextureFormat.Rgba8Unorm, view);
uint pw = (uint)(Width * Scale), ph = (uint)(Height * Scale);
host.Resize(pw, ph, Scale);
LibreWpfSurfaceHost.PumpDispatcher();

using var texture = new GpuTexture(context, pw, ph, TextureFormat.Rgba8Unorm,
    TextureUsage.RenderAttachment | TextureUsage.CopySrc | TextureUsage.TextureBinding, "XsgAppCheck");

bool ok = true;
void Check(bool condition, string what) { Console.WriteLine((condition ? "ok   " : "FAIL ") + what); ok &= condition; }

unsafe { host.Render(texture.ViewPtr); }
Save(Path.Combine(outDir, "before.bmp"), texture.ReadPixels(), pw, ph);

Check(view.ActualWidth > 0 && view.ActualHeight > 0, $"layout: view={view.ActualWidth}x{view.ActualHeight}");
Check(view.TapButton.Template != null && System.Windows.Media.VisualTreeHelper.GetChildrenCount(view.TapButton) > 0,
    "button template applied (XSG Aero2)");

var center = view.TapButton.TranslatePoint(new Point(view.TapButton.ActualWidth / 2, view.TapButton.ActualHeight / 2), view);
double x = center.X * Scale, y = center.Y * Scale;
view.PreviewMouseDown += (_, e) => Console.WriteLine($"trace PreviewMouseDown src={e.OriginalSource?.GetType().Name} btn={e.ChangedButton}");
view.PreviewMouseUp += (_, e) => Console.WriteLine($"trace PreviewMouseUp src={e.OriginalSource?.GetType().Name}");
view.PreviewMouseMove += (_, e) => Console.WriteLine($"trace PreviewMouseMove src={e.OriginalSource?.GetType().Name}");
bool down = host.PointerDown(x, y);
Console.WriteLine($"trace after down: pressed={view.TapButton.IsPressed} captured={System.Windows.Input.Mouse.Captured?.GetType().Name} over={view.TapButton.IsMouseOver} directlyOver={System.Windows.Input.Mouse.DirectlyOver?.GetType().Name}");
LibreWpfSurfaceHost.PumpDispatcher();
bool up = host.PointerUp(x, y);
LibreWpfSurfaceHost.PumpDispatcher();
Check(down && up, $"input accepted by the source at ({x},{y})");
Check(view.Clicks == 1, $"click raised: clicks={view.Clicks} text='{view.CountLabel.Text}'");

unsafe { host.Render(texture.ViewPtr); }
Save(Path.Combine(outDir, "after.bmp"), texture.ReadPixels(), pw, ph);
Console.WriteLine(ok ? "PASS" : "FAIL");
return ok ? 0 : 1;

static void Save(string path, byte[] rgba, uint w, uint h)
{
    using var s = new BinaryWriter(File.Create(path));
    int size = (int)(w * h * 4);
    s.Write((ushort)0x4D42); s.Write(54 + size); s.Write(0); s.Write(54);
    s.Write(40); s.Write((int)w); s.Write(-(int)h); s.Write((ushort)1); s.Write((ushort)32); s.Write(0); s.Write(size); s.Write(2835); s.Write(2835); s.Write(0); s.Write(0);
    for (int i = 0; i < size; i += 4) { s.Write(rgba[i + 2]); s.Write(rgba[i + 1]); s.Write(rgba[i]); s.Write(rgba[i + 3]); }
    Console.WriteLine("wrote " + path);
}
