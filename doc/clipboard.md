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

Both frameworks keep OLE. None of this runs there, except that a Windows Forms program on the portable backend gets its text from GLFW as before.
