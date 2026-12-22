using System.Globalization;
using System.Runtime.InteropServices;

namespace FramePacing;

/// <summary>A display as the system describes it, so that the check does not trust the rate that OpenAvalon found.</summary>
internal sealed record Display(double Left, double Top, double Width, double Height, double Hertz)
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    public static List<Display> All()
    {
        if (OperatingSystem.IsMacOS())
            return ReadMac();

        // linux.sh sets up the compositor, so it knows the rate. A Wayland window cannot choose its place.
        return double.TryParse(Environment.GetEnvironmentVariable("FRAMEPACING_HERTZ"), CultureInfo.InvariantCulture, out var hertz)
            ? [new(0, 0, 1280, 1024, hertz)]
            : [];
    }

    private static unsafe List<Display> ReadMac()
    {
        var ids = stackalloc uint[16];
        uint count;
        if (CGGetActiveDisplayList(16, ids, &count) != 0)
            return [];

        var displays = new List<Display>();
        for (var index = 0; index < count; index++)
        {
            var bounds = CGDisplayBounds(ids[index]);
            var mode = CGDisplayCopyDisplayMode(ids[index]);
            displays.Add(new(bounds.X, bounds.Y, bounds.Width, bounds.Height, mode == 0 ? 0 : CGDisplayModeGetRefreshRate(mode)));
            if (mode != 0)
                CGDisplayModeRelease(mode);
        }

        return displays;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds
    {
        public double X, Y, Width, Height;
    }

    [DllImport(CoreGraphics)] private static extern unsafe int CGGetActiveDisplayList(uint maximum, uint* displays, uint* count);
    [DllImport(CoreGraphics)] private static extern Bounds CGDisplayBounds(uint display);
    [DllImport(CoreGraphics)] private static extern nint CGDisplayCopyDisplayMode(uint display);
    [DllImport(CoreGraphics)] private static extern double CGDisplayModeGetRefreshRate(nint mode);
    [DllImport(CoreGraphics)] private static extern void CGDisplayModeRelease(nint mode);
}
