<img src="assets/openavalon.svg" alt="OpenAvalon island logo" width="112" align="right">

# OpenAvalon

OpenAvalon publishes the coordinated LibreWPF, LibreWinForms, and ProGPU NuGet
package closure used by OpenDevelop and other preview consumers.

This is an integration and packaging repository. The framework source is pinned
through the `LibreWPF` submodule; OpenAvalon builds, verifies, and publishes one
version-aligned closure. Preview packages are available on nuget.org and lextudio GitHub Packages.

## Why XSG, NativeAOT, and F# matter

The closure is not only a version-alignment exercise. It carries three
framework capabilities that change what a WPF-style application can be.

### XAML Source Generator (XSG)

XSG compiles XAML into ordinary C# at build time instead of leaving it as BAML
for `System.Xaml` to load and reflect over at run time. That removes a large
reflection surface in a WPF application; under `x:DataType`, `{Binding}` paths
become typed accessors and a wrong path is a build error. It is also what makes
trimming and NativeAOT possible at all.

This is not a toy path. With `-p:LibreWpfXsgThemes=true`, the build compiles the
in-box theme dictionaries (Aero2, Aero, AeroLite, Classic, Royale, Luna, and
Fluent) for equivalence testing, and a harness compares each generated
dictionary with its BAML original; for Aero2 that is 376 keys compared, 4
explained differences, 0 unexplained. The shipped theme assemblies still use the
BAML compiler. `samples/XsgMixed` proves that XSG-compiled and BAML-compiled
assemblies interoperate in one solution (49 cases, both directions).

BAML remains the default. Opt in per project:

```xml
<PropertyGroup>
  <UseOpenAvalonXamlSourceGenerator>true</UseOpenAvalonXamlSourceGenerator>
</PropertyGroup>
```

See the [XSG usage guide](LibreWPF/Documentation/XamlSourceGeneratorUsage.md)
and [samples/XsgMixed](samples/XsgMixed/README.md).

### NativeAOT

[samples/XsgNativeAot](samples/XsgNativeAot/README.md) publishes a WPF-style
window as one native Mach-O executable on macOS arm64: no JIT, no BAML, and no
`System.Xaml` at run time.
Its 20 self-checks cover window and template creation, compiled bindings (source
to target, INPC updates, TwoWay), `StartupUri`, `ResourceDictionary Source`, a
`UserControl`, a custom `Themes/Generic.xaml`, `Frame` navigation, and the real
in-box Aero2 theme. The JIT and NativeAOT builds produce the same 135-element
visual tree (only the native window frame differs) and, in the last measured
run, pixel-identical window content. That is the difference between "a WPF app
that starts a JIT" and a self-contained native application that keeps WPF's
programming model.

