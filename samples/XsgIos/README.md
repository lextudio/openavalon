# XSG on iOS (spike)

Can a LibreWPF app whose XAML is compiled by XSG run on iOS? ProGPU already runs on iOS (`ProGPU.iOS`: UIKit,
`CAMetalLayer`, Dawn); this spike checks the LibreWPF side.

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
| `Ui/` | `XsgIos.Ui`: an ordinary LibreWPF library, XAML compiled by XSG, with the in-box Aero2 theme compiled by XSG (shared with `../XsgNativeAot/Theme`) |
| `Shared/` | `WpfSurfaceHost`, compiled into both of the following |
| `MacCheck/` | the same path on macOS, offscreen (headless wgpu device, no window): renders, taps the button, checks the click |
| `App/` | the iOS app: `UIWindowScene`, a `CAMetalLayer` view, Dawn (`DawnGpuContext.CreateNativePresentation`), `CADisplayLink`, touches |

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
dotnet build App -c Debug -r iossimulator-arm64
xcrun simctl install booted App/bin/Debug/net10.0-ios/iossimulator-arm64/XsgIos.app && xcrun simctl launch booted com.lextudio.xsgios
```

## Results

- **macOS offscreen (2026-12-05): PASS.** Layout 375x320 at scale 2, Button template from the XSG Aero2 theme, the
  rendered frame matches the desktop look, a pointer down/up at the button's centre raises `Click` and the next frame shows
  `Clicks: 1` and the pressed style. No `Window`, no `ProGpuWpfWindowHost`, no Silk window.
- **Dawn for iOS:** `build-webgpu-dawn-ios.sh` builds `webgpu_dawn.xcframework` (device + simulator) on this machine.
- **iOS simulator (iPhone 17, iOS 26.5, 2026-12-05): works.** Dawn presents to the `CAMetalLayer` at 1206x2622 (scale 3),
  text through ProGPU's native engine, system fonts from `/System/Library/Fonts`, the XSG Aero2 theme. Tapping the button
  raises `Click` ("Clicks: 1", pressed style) and tapping the CheckBox checks it, through the same source input path.

## Fixed on the way

- **LibreWPF, PresentationCore:** no font directories on iOS / Mac Catalyst (`PortableTextInterface.GetSystemFontDirectories`,
  `FontCacheUtil.GetSystemFontsLocalPath`), so `TypefaceMap` failed an invariant on the first TextBlock. Both now use
  `/System/Library/Fonts` there (recursive: Core, CoreUI, ... subfolders). Uncommitted in the LibreWPF checkout.
- **Sample-local:** `ProGpuWpfNativeMediaServices.Initialize()` before creating WPF objects (the window host does this
  normally); the content scale is the screen's `NativeScale`; safe-area insets pad the content.

## Gaps found so far (what a real port needs)

0. **ProGPU mobile native package.** `build-progpu-native-mobile.sh` packs only `libprogpu_native_dawn.a`, but its text
   interop needs `libprogpu_native_text.a` (and siblings), which the lane builds and leaves out; the MIL channel's
   `build_scene` is not in the mobile build at all. Also, the iOS DllImport resolver (`NativeDawnAdapter`) maps only
   `progpu_native_dawn` to the main program, while the text, geometry and document entry points import `progpu_native`,
   and the app's exported-symbols list hides them. `App/XsgIos.csproj` works around all three for the simulator (links the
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
