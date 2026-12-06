# XSG on iOS and Android

**Supported:** a LibreWPF view whose XAML (and the Fluent theme) is compiled by XSG runs on iOS and Android, with
layout, text, control templates and touch input. The host is still sample-level (see the gaps below), and WebAssembly is
not there yet (see the end of this file).

| iOS simulator (iPhone 17, iOS 26.5) | Android emulator (arm64, API 35) |
|---|---|
| <img src="docs/ios.png" alt="LibreWPF on iOS" width="300" /> | <img src="docs/android.png" alt="LibreWPF on Android" width="300" /> |

Both screenshots show the same `Ui` assembly after tapping "Tap me" once and checking "Sync over cellular".

Can a LibreWPF app whose XAML is compiled by XSG run on iOS and Android? ProGPU already runs there (`ProGPU.iOS`: UIKit,
`CAMetalLayer`, Dawn; `ProGPU.Android`: `SurfaceView`, Vulkan); this spike checks the LibreWPF side.

## The seam

LibreWPF's window host, `ProGpuWpfWindowHost`, is bound to Silk.NET windowing (GLFW): `IWindow`, `SilkWindow`,
`Silk.NET.Input`, and Silk WebGPU calls in `Present`. ProGPU's mobile and browser hosts (`IWindowHost`) serve the
WinUI-shaped `ProGPU.WinUI.Window`, not WPF. So the spike does not use either of them. It uses three pieces that
already exist and have no window dependency:

| Piece | Role |
|---|---|
| `PortablePresentationSourceHost.Create()` (PresentationCore) | a PresentationSource without a `Window`: layout, focus, mouse device |
| `IPortableWindowActivationServiceRegistrar.TryProcessPresentationSourceInputEvent` (PresentationFramework) | routes raw pointer input into that source |
| `ProGpuWpfCompositionTarget` (public constructor on any `WgpuContext`) | replays the WPF visual tree and renders it into a texture view |

[`Shared/WpfSurfaceHost.cs`](Shared/WpfSurfaceHost.cs) joins them (about 100 lines). The platform supplies only a
`WgpuContext`, a frame clock, a drawable and pointer events. The device scale goes in a `LayoutTransform` *below* the
source root, because WPF hit-tests in the root's own untransformed space.

## Layout

| Folder | What |
|---|---|
| `Ui/` | `XsgIos.Ui`: an ordinary LibreWPF library, XAML compiled by XSG, with the in-box Aero2 theme compiled by XSG (shared with `../XsgNativeAot/Theme`) as the system theme |
| `Theme/` | `XsgIos.FluentTheme`: LibreWPF's `Fluent.Light.xaml` compiled by XSG; `MainView` merges it as an application dictionary (Fluent sets `OverridesDefaultStyle`, which a system theme may not) |
| `Shared/` | `WpfSurfaceHost`, compiled into `MacCheck/` and `App/` |
| `MacCheck/` | the same path on macOS, offscreen (headless wgpu device, no window): renders, taps the button, checks the click |
| `App/` | `Xsg.csproj`, one app for iOS and Android (`net10.0-ios;net10.0-android`); each platform compiles only its own entry point |
| `App/Platforms/iOS/` | `UIWindowScene`, a `CAMetalLayer` view, Dawn (`DawnGpuContext.CreateNativePresentation`), `CADisplayLink`, touches |
| `App/Platforms/Android/` | an `Activity` with a `SurfaceView`, `ANativeWindow` to Dawn (Vulkan), `Choreographer`, `MotionEvent` |

Packages and the XSG generator come from the NativeAOT sample (`../XsgNativeAot`: run its `prepare.sh` first; `NuGet.config`
here uses its `packages` folder).

## Run