Boundaries: the working prototype target is macOS arm64. Windows and Linux
NativeAOT are still planned; `XamlReader`/loose BAML, WinForms interop, and
printing/XPS stay outside the AOT subset. See
[LibreWPF's NativeAOT plan](LibreWPF/Documentation/NativeAotPlan.md).

To port an existing Windows WPF app, see
[Porting a WPF app to LibreWPF and NativeAOT](doc/nativeaot-wpf-app-porting.md), written from a real port
(project change, source-generated COM recipe, framework COM status, size notes).

### Desktop, iOS and Android from one project

[samples/XsgApp](samples/XsgApp/README.md) builds one project for the desktop, iOS, Android and the browser. It runs the
same XSG-compiled LibreWPF view, with the Fluent theme, in a macOS desktop window, on the iOS simulator (Dawn on
Metal) and on the Android emulator (Dawn on Vulkan), each after one tap; the device frames are illustrative. Layout,
text, templates, and touch input are real. `LibreWPF.Sdk` generates the entry point on each phone, and the app shows
an ordinary `Window`. The phones are still a preview: see the [support matrix](doc/support-matrix.md).

![The OpenAvalon distribution of LibreWPF on a MacBook, an iPhone and a Pixel](samples/XsgApp/docs/poster.png)

The browser head also runs the shared view with WebAssembly and WebGPU. Browser and device support depends on the
WebGPU implementation and platform; see [samples/XsgApp/WASM.md](samples/XsgApp/WASM.md) for sample details.

### F#

F# has neither source generators nor partial classes, which used to make the
compile-time XAML path unavailable to it. `LibreWPF.Xaml.FSharp.Tool` (shipped in
the SDK under `tools/xsg-fsharp`) runs the same XSG over the project's reference
compilation, prints the generated object graph as F#, and the SDK compiles the
`.g.fs` files ahead of the project's own sources. Each `x:Class` becomes an F#
class that inherits the root element, declares its `x:Name` fields, and builds
the tree in its constructor. `PortableBootstrap.fs` replaces the C# module
initializer, and `[<XsgComponent>]` registers resource paths.

Enable it in a `.fsproj` with the same
`UseOpenAvalonXamlSourceGenerator=true`. C# expressions in XAML are not part of
the F# output; event handlers named in XAML are resolved by name on the run-time
type, so write them in a subclass. Because it is the same XSG pipeline, F# gets
the same trimming and NativeAOT direction, not a separate reflective shortcut.

These are preview features, not a claim that every WPF application is ready for
NativeAOT today. They are why this closure is more than a rebuild of upstream
WPF: the XAML, theme, binding, and language pipelines are moving from run-time
reflection to compile-time code, and the samples and equivalence gates in this
repository are the evidence.

## What's published

Only the `OpenAvalon.*` packages, at `12.0.0-preview.<run>`:

- `OpenAvalon.Sdk`, the MSBuild SDK a project names (`Sdk="OpenAvalon.Sdk/<version>"`);
- `OpenAvalon.Runtime`, `OpenAvalon.Wpf`, `OpenAvalon.WinForms`, `OpenAvalon.WindowsFormsIntegration` and
  `OpenAvalon.Xaml.SourceGenerator`, which the SDK references;
- the head packages `OpenAvalon.iOS`, `OpenAvalon.Android` and `OpenAvalon.Browser`; and
- `OpenAvalon.Templates`, the project templates for `dotnet new`.

The LibreWPF, LibreWinForms and ProGPU packages are retired: the publish workflow still builds and checks that closure,
and takes ProGPU's native libraries from it, but no longer publishes it.

All packages are preview software. A successful publication proves that the
packages built and passed their release gates. It does not promise source
compatibility for every WPF application or full maturity of every native
graphics, accessibility, printing, NativeAOT, or mobile-rendering path.

## Consuming the packages

The first public preview, [`12.0.0-preview.188`](https://www.nuget.org/packages/OpenAvalon.Sdk/12.0.0-preview.188),
is available on nuget.org. Enable nuget.org in your NuGet configuration (it is normally enabled by default), then
reference the SDK from your project:

```xml
<Project Sdk="OpenAvalon.Sdk/12.0.0-preview.188">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <UseWPF>true</UseWPF>
  </PropertyGroup>
</Project>
```

Use one version for every `OpenAvalon.*` package; the SDK references the others at its own version. See the
[package page](https://www.nuget.org/packages/OpenAvalon.Sdk) for available releases. The public packages do not require
a GitHub token.

OpenDevelop CI restores from GitHub Packages. For local OpenDevelop work, use
its synchronized project-local feed instead of adding a GitHub token to NuGet
configuration:

```powershell
pwsh ./sync-openavalon-feed.ps1
```

See OpenDevelop's `AGENTS.md` for consumer pinning, authentication, and local
feed rules.

## Dialogs of a program

`MessageBox` and, in Windows Forms, `TaskDialog` work as usual. For anything more, `OpenAvalon.Dialogs` describes a dialog
once and shows it in WPF and in Windows Forms, on every platform and in the light or dark theme of the program. It comes with
the SDK and needs no other package.

```csharp
using OpenAvalon.Dialogs;

// The owner is a WPF Window, or a control or form of Windows Forms; without one it is the active window.
var answer = DialogPage.Message("Save the changes?", "Editor", DialogCommand.Yes, DialogCommand.No, DialogCommand.Cancel).Show(this);
if (answer.Command == DialogCommand.Yes) Save();

// Without holding up the caller. The page can change, show another page, or be closed by the program.
var page = new DialogPage { Heading = "Copying", ProgressBar = new DialogProgressBar(), Buttons = { new DialogButton(DialogCommand.Cancel) } };
Task<DialogButton> closed = page.ShowAsync(this);
page.ProgressBar.Value = 60;
page.Close(new DialogButton("Done"));
```

A page can also have command links, radio buttons, a check box, details to open, a footnote and links.

## Repository layout

| Path | Purpose |
| --- | --- |
| `LibreWPF/` | Pinned LibreWPF, LibreWinForms, and ProGPU source graph. |
| `dist.local.sh` | Canonical closure build run by the publication workflow. |
| `.github/workflows/publish-librewpf-github-packages.yml` | Serialized build, verification, and GitHub Packages publication workflow. |
| `dev-overlay.sh` | Temporarily overlays one locally built assembly into an OpenDevelop output. |
| `dev-patch-feed.sh` | Temporarily patches one assembly in OpenDevelop's local package feed. |

## Publishing

Pushes to `main` that change the source graph or publication workflow start the
publication workflow. It builds Windows, Linux, macOS, Android, and iOS native
inputs; packages and verifies the LibreWPF / LibreWinForms / ProGPU closure; then packs the `OpenAvalon.*` packages
from the same sources and publishes only those to GitHub Packages.

Publication is serialized and normally takes 1.5–2 hours. Do not use a local
feed-to-feed copy or a workstation `dist.local.sh` run as a substitute for a
consumer release. The workflow is the authoritative publication path.

## Developing a LibreWPF change

1. Make and verify the source change in `LibreWPF/`.
2. Commit the updated submodule pointer and any packaging changes here.
3. Push to `main` and wait for the publication workflow to succeed.
4. Move the consumer's aligned version pins and closure receipt to that publish.
5. Synchronize the consumer-local feed and run its relevant tests.

For a short-lived OpenDevelop experiment, use `dev-overlay.sh` or
`dev-patch-feed.sh`. Never hand-copy assemblies: a consumer rebuild or restore
would erase the change and can conceal a mismatched package closure.

## Contributing

Send changes to the upstream LibreWPF, LibreWinForms and ProGPU projects whenever you can. Only problems that are
specific to this distribution belong here. [CONTRIBUTING.md](CONTRIBUTING.md) explains how to tell them apart.

This repository does not take issues. Report problems with OpenAvalon in
[lextudio/OpenDevelop](https://github.com/lextudio/OpenDevelop/issues/new/choose).

## Support boundaries and further reading

The [support matrix](doc/support-matrix.md) says what runs on each platform today.

Read [LibreWPF's README](LibreWPF/README.md) for framework goals, supported
scenarios, migration guidance, and package details. Read [AGENTS.md](AGENTS.md)
before changing versions, native inputs, submodule pins, or publishing logic.

The closure is intentionally version-aligned. A package, SDK, or consumer pin
must not advance independently of its matching publication.

## License and security

OpenAvalon's own code is under the [MIT License](LICENSE). The projects it is built from keep their own copyright and
license: see the [third-party notices](THIRD-PARTY-NOTICES.md). OpenAvalon is not affiliated with or endorsed by
Microsoft.

Security information for the framework source is maintained in the [`LibreWPF` submodule](LibreWPF/).
