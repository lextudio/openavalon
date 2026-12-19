using System.Drawing;
using System.Windows;
using ProGPU.Wpf.Interop;

namespace LeXtudio.Web.WebView2.Wpf;

/// <summary>Where an element is in the native view its window draws into.</summary>
internal static class WebViewPlacement
{
    // False while the element is not shown in a window that has a native view. The bounds lie in a client area of the
    // given size, which fills the native view. The units are those of the root element, which fills the client area:
    // what the source calls its client size counts in other units on some systems.
    internal static bool TryGet(FrameworkElement element, out nint parent, out Rect bounds, out System.Windows.Size client)
    {
        parent = 0;
        bounds = default;
        client = default;
        if (!element.IsVisible ||
            element.RenderSize is not { Width: > 0, Height: > 0 } ||
            PresentationSource.FromVisual(element) is not { RootVisual: UIElement { RenderSize: { Width: > 0, Height: > 0 } rootSize } root } source ||
            source is not IPortableNativeViewHost { NativeViewProvider: { } provider })
        {
            return false;
        }

        parent = provider();
        if (parent == 0)
        {
            return false;
        }

        bounds = ReferenceEquals(root, element)
            ? new Rect(element.RenderSize)
            : element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        client = rootSize;
        return true;
    }

    /// <summary>The bounds in the units of the parent view, whose size the web view knows.</summary>
    internal static Rectangle ToParent(Rect bounds, System.Windows.Size client, System.Drawing.Size parent)
    {
        double scaleX = parent.Width / client.Width, scaleY = parent.Height / client.Height;
        int left = (int)Math.Round(bounds.X * scaleX), top = (int)Math.Round(bounds.Y * scaleY);
        return new Rectangle(left, top, (int)Math.Round(bounds.Right * scaleX) - left, (int)Math.Round(bounds.Bottom * scaleY) - top);
    }
}
