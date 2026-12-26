# One clipboard for WPF and Windows Forms

## What was wrong

On Windows both frameworks use OLE through `System.Private.Windows.Core`. Everywhere else each had a service of its own.
Measured on macOS with 12.0.0-preview.220:

| Case | Result |
|---|---|
| WPF copies, another program copies, WPF pastes | WPF pastes its own old text |
| Windows Forms copies text, WPF pastes | WPF pastes its own old text |
| WPF copies an image, Windows Forms or another program pastes | nothing |
| Files, HTML, RTF from or to another program | nothing |

WPF kept what it had copied and learned of a change only on Wayland, Android, iOS and in the browser.

## Design

```
System.Windows.Clipboard            System.Windows.Forms.Clipboard        public API, unchanged
PortableClipboardService            Clipboard.Portable                    IDataObject <-> neutral values
IPortableClipboard (Abstractions)   ILibreClipboardService                the same two members in both
                 \                   /
                  DesktopClipboard (OpenAvalon.Desktop)                   one state for the process
  NSPasteboard | X11 selection | Wayland data device | wl-copy, GLFW | head of the phone or page
```

- **The system owns the state.** `Get` asks the system every time whether what this process copied is still there. If it is, the
  caller gets back the very object that was set, with everything a data object can hold. If not, it gets what the other
  program offers. No framework remembers anything by itself.
- **Copying takes a snapshot.** The formats another program can use are turned into bytes when they are copied, on the thread that copies.
  Reading is lazy, one type at a time.
- **Neutral values** between the frameworks and `DesktopClipboard`: `string`, `string[]` (files) and `byte[]` (PNG for images), under
  the Windows format names both frameworks use. Each framework converts only its own image type and streams.
- **Between two OpenAvalon programs** custom formats that hold a `string` or bytes travel too. Any other object stays inside its process.
  Nothing is deserialized into objects.

| Windows format | macOS | X11, Wayland |
|---|---|---|
| UnicodeText, Text | `public.utf8-plain-text` | `text/plain;charset=utf-8`, `UTF8_STRING`, ... |
| HTML Format (header added and removed) | `public.html` | `text/html` |
| Rich Text Format | `public.rtf` | `text/rtf`, `application/rtf` |
| CSV | `public.comma-separated-values-text` | `text/csv` |
| Bitmap | `public.png`; `public.tiff` is read too | `image/png` |
| FileDrop | one `public.file-url` item for each file | `text/uri-list`, `x-special/gnome-copied-files` |
| WaveAudio | `com.microsoft.waveform-audio` | `audio/wav`, `audio/x-wav` |

### X11

It has its own connection and thread (XCB), so a copy is served and a paste answered whatever the windows are doing. When the program ends, the
clipboard manager is asked to keep the copy; without one, xclip or xsel keeps the text if installed.

### Wayland

The compositor takes a copy only from the focused window, and only with a serial that is newer than the last copy anywhere. It refuses without
a word. What it takes it offers back to the focused window, so after each copy one round trip looks for the mark of that copy. When it was
refused, `wl-copy` gets the text; this process still has everything. When the program ends, `wl-copy` keeps the text if installed.

Windows of Windows Forms belong to GLFW there: without WPF windows in the process, and without WPF's use of `wl-copy`, other programs get text only.

### Phones and the browser

The head gives `WpfHostClipboard.Use` four things: a version that changes with each copy, the types, reading and writing one type. Everything
else is shared. iOS exchanges text, HTML, RTF, CSV, images and formats of a program's own. Android exchanges text and HTML and reads images; writing one
needs a content provider, so it stays in the app. A page exchanges text, HTML and PNG images; it can read the clipboard only when the user pastes.
A head of one's own may still register plain text through `LibreWpfSurfaceHost.UsePlatformClipboard`.

### Windows

Windows Presentation Foundation keeps OLE and none of this runs there. Windows Forms on the portable backend exchanges text only with other
programs: it reads it with `user32` and writes it through GLFW.

# Draft: an interface of its own beside the two Clipboard classes

**Nothing in this part is built.** It is a proposal to decide on. `System.Windows.Clipboard` and `System.Windows.Forms.Clipboard` keep their public API.

They cannot offer three things: reading without blocking the window, word of a change, and a mark for secrets.

## The API

