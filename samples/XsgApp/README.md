# XSG on the desktop, iOS and Android

**Supported:** a LibreWPF view whose XAML (and the Fluent theme) is compiled by XSG runs on iOS and Android, with
layout, text, control templates and touch input. The host is still sample-level (see the gaps below), and WebAssembly is
not there yet (see the end of this file).

![The OpenAvalon distribution of LibreWPF on the macOS desktop, the iOS simulator (iPhone 17, iOS 26.5) and the Android emulator (arm64, API 35)](docs/poster.png)

Captured on the macOS desktop, the iOS simulator (iPhone 17, iOS 26.5) and the Android emulator (arm64, API 35); the
device frames are illustrative. The raw captures are `docs/desktop.png`, `docs/ios.png` and `docs/android.png`.

All three show the same `Ui` assembly (`MainView`, XAML compiled by XSG, Fluent light theme) after one tap on "Tap me",
built from the one `App/Xsg.csproj`:

- **What is on screen.** A gradient hero with a tap counter drawn with ellipses, three stat tiles in a `UniformGrid`, a
  counter card with an accent button, settings (check boxes, radio buttons) next to a volume card whose percentage and
  progress bar are bound to the slider, and an activity chart. The chart's bars are star-sized grid rows, so the chart
  takes whatever height the screen leaves and the view fills a phone screen of any height.
- **Desktop.** Ordinary WPF: a `Window` whose content is `MainView`, presented by LibreWPF's own macOS window host. Captured
  by the app itself (`XSG_CAPTURE=<png>`), which needs no Screen Recording permission but needs the screen on and
  unlocked: otherwise macOS draws no windows, and the app says so and exits with 1.
- **iOS.** The view is hosted on a `CAMetalLayer` through LibreWPF.Sdk's `LibreWpfSurfaceHost` and Dawn (Metal). The tap is a
  real simulator touch routed to WPF input.
- **Android.** The same host on a `SurfaceView` through Dawn (Vulkan); the tap is `adb shell input tap`. Android's
  Roboto is one variable font; its bold and semibold weights are static instances LibreWPF generates from the `wght` axis.
- The platform badge in the hero comes from `OperatingSystem.Is*()` at run time; everything else is identical XAML.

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

LibreWPF.Sdk's `LibreWPF.Hosting.LibreWpfSurfaceHost` joins them (it began here as `Shared/WpfSurfaceHost.cs`; the SDK compiles it into every phone and browser head, and `EnableLibreWpfSurfaceHost=true` into `MacCheck/`). The platform supplies only a
`WgpuContext`, a frame clock, a drawable and pointer events. The device scale belongs to the
source, as on the desktop: windows are laid out in device-independent units, and the host scales a frame when it draws it.

## Layout

| Folder | What |
|---|---|
| `Ui/` | `XsgApp.Ui`: an ordinary LibreWPF library, XAML compiled by XSG; `MainView.EnsureTheme` sets `ThemeMode.System`, so every platform uses the in-box `PresentationFramework.Fluent`, light or dark |
| `MacCheck/` | the same path on macOS, offscreen (headless wgpu device, no window): renders, taps the button, checks the click |
| `App/` | `Xsg.csproj`, one `LibreWPF.Sdk` project for the desktop, iOS, Android and the browser (`net10.0-desktop;net10.0-ios;net10.0-android`, plus `net11.0-browser` with `-p:XsgBrowser=true`); the SDK gives each target framework its platform's SDK and compiles `Platforms/<platform>/` only for that platform |
| `App/Platforms/Desktop/` | ordinary WPF: a `Window` with `MainView`, presented by LibreWPF's own window host (`check` clicks once and exits 0) |
| `App/App.cs` | the `Application`: `OnStartup` shows the main window; the phones run it from the entry point LibreWPF.Sdk generates (`UIWindowScene` and a `CAMetalLayer` view on iOS, an `Activity` with a `SurfaceView` on Android, both on Dawn) |
| `App/Platforms/iOS/` | `Info.plist` only |
| `App/Platforms/Browser/`, `App/wwwroot/` | a WebGPU canvas through ProGPU.Browser on .NET 11, in the interpreter ([WASM.md](WASM.md)) |

The packages are the published closure, unpatched (the browser target excepted: it calls
`LibreWpfSurfaceHost.UsePlatformCursor`, which the published 153.1 SDK does not have yet; see [WASM.md](WASM.md)): LibreWPF.Sdk `0.1.0-preview.69.153.1` (`global.json`) and the ProGPU
`0.1.0-preview.70.153.1` packages it depends on, restored from OpenDevelop's synced feed (`NuGet.config`) into the NativeAOT
sample's private `packages` folder. The XSG generator is a package of the same closure. To try an unpublished LibreWPF change, patch the
rebuilt assembly or SDK file into that version's folder in `../XsgNativeAot/packages` (keep a `.orig`, as
`../XsgNativeAot/prepare.sh` does), and run `dotnet build-server shutdown` after changing SDK files.

