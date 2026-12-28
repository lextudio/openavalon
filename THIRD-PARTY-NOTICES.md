# Third-party notices

OpenAvalon's own code is under the [MIT License](LICENSE), Copyright (c) 2026 LeXtudio Inc. OpenAvalon is a
distribution: most of what it builds and publishes comes from the projects below, which keep their own copyright and
license. OpenAvalon is not affiliated with or endorsed by Microsoft or the .NET Foundation.

Every package carries the license texts of the sources it is built from in `notices/`. The packages with native
libraries carry theirs in `notices/`, `licenses/` or `runtimes/<rid>/native/licenses/`. If a notice is missing here,
please [report it](https://github.com/lextudio/OpenDevelop/issues/new/choose).

## Sources, pinned as submodules

| Project | License | Copyright |
|---|---|---|
| [WPF](https://github.com/dotnet/wpf), through [LibreWPF](https://github.com/lextudio/LibreWPF) | MIT: `LibreWPF/LICENSE.TXT`; further notices in `LibreWPF/THIRD-PARTY-NOTICES.TXT` | .NET Foundation and Contributors |
| [Windows Forms](https://github.com/dotnet/winforms), through [LibreWinForms](https://github.com/lextudio/librewinforms) | MIT: `LibreWPF/external/LibreWinForms/LICENSE.TXT`; further notices in `THIRD-PARTY-NOTICES.TXT` beside it | .NET Foundation and Contributors |
| [ProGPU](https://github.com/wieslawsoltes/ProGPU), from the fork [lextudio/ProGPU](https://github.com/lextudio/ProGPU) | MIT: `LibreWPF/external/ProGPU/LICENSE`; further notices in `NOTICE.md` beside it | Wiesław Šoltés |
| [PrintingTools](https://github.com/lextudio/PrintingTools) | MIT: `LibreWPF/external/PrintingTools/LICENSE` | Wiesław Šoltés |

## Binaries in the packages

| Component | Package | License | Copyright |
|---|---|---|---|
| Native libraries of the Windows Desktop runtime (`wpfgfx_cor3.dll`, `PresentationNative_cor3.dll`, `PenImc_cor3.dll`, `D3DCompiler_47_cor3.dll`, `vcruntime140_cor3.dll`) | OpenAvalon.Wpf | the license that Microsoft ships with the runtime: `notices/Microsoft.WindowsDesktop.App.Runtime/LICENSE` | Microsoft Corporation, .NET Foundation and Contributors |
| [Roslyn](https://github.com/dotnet/roslyn) (`Microsoft.CodeAnalysis*.dll`, for the F# XAML generator) | OpenAvalon.Sdk | MIT | .NET Foundation and Contributors |
| [wgpu-native](https://github.com/gfx-rs/wgpu-native) and [wgpu](https://github.com/gfx-rs/wgpu) | OpenAvalon.Runtime | MIT or Apache-2.0 | The gfx-rs developers |
| [webgpu-headers](https://github.com/webgpu-native/webgpu-headers) | OpenAvalon.Runtime, .Android, .iOS | BSD-3-Clause | "WebGPU native" developers |
| [Dawn](https://dawn.googlesource.com/dawn) with its dependencies (Abseil, SPIRV-Headers, SPIRV-Tools, Vulkan-Headers, Vulkan-Utility-Libraries) | OpenAvalon.Android, .iOS | BSD-3-Clause; the dependencies under the licenses in `licenses/dawn/` | The Dawn & Tint Authors, and the authors of the dependencies |
| [FreeType](https://freetype.org), part of ProGPU's native engine | OpenAvalon.Runtime | FreeType License (FTL) | Portions of this software are copyright © 2026 The FreeType Project (www.freetype.org). All rights reserved. |
| [ICU](https://github.com/unicode-org/icu) data and code, part of ProGPU's native engine | OpenAvalon.Runtime | Unicode License V3 | Unicode, Inc. |

NuGet packages that OpenAvalon only references, such as Tmds.DBus.Protocol, are not part of its packages: NuGet restores
them from their own authors, under their own licenses.
