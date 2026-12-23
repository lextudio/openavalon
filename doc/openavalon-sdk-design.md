> Historical design record: OpenAvalon 12.0.0-preview.188 is now also available on [nuget.org](https://www.nuget.org/packages/OpenAvalon.Sdk/12.0.0-preview.188). Feed and implementation notes below describe the decisions and state at the time they were written.

# OpenAvalon.Sdk: one SDK in place of the LibreXXX packages

Status: agreed design, 2026-12-20. Every decision below comes from the user.

## Goal

OpenAvalon becomes the published product. It stands in for the original LibreWPF project, which is no longer
updated, and continues that line of work. Applications and libraries consume one MSBuild SDK, `OpenAvalon.Sdk`, and
no package whose name starts with `LibreWPF` or `LibreWinForms`. The source repositories (`lextudio/LibreWPF`,
`lextudio/librewinforms`, `lextudio/ProGPU`) stay where they are and keep their own projects. OpenAvalon assembles
the product from them with projects of its own.

## Decisions

1. **(decided)** One SDK package, `OpenAvalon.Sdk`. There is no second SDK for Windows Forms.
2. **(decided)** The project chooses the frameworks with SDK flags: `UseWPF` and `UseWindowsForms`. `UseWinForms`
   is accepted as an alias of `UseWindowsForms`. Either, or both (WindowsFormsIntegration), may be set. `UseWPF`
   defaults to `true` (2026-12-21, as LibreWPF.Sdk did): a Windows Forms-only project sets `<UseWPF>false</UseWPF>`,
   and a project with both flags off gets the shared runtime only (ProGPU, interop).
3. **(decided)** The existing projects in LibreWPF and LibreWinForms are not edited. OpenAvalon adds new projects
   (in this repository, under `src/`) that compile or repackage their outputs. A fix to framework code still goes
   into LibreWPF or LibreWinForms; only packaging and identity live here.
4. **(decided)** WebView2 belongs in the product: the WebView2 Core API and its WPF and Windows Forms
   controls ship from OpenAvalon, not from the separate `WebView2Core` repository.
5. **(decided)** The assembly structure and package map below.
6. **(decided)** Version line: `12.0.0-preview.<run>`, one version for every OpenAvalon package of a publish run.
   The major version follows .NET: OpenAvalon 12 is planned to release together with .NET 12, and each later major
   version with its .NET. OpenAvalon's own assemblies carry the same major (`AssemblyVersion` 12.0.0.0).
7. **(decided)** Feed: lextudio GitHub Packages first; nuget.org once the structure has settled.
8. **(decided)** WebView2 ships as `OpenAvalon.Web.WebView2.Core`, `.Wpf` and `.WinForms` assemblies. The
   `Microsoft.Web.WebView2.*` namespaces stay, so WebView2 code compiles unchanged (source compatible, not binary
   compatible with Microsoft's assemblies).

## Assembly structure

**(decided)** OpenAvalon plans its own assemblies instead of repeating the experimental split of ProGPU and the
LibreXXX bridges. In today's closure a WPF app carries 15 `ProGPU.*` assemblies, `ProGPU.Wpf` and
`ProGPU.Wpf.Interop`, and nine copies of one 59 KB native shim named `user32.dll`, `gdi32.dll`, `kernel32.dll`,
.... A Windows Forms app carries a second, separate host (`LibreWinForms.Platform`, `LibreWinForms.ProGPU`).

Two kinds of assembly, with different rules:

**Compatibility assemblies: names fixed by .NET.** Existing libraries bind to these names, so they keep them:
`WindowsBase`, `PresentationCore`, `PresentationFramework` and its theme assemblies, `System.Xaml`,
`UIAutomationTypes`, `UIAutomationProvider`, `UIAutomationClient`, `UIAutomationClientSideProviders`,
`System.Windows.Primitives`, `System.Windows.Presentation`, the `PresentationFramework-System*` extension assemblies,
`ReachFramework`, `System.Printing`, `PresentationUI`,
`System.Windows.Controls.Ribbon`, `System.Windows.Input.Manipulations`, `Accessibility`, `WindowsFormsIntegration`,
`System.Windows.Forms`, `System.Windows.Forms.Primitives`, `System.Windows.Forms.Design`, `Microsoft.VisualBasic.Forms`,
`System.Drawing.Common` and `SkiaSharp` (ProGPU's implementation of the SkiaSharp API, which `System.Drawing.Common`
builds on), `System.Private.Windows.Core` (shared by WPF and Windows Forms) and `System.Private.Windows.GdiPlus`.
New OpenAvalon projects compile them from the LibreWPF and LibreWinForms sources, so
their references point at the OpenAvalon assemblies below.

**OpenAvalon assemblies: our own design.**

| Assembly | Role | Built from today's |
|---|---|---|
| `OpenAvalon.Abstractions` | The contracts between the compatibility assemblies and the host: windows, input, native views, clipboard, dialogs, accessibility, web views, printing. Framework-neutral; no renderer dependency. | `ProGPU.Wpf.Interop`, the contract half of `LibreWinForms.Platform` |
| `OpenAvalon.Graphics` | The GPU device layer: the WebGPU backend, vector geometry, the shader transpiler, WinRT-style primitives. Its native runtime includes the Windows-only D3D12 WebGPU and DXC payload for the Windows RIDs. | `ProGPU.Backend`, `.Vector`, `.Transpiler`, `.WinRT`, the native payload of `ProGPU.Backend.Dx12` |
| `OpenAvalon.Graphics.Native` | The bindings to the native renderer (`progpu_native`). A separate assembly because it disables runtime marshalling assembly-wide, which `ProGPU.Backend`'s classic `DllImport`s (strings, `bool`, `ref`, `SetLastError`) cannot take. | `ProGPU.Backend.Native` |
| `OpenAvalon.Graphics.Dawn` | The Dawn WebGPU provider. Separate from `.Graphics.Native` because on iOS and Android each sets its own assembly's DllImport resolver, which .NET allows once per assembly; it also disables runtime marshalling. | `ProGPU.Backend.Dawn` |
| `OpenAvalon.Text` | Fonts, shaping, glyph rasterization, rich text; built on `OpenAvalon.Graphics`. | `ProGPU.Text`, `.Text.Shaping`, `.RichText`, `.RichText.Native` |
| `OpenAvalon.Rendering` | The scene, compute and the Direct3D-style API surface (cross-platform, on WebGPU); built on `.Graphics` and `.Text`. | `ProGPU.Scene`, `.Scene.Native`, `.Compute`, `.DirectX` |
| `OpenAvalon.Desktop` | **One host for both frameworks**: native windows, the run loop, input and IME, popups, native child views, file dialogs, the system web view, per-OS code for macOS, Windows, Linux (Wayland first, X11). | the `Platform` folder of `ProGPU.Wpf`, the host half of `LibreWinForms.ProGPU`/`.Platform` |
| `OpenAvalon.Wpf` | WPF on that host: composition of the visual tree into the renderer, presentation sources, the WPF side of popups and accessibility. | the rest of `ProGPU.Wpf` |
| `OpenAvalon.WinForms` | Windows Forms on that host: the typed backend, drawing on `OpenAvalon.Rendering`, and the Forms contracts whose signatures use `System.Drawing` types (`Font`, `Graphics`, as in `NativeDrawingInterop`), which cannot live in `OpenAvalon.Abstractions`. | the bridge half of `LibreWinForms.ProGPU`/`.Platform` |
| `OpenAvalon.Media` | Audio and video playback, media scenes and editing. Multi-targeted: the `net10.0` asset serves the desktop with providers chosen at run time (Media Foundation on Windows, the Linux provider, and on macOS an AVFoundation provider reached through the Objective-C runtime, as the WebView2 backend does, because today's `ProGPU.Apple.Media` needs a `net10.0-macos` app that WPF desktop apps are not); the `net10.0-ios` and `net10.0-android` assets carry the Apple and Android providers. This is the one exception to the single AnyCPU payload. | `ProGPU.Media`, `.Media.Scene`, `.Media.Editing`, `.Windows.Media`, `.Linux.Media`, `.Apple.Media`, `.Android.Media` |
| `OpenAvalon.Printing` | Print queues, dialogs and spooling for `System.Printing`: the CUPS provider and the Windows provider, chosen at run time. | `PrintingTools.Core`, `.Windows`, `.Cups` |
| `OpenAvalon.Fonts` | The bundled fallback fonts (resources only). | `ProGPU.Fonts.Inter`, `ProGPU.Fonts.Noto` |
| `OpenAvalon.Browser` | The WebAssembly host for the `net11.0-browser` head of a single project. It leans on `ProGPU.WinUI` today, as the phone hosts do, and gets the same treatment. | `ProGPU.Browser` |
| `OpenAvalon.Android`, `OpenAvalon.iOS` | The phone hosts (their own target frameworks), with the Dawn provider for Android. Today they lean on `ProGPU.WinUI` for their shell; the phone stage either compiles the parts they use into them or replaces them with `OpenAvalon.Desktop` code. | `ProGPU.Android`, `ProGPU.iOS`, `ProGPU.Backend.Dawn.Android`, the entry files the SDK generates today |
| `OpenAvalon.Web.WebView2.Core`, `.Wpf`, `.WinForms` | The WebView2 API in Microsoft's namespaces. WKWebView is reached through the Objective-C runtime from the Core assembly itself, which needs no other OpenAvalon assembly; the Android backend is source in the phone head. | `WebView2Core` |
| native `libopenavalon` | One native library per RID: renderer and text (today `libprogpu_native`, `libprogpu_native_dawn`). | `libprogpu_native`, `libprogpu_native_dawn` |
| native Win32 compatibility shim | Stays a separate library under the Windows names (`user32.dll`, `gdi32.dll`, `kernel32.dll`, `shell32.dll`, `comdlg32.dll`, `dwmapi.dll`, `uxtheme.dll`, `gdiplus.dll`, `PresentationNative_cor3.dll`; `lib*.dll.so` variants on Linux), not on Windows RIDs. The WPF and Forms sources, and also third-party libraries and application code, P/Invoke these names, and only a file under the exact name reaches every caller without a resolver: a per-assembly `SetDllImportResolver` cannot cover code we do not build (and several merged sources already install their own resolver, which may be set only once per assembly), and NativeAOT binds by file name. What changes is the delivery: the shim is built once per RID in our build and shipped in `OpenAvalon.Runtime`, instead of being compiled with `cc` on every developer's machine at application build time as today. Collapsing the copies into one file through a process-wide `AssemblyLoadContext.ResolvingUnmanagedDll` fallback is possible later, after it is proven under NativeAOT and before any caller runs. | `ProGPU.Wpf.Sdk.Win32Compat.c` |
| WPF's Windows native libraries | `PresentationNative_cor3.dll`, `wpfgfx_cor3.dll` (MIL, the default renderer on Windows), `PenImc_cor3.dll`, `vcruntime140_cor3.dll` and, on x64, `D3DCompiler_47_cor3.dll`: Microsoft's unmodified files from `Microsoft.WindowsDesktop.App.Runtime.win-*`, shipped in `OpenAvalon.Wpf`, because the SDK removes the Windows Desktop framework that would bring them. | the same files in `LibreWPF.Transport` |
| `wgpu_native` | One library per RID in `OpenAvalon.Runtime`. Windows and Linux: ProGPU's own builds of the pinned wgpu-native (FXC initialization fix on Windows; the Xlib entry point on Linux, without which no window opens on X11). macOS: the library of `Silk.NET.WebGPU.Native.WGPU`. That package is not a dependency, because its files have the same names. | `ProGPU.Backend`, `Silk.NET.WebGPU.Native.WGPU` |

Not part of the product: `ProGPU.Layout`, `ProGPU.Virtualization`, `ProGPU.Avalonia`, `ProGPU.WinUI` and
`ProGPU.WinUI.Themes.Fluent` are ProGPU's own UI frameworks, and `ProGPU.Direct2D`, `.Win2D`, `.Dxf`, `.Uno`,
`.WinUI.Charts` and `.BinaryCompatibility` are its other API surfaces; no WPF or Windows Forms application needs them;
OpenAvalon stops publishing them (ProGPU can publish them from its own repository). The phone and browser hosts
still use parts of `ProGPU.WinUI`; see their rows. `LibreWPF/src/ProGPU.Compatibility` (a `PresentationCore` and
`WindowsBase` that reference `ProGPU.Layout`) is not the shipped `PresentationCore` and stays out of the product. Today
`ProGPU.Wpf` compiles against it (`ProGPU.Wpf.csproj`, private, not shipped), as do `ProGPU.Wpf.Tests` and the
multi-window smoke harness; see the stage-2 risks. The `LibreWPF.WinFormsCompat.*`
lane (the SDK's fallback when `ProGpuWpfUseLibreWinForms` is not true) is dropped: OpenAvalon always uses the real
Windows Forms build.

Rules: dependencies point one way: `.Graphics` ← `.Graphics.Dawn` ← `.Graphics.Native` ← `.Text` ← `.Rendering` ← the hosts, and compatibility assemblies →
OpenAvalon assemblies, never back. The compatibility
assemblies may reference `OpenAvalon.Abstractions`, `OpenAvalon.Graphics`, `OpenAvalon.Text`, `OpenAvalon.Rendering` and
(`System.Printing` only) `OpenAvalon.Printing`,
and never a host
(`.Desktop`, `.Wpf`, `.WinForms`, the phone and browser hosts). Today's sources need that much: `PresentationCore`
references `ProGPU.WinRT` and `ProGPU.Text.Shaping` and compiles `ProGPU.Text` and `ProGPU.Vector` files;
`System.Windows.Forms`, `.Primitives`, `.Design`, `System.Drawing.Common`, `SkiaSharp` and `WindowsFormsIntegration`
reference `ProGPU.Backend`, `.Scene`, `.Text` and `.Vector`. Moving those calls behind `OpenAvalon.Abstractions` would
mean editing LibreWPF and LibreWinForms and is left to a later stage; every OpenAvalon assembly is AnyCPU, trimmable and NativeAOT-safe; per-OS code is chosen at
run time with `OperatingSystem` checks, so one payload serves every desktop RID. Third-party libraries (Silk.NET,
SkiaSharp, NWayland, ...) stay package dependencies.

How the new projects reach the sources without editing the LibreXXX projects: each OpenAvalon project compiles the
source folders of the projects it replaces (`<Compile Include="$(LibreWpfRoot)src/ProGPU.Wpf/Platform/**/*.cs" />`
and so on), adds `InternalsVisibleTo` for the new assembly names, and sets its own defines. Where a source file names
an old assembly at run time (resource paths, `Type.GetType` strings, `InternalsVisibleTo` in source), the project
supplies the new name, or the file gets a one-line change in its own repository first, reviewed there.

## Package map

Packages follow the assemblies above, not today's ids. The project names only the SDK; the SDK adds the packages
its flags need.

| Package | Contents | Added when |
|---|---|---|
| `OpenAvalon.Sdk` | The MSBuild SDK: `Sdk/Sdk.props` and `Sdk/Sdk.targets` dispatch on the flags; the build logic of today's `LibreWPF.Sdk` and `LibreWinForms.Sdk`, the XSG and F# tooling, single-project phone targets. | always (it is the SDK) |
| `OpenAvalon.Runtime` | `OpenAvalon.Abstractions`, `.Graphics`, `.Graphics.Dawn`, `.Graphics.Native`, `.Text`, `.Rendering`, `.Desktop`, `.Fonts`, `OpenAvalon.Web.WebView2.Core`, `System.Private.Windows.Core`; native `libopenavalon` and the Win32 compatibility shim under `runtimes/<rid>/native`. | always |
| `OpenAvalon.Media` | `OpenAvalon.Media` in its own package, because it is the one multi-targeted assembly (`lib/net10.0`, `lib/net10.0-ios`, `lib/net10.0-android`) while every other runtime assembly ships once in `lib/net10.0`. | always |
| `OpenAvalon.Wpf` | The WPF compatibility assemblies and themes, `OpenAvalon.Wpf`, `OpenAvalon.Printing`, `OpenAvalon.Web.WebView2.Wpf`; reference assemblies under `ref/`. | `UseWPF` |
| `OpenAvalon.WinForms` | The Windows Forms compatibility assemblies, `System.Drawing.Common`, `System.Private.Windows.GdiPlus`, `SkiaSharp`, `OpenAvalon.WinForms`, `OpenAvalon.Web.WebView2.WinForms`. | `UseWindowsForms` / `UseWinForms` |
| `OpenAvalon.WindowsFormsIntegration` | `WindowsFormsIntegration`, qualified against the same Forms build. | both flags |
| `OpenAvalon.Xaml.SourceGenerator` | XSG analyzer. | `UseWPF` with XSG on |
| `OpenAvalon.Android`, `OpenAvalon.iOS`, `OpenAvalon.Browser` | The phone and WebAssembly hosts. | a phone or browser target framework |

What the old ids become: `LibreWPF.Sdk` and `LibreWinForms.Sdk` → `OpenAvalon.Sdk`; `LibreWPF.Transport`,
`LibreWPF.ProGPU` → `OpenAvalon.Wpf`; `LibreWPF.Interop` and the 15+ `ProGPU.*` runtime packages →
`OpenAvalon.Runtime` and `OpenAvalon.Media`; `LibreWinForms.System.Windows.Forms`, `LibreWinForms.ProGPU`,
`ProGPU.System.Drawing.Common`, `ProGPU.SkiaSharp`,
`LibreWinForms.ApplicationIsolation` → `OpenAvalon.WinForms`; `LibreWinForms.WindowsFormsIntegration` →
`OpenAvalon.WindowsFormsIntegration`; `LibreWPF.Xaml.SourceGenerator` → `OpenAvalon.Xaml.SourceGenerator`;
`ProGPU.Android`, `ProGPU.iOS`, `ProGPU.Backend.Dawn.Android` → `OpenAvalon.Android`, `OpenAvalon.iOS`;
`ProGPU.Browser` → `OpenAvalon.Browser`; `ProGPU.Backend.Dx12` → the Windows native payload of `OpenAvalon.Runtime`;
`ProGPU.Native.Sdk` (the native build kit `ProGPU.Backend.Native` restores) becomes internal to the build and is no
longer published;
`LeXtudio.Web.WebView2.*` → inside `OpenAvalon.Runtime`, `.Wpf`, `.WinForms`. ProGPU keeps publishing its own
`ProGPU.*` packages from its own repository for its own users; OpenAvalon does not depend on them.

The SDK pins every runtime package to its own version, so a project names only the SDK:

```xml
<Project Sdk="OpenAvalon.Sdk/12.0.0-preview.N">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <UseWPF>true</UseWPF>
    <!-- <UseWindowsForms>true</UseWindowsForms> -->
  </PropertyGroup>
</Project>
```

## What stays inside (first stage)

Assembly names, namespaces and public types that carry the old names (`LibreWinForms.Platform`,
`LibreWinForms.Platform.LibreNativeViews`, MSBuild properties such as `UseLibreWpfXamlSourceGenerator`, AppContext
switches `LibreWPF.*`) stay in the first stage, because changing them means editing the LibreXXX projects and their
callers. The SDK accepts new `OpenAvalon*` spellings of the user-facing MSBuild properties and maps them onto the old
ones (for example `UseOpenAvalonXamlSourceGenerator` sets `UseLibreWpfXamlSourceGenerator`). A later stage can rename
what users see in code once the packaging has settled.

## Build and publish

- New projects under `openavalon/src/` build the assemblies above from the pinned sources (`LibreWPF`, its
  `external/LibreWinForms` and `external/ProGPU`) and from the WebView2 sources, which move into this repository
  (`openavalon/src/OpenAvalon.Web.WebView2.*`, copied from `lextudio/WebView2Core` at a recorded commit; that
  repository is then archived) and pack the packages above. They never
  import the LibreXXX or ProGPU `Directory.Build.*` files; `openavalon/src/Directory.Build.props` sets their common
  properties. ProGPU's native build (`eng/build-progpu-native.sh`) still produces the native objects; OpenAvalon links
  them into `libopenavalon`.
- `dist.local.sh` and `publish-librewpf-github-packages.yml` pack the OpenAvalon packages and stop publishing the
  LibreXXX ids. The workflow keeps its preflight, its one-run-at-a-time rule and its stages; the publish job uploads
  only `OpenAvalon.*`.
- The package audits (AnyCPU payloads, `ref/` vs `lib/`, no stray per-RID managed assets) apply to the new packages
  unchanged: they inspect contents, not ids.
- Already published `LibreWPF.*` / `LibreWinForms.*` versions stay in the feed so old pins keep restoring. They get
  no new versions.

## Risks to settle in stage 2

- **Compiling the compatibility assemblies outside Arcade.** `PresentationCore`, `PresentationFramework`,
  `WindowsBase` and `System.Xaml` are built today by Arcade projects that generate sources (string tables, resource
  wrappers, `MS.Internal` code), compile BAML themes and stamp versions. A new OpenAvalon project has to reproduce
  that, or drive the existing projects from outside with properties and an imported targets file (no edit to the
  projects themselves) so that their references point at `OpenAvalon.Abstractions`. Stage 2 tries the second way
  first on `WindowsBase` and `PresentationCore`, and records which one holds.
- **`ProGPU.Wpf` compiles against a stand-in.** Its sources build today against `LibreWPF/src/ProGPU.Compatibility`
  (a `WindowsBase` and `PresentationCore` that are not shipped). `OpenAvalon.Desktop` and `.Wpf` compile them against
  the real compatibility assemblies; stage 2 records every symbol that exists only in the stand-in and where it goes.
- **Splitting `LibreWinForms.Platform`.** Its contracts that use `System.Drawing` types go to `OpenAvalon.WinForms`,
  the rest to `OpenAvalon.Abstractions`; stage 3 checks that no source in the Forms compatibility assemblies needs a
  contract from the first group before `System.Drawing.Common` exists (that would be a cycle).
- **Merging ProGPU's assemblies.** Sources written as separate assemblies may clash when compiled together
  (duplicate type names in one namespace, global usings, `InternalsVisibleTo`-only access, assembly-name strings).
  Each merge is checked by building it and running ProGPU's own tests against the merged assembly.
- **Compatibility sources call the renderer directly.** `PresentationCore` and the Forms, Drawing and WFI
  compatibility assemblies keep references to `OpenAvalon.Graphics`, `.Text` and `.Rendering` (see the rules above). Stages 2 and 3
  check that their sources compile
  against the merged assemblies without edits; a type that moved namespace in the merge would need an edit in
  LibreWinForms.
- **One native library.** Linking `libprogpu_native` and Dawn into `libopenavalon` per RID touches
  the native build of every lane (macOS, Windows x64/arm64, Linux x64/arm64, Android, iOS). Until it is done the
  runtime package may carry the existing native files under their current names.

## Stage 2 progress (2026-12-20)

A WPF application builds and runs on macOS (arm64) from a local feed that holds only `OpenAvalon.*` packages; all
other packages come from nuget.org. Built from the pinned sources:

- `src/OpenAvalon.Graphics`, `.Graphics.Dawn`, `.Graphics.Native`, `.Text`, `.Rendering`, `.Abstractions`,
  `.Desktop`, `.Wpf`: each compiles the source folders of the projects it replaces. What the merges needed:
  Backend.Native and Backend.Dawn disable runtime marshalling for their assembly and ProGPU.Backend must not (its
  classic `DllImport`s marshal strings, `bool`, `ref` and `SetLastError`, which would fail or change at run time without
  a build error); and on iOS and Android each of the two sets its own assembly's DllImport resolver, which .NET allows
  once per assembly. So each stays an assembly of its own; merging is only safe where no such per-assembly state
  collides (the merged sources set no other resolver, apart from ProGPU.DirectX's for the assembly of its caller); ProGPU.Text's type forwarders to
  ProGPU.Text.Shaping are dropped (one assembly now); each project's `Shaders` folder (embedded by ProGPU's
  `Directory.Build.props`, which these projects do not import) is embedded into the assembly that holds the project,
  named after that assembly, as `ShaderResource` looks shaders up by the anchor type's assembly name; friend grants mirror the old ones exactly (Graphics and Text grant Rendering, Desktop
  grants Wpf) - granting more made an internal overload visible and a call ambiguous.
- The WPF compatibility assemblies and themes: `src/OpenAvalon.Wpf.Compatibility/OpenAvalon.Wpf.Compatibility.proj`
  drives LibreWPF's own projects with two global properties, `ArtifactsDir` (outputs under `artifacts/wpf`) and
  `CustomAfterMicrosoftCommonTargets` (`src/build/OpenAvalon.CompatibilityRedirect.targets`, which turns every
  reference to a ProGPU or ProGPU.Wpf.Interop project into one to the OpenAvalon assembly holding it, at evaluation
  time so restore sees it). All 14 assemblies and 8 theme projects build unchanged; PresentationCore references
  `OpenAvalon.Abstractions` and `OpenAvalon.Text` and no ProGPU assembly. The targets file also compiles one source
  into PresentationCore that grants its internals to `OpenAvalon.Wpf` (LibreWPF grants them to `ProGPU.Wpf`).
- `OpenAvalon.Desktop` needed two source moves in LibreWPF (commit `1a11cfdca`, not yet pushed or pinned here): the
  window enums in their own file, and the message box owner lookup registered by the host.
- `OpenAvalon.Wpf` compiles, as ProGPU.Wpf does, against the ProGPU.Compatibility WindowsBase and PresentationCore
  (reference only, built into `artifacts/wpf-standin`). Against the real ones about 120 call sites in 7 files fail
  (`GlyphRun.Position`, `FormattedText.Font`, `new DrawingContext`, ...): a second rendering lane for the stand-in
  object model lives inside the host. Removing that lane, and with it the stand-in, is later work.
- `OpenAvalon.Printing` merges PrintingTools.Core, .Windows and .Cups; System.Printing (LibreWPF's managed one, added to
  the compatibility build) references it and no PrintingTools assembly. `OpenAvalon.Fonts` merges ProGPU.Fonts.Inter and
  .Noto; nothing in the WPF path uses it, and no package ships it yet.
- Packages (`src/OpenAvalon.Packages/OpenAvalon.Packages.proj` packs all three into `artifacts/openavalon-feed`; each
  pack project builds the assemblies it ships first, and restores the packages it takes files from with
  `PackageDownload`, so restore must reach the lextudio GitHub Packages feed for `ProGPU.Backend.Native`):
  - `OpenAvalon.Runtime`: the seven runtime assemblies, the native renderer for every RID, and the Win32 shim for the
    build machine's RID (macOS arm64 here) under its nine names. LibreWPF.Sdk's
    `ProGPU.Wpf.Sdk.Win32Compat.c` is the source, compiled with `cc` once when packing instead of in every app build.
  - `OpenAvalon.Wpf`: the WPF assemblies, themes and satellites, System.Printing, `OpenAvalon.Wpf`,
    `OpenAvalon.Printing`; `ref/` holds the WPF reference assemblies (the old transport's set) plus `OpenAvalon.Wpf`, so
    Accessibility, PresentationFramework-SystemCore and the rest stay runtime-only; the symbol font as a content file at
    `LibreWPF/Fonts`, where PresentationCore looks for it.
  - `OpenAvalon.Sdk`: `Sdk/Sdk.props` and `Sdk.targets` over `Microsoft.NET.Sdk`. With `UseWPF` it skips the Windows
    Desktop targets and their Windows-only target-platform check, imports `Microsoft.WinFX.targets` with the
    PresentationBuildTasks it ships, adds the `OpenAvalon.Wpf` package at its own version, the default XAML and
    resource items, and links a startup file into executables that registers the portable window host (the old SDK's
    bootstrap, C# only for now).
- Taken from elsewhere for now, to be replaced: the native renderer comes from the published `ProGPU.Backend.Native`
  until OpenAvalon builds `libopenavalon` itself (since stage 3 0.1.0-preview.70.180.1, which openavalon's publish run
  180 built from the pinned ProGPU `81b649432`). Accessibility.dll and System.Private.Windows.Core.dll came from
  Microsoft's packages in stage 2; stage 3 builds them from LibreWinForms.
- The sample: `samples/WpfHello` (`<Project Sdk="OpenAvalon.Sdk/12.0.0-preview.0">`, `UseWPF`, `net10.0`) restores
  with a package folder of its own, builds, opens its window, renders it at 480x320 and closes cleanly. The process
  loads the OpenAvalon assemblies, the real WPF assemblies and `libprogpu_native.dylib`, and no ProGPU or LibreWPF
  package is in its package folder.
- Not done in stage 2: Visual Basic and F# startup code, XSG and NativeAOT, Linux and Windows runs, a publish workflow
  for the new packages, and .NET Framework MSBuild (Visual Studio): the SDK ships PresentationBuildTasks for net10.0 only
  and fails with that message under the other MSBuild.

## Stage 3 progress (2026-12-20)

Windows Forms builds and runs on macOS (arm64) from the same kind of local feed, `net10.0` only.

- `src/OpenAvalon.WinForms.Compatibility/OpenAvalon.WinForms.Compatibility.proj` drives LibreWinForms' own projects, as
  the WPF one does: System.Windows.Forms.Design (which pulls in the whole Forms graph: System.Windows.Forms,
  .Primitives, System.Private.Windows.Core, .GdiPlus, Accessibility, LibreWinForms.Platform, and ProGPU's
  System.Drawing.Common and SkiaSharp), Microsoft.VisualBasic.Forms and the Microsoft.VisualBasic facade, with the
  global properties LibreWinForms' own package build uses (`NetCurrent=net10.0`, `LibreWinFormsReferenceMode=Project`,
  `LibreWinFormsUseProGpuSystemDrawing=true`) plus `ArtifactsDir` (outputs under `artifacts/winforms`) and the same
  redirect targets. They build unchanged and reference `OpenAvalon.Graphics`, `.Text` and `.Rendering`, no ProGPU
  assembly. Two things were needed: the support packages pinned to the 10.0 line
  (`LibreWinFormsPortableSupportPackageVersion` and `SystemCodeDomPackageVersion` 10.0.11; LibreWinForms' own default
  compiled System.Windows.Forms.Design against System.CodeDom 11.0.0.0, which a net10.0 app must not need), and the
  OpenAvalon assemblies built once before the Forms graph, with every drive property removed from their references
  (`_OpenAvalonDriveProperties` in the redirect targets): building them from inside the graph raced two builds of one
  project.
- `src/OpenAvalon.WinForms` compiles the sources of LibreWinForms.ProGPU (the Forms backend: windows, input and IME,
  drawing, dialogs, the Linux file chooser portal) under its new name. Applications reach it only through the startup
  code the SDK links in, which calls `LibreWinForms.ProGPU.ProGpuPlatform.Register()`, so its namespaces stay; no
  assembly grants internals to it by its old name. Splitting it between `OpenAvalon.Desktop` and `.WinForms`, as
  planned above, has begun: since 2026-12-21 the input method, the macOS file panels, the Linux file chooser portal
  and the Windows file dialogs are one copy of code in `OpenAvalon.Desktop` for both frameworks (the sources are in
  LibreWinForms' `src/Common/src/Desktop`). Windows and popups, monitors, the clipboard, drag and drop, and the
  message, color and font dialogs are still separate for each framework.
- Packages: `OpenAvalon.WinForms` ships System.Windows.Forms, .Primitives, .Design, System.Private.Windows.GdiPlus,
  LibreWinForms.Platform, System.Drawing.Common, SkiaSharp, Microsoft.VisualBasic(.Forms) and `OpenAvalon.WinForms`,
  with reference assemblies for the public ones and satellites. System.Private.Windows.Core (11.0.0.0 from the Forms
  build, which satisfies the 10.0.0.0 the WPF assemblies ask for) and Accessibility (Microsoft's identity, 4.0.0.0)
  move from `OpenAvalon.Wpf` into `OpenAvalon.Runtime`, so a project with both flags gets one copy of each.
  `OpenAvalon.Runtime` now has a `ref/` folder with only the OpenAvalon assemblies, which keeps the two out of a WPF
  app's compilation; `OpenAvalon.WinForms` lists them (and System.Private.Windows.GdiPlus) in its `ref/`, as the
  Forms public API uses them.
- `OpenAvalon.Sdk`: `UseWindowsForms` (or `UseWinForms`) skips the Windows Desktop targets and their target-platform
  check as `UseWPF` does, adds the `OpenAvalon.WinForms` package, `System.Drawing` and `System.Windows.Forms` implicit
  usings, `ApplicationConfiguration.Initialize()` for C#, and startup code that registers the Forms host for C#,
  Visual Basic and F# (the old SDK's files; the VB and F# ones are found by the module initializer of
  System.Windows.Forms).
- The sample: `samples/WinFormsHello` (`UseWindowsForms`, `net10.0`) builds from a package folder holding only
  `OpenAvalon.Runtime` and `OpenAvalon.WinForms`, shows its form (480x240) and closes; `WINFORMSHELLO_SNAPSHOT` saves
  what the form draws (label, button, text). `samples/WpfHello` still renders with the moved assemblies.
- Restore of `OpenAvalon.Runtime` needs `ProGPU.Backend.Native` from the lextudio GitHub Packages feed; locally,
  download it and pass the folder as `-p:RestoreAdditionalProjectSources=...`.
- Both flags: `src/OpenAvalon.WindowsFormsIntegration.Compatibility` builds LibreWPF's WindowsFormsIntegration and its
  reference assembly against the two builds, passing the Forms output folder as `ProGpuWpfCanonicalWinFormsAssemblyRoot`
  (the property LibreWPF's canonical build uses). The redirect targets turn its file references to ProGPU assemblies
  into OpenAvalon project references, drop its check that those files exist, and keep the Forms folder properties off
  its WPF references, so the WPF assemblies are not built a second time. The `OpenAvalon.WindowsFormsIntegration`
  package depends on `OpenAvalon.Wpf` and `OpenAvalon.WinForms`; the SDK adds it when a project sets `UseWPF` and
  `UseWindowsForms`. In such a C# executable the WPF startup code registers the Forms host first, then turns on
  WindowsFormsHost interop, then registers the WPF host, the old SDK's order; the Forms startup code is then not a
  module initializer of its own, so the Forms host is registered once.
- The sample `samples/WpfWinFormsHello` builds from a package folder holding only the four OpenAvalon runtime packages,
  renders its WPF window, and creates and shows a Windows Forms window (visible, with a handle) and a WindowsFormsHost
  child, whose `Shown` event is raised. Off Windows, Windows Forms keeps its posted work and native window events in
  its own dispatcher, which nothing pumped while WPF ran the loop (so `Shown` never came); LibreWPF `271f0feb9` has
  `WindowsFormsHost.EnableWindowsFormsInterop` pump it from a WPF dispatcher timer without blocking the WPF thread.
- Satellite assemblies: NuGet appends the culture folder of a wildcard item itself, so the package projects give
  `lib/net10.0/` as the path (an earlier `%(RecursiveDir)` doubled it, `lib/net10.0/cs/cs/`).
- An MSBuild SDK is extracted into the global packages folder, not `--packages`, and a reused MSBuild node keeps the
  SDK it loaded: after repacking `OpenAvalon.Sdk` at the same version, remove its folder from the global packages
  folder and build with `-nodeReuse:false` (or shut the build server down).
- XAML source generator (XSG), Visual Basic and F#:
  - `src/OpenAvalon.Xaml.SourceGenerator` and `src/OpenAvalon.Xaml.FSharp.Tool` compile LibreWPF's generator and its F#
    tool (with the WinUI BindingPath grammar) under their LibreWPF assembly names, Roslyn 4.12 as in LibreWPF. The
    generator ships in the `OpenAvalon.Xaml.SourceGenerator` package (`analyzers/dotnet/cs` and `vb`), the F# tool in
    `OpenAvalon.Sdk`'s `tools/xsg-fsharp`.
  - The SDK's `targets/OpenAvalon.Xsg.*.targets` are LibreWPF's XSG targets with their property names
    (`UseLibreWpfXamlSourceGenerator`, `LibreWpfSimplerXaml`, ...); `UseOpenAvalonXamlSourceGenerator` sets the
    overall switch, and `PublishAot` turns it on unless the project says otherwise. With XSG on, the markup compiler is
    not imported and the XAML goes to the generator as AdditionalFiles; the SDK references the generator package at its
    own version.
  - Visual Basic and F# WPF executables get the old SDK's combined startup file (`OpenAvalon.Wpf.Bootstrap.vb` / `.fs`,
    selected by its `PROGPU_WPF_*` constants, Windows Forms first when `UseWindowsForms` is set); its type and module
    names are contracts with PresentationFramework, System.Windows.Forms and the F# tool, so they stay. Forms-only
    Visual Basic and F# projects keep the Forms startup files.
  - Samples, each built from its own package folder and run on macOS: `samples/WpfXsgHello` (C#, XSG, no BAML),
    `samples/FSharpWpfHello` (F#, generated `MainWindow` class) and `samples/VbWpfHello` (Visual Basic, BAML) open and
    render their window.
- **The renderer on Windows.** The native MIL draws by default. A WPF executable can draw with the managed ProGPU renderer that
  macOS and Linux use instead, to compare the two or to get the renderer's own trace events:
  - `<OpenAvalonWindowsManagedRenderer>true</OpenAvalonWindowsManagedRenderer>` in the project writes the AppContext switch
    `OpenAvalon.Windows.UseManagedRenderer` into `runtimeconfig.json`.
  - The environment variable `OPENAVALON_WINDOWS_MANAGED_RENDERER` (`1` or `0`) wins over the switch, without a rebuild.
  - The choice is made once, in the bootstrap (C#, Visual Basic and F#). Other systems ignore it.
  - It is a tool for tests, not a supported way to ship. Seen with 12.0.0-preview.199 on one Windows 11 virtual machine: an
    animated window presents about 20 frames a second (MIL: 56) and none under a modal dialog, and a Windows Forms `Form` shown
    from a WPF application is not painted before something invalidates it. `WindowsFormsHost` content is painted.
- Not done yet in stage 3: the Windows Forms analyzers, the drawing identity checks of the old SDK, Simpler XAML /
  Fluent-only themes / ReadyToRun options of the old SDK, and the phone and browser hosts.

## Consumers to move

| Consumer | Change |
|---|---|
| OpenDevelop | `global.json` `msbuild-sdks` to `OpenAvalon.Sdk`; `Directory.Build.props` and `Directory.Packages.props` pins; `sync-openavalon-feed.ps1` package list; projects that use `Sdk="LibreWPF.Sdk"` or `LibreWinForms.Sdk`. |
| AvalonEdit, AvalonDock (`*.LibreWPF` packages) | Build on `OpenAvalon.Sdk`. Their own package ids are a separate decision. |
| DevFlow agents (`LeXtudio.DevFlow.Agent.LibreWpf/.LibreWinForms`) | Reference the OpenAvalon packages. |
| opendevelop-addins (VersoNotebook and others) | `OpenAvalon.Sdk`, and `OpenAvalon.Web.WebView2.Wpf` instead of a project reference into `WebView2Core`. |
| openavalon samples | `samples/*` move to `OpenAvalon.Sdk`. |

## Phone heads (2026-12-20)

An OpenAvalon.Sdk project with `-ios` or `-android` target frameworks (`samples/PhoneHello`) builds those heads on
`Microsoft.NET.Sdk` with the platform workload. The single-project machinery of LibreWPF.Sdk is in
`targets/heads/` (copied from `LibreWPF/packaging/ProGPU.Wpf.Sdk/targets/LibreWPF.Sdk.*` and `android/`, unchanged):
platform folders, the generated UIKit or Activity entry point, the surface host, fonts, icons, and what a phone must
not pack. `OpenAvalon.Heads.targets` references `OpenAvalon.Wpf` and the head's platform package, turns on unsafe code
and drops the Android implicit usings that collide with WPF. `Sdk.props` imports the desktop WPF and Forms targets only
for the desktop head.

The phones need no extra managed assembly: the entry points use `ProGPU.Backend`, `.Backend.Dawn` and `.Backend.Native`
types, which are in `OpenAvalon.Graphics`, `.Graphics.Dawn` and `.Graphics.Native` under their original namespaces.
The platform packages carry only native code:

| Package | Contents | From |
|---|---|---|
| `OpenAvalon.Android` | `runtimes/android-{arm64,x64}/native/libprogpu_native_dawn.so` and `libwebgpu_dawn.so` | `ProGPU.Android` and `ProGPU.Backend.Dawn.Android` of the run |
| `OpenAvalon.iOS` | `native/ios/progpu_native_dawn.xcframework`, `native/ios/webgpu_dawn.xcframework`, link settings in `buildTransitive/` | `ProGPU.iOS` of the run; Dawn built by ProGPU's `eng/build-webgpu-dawn-ios.sh` in the publish job (cached) |

The phone media providers (`ProGPU.Apple.Media`, `ProGPU.Android.Media`) are not in yet.

## Browser head (2026-12-20)

A `net11.0-browser` target framework (SDK 11 builds `net10.0` WebAssembly only with the `wasm-tools-net10` workload)
builds on `Microsoft.NET.Sdk.WebAssembly` and needs `dotnet workload install wasm-tools`. The SDK compiles its entry point
into the head (`heads/OpenAvalon.Entry.Browser.cs`, `LibreWPF.Hosting.LibreWpfBrowserEntry`, generalized from the XsgApp
sample): it fetches the served fonts into the virtual file system, starts WebGPU on `#progpu-canvas`, runs the project's
`Application` on a `LibreWpfSurfaceHost` and renders on each animation frame. `heads/OpenAvalon.BrowserTextInput.cs` takes
the input method through TextCore (1.3.1, from OpenAvalon.Runtime), and `heads/browser/openavalon-input.js` forwards the
page's pointer, key, wheel, paste, focus, on-screen keyboard and color scheme events. A project without
`wwwroot/index.html` gets `heads/browser/index.html` (a canvas and a loading line). Dialogs that block their caller
(`Window.ShowDialog`, `MessageBox.Show`, an application's `DispatcherFrame`) wait in Chrome and Edge from version 137:
`heads/browser/openavalon-dialogs.js` suspends the WebAssembly call (JavaScript Promise Integration) until the next frame,
through the import in `heads/browser/openavalon_wait.c`. A project with a page of its own loads that script before
`main.js`: `<script type="module" src="openavalon-dialogs.js"></script>`. Without it, and in a browser that cannot suspend,
`ShowDialog` throws a `PlatformNotSupportedException` that says which of the two it is, and `Dispatcher.PushFrame` returns
at once. `OpenFileDialog`, `SaveFileDialog` and `OpenFolderDialog` use the browser's pickers (File System Access; Chrome and
Edge on a computer, on https and localhost) and throw a `PlatformNotSupportedException` elsewhere. The application gets the
path of a copy in the page's file system (`/files/<n>/<name>`, `/folders/<name>`), and `heads/browser/openavalon-files.js`
keeps it and the file on the computer the same: what the application writes gets there about a second later, a change there
comes back when the page gets the focus, and a file that changed on both sides is left alone until the user has chosen. A
folder is read as a whole, up to 20,000 files and 1 GB. A page with folders of its own sets `globalThis.openAvalonFolders`
(the script says how). An exception of an input handler goes to `Application.DispatcherUnhandledException`, as on the desktop. Fonts: every `OpenAvalonFont`, the
font files of `LeXtudio.Fonts.*` packages and the packages' `LibreWPF/Fonts` files are served under `wwwroot/fonts/` and
registered at startup. OpenAvalon brings no text font: an app references a font package such as `LeXtudio.Fonts.Inter`, and
the build warns (`OPENAVALON1001`) when it has none. The SDK lifts the .NET SDK's check against
trimming WPF (`_SuppressWpfTrimError`, Microsoft's WPF) and trims partially: OpenAvalon's assemblies are not marked
trimmable, so only the framework is trimmed. WPF loads a theme by name at run time, so the head keeps the `Aero2` and
`Fluent` theme assemblies in a published page (`LibreWpfXsgRootThemes=false` leaves that to the app).

| Package | Contents |
|---|---|
| `OpenAvalon.Browser` | `lib/net10.0/OpenAvalon.Browser.dll`: the GPU part of `ProGPU.Browser` (runtime, command protocol, WebGPU API; its WinUI, storage and media parts stay out). `browser/native/progpu_native.a`: ProGPU's engine for the wasm link (`tools/build-progpu-native-wasm.sh`, with the workload's Emscripten; the publish job builds it). ProGPU's shell as `wwwroot/main.js` and `progpu-browser-host.js`; `buildTransitive/OpenAvalon.Browser.targets` (native build, the emdawnwebgpu port, a writable Emscripten cache, no runtime WindowsBase facade). |

The shell binds the `[JSExport]`s of `ProGPU.Browser.dll` (its WinUI input dispatcher and media callbacks). The packed
copy replaces that one lookup with an empty stand-in (an inline task in the package project, which fails the pack when
the line changes upstream): a WPF head takes input through `openavalon-input.js`, and the shell calls each hook only when
it is set or when ProGPU's media is used.

Checked on 2026-12-20: `samples/PhoneHello` with `-p:PhoneHelloBrowser=true` builds from the packages (Debug, about a
minute), renders in Chromium and counts a click. Checked on 2026-12-22 in Chromium, as a Debug build and as a publish
with trimming and Mono AOT: a dialog, dialogs over a dialog, a message box and a `DispatcherFrame`, opened from a click, a
key, a timer and after an `await`.

## Stages

1. This design.
2. `OpenAvalon.Abstractions`, `.Graphics`, `.Text`, `.Rendering`, `.Desktop`, `.Wpf`, `.Printing`, `.Fonts`,
   `System.Private.Windows.Core` and the WPF compatibility assemblies build from the pinned sources, as does the
   `net10.0` asset of `OpenAvalon.Media`; `OpenAvalon.Sdk` with `UseWPF`; a WPF sample runs on macOS from a local feed
   with only `OpenAvalon.*` packages. (Its phone assets follow in stage 3.)
3. `OpenAvalon.WinForms`, the Windows Forms compatibility assemblies and `UseWindowsForms`; then both flags with
   `OpenAvalon.WindowsFormsIntegration`; the phone and browser hosts, with the `net10.0-ios` and `net10.0-android`
   assets of `OpenAvalon.Media`.
4. WebView2 moves in (`OpenAvalon.Web.WebView2.*` assemblies). Done on 2026-12-21 from `lextudio/WebView2Core` at
   `3b0d994`, with its tests and probes in `tests/WebView2` and `samples/WebView2Hello` for the desktop and the phones.
   The backends stayed in the Core assembly instead of `OpenAvalon.Desktop`: that assembly has the window, GPU and
   Linux packages behind it, which an application that only needs the Core API would then carry, and the phones do not
   use it. Backends for Windows and Linux are still to be written.
5. The publish workflow switches; one publish run. (2026-12-20: job `publish-openavalon` added after the closure's
   `publish` job: it packs every `OpenAvalon.*` package at `12.0.0-preview.<run>` with `OpenAvalonNativePackageVersion`
   set to the run's `ProGPU.Backend.Native`, the Linux Win32 shims built by `build-openavalon-linux-shims`, checks that
   a WPF sample builds from them, and pushes them with `tools/publish-openavalon-packages.sh`. 2026-12-21: the
   LibreXXX packages are retired and no longer published; the closure is built and checked only, and its ProGPU native
   packages reach the packing job as a workflow artifact. The job is split: `pack-openavalon` packs,
   `check-openavalon-windows` and `check-openavalon-linux` open sample windows from those packages (x64 and arm64;
   Linux also runs Windows Forms, on Wayland and on X11, and with a distribution's runtime identifier and with
   another thread inside the framework's module initializer), and
   `publish-openavalon` pushes them only if that passes. 2026-12-22: `pack-openavalon` packs `ProGPU.Backend.Native`
   itself and no longer waits for LibreWinForms' lifecycle tests and the Windows native qualification, which gate
   `publish-openavalon` instead; `stage-linux-native` builds the Linux Win32 shims.)
6. Consumers move their pins (OpenDevelop first), each through its own review and commit.
7. README and docs describe OpenAvalon as the product; the LibreXXX names appear only as the source repositories.