```csharp
namespace OpenAvalon;

public static class SystemClipboard
{
    /// What is on the clipboard now. Tells the formats, reads no contents.
    public static ClipboardSnapshot Current { get; }

    /// The contents changed, by this program or another one. Nothing listens or polls before the first subscriber.
    public static event EventHandler? Changed;

    /// True when the system took it. False when it refused; then only this process can paste it.
    public static ValueTask<bool> SetAsync(ClipboardContent content, CancellationToken cancellationToken = default);
    public static ValueTask<bool> SetTextAsync(string text, CancellationToken cancellationToken = default);
    public static ValueTask<bool> ClearAsync(CancellationToken cancellationToken = default);

    public static ClipboardFeatures Features { get; }
    /// Whether other programs get this format from us here.
    public static bool CanShare(string format);
}

/// Reads return null when the format is missing, or when something else has been copied since.
public sealed class ClipboardSnapshot
{
    public IReadOnlyList<string> Formats { get; }
    public bool Contains(string format);
    /// False once the clipboard holds something else.
    public bool IsCurrent { get; }

    public ValueTask<string?> GetTextAsync(CancellationToken cancellationToken = default);
    public ValueTask<string?> GetHtmlAsync(CancellationToken cancellationToken = default);
    public ValueTask<IReadOnlyList<string>?> GetFilesAsync(CancellationToken cancellationToken = default);
    /// A PNG file for an image, else the bytes as they are.
    public ValueTask<byte[]?> GetBytesAsync(string format, CancellationToken cancellationToken = default);
}

/// One thing to copy, in as many forms as the program has.
public sealed class ClipboardContent
{
    public string? Text { get; init; }
    public string? Html { get; init; }
    public IReadOnlyList<string>? Files { get; init; }
    public byte[]? Png { get; init; }
    /// Other formats: Rich Text Format, CSV, a program's own.
    public IDictionary<string, byte[]> Data { get; }
    /// Keeps it out of the clipboard history and off other devices, as far as the system has a way to ask for that.
    public bool IsSensitive { get; init; }
}

/// The names of Windows, the same as in both DataFormats classes.
public static class ClipboardFormat { /* Text, Html, Rtf, Csv, Files, Image: constants */ }

[Flags]
public enum ClipboardFeatures
{
    None = 0,
    ReadAnytime = 1,           // without the user pasting, and without a question of the system
    ChangesWhileInactive = 2,  // Changed also comes while another program is in front
    MarksSensitive = 4,        // the system has a mark for secrets
}
```

- **Threads.** A handler runs on the `SynchronizationContext` it subscribed on, so in a window it may touch controls. Without one it runs on a thread
  of the clipboard. The event is static: a window that goes must unsubscribe.
- **Cancelling** ends the wait. What the other program still sends is dropped. A program that hangs may keep the clipboard thread waiting
  until the time limit, but not the window.
- **No types of WPF or Windows Forms.** An image is a PNG file; both frameworks read and write one in two lines.
- **Together with the two classes.** All use one state: what `Clipboard.SetDataObject` copied is in `Current`, and the other way round.
- **Do not call `.Result` on the window's thread.** On Windows the data may come from that very thread. Synchronous code keeps the two classes.

The name is not `Clipboard`, because a file that also uses `System.Windows` could then not say which one it means.

## Where it goes

A new assembly `OpenAvalon.Clipboard` that references neither framework nor the renderer. It ships in the `OpenAvalon.Runtime` package, which both
frameworks already bring, so there is no package more to sign and publish.

**With Microsoft's WPF** it can work, on Windows: there it talks to `user32` directly and needs nothing of ours. That would need a package of its own.
Recommended: keep the assembly free of dependencies, and make that package only when somebody asks for it.

## What each system can do

