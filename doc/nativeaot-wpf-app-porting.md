# Porting a WPF app to LibreWPF and NativeAOT (Windows) — lessons from WinOrbit

Written 2026-12-01 from a real port: [WinOrbit](https://github.com/mahadi-siraj/WinOrbit), a .NET 10 WPF desktop app
(about 29,000 lines, no NuGet packages, WinForms used once, HLSL shader effects, lots of Win32 and COM).
Treat the numbers as one data point, not a benchmark. Statements marked **(unverified)** were not tested.

## 1. What to expect

| | Stock WPF, self-contained single-file, ReadyToRun | LibreWPF, NativeAOT |
|---|---|---|
| Main exe | 244.7 MB (runtime and WPF bundled) | 57.6 MB, then 59.5 MB after the COM conversion added code (decimal MB, from file sizes) |
| Whole publish folder | 244.7 MB (one file) | about 264 MB (ProGPU native renderer files sit beside the exe) |
| Publish time | about 9.5 minutes | about 8 minutes |

* The exe shrinks about 4x because NativeAOT compiles the whole program ahead of time and drops unused code.
  No size tuning was done (section 7), so this is not a floor.
* The folder does **not** shrink: ProGPU's native renderer (`progpu_native.dll`, `progpu_native_dawn.dll`,
  `webgpu_dawn.dll`, `wgpu_native.dll`, about 100 MB) is copied next to the exe. About 100 MB of static `.lib` files also
  land in the publish folder; whether they are needed at run time was not checked.
* Starting the app is a separate question from publishing it. A WPF app can publish cleanly and still fail in a static
  constructor. Section 5 lists what had to be fixed in LibreWPF for that.
* Status of the WinOrbit port when this was written: the AOT build publishes with no COM warnings and, once the LibreWPF
  COM conversion is in, runs past window creation (its log reaches the shortcut-registration line). It did **not** yet show
  its UI in a screenshot taken 12 seconds after launch, where the original build shows it, so treat it as "starts" and not
  as "works". The two remaining blockers seen in its log are app-side (section 6).

## 2. Prerequisites