## Run

Prerequisites: the iOS workload (`sudo dotnet workload install ios` from this folder, so it lands in the SDK `global.json`
pins) and Dawn for iOS (`build-webgpu-dawn-ios.sh` below). ProGPU's C++ engine for iOS comes from the published ProGPU.iOS package
(`App/Xsg.csproj` downloads it at the ProGPU version above), so it always matches the managed ProGPU assemblies.
Android takes its engine from the ProGPU.Android package the same way; both phones still need Dawn from the local build.

```bash
dotnet build Ui -c Debug   # only for MacCheck: App builds Ui itself
dotnet build MacCheck -c Debug && MacCheck/bin/Debug/net10.0-windows/osx-arm64/XsgApp.MacCheck /tmp/xsgapp   # PASS + before/after.bmp
../../LibreWPF/external/ProGPU/eng/build-webgpu-dawn-ios.sh                                                    # Dawn XCFramework (once)
dotnet build App -c Debug -f net10.0-desktop && App/bin/Debug/net10.0-desktop/osx-arm64/Xsg check    # desktop (macOS); -p:XsgDesktopRuntime=win-x64 ...
dotnet build App -c Debug -f net10.0-ios   # simulator; device: -p:XsgIosRuntime=ios-arm64
xcrun simctl install booted App/bin/Debug/net10.0-ios/iossimulator-arm64/Xsg.app && xcrun simctl launch booted com.lextudio.xsg
```

On a device, the build needs a development provisioning profile for `com.lextudio.xsg`. Xcode creates one: build any
throwaway app target with that bundle id and your team (`xcodebuild -allowProvisioningUpdates -destination id=<udid>`),
then copy the profile from `~/Library/Developer/Xcode/UserData/Provisioning Profiles` to
`~/Library/MobileDevice/Provisioning Profiles`. Then:

```bash
dotnet build App -c Debug -f net10.0-ios -p:XsgIosRuntime=ios-arm64 -p:CodesignKey="Apple Development: <name> (<id>)" -p:CodesignProvision="iOS Team Provisioning Profile: com.lextudio.xsg"
xcrun devicectl device install app --device <udid> App/bin/Debug/net10.0-ios/ios-arm64/Xsg.app
xcrun devicectl device process launch --console --device <udid> com.lextudio.xsg   # [Xsg] lines on stdout
xcrun devicectl device capture screenshot --device <udid> --destination ipad.png
```

A Release build is the ahead-of-time compiled one. To check that it compiles for a device without a signing identity:

```bash
dotnet build App -c Release -f net10.0-ios -p:XsgIosRuntime=ios-arm64 -p:EnableCodeSigning=false
```

Android (`sudo dotnet workload install android`; an arm64 emulator or device):

```bash
ANDROID_HOME=~/Library/Android/sdk ../../LibreWPF/external/ProGPU/eng/build-webgpu-dawn-android.sh arm64     # Dawn (once)
dotnet build App -c Debug -f net10.0-android -p:AndroidSdkDirectory=$HOME/Library/Android/sdk
adb install -r App/bin/Debug/net10.0-android/android-arm64/com.lextudio.xsg-Signed.apk
adb shell am start -n "$(adb shell cmd package resolve-activity --brief -c android.intent.category.LAUNCHER com.lextudio.xsg | tail -1 | tr -d '\r')"
```

On the emulator, Dawn needs one local patch first (gap 6 below); the alpha-mode fix (gap 7) is in the published packages.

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
  iOS bundles it at that path; Android ships it as an asset, and the generated Android activity copies it out and registers it with
  `ApplicationFonts.AddFile`. `LibreWpfSurfaceHost` binds its root background to the content's background, so the safe areas
  take the page colour instead of black.
- **SDK-managed assets (2026-12-06):** `App/Xsg.csproj` no longer lists fonts, natives or link flags per platform.
  LibreWPF.Sdk bundles the package fonts (iOS `BundleResource` under `LibreWPF/Fonts`, Android `AndroidAsset`, desktop
  `Content`); `<LibreWpfAppIcon Include="Assets/icon.svg" ForegroundFile="Assets/icon_foreground.svg" />` renders the
  home-screen icon through Uno.Resizetizer (iOS `Assets.car`, Android `@mipmap/icon`); `LibreWpfMobileNativeRoot` points at
  the Dawn and ProGPU engine builds and the SDK adds the XCFramework references, exported symbols and Android `.so` files.
  The iOS engine now comes from the ProGPU.iOS package (gap 0).
