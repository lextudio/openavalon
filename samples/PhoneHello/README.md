# PhoneHello: one OpenAvalon project for the desktop, iOS, Android and the browser

`PhoneHello.csproj` lists `net10.0-desktop;net10.0-ios;net10.0-android`. OpenAvalon.Sdk gives each target framework the
SDK its platform needs. On iOS and Android it generates the entry point (a UIKit scene with a Metal layer, or an Activity
with a surface, both on Dawn) and runs `App`, the same `System.Windows.Application` the desktop runs from
`Platforms/Desktop/Program.cs`. `Platforms/<name>/` is compiled only for its platform.

The heads restore `OpenAvalon.Wpf` (the same net10.0 assemblies as the desktop) and `OpenAvalon.iOS` or
`OpenAvalon.Android` (ProGPU's native engine and Dawn). Settings: `OpenAvalonApplication` (default
`$(RootNamespace).App`), `OpenAvalonAppIcon` and `OpenAvalonFont` items, `OpenAvalonAndroidTheme`,
`OpenAvalonAndroidMultiInstance`, `OpenAvalonGenerateEntryPoint=false` for an entry point of your own, and
`OpenAvalonMobileNativeRoot` to link a local ProGPU build instead of the packaged engine.

A Release build for Android is trimmed (the .NET framework only) and compiled ahead of time. `AndroidLinkMode=None` turns off
both, because the Android SDK's ahead-of-time code does not fit an app that is not trimmed.
With OpenAvalon.Sdk up to 12.0.0-preview.223, set both `AndroidLinkMode=None` and `RunAOTCompilation=false`.

Build one head at a time:

```bash
dotnet build -f net10.0-desktop
dotnet build -f net10.0-ios        # simulator (iossimulator-arm64); -p:RuntimeIdentifier=ios-arm64 for a device
dotnet build -f net10.0-android    # android-arm64
```

The browser head is opt-in (it needs `dotnet workload install wasm-tools`, and linking ProGPU's engine into
`dotnet.native.wasm` takes a minute): `dotnet build -f net11.0-browser -p:PhoneHelloBrowser=true`. The page is
`bin/Debug/net11.0-browser/wwwroot`; `dotnet run -f net11.0-browser -p:PhoneHelloBrowser=true --no-build` serves it (see
`samples/XsgApp/WASM.md` for serving a Debug build). It needs a browser with WebGPU.

A browser has no system fonts and OpenAvalon brings none, so the browser head adds Inter. Your own application references a
font package, such as `LeXtudio.Fonts.Inter`, or adds `OpenAvalonFont` items; the SDK serves both with the page.

## Units of windows on phones and in the browser

After version 12.0.0-preview.210, windows on iOS, Android and in a browser use device-independent units, as on Windows. Up to
that version they were in pixels there. Desktop applications are not affected. What an application may have to change:

- `Left` and `Top` of a window that says where it goes, and `ActualWidth` and `ActualHeight` of a window, are in units. Remove a
  division by the device scale.
- `PointToScreen` still returns pixels. Convert its result before you assign it to `Left` or `Top`, for example with
  `PresentationSource.FromVisual(window).CompositionTarget.TransformFromDevice.Transform(point)`.
- `CompositionTarget.TransformToDevice` and `VisualTreeHelper.GetDpi` return the real device scale (they returned 1), and
  `TransformToAncestor` of the window no longer holds it.

`PHONEHELLO_EXIT_AFTER_MS=<ms>` closes the desktop window after it rendered; every head prints `PHONEHELLO rendered`
and `PHONEHELLO clicks=<n>` to its console (the simulator's or `adb logcat`).

The iOS workload may need a newer Xcode than the one installed (`requires Xcode 27.3`, `MT0180` from the trimmer).
Building with an older workload pack works then, for example `net10.0-ios26.0` in `TargetFrameworks`.

Checked on 2026-12-20 on macOS arm64: the desktop window, the iOS simulator (iPhone 17, iOS 26.5, `net10.0-ios26.0`
pack with Xcode 27.2), the Android emulator (arm64, API 35) and Chromium (the browser head) each render the window and count a tap.
