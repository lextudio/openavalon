using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WinFormsProbe;

/// <summary>
/// The few AppKit calls the probe needs to act as the user does: key and mouse events sent to the window of the form,
/// and what is under a point. Keys go through the event queue of the application, clicks straight to the window.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class AppKit
{
    private const string Library = "/usr/lib/libobjc.A.dylib";
    private const nuint KeyDown = 10, KeyUp = 11, FlagsChanged = 12, LeftMouseDown = 1, LeftMouseUp = 2, ShiftFlag = 1 << 17;
    private const ushort TabKeyCode = 48, ShiftKeyCode = 56;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NSPoint(double X, double Y);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NSRect(double X, double Y, double Width, double Height);

    /// <summary>Makes the probe the active application and the form its key window, as a click on it would.</summary>
    internal static void Activate(nint window)
    {
        nint application = Send(Class("NSApplication"), Sel("sharedApplication"));
        SendVoidBool(application, Sel("activateIgnoringOtherApps:"), 1);
        SendVoid(window, Sel("makeKeyAndOrderFront:"), 0);
    }

    /// <summary>Tab, or Shift+Tab, pressed and released; Shift goes down before and up after, as on a keyboard.</summary>
    internal static void Tab(nint window, bool shift)
    {
        nint characters = NSString(shift ? "\u0019" : "\t"), plain = NSString("\t"), none = NSString(string.Empty);
        if (shift)
        {
            Key(window, FlagsChanged, ShiftFlag, none, none, ShiftKeyCode);
        }

        Key(window, KeyDown, shift ? ShiftFlag : 0, characters, plain, TabKeyCode);
        Key(window, KeyUp, shift ? ShiftFlag : 0, characters, plain, TabKeyCode);
        if (shift)
        {
            Key(window, FlagsChanged, 0, none, none, ShiftKeyCode);
        }
    }

    // Through the event queue of the application, as the keyboard's own events come: the key window gets them.
    private static void Key(nint window, nuint type, nuint flags, nint characters, nint plain, ushort keyCode)
    {
        nint e = SendKeyEvent(Class("NSEvent"), Sel("keyEventWithType:location:modifierFlags:timestamp:windowNumber:context:characters:charactersIgnoringModifiers:isARepeat:keyCode:"),
            type, default, flags, Uptime(), SendNInt(window, Sel("windowNumber")), 0, characters, plain, 0, keyCode);
        SendPost(Send(Class("NSApplication"), Sel("sharedApplication")), Sel("postEvent:atStart:"), e, 0);
    }

    /// <summary>A click at a point of the client area of the form, in its pixels.</summary>
    internal static void Click(nint window, Point point, double scale)
    {
        NSPoint location = ToWindow(window, point, scale);
        foreach (nuint type in new[] { LeftMouseDown, LeftMouseUp })
        {
            nint e = SendMouseEvent(Class("NSEvent"), Sel("mouseEventWithType:location:modifierFlags:timestamp:windowNumber:context:eventNumber:clickCount:pressure:"),
                type, location, 0, Uptime(), SendNInt(window, Sel("windowNumber")), 0, 0, 1, type == LeftMouseDown ? 1f : 0f);
            SendVoid(window, Sel("sendEvent:"), e);
        }
    }

    /// <summary>Whether a click at the point (client pixels of the form) would reach the web view.</summary>
    internal static bool HitsWebView(nint window, Point point, double scale)
    {
        nint content = Send(window, Sel("contentView"));
        for (nint view = SendPoint(content, Sel("hitTest:"), ToWindow(window, point, scale)); view != 0; view = Send(view, Sel("superview")))
        {
            if (SendBool(view, Sel("isKindOfClass:"), Class("WKWebView")) != 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The class of the window's first responder: the view that gets the keys.</summary>
    internal static string FirstResponder(nint window)
    {
        nint responder = Send(window, Sel("firstResponder"));
        return responder == 0 ? "none" : Marshal.PtrToStringUTF8(Send(Send(responder, Sel("className")), Sel("UTF8String"))) ?? "?";
    }

    // Window coordinates count from the bottom left of the content area, in points.
    private static NSPoint ToWindow(nint window, Point point, double scale)
    {
        NSRect content = SendRect(Send(window, Sel("contentView")), Sel("bounds"));
        return new NSPoint(point.X / scale, content.Height - point.Y / scale);
    }

    private static double Uptime() => SendDouble(Send(Class("NSProcessInfo"), Sel("processInfo")), Sel("systemUptime"));

    private static nint NSString(string text) => SendString(Class("NSString"), Sel("stringWithUTF8String:"), text);

    private static nint Class(string name) => GetClass(name);

    private static nint Sel(string name) => GetSelector(name);

    [DllImport(Library, EntryPoint = "objc_getClass")]
    private static extern nint GetClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Library, EntryPoint = "sel_registerName")]
    private static extern nint GetSelector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern nint SendNInt(nint receiver, nint selector);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern double SendDouble(nint receiver, nint selector);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern byte SendBool(nint receiver, nint selector, nint argument);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(nint receiver, nint selector, nint argument);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern void SendVoidBool(nint receiver, nint selector, byte argument);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern void SendPost(nint receiver, nint selector, nint e, byte atStart);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern nint SendString(nint receiver, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern nint SendPoint(nint receiver, nint selector, NSPoint point);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern NSRect SendRect(nint receiver, nint selector);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern nint SendKeyEvent(nint receiver, nint selector, nuint type, NSPoint location, nuint flags, double timestamp,
        nint windowNumber, nint context, nint characters, nint charactersIgnoringModifiers, byte isARepeat, ushort keyCode);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern nint SendMouseEvent(nint receiver, nint selector, nuint type, NSPoint location, nuint flags, double timestamp,
        nint windowNumber, nint context, nint eventNumber, nint clickCount, float pressure);
}
