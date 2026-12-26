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

# LeXtudio.UI.Clipboard: a package of its own

Decided on 2026-12-25: what the two Clipboard classes cannot offer (reading without blocking the window, word of a change, a mark for secrets) goes into a
repository and package of its own, [lextudio/Clipboard](https://github.com/lextudio/Clipboard) and `LeXtudio.UI.Clipboard`. It depends on no UI framework, so it also
works with Microsoft's WPF. `System.Windows.Clipboard` and `System.Windows.Forms.Clipboard` keep their public API.

The API, what each system can do and the hosting interface are described there. **OpenAvalon does not use the package yet**; the rest of this page says how it will.

The namespace is `LeXtudio.UI`, not `LeXtudio.UI.Clipboard`: code in a namespace below that could no longer say `Clipboard` and mean WPF's class.

## An example: Paste in OpenDevelop's WPF designer

`CanPaste` in `WpfSurfaceDesignerControl.cs` reads the whole text at each command query, on the window's thread. With the new package:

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
- **One difference for the user** (decided): Paste is enabled for any text, and says so when that is no XAML. Looking into the text at each change would bring
  the old behaviour back, but reads what the user copies in other programs, about which macOS may ask them.

## Afterwards: one implementation

| Repository | Goes | Stays |
|---|---|---|
| LibreWinForms | the sources in `src/Common/src/Desktop/Clipboard` (the package has them now), and the GLFW and `user32` text of `ProGpuClipboardService` | `Clipboard.Portable.cs`, which turns an `IDataObject` into neutral values |
| LibreWPF | the text-only half of `PortableClipboardService` with its state, `IWpfClipboard`, `ProcessWpfClipboard`, `PortableWinFormsClipboardService` with the old packages it belongs to | the conversion between `IDataObject` and neutral values; the Wayland data device, which needs the window's connection, as an `IClipboardBackend` |
| openavalon | the public `IWpfHostClipboard`, replaced by `IClipboardBackend`, and `LibreWpfSurfaceHost.UsePlatformClipboard` | the clipboard code in the three heads |
| ProGPU | nothing | its WinUI clipboard helpers belong to upstream |

- **OLE stays separate on Windows** (`System.Private.Windows.Core`, `WpfOleServices`): dragging, data rendered on demand, objects of .NET and metafiles depend on
  it, and programs rely on how it behaves. The package reads and writes the same system clipboard beside it.
- Windows Forms on the portable backend gains images, files and HTML on Windows, because it can use the package's Windows part.
- `IWpfHostClipboard` and `UsePlatformClipboard` are public. A head somebody wrote by hand must change, so both stay for one version, marked obsolete.

## Order

1. The package with Windows, macOS and Linux, tested on all three, then published.
2. OpenDevelop's designer uses it, which shows whether the API is right before more depends on it.
3. LibreWinForms goes over, then LibreWPF, then the heads; what the table names is removed. Only then does the package see Wayland's formats, iOS, Android and
   the browser. Checked on every system.