* .NET SDK 11 (the `global.json` in this repo's samples pins `11.0.100`), with `LibreWPF.Sdk` in `msbuild-sdks`.
* The OpenAvalon packages from lextudio GitHub Packages. Use a **recent** version: packages published before 2026-11-27
  still ship the C++/CLI `DirectWriteForwarder.dll`, and ILC stops on it (`C++/CLI is not supported`). Check that
  `LibreWPF.Transport` has no `runtimes/win-x64/lib/.../DirectWriteForwarder.dll`.
* Windows, with Visual Studio Build Tools (the C++ workload) for the native linker. NativeAOT needs `link.exe`.
  If the build prints `'vswhere.exe' is not recognized` and then `link.exe ... exited with code 123`, put
  `C:\Program Files (x86)\Microsoft Visual Studio\Installer` on `PATH`; the toolchain was fine, only its discovery failed.
* Do not leave the app on the stock `Microsoft.NET.Sdk` in a test project that references it. Switch that project to
  `LibreWPF.Sdk` too (LibreWinForms reports `LWFDRAW001` otherwise).

## 3. The project change

```xml
<!-- WinOrbit.csproj: the only edit needed once the SDK below is published -->
<Project Sdk="LibreWPF.Sdk">
```

```jsonc
// global.json
{ "sdk": { "version": "11.0.100", "rollForward": "latestMinor" },
  "msbuild-sdks": { "LibreWPF.Sdk": "<published version>" } }
```

`NuGet.config`: add the OpenAvalon feed (or your project-local feed) and map `LibreWPF.*`, `LibreWinForms.*` and
`ProGPU.*` to it, as `samples/XsgNativeAot/NuGet.config` does.

Publish:

```powershell
dotnet publish -c Release -r win-x64 -p:PublishAot=true
```

### What the SDK now does for you

These were csproj workarounds during the port; LibreWPF commit `4c240b434` moved them into `LibreWPF.Sdk`
(they reach you with the next published SDK version after that commit):

* `PublishAot=true` on a `UseWPF` project turns on the XAML source generator (`UseLibreWpfXamlSourceGenerator`).
  AOT cannot use BAML or run-time XAML parsing. `UseLibreWpfXamlSourceGenerator=false` opts out.
* `UseWindowsForms` under XSG + AOT no longer stops with `NETSDK1175` (LibreWinForms is built for AOT; the stock check
  only knows the in-box Windows Forms).
* `TrimmerSingleWarn` defaults to false, so each AOT/trim warning is listed instead of one line per assembly.
* `ProGPU.WinRT` is moved to the extern alias `progpuwinrt` when the Windows SDK projection is also referenced, so
  `DirectXPixelFormat` and the other duplicated `Windows.*` types stop being `CS0433`. `ProGpuWpfAliasProGpuWinRT=false`
  turns this off.

Until you have that SDK, put the equivalent properties in your csproj (see the commit for the exact items).

### Things the SDK cannot do for you

* Keep `TargetFramework` as `net10.0-windows10.0.19041.0` (with `SupportedOSPlatformVersion`) if you use WinRT APIs such
  as `Windows.Media.Control`, `Windows.Devices.Radios` or `Windows.Graphics.Capture`. `ProGPU.WinRT` is a small set of
  hand-written contracts, not a full WinRT projection, so plain `net10.0-windows` loses those namespaces.
* Add `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` if you convert COM to generated COM (section 4).

## 4. Converting classic COM (`[ComImport]`) to source-generated COM

NativeAOT turns the built-in COM marshaller off. A `[ComImport]` interface or coclass compiles, but ILC replaces
its methods with ones that always throw (`IL3052`, "Invalid IL or CLR metadata"), and an `object`-typed COM parameter fails
at run time with `COM Interop requires ComWrapper instance registered for marshalling`. The fix is
`[GeneratedComInterface]` (a source generator in the .NET SDK; no package to install).

### Recipe

1. `using System.Runtime.InteropServices.Marshalling;` (the attributes live there, not in `...InteropServices`).
2. `[ComImport, Guid("..."), InterfaceType(IsIUnknown)] interface I` becomes
   `[GeneratedComInterface, Guid("...")] internal partial interface I`.
   The interface and every containing type must be `partial` and at least `internal` (otherwise `SYSLIB1090`).
3. A coclass used with `new FooCom()` becomes `CoCreateInstance` plus a wrapper:

   ```csharp
   static readonly StrategyBasedComWrappers Wrappers = new();
   [DllImport("ole32.dll")] static extern int CoCreateInstance(in Guid clsid, IntPtr outer, uint ctx, in Guid iid, out IntPtr p);

   static T Create<T>(Guid clsid) where T : class {
       var iid = typeof(T).GUID;
       Marshal.ThrowExceptionForHR(CoCreateInstance(in clsid, IntPtr.Zero, 23 /*CLSCTX_ALL*/, in iid, out var p));
       try { return (T)Wrappers.GetOrCreateObjectForComInstance(p, CreateObjectFlags.UniqueInstance); }
       finally { Marshal.Release(p); }
   }
   ```

4. Casting a wrapped object to another generated interface (`(IFoo)obj`, `obj is IBar`) does a `QueryInterface`. It works, and the
   resulting view holds its own native reference until it is finalized (see item 5).
5. Releasing. `Marshal.ReleaseComObject(x)` does not work on a generated wrapper (it throws). `((ComObject)x).FinalRelease()` drops
   the wrapper's reference at once, but use it only on a wrapper **you** created from a raw pointer. A wrapper the marshaller produces
   for an interface-typed `out` parameter or a callback argument is cached per native object and can be handed to other callers, so
   finishing it can break them. If the old code released such an object to close something (for example a compound-file storage, so
   the file handle closes at `Dispose`), change that member to return `out IntPtr` and wrap the pointer yourself, so the wrapper is
   yours and `FinalRelease` is safe; for a second interface of the same object, QueryInterface the raw pointer and wrap that, rather
   than casting. `Marshal.GetObjectForIUnknown` becomes the wrapper call above.
6. A managed class that **native code calls** (a callback sink, a drop target) becomes
   `[GeneratedComClass] partial class C : IFoo`. Hand it to native as a parameter of the generated interface type, or get
   a pointer in an `unsafe` context (it needs `AllowUnsafeBlocks`; `ConvertToUnmanaged` returns `void*`):
   `IntPtr p = (IntPtr)ComInterfaceMarshaller<IFoo>.ConvertToUnmanaged(obj);`. This is the replacement for
   `Marshal.GetComInterfaceForObject`; the pointer carries a reference, so release it with `Marshal.Release` once.
7. A `[PreserveSig]` method no longer turns managed exceptions into HRESULTs when native calls your callback. Catch and
   return `Marshal.GetHRForException(ex)` yourself.

### What the generator rejects (and what to write instead)

| Old declaration | Problem | Write |
|---|---|---|
| `[MarshalAs(UnmanagedType.Interface)] object` / `out object` | object marshalling is unsupported | the generated interface type, or `IntPtr` + wrap |
| `StringBuilder`, `[In, Out]` arrays, `LPArray` + `SizeParamIndex` | not supported | `char*`, `T*` with a count, or `Span` |
| `[In] ref T` | `[In]` is not allowed on `ref` | `ref T` (or `in T`) |
| `UnmanagedType.BSTR` | no such member | `UnmanagedType.BStr` |
| a `string` with no marshalling info | `SYSLIB1051` | `[MarshalAs(UnmanagedType.LPWStr)]` or `StringMarshalling = Utf16` |
| `System.Runtime.InteropServices.ComTypes.FILETIME` as a field or parameter | rejected as non-blittable | a local struct of two `int` (or one `long` when alignment allows) |
| a struct wrapper over an int used as a return (`HRESULT`) | struct return rejected | return `int`; add an implicit `int` to wrapper conversion if callers use the wrapper |
| explicit-layout union structs (`PROPSPEC`) | not accepted | pass pointers, or leave that interface as `[ComImport]` |
| properties on a dual interface (`IDispatch`) | no property or `IDispatch` support | `GetX`/`SetX` methods in vtable order, with a placeholder base for the four `IDispatch` slots |
| a derived interface whose base has pointer parameters | `CS9363` | mark the derived interface `unsafe` too |
| redeclaring a base interface's methods in a derived interface | the generator already includes base methods, so you get extra vtable slots | delete the redeclaration |

`SYSLIB1051` messages that say "Runtime marshalling must be disabled" mean one of the parameter types above, not that you
should disable runtime marshalling for the assembly.

### Gotchas

* **Do not name a helper class `Com`.** It collides with an existing namespace in the WPF references (`CS0234`).
* `typeof(T).GUID` works for the IID under NativeAOT.
* Declared method order is the vtable order. Keep it identical to the native header, and keep unused leading methods as
  placeholders. (The interface may call only one method; the slots before it still must exist.)
* A generated wrapper is bound to the thread's apartment less strictly than a classic RCW: it calls the raw pointer on
  whatever thread you use. Keep STA-bound objects on their thread. **(unverified for TSF, which releases some wrappers
  from the finalizer thread.)**
* `ComObject.FinalRelease()` fully releases the wrapper (item 5 says which wrappers it is safe for). If the old code released an
  object and a cast alias of it, release once. `ComWrappers.TryGetComInstance` hands back a pointer that has been AddRef'd for
  you (measured on .NET 10: each call raised the reference count by one): release it.
* Tests: a small console app that compiles your interop file and calls each interface against the real Windows service
  (Core Audio, shell wallpaper) is a fast check. For WinOrbit it published as a 2 MB AOT exe in about 30 seconds and ran
  identically under JIT and AOT, including a managed callback firing.

## 5. LibreWPF itself: classic COM that blocked startup

A WPF app that never touches COM directly still dies at startup under NativeAOT if the framework does. Reproduce it with a
minimal AOT app that calls the suspect API inside `try/catch` and writes `ex.ToString()` to a file. The inner exception and
its stack show the framework type; the app's own log may drop the stack.

Found on WinOrbit, in order:

1. The Windows accent-colour lookup. The stack seen in the minimal probe (built against the 0.1.0-preview.69.81.1
   packages) was `TextElement` static constructor → `SystemFonts.ThemeMessageFontSize` → `ThemeManager.IsFluentThemeEnabled`
   → `ThemeManager` static constructor → `SystemColors.GetAccentColor` → `AccentColorHelper` → `UISettings`, ending in
   `RoActivateInstance(..., out object)` with a `[ComImport]` `IUISettings3`. Fixed with a generated interface and an
   `IntPtr` out parameter. It was the first failure in both WinOrbit and the probe, so check it first when an AOT WPF app
   does nothing. Do not assume every WPF app reaches it: whether the accent colours are read depends on the theme in use and
   on the `ThemeManager` version (the `ThemeManager` static constructor in the LibreWPF tree this document was written
   against does not read them directly). **(unverified for apps other than WinOrbit and the probe.)**
2. `HwndSource.Initialize` → `DragDrop.RegisterDropTarget` → `RegisterDragDrop(IOleDropTarget)`: OLE drag and drop.
   Fixed with generated `IOleDropTarget`/`IOleDropSource`, a new native `IOleDataObject`, and an adapter that forwards to
   the managed `DataObject`.

LibreWPF's COM migration status (as of this writing the conversions are committed in LibreWPF, each after an independent review,
but not yet pushed or released; none of them has been exercised at run time, only compiled):