Prerequisites beyond the NativeAOT sample: the iOS workload (`sudo dotnet workload install ios` from this folder, so it lands in
the SDK `global.json` pins), Dawn and ProGPU's C++ engine for iOS (two scripts below, about an hour together), and
PresentationCore + WindowsBase rebuilt from this LibreWPF checkout and patched into `../XsgNativeAot/packages` (the iOS
font-directory fix below is not in a published package yet; keep a `.orig` like `prepare.sh` does).

```bash
dotnet build Ui -c Debug
dotnet build MacCheck -c Debug && MacCheck/bin/Debug/net10.0-windows/osx-arm64/XsgIos.MacCheck /tmp/xsgios   # PASS + before/after.bmp
../../LibreWPF/external/ProGPU/eng/build-webgpu-dawn-ios.sh                                                    # Dawn XCFramework (once)
../../LibreWPF/external/ProGPU/eng/build-progpu-native-mobile.sh ios                                          # ProGPU C++ engine (once)
dotnet build App -c Debug -f net10.0-ios -r iossimulator-arm64
xcrun simctl install booted App/bin/Debug/net10.0-ios/iossimulator-arm64/Xsg.app && xcrun simctl launch booted com.lextudio.xsg
```

Android (`sudo dotnet workload install android`; an arm64 emulator or device):

```bash
ANDROID_HOME=~/Library/Android/sdk ../../LibreWPF/external/ProGPU/eng/build-webgpu-dawn-android.sh arm64     # Dawn (once)
ANDROID_HOME=~/Library/Android/sdk ../../LibreWPF/external/ProGPU/eng/build-progpu-native-mobile.sh android    # C++ engine (once)
dotnet build App -c Debug -f net10.0-android -p:AndroidSdkDirectory=$HOME/Library/Android/sdk
adb install -r App/bin/Debug/net10.0-android/android-arm64/com.lextudio.xsg-Signed.apk
adb shell am start -n "$(adb shell cmd package resolve-activity --brief -c android.intent.category.LAUNCHER com.lextudio.xsg | tail -1 | tr -d '\r')"
```

On the emulator, two local patches are needed first (see Android gaps below).

## Results

- **macOS offscreen (2026-12-05): PASS.** Layout 375x320 at scale 2, Button template from the XSG Aero2 theme, the
  rendered frame matches the desktop look, a pointer down/up at the button's centre raises `Click` and the next frame shows
  `Clicks: 1` and the pressed style. No `Window`, no `ProGpuWpfWindowHost`, no Silk window.
- **Dawn for iOS:** `build-webgpu-dawn-ios.sh` builds `webgpu_dawn.xcframework` (device + simulator) on this machine.
- **iOS simulator (iPhone 17, iOS 26.5, 2026-12-05): works.** Dawn presents to the `CAMetalLayer` at 1206x2622 (scale 3),
  text through ProGPU's native engine, system fonts from `/System/Library/Fonts`, the XSG Aero2 theme. Tapping the button
  raises `Click` ("Clicks: 1", pressed style) and tapping the CheckBox checks it, through the same source input path.
- **Fluent theme (2026-12-05):** the page uses Fluent cards, `AccentButtonStyle`, CheckBox, RadioButton, Slider and
  ProgressBar on both platforms. The CheckBox glyph needs LibreWPF's symbol font (`LibreWPF/Fonts/LibreWPF.FluentSymbols.ttf`):
  iOS bundles it at that path; Android ships it as an asset, and `MainActivity` copies it out and registers it with
  `ApplicationFonts.AddFile`. `WpfSurfaceHost` binds its root background to the content's background, so the safe areas
  take the page colour instead of black.
- **Android emulator (arm64, API 35, SwiftShader Vulkan, 2026-12-05): works** with the two patches below. Dawn presents to
  the `SurfaceView` at 1080x2400 (density 2.625), system fonts from `/system/fonts`, the same XSG `Ui` assembly and
  `WpfSurfaceHost` unchanged. Tapping the button raises `Click` ("Clicks: 1") and the CheckBox checks. Unlike iOS, no link
  tricks: `libprogpu_native_dawn.so` exports the text, geometry and document entry points; a DllImport resolver maps
  `progpu_native` to it.

