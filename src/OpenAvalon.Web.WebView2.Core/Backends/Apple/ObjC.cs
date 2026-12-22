using System.Runtime.InteropServices;

namespace OpenAvalon.Web.WebView2.Core.Backends.Apple;

/// <summary>The Objective-C runtime calls the WKWebView backend needs; no helper library is built or loaded.</summary>
internal static unsafe partial class ObjC
{
    private const string Library = "/usr/lib/libobjc.A.dylib";
    internal const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    /// <summary>The beginning of each Objective-C block.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Block
    {
        internal nint Type;
        internal int Flags, Reserved;
        internal nint Invoke, Descriptor;
    }

    /// <summary>CGRect.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Rect(double X, double Y, double Width, double Height);

    /// <summary>Releases the temporary objects of the system's methods.</summary>
    internal readonly ref struct Pool
    {
        private readonly nint _pool = PushPool();

        public Pool()
        {
        }

        public void Dispose() => PopPool(_pool);
    }

    internal static nint Class(string name) => GetClass(name);

    internal static nint Sel(string name) => GetSelector(name);

    internal static string? ToString(nint text) => text == 0 ? null : Marshal.PtrToStringUTF8(Send(text, Sel("UTF8String")));

    internal static string? UrlToString(nint url) => url == 0 ? null : ToString(Send(url, Sel("absoluteString")));

    /// <summary>An autoreleased NSString.</summary>
    internal static nint NSString(string value)
    {
        fixed (char* characters = value)
        {
            return SendCharacters(Class("NSString"), Sel("stringWithCharacters:length:"), characters, (nuint)value.Length);
        }
    }

    internal static bool Responds(nint receiver, string selector) => SendBool(receiver, Sel("respondsToSelector:"), Sel(selector)) != 0;

    internal static bool IsKind(nint receiver, string className) => SendBool(receiver, Sel("isKindOfClass:"), Class(className)) != 0;

    // Intel processors have an own entry point for results that do not fit into registers.
    internal static Rect Bounds(nint view) => RuntimeInformation.ProcessArchitecture == Architecture.X64
        ? SendRectIntel(view, Sel("bounds"))
        : SendRect(view, Sel("bounds"));

    /// <summary>Runs the run loop of this thread in its default mode, for at most the given time or one event.</summary>
    internal static void RunLoopOnce(double seconds) => CFRunLoopRunInMode(
        *(nint*)NativeLibrary.GetExport(NativeLibrary.Load(CoreFoundation), "kCFRunLoopDefaultMode"), seconds, 1);

    [LibraryImport(CoreFoundation)]
    private static partial int CFRunLoopRunInMode(nint mode, double seconds, byte returnAfterSourceHandled);

    [LibraryImport(Library, EntryPoint = "objc_autoreleasePoolPush")]
    internal static partial nint PushPool();

    [LibraryImport(Library, EntryPoint = "objc_autoreleasePoolPop")]
    internal static partial void PopPool(nint pool);

    [LibraryImport(Library, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetClass(string name);

    [LibraryImport(Library, EntryPoint = "objc_getProtocol", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint GetProtocol(string name);

    [LibraryImport(Library, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetSelector(string name);

    [LibraryImport(Library, EntryPoint = "objc_allocateClassPair", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint AllocateClassPair(nint superclass, string name, nuint extraBytes);

    [LibraryImport(Library, EntryPoint = "objc_registerClassPair")]
    internal static partial void RegisterClassPair(nint type);

    [LibraryImport(Library, EntryPoint = "class_addMethod", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial byte AddMethod(nint type, nint selector, nint implementation, string types);

    [LibraryImport(Library, EntryPoint = "class_addProtocol")]
    internal static partial byte AddProtocol(nint type, nint protocol);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint receiver, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint receiver, nint selector, nint argument);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint receiver, nint selector, nint first, nint second);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint receiver, nint selector, nint first, nint second, nint third);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint receiver, nint selector, nint first, nint second, nint third, nint fourth);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial nint SendScript(nint receiver, nint selector, nint source, nint time, byte mainFrameOnly);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial nint SendInitWithFrame(nint receiver, nint selector, Rect frame, nint configuration);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial nint SendInitWithFrame(nint receiver, nint selector, Rect frame);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint SendCharacters(nint receiver, nint selector, char* characters, nuint length);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial nint SendNInt(nint receiver, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial double SendDouble(nint receiver, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial byte SendBool(nint receiver, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial byte SendBool(nint receiver, nint selector, nint argument);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector, nint argument);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector, nint first, nint second);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector, nint first, nint second, nint third, nint fourth);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoidBool(nint receiver, nint selector, byte value);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoidDouble(nint receiver, nint selector, double value);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoidRect(nint receiver, nint selector, Rect value);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial void SendPerform(nint receiver, nint selector, nint method, nint argument, byte wait);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial void SendPerformAfter(nint receiver, nint selector, nint method, nint argument, double delay);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial Rect SendRect(nint receiver, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend_stret")]
    private static partial Rect SendRectIntel(nint receiver, nint selector);
}
