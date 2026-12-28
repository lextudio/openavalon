# Support matrix

What the published closure does on each platform today. Every package is preview software. A cell says
what has been run, not what is promised; "not checked" means nobody has run it, not that it fails.

Status words: **yes** = implemented and run on that platform; **partial** = works with the limits named;
**no** = not implemented; **blocked** = waits for something outside this repository.

| Area | Windows | macOS | Linux | iOS | Android | Browser |
|---|---|---|---|---|---|---|
| Windows, layout, controls, themes, data binding | yes | yes | yes (Wayland by default, X11 on request) | yes | yes | yes (Chromium; Safari was run too) |
| `Window.Left`/`Top`, global positioning | yes | yes | X11 only; a Wayland compositor does not tell | one window per scene | one window per screen | one window fills the page |
| Popups, `ComboBox` drop-down, `ContextMenu` | yes | yes | yes | yes | yes; the first popup with a shadow was slow on the emulator | yes |
| Drag and drop with other programs (text, HTML, RTF, images, files, own formats), WPF and Windows Forms | yes: two OpenAvalon programs, programs on Microsoft's WPF and Windows Forms, Explorer, Edge | yes, between two OpenAvalon programs | yes: X11 and Wayland (sway), also with a GTK 4 program; on sway text and images of other programs do not reach Windows Forms ([details](clipboard.md#drag-and-drop)) | no | no | no |
| Text input and input methods | yes | partial: a run with a real input method is still open | yes, with the input method platforms named [below](#input-methods-on-linux) | yes | yes | yes; composition was driven by scripts only, and CJK text needs a font of the application |
| Touch, manipulation, hardware keyboard and mouse | not checked | n/a | not checked | yes | yes | mouse and keyboard yes; touch is forwarded, not checked |
| App lifecycle, safe area, soft keyboard, dark mode | n/a | n/a | n/a | yes | yes | no |
| `WebBrowser` | the ActiveX control, as in WPF | yes (WKWebView) | no | yes (WKWebView) | yes (Android WebView) | no |
| WebView2 control (WPF; Windows Forms on the desktop) | yes (WebView2 runtime, x64) | yes (WKWebView) | no | yes (WKWebView), simulator | yes (Android WebView), emulator | no |
| File and folder dialogs | the system's; compiled, **not run** | the system's panels | the desktop's own (XDG portal; checked against a stand-in portal only); zenity or kdialog where there is no portal | the system's picker | the system's picker | the browser's pickers, in Chrome and Edge on a computer; checked against stand-in pickers, and that the browser accepts the call |
| Message, color and font dialogs | WPF: through PowerShell; Windows Forms draws its own | WPF: through `osascript`; Windows Forms draws its own | WPF: zenity or kdialog; Windows Forms draws its own | `MessageBox` yes; color and font not checked | `MessageBox` yes; color and font not checked | `MessageBox` in Chrome and Edge; color and font not checked |
| Sound and video | not checked | yes (local files) | sound through ALSA; video not checked | yes (local files) | yes (local files) | not checked |
| Accessibility tree for screen readers | partial: UI Automation providers, audit is advisory | partial: published through AppKit | no | partial: automation peers published | partial: automation peers published | no |
| Printing | Windows paths, as in WPF | yes (CUPS) | yes (CUPS) | yes (system print screen) | yes (system print screen) | no |
| XAML Source Generator (XSG) | yes | yes | yes | yes | yes | yes |
| NativeAOT | planned | prototype (arm64) | planned | ahead-of-time compiled, simulator and one iPad | not checked | n/a; Mono ahead-of-time compilation runs |
| Windows Forms, `WindowsFormsHost` | not checked in this repository until the next publish run | yes | yes (Wayland and X11, arm64) | n/a | n/a | n/a |

## Notes

- **Phones.** The app model was closed item by item in
  [samples/XsgApp/docs/mobile-gaps.md](../samples/XsgApp/docs/mobile-gaps.md). Almost every run was on the iOS
  simulator or the Android emulator. Frame pacing on an Android device, media on a device and a signed store
  build have not been done, so the phones are a preview, not a supported target. Restoring state after the
  process was killed, and push, permissions and sharing, are left to the application by design.
- **Browser.** The `net11.0-browser` head runs on WebGPU with the Mono interpreter or Mono AOT. `samples/PhoneHello`
  renders and counts a click in Chromium (2026-12-21). What was tried in detail is in
  [samples/XsgApp/WASM.md](../samples/XsgApp/WASM.md). Firefox has not been tried.
- **WebView2.** In the packages from preview.195 on, there without the backend for Windows. That one, and cookies, objects of the
  host, permissions, downloads and new windows come with a later version. What works, and what differs from Microsoft's,
  is in [webview2.md](webview2.md). Windows needs the WebView2 runtime, which Windows 11 has.
  Linux has no backend: creating the web view throws `PlatformNotSupportedException`.
- **Calendars and print preview in Windows Forms.** Outside Windows, `MonthCalendar` and `DateTimePicker` are drawn by OpenAvalon and look the same on every system.
  `PrintPreviewDialog` shows a document without a printer and without the "Generating previews" window. Printing a Windows Forms `PrintDocument` still throws
  `PlatformNotSupportedException` there, also from the preview's Print button.
- **Windows Forms controls outside Windows.** `ListBox` (all draw modes, columns, both scroll bars), `CheckedListBox`, `TreeView` (check boxes, lines, state images, label editing),
  `PropertyGrid` and buttons with `FlatStyle.System` are drawn and driven by OpenAvalon. MDI children can be opened, activated, closed, cascaded, tiled and maximized, but they have no
  title bar and no border, so the user cannot move or resize them with the mouse.
- **Windows Forms properties without an effect outside Windows.** `Form.FormScreenCaptureMode` can be set and keeps its value, but a window that asks to be left out of screenshots is
  not left out.
- **Dialogs.** The input method and the file dialogs are one copy of code for WPF and Windows Forms.
- **`WebBrowser`.** The page lies above everything WPF draws in the window, so a popup cannot cover it. There is
  no `Document`.
- **Linux.** [LibreWPF's README](../LibreWPF/README.md#linux-windowing-behavior) explains the Wayland and X11
  choice and how a library asks which one is active.
- **Shortcuts and keyboard layouts.** On the desktop, letters and punctuation in shortcuts follow the keyboard layout, as on Microsoft's WPF: Ctrl+Z is the key
  that types "z". Digits and layouts without Latin letters go by the place of the key.
- **Accessibility, printing and NativeAOT.** No platform has been qualified with a real screen reader. The limits and the delivery gates are in
  [LibreWPF/docs/nativeaot-accessibility-printing.md](../LibreWPF/docs/nativeaot-accessibility-printing.md).

## Input methods on Linux

OpenAvalon requires one of these. It chooses by itself; nothing has to be set.

| Session | Required | Supported |
|---|---|---|
| Wayland (the default of GNOME and KDE) | a compositor with `text-input-v3`, and an input method connected to it | yes |
| X11 | IBus, or an input method that offers IBus's D-Bus interface, such as Fcitx 5 with its IBus frontend | yes |
| X11 | an input method that offers XIM only | **no** |

- On X11, IBus is found by the environment variable `IBUS_ADDRESS` or by the address file it writes for the display, `~/.config/ibus/bus/*-unix-<display number>`.
  A Wayland session writes that file for its Wayland display, so a program that is forced to X11 there does not find it.
- XIM is the old input method protocol of X11 and is out of the supported range. Without IBus a program still starts and takes keys over XIM, but text can
  arrive after keys that were typed later: fast typing can lose or reorder letters, and Enter can act before the text. Defects of that way are not repaired.
- X11 without any input method is supported for keyboards that need none.