## Fixed on the way

- **LibreWPF, PresentationCore:** no font directories on iOS / Mac Catalyst (`PortableTextInterface.GetSystemFontDirectories`,
  `FontCacheUtil.GetSystemFontsLocalPath`), so `TypefaceMap` failed an invariant on the first TextBlock. Both now use
  `/System/Library/Fonts` there (recursive: Core, CoreUI, ... subfolders). Committed in LibreWPF `3db919e5f`.
- **LibreWPF, PresentationCore, Android:** the same two functions had no Android branch (`OperatingSystem.IsLinux()` is
  false on Android); both now use `/system/fonts`. Uncommitted in the LibreWPF checkout at the time of writing.
- **Android sample-local:** window insets are pixels, but the safe-area padding sits under the device-scale transform, so it
  is given in dp.
- **Sample-local:** `ProGpuWpfNativeMediaServices.Initialize()` before creating WPF objects (the window host does this
  normally); the content scale is the screen's `NativeScale`; safe-area insets pad the content.

## Gaps found so far (what a real port needs)

0. **ProGPU mobile native package.** `build-progpu-native-mobile.sh` packs only `libprogpu_native_dawn.a`, but its text
   interop needs `libprogpu_native_text.a` (and siblings), which the lane builds and leaves out; the MIL channel's
   `build_scene` is not in the mobile build at all. Also, the iOS DllImport resolver (`NativeDawnAdapter`) maps only
   `progpu_native_dawn` to the main program, while the text, geometry and document entry points import `progpu_native`,
   and the app's exported-symbols list hides them. `App/Xsg.csproj` works around all three for the simulator (links the
   component libraries from the build tree, exports `progpu_native_{text,geometry,document,hinted,get}_*`, sets a
   resolver). ProGPU's own iOS sample never needs them because ProGPU.WinUI shapes text in managed code.

1. **Host abstraction.** Either extract an interface from `ProGpuWpfWindowHost` (what `WpfPortableWindowActivation` uses:
   input, window events, render wakeups, update tick) or grow `WpfSurfaceHost` into a full single-surface host. Real
   `Window`/`Application.Run`/`StartupUri` should then work on iOS with the window filling the scene.
2. **TFM.** Every LibreWPF assembly is `net10.0-windows`; a `net10.0-ios` project cannot take them through NuGet, so
   `App/` references the closure by path. Packages need an iOS-compatible asset (`net10.0` or `net10.0-ios`).
3. **Win32 shims.** The desktop lane ships macOS Mach-O `kernel32.dll`, `user32.dll`, `gdi32.dll`, `uxtheme.dll`, ... next to
   the managed closure. They cannot load on iOS; every P/Invoke into them that a mobile path reaches must be guarded or get an
   iOS build.
4. **Popups.** `WpfPortablePopupService` / native popup hosts open separate native windows; on iOS they must stay inside the
   single surface (compositor layers), as ProGPU.WinUI already does.
5. **Text input, IME, safe areas, lifecycle, AOT.** Not addressed: ProGPU.iOS has a `UITextInput` bridge to borrow; device
   builds need full AOT with the trimming roots learned in `../XsgNativeAot`.

### Android-specific gaps

6. **Dawn on SwiftShader (the emulator).** At ProGPU's pinned Dawn (`01249a973`, chromium/7871),
   `vulkan::PhysicalDevice::SetupBackendDeviceToggles` force-sets `VulkanUseExtendedDynamicState` once for SwiftShader and
   again when the extended-dynamic-state extension is missing; the second `ForceSet` fails a `DAWN_CHECK` and aborts in
   `wgpuAdapterRequestDevice`. The emulator's guest Vulkan is SwiftShader in both `-gpu host` and `-gpu swiftshader` modes.
   ProGPU's own emulator qualification never hit it: it is UI-only on wgpu-native with Dawn excluded. The spike skipped the
   second `ForceSet` when `IsSwiftshader()` in the local Dawn checkout and rebuilt the existing CMake tree (the build script
   refuses a modified checkout). A real fix belongs in ProGPU's Dawn build (patch or newer pin). Physical devices are not
   affected by this path.
