# XSG in the browser (WebAssembly): status (2026-12-19)

The browser target of `App/Xsg.csproj` runs on .NET 11 with the Mono interpreter, and a Release publish with Mono AOT
(11.0.1 packs or later): the Fluent view renders on a WebGPU
canvas and takes clicks. It needs LibreWPF `56098c428` and ProGPU `b83e82ddf` or later, and a `progpu_native.a` built
from that ProGPU source (below). Startup of a Debug build takes about two minutes; frame rate is not measured. Mono AOT
is described at the end.

## What the target is

The `net11.0-browser` target (`App/Platforms/Browser/`, `App/wwwroot/`) hosts the same `Ui` and `WpfSurfaceHost` on a canvas: ProGPU.Browser (built from the ProGPU source LibreWPF pins)
puts `navigator.gpu` behind an ordinary `WgpuContext`, `progpu-browser.js` is the page's entry module, and
`wwwroot/xsg-input.js` forwards canvas pointer events. Requires `sudo dotnet workload install wasm-tools`; build with
`dotnet build App -f net11.0-browser -p:XsgBrowser=true` (the target is opt-in). It is `net11.0` because SDK 11 builds `net10.0` wasm only with `wasm-tools-net10`.

## Building progpu_native.a

ProGPU's C++ text, geometry and document engine is linked into `dotnet.wasm`. ProGPU's own browser C++ module is a
separate ES module with its own memory, which .NET P/Invokes cannot reach. Built with the workload's Emscripten (6.0.3, at
`packs/Microsoft.NET.Runtime.Emscripten.6.0.2.Sdk.*`, with `EM_LLVM_ROOT`/`EM_BINARYEN_ROOT`/`EM_NODE_JS`/a writable
`EM_CACHE`):
`emcmake cmake -S LibreWPF/external/ProGPU/src/ProGPU.Native -B .../artifacts/progpu-native/build-dotnet-wasm -G Ninja
-DCMAKE_BUILD_TYPE=Release -DBUILD_TESTING=OFF -DPROGPU_NATIVE_BUILD_SAMPLE=OFF` with a compiler launcher that appends
`-Wno-error` (clang 23 reports `-Wunused-template` in `progpu_native_hinted_source_resource_cache.cpp`), then build
`progpu_native_{text,scene_builder,mil,direct2d_core,compression,hit_testing,image}` and
`progpu_native_browser_renderer_objects` (the C exports live in the renderer sources; Emscripten fetches its
`emdawnwebgpu` port for `webgpu.h`), and merge all objects into one archive named `progpu_native.a`: the wasm SDK names a
P/Invoke module after the archive's file name, so `libprogpu_native.a` would not satisfy `DllImport("progpu_native")`.
The app links the port with `--use-port=emdawnwebgpu:cpp_bindings=false` and points `WasmCachePath` at a writable copy
of the workload's Emscripten cache.

## Status

What works: the .NET runtime starts, WebGPU initializes, the XSG theme and `MainView` are created, the font served from
`wwwroot/fonts` is written to the virtual file system and registered with `ApplicationFonts.AddFile`, and layout reaches
ProGPU's native text engine.

Fixed on the way (LibreWPF PresentationCore, `aba310e86`):
- `FontCacheUtil.GetSystemFontsLocalPath`: a browser branch (`/`; `AppContext.BaseDirectory` is empty there), and the root
  path no longer trims to an empty string before `Path.GetFullPath`.
- `PortablePresentationSource`: the synthetic handle counter started at `0x505750460000`, which `new IntPtr(long)` rejects
  in a 32-bit process (WebAssembly, x86); it now starts at `0x50570000` there.
Sample-local: `InvariantGlobalization=false` (WPF reads `en-US` culture data).

