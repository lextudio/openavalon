# Support matrix

What the published closure does on each platform today. Every package is preview software. A cell says
what has been run, not what is promised; "not checked" means nobody has run it, not that it fails.

Status words: **yes** = implemented and run on that platform; **partial** = works with the limits named;
**no** = not implemented; **blocked** = waits for something outside this repository.

| Area | Windows | macOS | Linux | iOS | Android | Browser |
|---|---|---|---|---|---|---|
| Windows, layout, controls, themes, data binding | yes | yes | yes (Wayland by default, X11 on request) | yes | yes | blocked |
| `Window.Left`/`Top`, global positioning | yes | yes | X11 only; a Wayland compositor does not tell | one window per scene | one window per screen | blocked |
| Popups, `ComboBox` drop-down, `ContextMenu` | yes | yes | yes | yes | yes; the first popup with a shadow was slow on the emulator | blocked |
| Text input and input methods | yes | partial: a run with a real input method is still open | yes (IBus on X11 was run for the LibreWinForms editors) | yes | yes | blocked |
| Touch, manipulation, hardware keyboard and mouse | not checked | n/a | not checked | yes | yes | blocked |
| App lifecycle, safe area, soft keyboard, dark mode | n/a | n/a | n/a | yes | yes | blocked |
| `WebBrowser` | the ActiveX control, as in WPF | yes (WKWebView) | no | yes (WKWebView) | yes (Android WebView) | blocked |
| Sound and video | not checked | yes (local files) | sound through ALSA; video not checked | yes (local files) | yes (local files) | blocked |
| Accessibility tree for screen readers | partial: UI Automation providers, audit is advisory | partial: published through AppKit | no | partial: automation peers published | partial: automation peers published | blocked |
| Printing | Windows paths, as in WPF | yes (CUPS) | yes (CUPS) | yes (system print screen) | yes (system print screen) | blocked |
| XAML Source Generator (XSG) | yes | yes | yes | yes | yes | builds |
| NativeAOT | planned | prototype (arm64) | planned | ahead-of-time compiled, simulator and one iPad | not checked | blocked |
| `WindowsFormsHost` | no | no | no | no | no | no |

## Notes

- **Phones.** The app model was closed item by item in
  [samples/XsgApp/docs/mobile-gaps.md](../samples/XsgApp/docs/mobile-gaps.md). Almost every run was on the iOS
  simulator or the Android emulator. Frame pacing on an Android device, media on a device and a signed store
  build have not been done, so the phones are a preview, not a supported target. Restoring state after the
  process was killed, and push, permissions and sharing, are left to the application by design.
- **Browser.** The `net11.0-browser` target builds but does not run. It waits for CoreCLR's WebAssembly target
  and for ProGPU's move to request structs; see [samples/XsgApp/WASM.md](../samples/XsgApp/WASM.md).
- **`WebBrowser`.** The page lies above everything WPF draws in the window, so a popup cannot cover it. There is
  no `Document`.
- **Linux.** [LibreWPF's README](../LibreWPF/README.md#linux-windowing-behavior) explains the Wayland and X11
  choice and how a library asks which one is active.
- **Accessibility, printing and NativeAOT.** No platform has been qualified with a real screen reader. The limits and the delivery gates are in
  [LibreWPF/docs/nativeaot-accessibility-printing.md](../LibreWPF/docs/nativeaot-accessibility-printing.md).
