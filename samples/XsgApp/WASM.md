# XSG in the browser (WebAssembly): status and blockers (2026-12-05)

The browser target of `App/Xsg.csproj` builds but does not run yet. This page records what was tried and why it stops.

## Why it stops

Two things block it, both outside LibreWPF. First, ProGPU's paradigm: its C++ text,
geometry and document engine is driven through flat P/Invokes with long argument lists (9 to 27 arguments), which the Mono
interpreter cannot call. Second, Mono AOT, which would call them directly, crashes on the ProGPU backend assemblies. Mono
remains the only .NET runtime for the browser until CoreCLR's WebAssembly target arrives. That target, together with
ProGPU's move to request structs, is expected in the .NET 12 cycle and should remove both blockers. The details follow.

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