Fixed for .NET 11 (2026-12-18):
- The interpreter passes at most 12 integer-class and 12 floating-point arguments to a native function on wasm
  (`INTERP_ICALL_TRAMP_IARGS`/`FARGS` in Mono's `interp.h`) and aborts on a longer signature. Seventeen ProGPU exports
  are longer. ProGPU `b83e82ddf` adds a `<export>_packed` twin of each that takes the arguments in an array of 8-byte
  slots; `ProGPU.Backend.Native` uses the twin in a browser (`NativePackedCalls`). ProGPU.Direct2D's two over-limit
  glyph-run imports are not covered; a browser does not load that library.
- LibreWPF `56098c428`: pack URIs are read from the package part instead of through `WebRequest` (resource
  dictionaries, images, cursors, fonts); the four `ConfigurationManager.AppSettings` reads tolerate the missing
  configuration file; the last-resort family "Arial" resolves to a registered family when no stand-in is installed.
- Sample: `LibreWPF.FluentSymbols.ttf` is served and registered like Inter, for the theme's glyphs.
- Sample: the view's assemblies are referenced by path from its desktop output, which holds the packaged
  `ProGPU.Backend.Native` (without the packed calls); the browser target references ProGPU's
  `ProGPU.Backend.Native` project itself, or the packaged copy wins and the first long call fails with
  `EntryPointNotFoundException: ..._packed`.

Running it: the .NET dev host (`dotnet run -f net11.0-browser -p:XsgBrowser=true --no-build`) serves the
fingerprinted `_framework` files but empty copies of `main.js` and `progpu-browser-host.js`; a static server over
`bin/Debug/net11.0-browser/wwwroot` has those two but not the fingerprinted names. Serve the static folder first and
fall back to the dev host, without caching.

## Input

`wwwroot/xsg-input.js` forwards the page's input to `Program` (`Platforms/Browser/Program.cs`), which hands it to
`LibreWpfSurfaceHost`: the mouse with its buttons and modifiers, the wheel, keys by their WPF name, and touch. Copy and
cut write the page's clipboard; paste arrives as the browser's paste event, the only way to read the clipboard without
a permission prompt. Command is Control on a Mac.

The input method goes through TextCore (`LeXtudio.UI.Text.Core` 1.3.1 or later: 1.3.0 added the browser adapter,
and 1.3.1 keeps a caret the app reports while it handles an update; `Platforms/Browser/BrowserTextInput.cs`). TextCore adds a hidden `textarea` to the page that holds the keyboard focus,
so the browser sends it key, composition, input and paste events, which bubble to the document where `xsg-input.js`
reads the keys. The app tells TextCore where the caret is each frame, which is where an input method opens its
candidate window. Text being composed is in the box and underlined until the input method commits it.

`?probe=input` shows text boxes, a rich text box, a drop-down, a list and a context menu instead of the sample's view,
and logs each change to the console as `[Xsg] ...` (`Platforms/Browser/InputProbe.cs`).

Fonts: Inter has no Chinese, Japanese or Korean glyphs, and a browser has no system fonts to fall back to, so such text
shows as boxes. `?fonts=a.ttf,b.ttc` loads more files from `wwwroot/fonts`; WPF's font fallback finds them by family
name (a Noto Sans CJK file, or Hiragino Sans GB). An application for those languages has to serve such a font.

Tried in Chromium on macOS (2026-12-18): typing, selection and editing keys, select all, copy, cut, paste, undo and
redo, a password box, a rich text box, composition (driven by scripted composition events, not by a real input
method), a drop-down, a context menu, the wheel, Tab and Space, and resizing the page. Through TextCore (2026-12-19):
typing, composition in a text box and a rich text box, a dropped composition, text without a key, paste, Backspace,
Tab and Enter. In Safari 27.3 on macOS (2026-12-19, driven by safaridriver's real mouse and key input): the page starts on
WebGPU, the cursor is `text` over a text box and `default` elsewhere, a click checks a check box, and typing fills a
text box. A real input method and a real touch screen were tried on an iPhone (below); not tried: Firefox.

Touch goes as on a phone: every finger is a touch of the host (`TouchDown`/`TouchMove`/`TouchUp`, by the page's pointer
id), and the primary one is also the pointer (`PointerDown`/`PointerMove`/`PointerUp`), so pans, flicks and long
presses go through the same touch handling as on iOS and Android. Checked in Chromium with touch pointer events sent
from a script: a tap checks a check box. The iOS simulator's Safari has no WebGPU adapter
(`requestProGpuWebGpuDevice` fails with "No WebGPU adapter"), so the sample cannot be tried there; a device can.

On an iPhone (2026-12-20, Safari 27.3, the Mono AOT build served over HTTPS from this Mac) the sample runs: WebGPU, exnref,
first frame after about 12 s with Brotli (17 s without, most of it downloading 164 files). What a phone needed:
- The keyboard: Safari shows it only for a focus given while a finger lifts, and TextCore's textarea took the focus from
  script. On `pointerup` of a touch the page asks `Program.IsEditableAt` (a WPF hit test of the point) and focuses the textarea again inside the tap; a tap elsewhere hides the keyboard (`xsg-input.js`).
  `Program.DescribeAt` lists the elements under a point, for checking that hit test.
- The keyboard covers the page without resizing it; only `visualViewport` shrinks. The covered height goes to
  `LibreWpfSurfaceHost.SetInputPane`, which lays the window out above the keyboard, and the host then brings the focused
  box into view (LibreWPF.Sdk's surface host did not, on the phones either). The Notes box at the bottom of the page
  stays above the keyboard. Typing English and Chinese pinyin (the system keyboard's candidates) works in both boxes.
- A loading line (`Loading… s · files · MB`) shows until the first frame, and a failed download says so instead of a
  white page.
The main view has a Notes card with two text boxes and System/Light/Dark buttons that set `ThemeMode` (they did nothing
before, on every platform).
The Android emulator was no better on this Mac (2026-12-19, emulator 37.3.10): the Android 15 image's Chrome 124 has a
WebGPU adapter (with `--enable-unsafe-webgpu`), but the .NET 11 runtime needs Chrome 137 (its WebAssembly uses exnref)
and stops with "This emscripten-generated code requires Chrome v137"; the Android 16 QPR2 and Android 17 images, whose
Chrome would be new enough, never finish booting (the emulator's hang detector stops them). An Android 12 or later
phone with a current Chrome can try touch and Gboard.

Linux has no answer from a container on this Mac either (2026-12-20, Apple `container`, Debian 13 arm64, no GPU): the
only WebGPU adapter there is SwiftShader (`--enable-unsafe-webgpu --use-webgpu-adapter=swiftshader`), and Chromium 140
(Playwright) and 156 (Debian) both lose the device on the first frame presented to a canvas ("A valid external Instance
reference no longer exists"), headless or headed under Xvfb, with every ozone, ANGLE, Vulkan and Graphite switch tried.
A plain WebGPU page without ProGPU does the same, while rendering into a texture works (120 frames), so it is
Chromium's software presentation, not the sample: the sample starts (`[XsgBrowser] started ... adapter=google`) and
then reloads on every loss. A Linux desktop with a GPU and a current Chrome is needed.

The mouse cursor WPF asks for becomes the canvas's CSS cursor: `LibreWpfSurfaceHost.UsePlatformCursor` (LibreWPF.Sdk)
hands over the name of the `Cursors` member, for the window and for every popup, and `setCursor` in `xsg-input.js` maps
it (`IBeam` to `text`, `Hand` to `pointer`, the sizing cursors to the `*-resize` ones). Checked in Chromium: `text`
over a text box, `default` over a button. The hook is newer than the pinned LibreWPF.Sdk `0.1.0-preview.69.153.1`: until a
published SDK has it, copy `LibreWPF/packaging/ProGPU.Wpf.Sdk/targets/LibreWPF.Sdk.SurfaceHost.cs` into
`../XsgNativeAot/packages/librewpf.sdk/0.1.0-preview.69.153.1/targets/` before building the browser target, or it does
not compile.

The view is the content of a WPF `Window` that the host shows, as on a phone, not an element handed to the host. A
window is what tells the host which element changed and what follows the system's light or dark appearance: given a
bare element, the host redrew some changes only when the page was resized, and the controls kept light colors on a
dark page. The host installs the dispatcher's synchronization context, so the frame loop awaits the next animation
frame with `ConfigureAwait(false)`; otherwise its continuation waits in a queue that only a frame runs.

Text in a family that is not there (a ToolTip's default font is one) shows in a registered font from the LibreWPF
commit "Show text in a registered font when its family is missing" on; before it, such text threw or showed nothing.

Mono AOT works with the 11.0.1 WebAssembly packs (SDK 11.0.101, `dotnet workload update`). With 11.0.0 the AOT
compiler aborted on `ProGPU.Backend.dll`, `ProGPU.Backend.Native.dll` and `ProGPU.Backend.Dawn.dll`
(`sgen-alloc.c:409, condition '*p == NULL'`): dotnet/runtime#136351, a P/Invoke with
`[UnmanagedCallConv(CallConvs = ...)]`, fixed in 11.0.1 (not in .NET 10, dotnet/runtime#138667).

`dotnet publish App -f net11.0-browser -c Release -p:XsgBrowser=true -p:RunAOTCompilation=true -p:PublishTrimmed=true
-p:TrimMode=partial` takes about 15 minutes and gives a 144 MB `dotnet.native.wasm` (23 MB with Brotli); the publish
folder's `wwwroot` is served as it is. After a code change, delete `App/obj/Release/net11.0-browser/wasm` and `linked` first: an
incremental AOT publish compiled 2 of 159 assemblies and the page stopped in `aot-runtime.c` (`mono_wasm_load_runtime ()
failed`). Rebuilding `Ui` puts the packaged LibreWPF assemblies back over the overlaid ones: overlay them again. AOT needs `Configuration=Release`, while the view's output with unpublished
LibreWPF assemblies is the Debug one: pass `-p:XsgUiOutput=../Ui/bin/Debug/net10.0/` (relative to `App/`, with the trailing slash). Until a published LibreWPF has the
browser fixes (pack parts, see above), PresentationCore, PresentationFramework, WindowsBase, ProGPU.Wpf.Interop and
ProGPU.Wpf of the same LibreWPF commit have to be overlaid there (`../../dev-overlay.sh`); with the 153.1 ones the
theme's resource dictionary fails with `PlatformNotSupportedException: SystemNetRequests_PlatformNotSupported`.
Checked in Chromium (2026-12-19): the input probe starts, a click checks a check box, typing fills a text box, and the
cursor follows.