| | Word of a change | While another program is in front | Reading without a paste | Mark for secrets |
|---|---|---|---|---|
| Windows | `AddClipboardFormatListener` | yes | yes | `ExcludeClipboardContentFromMonitorProcessing`: neither history nor cloud |
| macOS | none; `changeCount` is compared twice a second, only while somebody subscribes | yes | the user may be asked (from macOS 15.4, setting for each program) | `org.nspasteboard.ConcealedType` (a convention, not Apple's), and `NSPasteboardContentsCurrentHostOnly` against other devices |
| Linux, X11 | XFixes, received already | yes | yes | `x-kde-passwordManagerHint` = `secret` (KDE's Klipper) |
| Linux, Wayland | the compositor's `selection` event | no: on getting the focus | only with the focus | the same |
| Android | `OnPrimaryClipChangedListener` | no: on coming back | shows a notice (Android 12) | `EXTRA_IS_SENSITIVE`: no preview (Android 13); the history is not mentioned |
| iOS | `UIPasteboardChangedNotification`, and `changeCount` on coming back | no | the user is told or asked, unless they paste | no mark; `localOnly` keeps it off other devices |
| Browser | `clipboardchange` where it exists (experimental), else on a paste or copy | no | needs the user or a permission | none |

Checked in: Microsoft's pages on [formats](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-formats) and the
[listener](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-addclipboardformatlistener), `NSPasteboard.h` and `UIPasteboard.h` of
Xcode, [nspasteboard.org](http://nspasteboard.org/), [Klipper's source](https://github.com/KDE/plasma-workspace/blob/master/klipper/historymodel.cpp),
[Android's guide](https://developer.android.com/develop/ui/views/touch-and-input/copy-paste) and
[MDN](https://developer.mozilla.org/en-US/docs/Web/API/Clipboard/clipboardchange_event).

Still to check when building: other clipboard managers on Linux; Android and iOS while the program is in the background; how macOS asks. Apple's web page lists a
`concealed` option for iOS that the headers here do not have. `ext-data-control-v1` gives Wayland programs every change, but GNOME (Mutter 51)
does not offer it, so the first version does without.

A mark is a request. A program that watches the clipboard can ignore it.

## An example: Paste in OpenDevelop's WPF designer

`CanPaste` in `WpfSurfaceDesignerControl.cs` reads the whole text at each command query, on the window's thread. With the new API:

```csharp
const string SnippetsFormat = "OpenDevelop.DesignerSnippets";

// When the designer opens, and the other way round when it closes:
SystemClipboard.Changed += OnClipboardChanged;

void OnClipboardChanged(object? sender, EventArgs e)
{
    var now = SystemClipboard.Current;
    clipboardCanPaste = now.Contains(SnippetsFormat) || now.Contains(ClipboardFormat.Text);
    CommandManager.InvalidateRequerySuggested();
}

internal bool CanPaste => state?.Accepted == true && (copying > 0 || clipboardCanPaste);

static async Task<string[]> ClipboardSnippetsAsync(CancellationToken token)
{
    var now = SystemClipboard.Current;
    if (await now.GetBytesAsync(SnippetsFormat, token) is { } own)
        return JsonSerializer.Deserialize<string[]>(own) ?? [];
    var text = await now.GetTextAsync(token);
    return text?.TrimStart().StartsWith('<') == true ? [text] : [];
}

// Copy:
var content = new ClipboardContent { Text = text, Data = { [SnippetsFormat] = JsonSerializer.SerializeToUtf8Bytes(snippets) } };
await SystemClipboard.SetAsync(content, token);
```

- The fields `clipboardText`, `clipboardSnippets` and `systemClipboardStale` go: when the system refuses a copy, `Current` still gives it to this process.
  Several copied elements also stay separate when pasted into another OpenDevelop.
- **One difference for the user:** Paste is enabled for any text, and says so when that is no XAML. Looking into the text at each change would bring
  the old behaviour back, but reads what the user copies in other programs, about which macOS may ask them.

## Afterwards: one implementation

| Repository | Goes | Stays |
|---|---|---|
| LibreWinForms | `ILibreClipboardService` and `ProGpuClipboardService` (GLFW and `user32` text) | `Clipboard.Portable.cs` as the thin layer that turns an `IDataObject` into neutral values; the sources in `src/Common/src/Desktop/Clipboard`, which the new assembly compiles |
| LibreWPF | the text-only half of `PortableClipboardService` with its state, `IWpfClipboard`, `DesktopWpfClipboard`, `ProcessWpfClipboard` (`wl-copy` moves to the shared sources), `PortableWinFormsClipboardService` with the old packages it belongs to | the conversion between `IDataObject` and neutral values; the Wayland data device, which needs the window's connection |
| openavalon | the public `IWpfHostClipboard`, replaced by one with an asynchronous read, and `LibreWpfSurfaceHost.UsePlatformClipboard` | the clipboard code in the three heads |
| ProGPU | nothing | its WinUI clipboard helpers belong to upstream |

- **OLE stays separate on Windows** (`System.Private.Windows.Core`, `WpfOleServices`): dragging, data rendered on demand, objects of .NET and metafiles depend on
  it, and programs rely on how it behaves. The new API reads and writes the same system clipboard beside it.
- Windows Forms on the portable backend gains images, files and HTML on Windows, because it can use the new Windows part.
- `IWpfHostClipboard` and `UsePlatformClipboard` are public. A head somebody wrote by hand must change, so both stay for one version, marked obsolete.

## Order

1. The assembly, with the present implementation moved into it. No change in behaviour.
2. Asynchronous reading and writing, and the Windows part.
3. The event and the mark for secrets.
4. OpenDevelop's designer uses it, which shows whether the API is right before more depends on it.
5. LibreWinForms goes over, then LibreWPF, then the heads; what the table names is removed.

Each step is a reviewed commit of its own. Steps 1 to 3 and 5 are checked on macOS, X11, Wayland, iOS, Android, in a browser and on Windows.

## To decide

1. The name `OpenAvalon.SystemClipboard` and the shape above.
2. No package of its own for now, so not usable with Microsoft's WPF.
3. Paste in the designer is enabled for any text.