- **Android emulator (arm64, API 35, SwiftShader Vulkan, 2026-12-05): works** with the two patches below. Dawn presents to
  the `SurfaceView` at 1080x2400 (density 2.625), system fonts from `/system/fonts`, the same XSG `Ui` assembly and
  `LibreWpfSurfaceHost` unchanged. Tapping the button raises `Click` ("Clicks: 1") and the CheckBox checks. Unlike iOS, no link
  tricks: `libprogpu_native_dawn.so` exports the text, geometry and document entry points; a DllImport resolver maps
  `progpu_native` to it.

## Fixed on the way

- **LibreWPF, PresentationCore:** no font directories on iOS / Mac Catalyst (`PortableTextInterface.GetSystemFontDirectories`,
  `FontCacheUtil.GetSystemFontsLocalPath`), so `TypefaceMap` failed an invariant on the first TextBlock. Both now use
  `/System/Library/Fonts` there (recursive: Core, CoreUI, ... subfolders). Committed in LibreWPF `3db919e5f`.
- **LibreWPF, PresentationCore, Android:** the same two functions had no Android branch (`OperatingSystem.IsLinux()` is
  false on Android); both now use `/system/fonts`. Committed in LibreWPF `1efc44606`.
- **Android sample-local:** window insets are pixels, but the safe-area padding sits under the device-scale transform, so it
  is given in dp.
- **Sample-local:** `ProGpuWpfNativeMediaServices.Initialize()` before creating WPF objects (the window host does this
  normally); the content scale is the screen's `NativeScale`; safe-area insets pad the content.

## Gaps found so far (what a real port needs)

0. **ProGPU mobile native package. Resolved for iOS (2026-12-09).** The engine archive used to hold only
   `libprogpu_native_dawn.a`, so the app linked `libprogpu_native_text.a` and its siblings from the build tree. ProGPU's
   self-contained iOS slice (`1813f66e3`) puts them all in one archive, and the published ProGPU.iOS package carries it for
   device and simulator; `App/Xsg.csproj` now links that archive, and LibreWPF.Sdk exports the `progpu_native_*` entry
   points (they are P/Invoked under `progpu_native`). Dawn is still not in a package (ProGPU.iOS expects the app to supply
   it). Android takes `libprogpu_native_dawn.so` from the ProGPU.Android package (`App/Xsg.csproj` swaps it for the one
   LibreWPF.Sdk adds from `LibreWpfMobileNativeRoot`, which has no property for that path).