| Area | Status |
|---|---|
| Text Services Framework / IME (`ITf*`, `ITextStoreACP`) | converted |
| OLE drag and drop, `IOleDataObject`; clipboard (already pointer-based) | converted |
| Shell: taskbar, jump lists, file dialogs (`ShellProvider`) | converted |
| Spell checking (`MsSpellCheckLib`, `NLGSpellerInterop`) | converted |
| Compound file (structured storage) and the attachment service | converted |
| WIC metadata block writer and managed bitmap source | converted |
| PenIMC (stylus and tablet) | converted |
| WinRT: `UISettings` (accent colour), `InputPane` | converted |
| UI Automation: RichEdit text object model (`Tom.cs`), embedded objects | converted (property interfaces wrapped) |
| PresentationUI: the Active Directory people picker | converted |
| XPS/print object model RCW (`ReachFramework`, about 70 files) | **not converted, on purpose**: printing is outside the AOT subset, the interfaces cannot be exercised here, and converting them would break the optional C++/CLI `System.Printing` build. The shipped `System.Printing` is the managed one (since `5ad647e34`, see `doc/managed-system-printing-design.md`). Printing under NativeAOT was **not tested** |
| ActiveX / WebBrowser hosting (about 25 interfaces: `IOleObject`, `IOleClientSite`, `IWebBrowser2`, `IDispatch`...) | **not converted** (dual interfaces, `StringBuilder`, object arrays) |
| IFilter / IndexingFilter (Windows Search over XPS) | **not converted** (union-based `PROPSPEC`) |
| DirectWrite interfaces used by the C++/CLI lane; the browser-hosted progress page (`INativeProgressPage`); `ByteStream`, `IByteRangeDownloaderService` (no callers); the older duplicate shell interfaces in the `Standard` namespace | left as `[ComImport]` on purpose: not part of an AOT build, unused, or not verifiable here |
| Build-time tools (`PresentationBuildTasks`) | not applicable to AOT |

