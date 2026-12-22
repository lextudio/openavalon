using System.Drawing;
using System.Windows;
using ProGPU.Wpf.Interop;

namespace OpenAvalon.Web.WebView2.Wpf;

/// <summary>Where an element is in the native view its window draws into.</summary>
internal static class WebViewPlacement
{
    // False while the element is not shown in a window that has a native view. OpenAvalon places it: the bounds, and the
    // part of them its containers leave to be seen (a scrolled ScrollViewer, ClipToBounds, layout clips), as the windows
    // of the containers clip a child window on Windows. Both lie in a client area of the given size, which fills the
    // native view; the visible part is empty when the containers hide all of the element.
    internal static bool TryGet(FrameworkElement element, out nint parent, out Rect bounds, out Rect visible, out System.Windows.Size client)
    {
        parent = 0;
        bounds = visible = default;
        client = default;
        if (PresentationSource.FromVisual(element) is not IPortableNativeViewHost { NativeViewProvider: { } provider } host ||
            !host.TryGetNativeChildPlacement(element, out PortableRect placed, out PortableRect seen, out double width, out double height))
        {
            return false;
        }

        parent = provider();
        if (parent == 0)
        {
            return false;
        }

        bounds = new Rect(placed.X, placed.Y, placed.Width, placed.Height);
        visible = seen.IsEmpty ? Rect.Empty : new Rect(seen.X, seen.Y, seen.Width, seen.Height);
        client = new System.Windows.Size(width, height);
        return true;
    }

    /// <summary>The bounds in the units of the parent view, whose size the web view knows.</summary>
    internal static Rectangle ToParent(Rect bounds, System.Windows.Size client, System.Drawing.Size parent)
    {
        if (bounds.IsEmpty)
        {
            return Rectangle.Empty;
        }

        double scaleX = parent.Width / client.Width, scaleY = parent.Height / client.Height;
        int left = (int)Math.Round(bounds.X * scaleX), top = (int)Math.Round(bounds.Y * scaleY);
        return new Rectangle(left, top, (int)Math.Round(bounds.Right * scaleX) - left, (int)Math.Round(bounds.Bottom * scaleY) - top);
    }
}
