using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ProGPU.Wpf.Interop;

namespace OpenAvalon.Web.WebView2.Wpf;

/// <summary>Where an element is in the native view its window draws into.</summary>
internal static partial class WebViewPlacement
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
        if (OperatingSystem.IsWindows())
        {
            return PresentationSource.FromVisual(element) is HwndSource source && TryGetInWindow(source, element, out parent, out bounds, out visible, out client);
        }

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

    // On Windows WPF has a window of the system, as Microsoft's does, and places the element in it itself.
    private static bool TryGetInWindow(
        HwndSource source, FrameworkElement element, out nint parent, out Rect bounds, out Rect visible, out System.Windows.Size client)
    {
        parent = source.Handle;
        bounds = visible = default;
        client = default;
        if (parent == 0 || !element.IsVisible || element.RenderSize is { Width: <= 0 } or { Height: <= 0 } ||
            source.RootVisual is not { } root || source.CompositionTarget is not { } target || !GetClientRect(parent, out ClientRect pixels) ||
            pixels.Right <= 0 || pixels.Bottom <= 0)
        {
            return false;
        }

        Matrix toUnits = target.TransformFromDevice;
        client = new System.Windows.Size(pixels.Right * toUnits.M11, pixels.Bottom * toUnits.M22);
        bounds = ToRoot(element, root, new Rect(element.RenderSize));
        visible = Rect.Intersect(bounds, new Rect(client));
        for (DependencyObject? above = element; above is Visual visual && !visible.IsEmpty; above = VisualTreeHelper.GetParent(visual))
        {
            if (VisualTreeHelper.GetClip(visual) is { } clip)
            {
                visible.Intersect(ToRoot(visual, root, clip.Bounds));
            }
        }

        if (visible is { Width: <= 0 } or { Height: <= 0 })
        {
            visible = Rect.Empty;
        }

        return true;
    }

    private static Rect ToRoot(Visual visual, Visual root, Rect area) =>
        area.IsEmpty || ReferenceEquals(visual, root) ? area : visual.TransformToAncestor(root).TransformBounds(area);

    private readonly record struct ClientRect(int Left, int Top, int Right, int Bottom);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(nint window, out ClientRect client);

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