Consequences for an app: WebBrowser and ActiveX-hosted controls (WinForms `AxHost`, so WinOrbit's classic Windows Media
Player host) stay JIT-only for now.

## 6. App-side AOT issues to expect

* **Reflection JSON.** `System.Text.Json` without a `JsonSerializerContext` fails (`Reflection-based serialization has been
  disabled`). Settings that fail to load can leave the app running with no window. Use source generation. As a stopgap for
  a trial, `<JsonSerializerIsReflectionEnabledByDefault>true</JsonSerializerIsReflectionEnabledByDefault>`; it did not
  help WinOrbit: its settings type then failed with "Deserialization of types without a parameterless constructor ...",
  because the constructor metadata was trimmed. Source generation is the real fix.
* **WinRT collections.** WinRT calls that pass or return collections (WinOrbit's Bluetooth and USB watchers) failed with
  `Failed to create a CCW for object of type 'System.String[]' for interface with IID ...: the specified cast is not valid`.
  This is the C#/WinRT marshalling layer under AOT, not LibreWPF; it needs the C#/WinRT AOT options for the project.
  **(unverified: the exact options were not tried.)**
* **Silent failure.** An app with a global `DispatcherUnhandledException` handler can stay alive and show nothing. Log the
  stack trace there while porting, not only the message.
* **Settings and single instance:** run the AOT build with the original app closed, and delete its log first, so the log you
  read is the new run's.
* Check `IL3050`/`IL3052`/"will always throw" warnings in the publish log; each names a call that will throw at run time.

## 7. Size: not tuned yet

The ILC options used by default were `-O` (speed), invariant globalization off, `UseSystemResourceKeys=false`, stack-trace
data on. Things worth trying, one at a time, and re-checking behaviour:
`IlcOptimizationPreference=Size`, `InvariantGlobalization=true` (changes culture formatting), `UseSystemResourceKeys=true`,
`StackTraceSupport=false`, `IlcFoldIdenticalMethodBodies=true`, and an ILC map file to see which assemblies are large.
A size-first preset in `LibreWPF.Sdk`, so apps do not each repeat these, is an open idea.

## 8. A checklist

1. Switch the project (and its test project) to `LibreWPF.Sdk`; restore from the OpenAvalon feed with a recent version.
2. Build normally first. Fix `CS0433` duplicates (the SDK alias) and anything else before involving AOT.
3. `dotnet publish -p:PublishAot=true`; put `vswhere` on `PATH` if the link step fails.
4. Read the warnings: convert your own `[ComImport]` code (section 4); note framework-side ones for LibreWPF.
5. Run the exe. If it dies or shows nothing, find the first exception with a minimal probe app (section 5).
6. Compare size and behaviour against your current build before deciding to ship it.