1. **Host abstraction.** Done for `Window` (2026-12-06): `LibreWpfSurfaceHost(context, format)` registers PresentationFramework's
   portable window-activation callbacks itself (no `ProGpuWpfWindowHost`, no Silk), so `new Window { Content = ... }.Show()`
   fills the screen on iOS and Android; the device scale sits on the window's template root, the safe area is its border in
   its own background, and `PrefersDarkSystemBarIcons` (from that background) picks the status-bar icon colour. `Application.Run(window)` works
   too: the host sets PresentationFramework's `LibreWPF.Application.PlatformOwnsRunLoop` switch, so `Run` raises `Startup`,
   handles `StartupUri`, shows the main window and returns, and each frame's `PumpDispatcher` keeps the application going
   (both heads use it). The platform entry points are generated by the SDK too (`App/App.cs` is the only app code). Closing works (the Android back gesture raises
   `Closing`/`Closed` and `Exit`), and a window with an owner or a size floats as a dimmed-backdrop card; `ShowDialog` blocks on
   iOS and Android, and in OpenAvalon.Sdk's browser head in Chrome and Edge. `XSG_DIALOG=1` shows an About window two seconds after startup. `XSG_FILE=open`, `openmany`, `save` or `folder` (`App/FileProbe.cs`) shows a file dialog (`docs/mobile-gaps.md`, #27). `XSG_NAV=1`, or the address of a web page, shows a `Frame` with pages and links (`App/NavigationProbe.cs`, #28). `XSG_CONTROLS=1` to `4` shows a page of controls to try by touch, `5` a page for a hardware keyboard and mouse, and `6` a page for a screen reader (`App/ControlsProbe.cs`, #29 to #31). `XSG_PRINT=1` shows a page that prints and takes a picture of a visual (`App/PrintProbe.cs`, #32). iPad
   scenes (2026-12-07): a window marked `PlatformWindows.OpensNewScene` opens in a scene of its own when `Info.plist` allows
   multiple scenes (`UIApplicationSupportsMultipleScenes`); `XSG_SCENES=1` (`App/ScenesProbe.cs`) opens one three seconds in, and answers `PlatformWindows.NewWindowRequested` (the app icon's "New Window") with another. `XSG_SEAMS=1` (`App/SeamsProbe.cs`) shows translucent, partially rounded borders on black for finding uncovered or doubly covered pixels in ProGPU's triangulated fills. `XSG_DEFERRAL=<seconds>` (`App/DeferralProbe.cs`) saves asynchronously under an `EnteredBackground` deferral and logs when it finishes or expires (also to `Documents/xsg-events.log`, for a device run without a console). `XSG_UNIVERSALLINK=1` (iOS, `App/UniversalLinkProbe.cs`) hands the scene delegate a universal-link activity, which should arrive as `UriActivated` (LibreWPF `2dd0f0ecd`); it checks LibreWPF's delivery, not iOS's domain verification.
   After changing `Info.plist`, delete `App/obj/Debug/net10.0-ios/<rid>/AppManifest.plist`: the incremental build keeps the
   old manifest. Android (2026-12-07): where Android shows several windows (split screen, freeform windows, a screen 600 dp
   and wider) the window opens in an activity of its own (`LibreWpfWindowActivity`, a task of its own next to the app's); on
   a phone in full screen it is shown over the main window as before. To try it on a phone emulator, put XSG in split screen
   from Recents and tap the probe window's "Open another window". A second instance of the app's activity in a task of its
   own (`adb shell am start -f 0x18080000 -n com.lextudio.xsg/.LibreWpfActivity` from the home screen) raises
   `NewWindowRequested` the same way (`LibreWpfAndroidMultiInstance=true` in `App/Xsg.csproj`, LibreWPF `e168c5214`,
   declares the activity multi-instance for launchers that offer "New window"). From a freeform window the new window opens as another freeform window (LibreWPF
   `730fd1c04`): enable freeform
   windows in developer options and start XSG with `adb shell am start --windowingMode 5 -n com.lextudio.xsg/.LibreWpfActivity`.
2. **TFM.** Done: the LibreWPF packages carry `lib/net10.0`, and `Ui/` is a plain `net10.0` library, so
   every head takes `Ui` through a `ProjectReference`. LibreWPF.Sdk filters what a phone must not pack: the macOS Win32
   shims below, and on Android the packages' `runtimes/linux-*/native` libraries, which the RID graph (`android-arm64`
   falls back to `linux-arm64`) would otherwise pack over the Android `libprogpu_native_dawn.so`.
3. **Win32 shims.** The desktop lane ships macOS Mach-O `kernel32.dll`, `user32.dll`, `gdi32.dll`, `uxtheme.dll`, ... next to
   the managed closure. They cannot load on iOS; every P/Invoke into them that a mobile path reaches must be guarded or get an
   iOS build.
4. **Popups.** Done: the mobile host registers LibreWPF's popup service, so a `Popup`, a `ComboBox` drop-down and a
   `ContextMenu` draw on their owner's surface above the window, inside the single surface (`docs/mobile-gaps.md` row 18,
   `XSG_POPUP=1`).
5. **Text input, IME, safe areas, lifecycle.** Done, as tracked row by row in `docs/mobile-gaps.md`: lifecycle (rows 1-5),
   safe area and soft keyboard (rows 7-8), text input bridge (LibreWPF `c92f61416`), input method composition
   (`1bdc79c78`), touch selection and clipboard (`8615faafe`); `XSG_TEXT=1` types into WPF text boxes.
   **AOT works on the iOS simulator and on an iPad** (row 22): `-c Release` is ahead-of-time compiled with the system libraries trimmed. `-p:MtouchLink=Full` also trims WPF and
   the app. A phone app ships Fluent as its only theme; `LibreWpfMobileFluentOnly=false` keeps all seven. After moving from
   packages older than 69.130.1, delete `App/bin` and `App/obj`: an incremental build keeps the other themes in the app.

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
   `DawnGpuContext.SelectAlphaMode` requires `Opaque` on Vulkan. ProGPU now accepts a lone `Inherit`
   (`DawnNativePresentation.cs`), and the published 70.121.1 packages have it (checked on the emulator, 2026-12-09).
8. **Packaging.** Debug builds need `EmbedAssembliesIntoApk` when installed with `adb` instead of `dotnet run`.

## WebAssembly

The browser target runs on .NET 11 in Mono's interpreter or, published, with Mono AOT, with the keyboard, an input
method (through TextCore), the clipboard, the mouse and its cursor, and touch (tried with scripted touch events only).
How to build, publish and serve it, and what was tried in which browser, is in [WASM.md](WASM.md).
