# One clipboard, and one drag and drop, for WPF and Windows Forms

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
                  ClipboardHost (LeXtudio.UI.DataTransfer)                one state for the process
  NSPasteboard | Windows | X11 selection | iOS | Android | Wayland data device (LibreWPF, or the package on GLFW's connection) | wl-copy | page
```

- **The system owns the state.** `Get` asks the system every time whether what this process copied is still there. If it is, the
  caller gets back the very object that was set, with everything a data object can hold. If not, it gets what the other
  program offers. No framework remembers anything by itself.
- **Copying takes a snapshot.** The formats another program can use are turned into bytes when they are copied, on the thread that copies.
  Reading is lazy, one type at a time.
- **Neutral values** between the frameworks and `ClipboardHost`: `string`, `string[]` (files) and `byte[]` (PNG for images), under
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

The windows of WPF have a data device of their own. Those of Windows Forms belong to GLFW, which exchanges text only, so `ClipboardHost.UseWaylandDisplay`
makes the package a second user of GLFW's `wl_display`: with its own registry, seat, data device, event queue and thread. A client is a connection, so the
compositor tells that data device of the clipboard whenever a window of GLFW has the keyboard, and takes a copy with the serial its own keyboard and pointer
have seen. GLFW notices nothing.

A program copies or pastes through `wl-copy` and `wl-paste` while none of its windows has the keyboard, so text only.

### Phones

The heads of iOS and Android call `WpfHostClipboard.UseSystem()`, and the package does the rest. iOS exchanges text, HTML, RTF, CSV, images and formats of a
program's own. Android exchanges text and HTML and reads images; writing one needs a content provider, so it stays in the app.

### Browser

The page's part of the package writes at once and reads only with `await`. WPF cannot wait, so the head of the page brings the contents before WPF pastes:
the `paste` event of Ctrl+V carries them without a question to the user (`ClipboardHost.SetFromPasteEvent`), and for a menu's Paste the page asks the browser
(`ReadPageAsync`). When the browser or the user refuses, such a Paste does nothing; Ctrl+V still works. It exchanges text, HTML and PNG images. A
head somebody wrote by hand can do the same, or register plain text through `LibreWpfSurfaceHost.UsePlatformClipboard`.

### Windows

Windows Presentation Foundation keeps OLE and none of this runs there. Windows Forms on the portable backend uses the package, which exchanges text,
HTML, images and files with other programs.

## Drag and drop

A drag stays inside the program as long as the pointer is over the window in which it began, and WPF or Windows Forms runs it as before. When the pointer
leaves that window, only the system knows what lies under it, so the system takes over: `DragDropHost.TryStart` of the package. Every window takes drops
through `DragDropHost.Attach`, also those from another window of the same program, which gets the source's own data object. The formats are those of the clipboard.

```
DragDrop.DoDragDrop                 Control.DoDragDrop                    public API, unchanged
PortableDragDropOperation           ProGpuDragDropService                 inside a window: hit testing and events
                 \                   /
                  DragDropHost (LeXtudio.UI.DataTransfer)                 outside of it
        NSDraggingSession | OLE | XDND | Wayland data device (LibreWPF's own, or the package on GLFW's connection)
```

| System | How | Worth knowing |
|---|---|---|
| Windows | `DoDragDrop` and `IDropTarget` | the system keeps the thread until the drop, so the windows of the source program are not painted meanwhile |
| macOS | a dragging session; the methods of a drop destination are added to GLFW's view | |
| X11 | XDND from the package's own connection. The messages to a window come only to the connection that made it, so they are taken in Xlib (`XESetWireToEvent`) before GLFW sees them | `XdndProxy` would be the clean way, but GTK (4.22 too) forgets the proxy with the second move |
| Wayland | a data device; the target asks for file names when a drag enters and for everything else at the drop | GLFW has a data device too, see below |

- **Known limit, Windows Forms on compositors based on wlroots (sway):** GLFW refuses a drag that offers no files, and the compositor then ends it for the source. So
  text, HTML and images from *other* programs do not reach a window of Windows Forms there; files do, and so does everything from OpenAvalon programs, whose
  sources go on. WPF has its own Wayland windows and is not concerned. GNOME and KDE tell or ignore the two data devices differently and should not have
  this; that comes from reading their code, not from a test.
- **Known limit:** in a program that shows windows of both frameworks on one thread, a drag from Windows Forms onto a window of WPF is not taken, because a loop
  inside Windows Forms does not run WPF's dispatcher. The other direction works, and so do two programs.
- **Known limits on Windows:** a picture dragged from Windows Forms on OpenAvalon does not reach Microsoft's Windows Forms (WPF takes it). Values in a program's own
  format do not pass between Windows Forms on OpenAvalon and Microsoft's Windows Forms or WPF as what they were: each side gets nothing or a stream.
- Once the system has a drag, the source gets no `GiveFeedback` and `QueryContinueDrag` any more. Escape and the cursors are the system's.
- Bytes in a format of a program's own arrive as a `MemoryStream` in another program, as on Windows.
- iOS, Android and browsers have no drags between programs here.

# LeXtudio.UI.DataTransfer: a package of its own

Decided on 2026-12-25: what the two Clipboard classes cannot offer (reading without blocking the window, word of a change, a mark for secrets) goes into a
repository and package of its own, [lextudio/DataTransfer](https://github.com/lextudio/DataTransfer) and `LeXtudio.UI.DataTransfer`. It depends on no UI framework, so it also
works with Microsoft's WPF. `System.Windows.Clipboard` and `System.Windows.Forms.Clipboard` keep their public API and use it underneath.

The API, what each system can do and the hosting interface are described there.

The namespace is `LeXtudio.UI`. The package was to be called `LeXtudio.UI.Clipboard` until drag and drop joined it on 2026-12-26, before anything was
published; UWP's `Windows.ApplicationModel.DataTransfer` has the same two things.

## An example: Paste in OpenDevelop's WPF designer

`CanPaste` in `WpfSurfaceDesignerControl.cs` reads the whole text at each command query, on the window's thread. With the new package:

```csharp
const string SnippetsFormat = "OpenDevelop.DesignerSnippets";

// When the designer opens, and the other way round when it closes. The event tells only of later changes, so look once at the start.
SystemClipboard.Changed += OnClipboardChanged;
OnClipboardChanged(null, EventArgs.Empty);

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

- Where `SystemClipboard.Features` lacks `ClipboardFeatures.ReportsChanges` (a browser, a Wayland program with only the tools), look again when the window
  is activated.
- The fields `clipboardText`, `clipboardSnippets` and `systemClipboardStale` go: when the system refuses a copy, `Current` still gives it to this process.
  Several copied elements also stay separate when pasted into another OpenDevelop.
- **One difference for the user** (decided): Paste is enabled for any text, and says so when that is no XAML. Looking into the text at each change would bring
  the old behaviour back, but reads what the user copies in other programs, about which macOS may ask them.

## What is where

| Repository | Has |
|---|---|
| DataTransfer | the state of the process, the formats, drags from and to other programs, the clipboards of Windows, macOS, X11, iOS, Android and the browser, a data device on another's Wayland connection, the tools of Wayland |
| LibreWinForms | `Clipboard.Portable.cs`, which turns an `IDataObject` into neutral values; hands over GLFW's Wayland connection |
| LibreWPF | the conversion between `IDataObject` and neutral values; the Wayland data device, which needs the window's connection, as an `IClipboardBackend` |
| openavalon | the paste event and the menu's Paste of the browser head; the Copy and Paste menus of the phone heads |

- **OLE stays separate on Windows** (`System.Private.Windows.Core`, `WpfOleServices`): dragging, data rendered on demand, objects of .NET and metafiles depend on
  it, and programs rely on how it behaves. The package reads and writes the same system clipboard beside it.
- The packages of OpenAvalon depend on `LeXtudio.UI.DataTransfer`, so a version of it must be out before they are built from new sources.