7. **Alpha mode.** SwiftShader's Android surface advertises only `CompositeAlphaMode.Inherit`, and
   `DawnGpuContext.SelectAlphaMode` requires `Opaque` on Vulkan. The spike accepted a lone `Inherit` in the ProGPU checkout
   (`DawnNativePresentation.cs`, uncommitted) and swapped the rebuilt `ProGPU.Backend.Dawn.dll` into `Ui/bin`.
8. **Packaging.** Like iOS, the closure is `net10.0-windows` and referenced by path; Debug builds need
   `EmbedAssembliesIntoApk` when installed with `adb` instead of `dotnet run`.

## WebAssembly (in progress, 2026-12-05)

**Why it stops, in short.** Two things block it, both outside LibreWPF. First, ProGPU's paradigm: its C++ text,
geometry and document engine is driven through flat P/Invokes with long argument lists (9 to 27 arguments), which the Mono
interpreter cannot call. Second, Mono AOT, which would call them directly, crashes on the ProGPU backend assemblies. Mono
remains the only .NET runtime for the browser until CoreCLR's WebAssembly target arrives. That target, together with
ProGPU's move to request structs, is expected in the .NET 12 cycle and should remove both blockers. The details follow.

`Browser/` hosts the same `Ui` and `WpfSurfaceHost` on a canvas: ProGPU.Browser (built from the ProGPU source LibreWPF pins)
puts `navigator.gpu` behind an ordinary `WgpuContext`, `progpu-browser.js` is the page's entry module, and
`wwwroot/xsg-input.js` forwards canvas pointer events. Requires `sudo dotnet workload install wasm-tools`; targets `net11.0`
(SDK 11 builds `net10.0` wasm only with `wasm-tools-net10`).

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

What works: the .NET runtime starts, WebGPU initializes, the XSG theme and `MainView` are created, the font served from
`wwwroot/fonts` is written to the virtual file system and registered with `ApplicationFonts.AddFile`, and layout reaches
ProGPU's native text engine.

Fixed on the way (LibreWPF PresentationCore, uncommitted):
- `FontCacheUtil.GetSystemFontsLocalPath`: a browser branch (`/`; `AppContext.BaseDirectory` is empty there), and the root
  path no longer trims to an empty string before `Path.GetFullPath`.
- `PortablePresentationSource`: the synthetic handle counter started at `0x505750460000`, which `new IntPtr(long)` rejects
  in a 32-bit process (WebAssembly, x86); it now starts at `0x50570000` there.
Sample-local: `InvariantGlobalization=false` (WPF reads `en-US` culture data).

Blocked: the Mono interpreter cannot call ProGPU's text, document and geometry imports. Many take 9 to 27 arguments, and
the interpreter's generic P/Invoke path aborts past its fixed register budget (`interp.c`, `build_args_from_sig: TODO,
allocate gregs`). AOT code calls P/Invokes directly, but `RunAOTCompilation` (with `PublishTrimmed`, `TrimMode=partial`)
fails deterministically in the .NET 11 Mono AOT compiler on `ProGPU.Backend.dll`, `ProGPU.Backend.Native.dll` and
`ProGPU.Backend.Dawn.dll` (`sgen-alloc.c:409, condition '*p == NULL'`). Ways forward: AOT with the .NET 10 wasm toolchain
(the one ProGPU's browser gallery uses), a reduced Mono repro for the compiler crash, or ProGPU packing those long
argument lists into request structs, which also lifts the interpreter limit.
