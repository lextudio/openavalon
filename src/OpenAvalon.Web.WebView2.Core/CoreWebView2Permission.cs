using OpenAvalon.Web.WebView2.Core.Backends;

namespace Microsoft.Web.WebView2.Core;

/// <summary>What a page asks to be allowed.</summary>
public enum CoreWebView2PermissionKind
{
    /// <summary>Something this version does not know.</summary>
    UnknownPermission = 0,
    /// <summary>To record sound.</summary>
    Microphone = 1,
    /// <summary>To record video.</summary>
    Camera = 2,
    /// <summary>To know the place of the device.</summary>
    Geolocation = 3,
    /// <summary>To show notifications.</summary>
    Notifications = 4,
    /// <summary>To read other sensors.</summary>
    OtherSensors = 5,
    /// <summary>To read the clipboard without a gesture of the user.</summary>
    ClipboardRead = 6,
    /// <summary>To download several files by itself.</summary>
    MultipleAutomaticDownloads = 7,
    /// <summary>To read and write files.</summary>
    FileReadWrite = 8,
    /// <summary>To play sound and video by itself.</summary>
    Autoplay = 9,
    /// <summary>To use the fonts of the device.</summary>
    LocalFonts = 10,
    /// <summary>To send system exclusive messages to MIDI devices.</summary>
    MidiSystemExclusiveMessages = 11,
    /// <summary>To place windows on several screens.</summary>
    WindowManagement = 12,
    /// <summary>To keep its storage when space runs low.</summary>
    PersistentStorage = 13,
    /// <summary>To reach devices in the local network.</summary>
    LocalNetwork = 14,
    /// <summary>To reach servers on this device.</summary>
    LoopbackNetwork = 15,
}

/// <summary>The answer to a permission.</summary>
public enum CoreWebView2PermissionState
{
    /// <summary>The engine decides, usually by asking the user.</summary>
    Default = 0,
    /// <summary>The page may.</summary>
    Allow = 1,
    /// <summary>The page may not.</summary>
    Deny = 2,
}

/// <summary>Data of <see cref="CoreWebView2.PermissionRequested"/>.</summary>
public class CoreWebView2PermissionRequestedEventArgs : WebViewDeferrableEventArgs
{
    /// <summary>Makes the data; a backend does.</summary>
    public CoreWebView2PermissionRequestedEventArgs(string uri, CoreWebView2PermissionKind kind, bool isUserInitiated)
    {
        Uri = uri;
        PermissionKind = kind;
        IsUserInitiated = isUserInitiated;
    }

    /// <summary>The address of the page that asks.</summary>
    public string Uri { get; }

    /// <summary>What it asks for.</summary>
    public CoreWebView2PermissionKind PermissionKind { get; }

    /// <summary>Whether a gesture of the user led to it.</summary>
    public bool IsUserInitiated { get; }

    /// <summary>The answer.</summary>
    public CoreWebView2PermissionState State { get; set; }

    /// <summary>Whether the host has dealt with it.</summary>
    public bool Handled { get; set; }

    /// <summary>Whether the engine remembers the answer and does not ask for this site again. On by default.</summary>
    public bool SavesInProfile { get; set; } = true;
}
