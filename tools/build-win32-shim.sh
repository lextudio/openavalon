#!/usr/bin/env bash
# Builds OpenAvalon's Win32 compatibility shim for this Linux or macOS machine into <out>/<rid>/names/, one copy per
# Windows name, as OpenAvalon.Runtime's _OpenAvalonPackWin32Shim does for the packing machine. The publish workflow runs
# it on the Linux runners and hands the folders to the packing job (OpenAvalonWin32ShimRoot).
set -euo pipefail
rid="$1"; out="$2"
root="$(cd "$(dirname "$0")/.." && pwd)"
src="${root}/LibreWPF/packaging/ProGPU.Wpf.Sdk/targets/ProGPU.Wpf.Sdk.Win32Compat.c"
names=(kernel32.dll user32.dll gdi32.dll dwmapi.dll uxtheme.dll shell32.dll gdiplus.dll comdlg32.dll PresentationNative_cor3.dll)
dir="${out}/${rid}"; mkdir -p "${dir}/names"
case "$(uname -s)" in
  Linux)
    cc -shared -fPIC -O2 -fvisibility=hidden -o "${dir}/libopenavalon_win32.so" "${src}"
    for n in "${names[@]}"; do cp "${dir}/libopenavalon_win32.so" "${dir}/names/${n}.so"; cp "${dir}/libopenavalon_win32.so" "${dir}/names/lib${n}.so"; done ;;
  Darwin)
    cc -dynamiclib -O2 -fvisibility=hidden -o "${dir}/libopenavalon_win32.dylib" "${src}"
    for n in "${names[@]}"; do cp "${dir}/libopenavalon_win32.dylib" "${dir}/names/${n}"; done ;;
  *) echo "unsupported OS" >&2; exit 1 ;;
esac
ls "${dir}/names"
