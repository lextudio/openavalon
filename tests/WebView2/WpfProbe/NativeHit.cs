using System.Runtime.InteropServices;
using System.Windows;
using ProGPU.Wpf.Interop;

namespace WpfProbe;

/// <summary>What a click on the native view of a LibreWPF window would reach, asked of AppKit.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
internal static class NativeHit
{
    private const string Library = "/usr/lib/libobjc.A.dylib";

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NSPoint(double X, double Y);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NSRect(double X, double Y, double Width, double Height);

    /// <summary>Whether a click at a point of the client area of the element's window (in WPF units) reaches a web view.</summary>
    internal static bool HitsWebView(UIElement element, Point point)
    {
        if (PresentationSource.FromVisual(element) is not IPortableNativeViewHost { NativeViewProvider: { } provider } host ||
            !host.TryGetClientSize(out double clientWidth, out double clientHeight) ||
            provider() is var view && view == 0)
        {
            return false;
        }

        // Intel processors have an own entry point for results that do not fit into registers.
        NSRect bounds = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? SendRectIntel(view, Sel("bounds")) : SendRect(view, Sel("bounds"));
        double x = bounds.X + point.X * bounds.Width / clientWidth, y = point.Y * bounds.Height / clientHeight;
        var local = new NSPoint(x, SendBool(view, Sel("isFlipped")) != 0 ? bounds.Y + y : bounds.Y + bounds.Height - y);
        // hitTest: takes a point of the superview.
        nint superview = Send(view, Sel("superview"));
        NSPoint asked = superview == 0 ? local : SendConvert(view, Sel("convertPoint:toView:"), local, superview);
        for (nint hit = SendPoint(view, Sel("hitTest:"), asked); hit != 0; hit = Send(hit, Sel("superview")))
        {
            if (SendBool(hit, Sel("isKindOfClass:"), Class("WKWebView")) != 0)
            {
                return true;
            }
        }

        return false;
    }

    [DllImport(Library, EntryPoint = "objc_getClass")]
    private static extern nint Class(string name);

    [DllImport(Library, EntryPoint = "sel_registerName")]
    private static extern nint Sel(string name);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern byte SendBool(nint receiver, nint selector);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern byte SendBool(nint receiver, nint selector, nint argument);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern NSRect SendRect(nint receiver, nint selector);

    [DllImport(Library, EntryPoint = "objc_msgSend_stret")]
    private static extern NSRect SendRectIntel(nint receiver, nint selector);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern nint SendPoint(nint receiver, nint selector, NSPoint point);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern NSPoint SendConvert(nint receiver, nint selector, NSPoint point, nint view);
}
