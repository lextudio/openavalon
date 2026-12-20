#!/usr/bin/env bash
# Builds progpu_native.a: ProGPU's C++ text, geometry and document engine for .NET's WebAssembly link, which OpenAvalon.Browser
# packs and a -browser head links into dotnet.native.wasm (see doc/openavalon-sdk-design.md, "Browser head").
#
#   tools/build-progpu-native-wasm.sh [build-dir]
#
# build-dir defaults to LibreWPF/external/ProGPU/artifacts/progpu-native/build-dotnet-wasm, where the OpenAvalon.Browser
# package project looks for the archive. It uses the Emscripten of the wasm-tools workload of the dotnet on PATH (or
# DOTNET_ROOT), so the archive matches the compiler that links the app; cmake, ninja and a writable Emscripten cache
# (a copy of the workload's, under build-dir) are needed. The C exports live in the renderer sources; Emscripten fetches its
# emdawnwebgpu port for webgpu.h. All objects go into one archive named progpu_native.a: the wasm SDK names a P/Invoke
# module after the archive's file name, so libprogpu_native.a would not satisfy DllImport("progpu_native").
set -euo pipefail

root=$(cd "$(dirname "$0")/.." && pwd)
src="$root/LibreWPF/external/ProGPU/src/ProGPU.Native"
build=${1:-$root/LibreWPF/external/ProGPU/artifacts/progpu-native/build-dotnet-wasm}
mkdir -p "$build"
build=$(cd "$build" && pwd)

dotnet_root=${DOTNET_ROOT:-$(dirname "$(readlink -f "$(command -v dotnet)")")}
packs="$dotnet_root/packs"
case "$(uname -s)-$(uname -m)" in
  Darwin-arm64) host=osx-arm64 ;;
  Darwin-x86_64) host=osx-x64 ;;
  Linux-x86_64) host=linux-x64 ;;
  Linux-aarch64) host=linux-arm64 ;;
  *) echo "unsupported host $(uname -s)-$(uname -m)" >&2; exit 1 ;;
esac
# The newest Emscripten SDK pack of the workload (its directory names carry the Emscripten version).
sdk_pack=$(ls -d "$packs"/Microsoft.NET.Runtime.Emscripten.*.Sdk.$host/* 2>/dev/null | sort -V | tail -n 1 || true)
if [[ -z "$sdk_pack" ]]; then
  echo "No Emscripten SDK pack under $packs: run 'dotnet workload install wasm-tools'." >&2
  exit 1
fi
em_version=$(basename "$(dirname "$sdk_pack")" | sed -E 's/^Microsoft\.NET\.Runtime\.Emscripten\.(.*)\.Sdk\..*$/\1/')
tools="$sdk_pack/tools"
node=$(ls "$packs"/Microsoft.NET.Runtime.Emscripten.$em_version.Node.$host/*/tools/bin/node | sort -V | tail -n 1)
cache_pack=$(ls -d "$packs"/Microsoft.NET.Runtime.Emscripten.$em_version.Cache.$host/*/tools/emscripten/cache | sort -V | tail -n 1)

export EM_LLVM_ROOT="$tools/bin" EM_BINARYEN_ROOT="$tools" EM_NODE_JS="$node" EM_CACHE="$build/emcache"
export PATH="$tools/emscripten:$tools/bin:$PATH"
# The workload's .emscripten freezes the cache unless FROZEN_CACHE is empty; the build fetches the emdawnwebgpu port into it.
export FROZEN_CACHE=
if [[ ! -d "$EM_CACHE/sysroot" ]]; then
  mkdir -p "$EM_CACHE"
  cp -R "$cache_pack/." "$EM_CACHE/"
fi

# clang reports -Wunused-template in ProGPU's sources as an error; the engine does not build with -Werror under it.
launcher="$build/nowerror.sh"
printf '#!/bin/sh\nexec "$@" -Wno-error\n' > "$launcher"
chmod +x "$launcher"

echo "Emscripten $em_version ($sdk_pack) -> $build"
emcmake cmake -S "$src" -B "$build" -G Ninja -DCMAKE_BUILD_TYPE=Release -DBUILD_TESTING=OFF -DPROGPU_NATIVE_BUILD_SAMPLE=OFF \
  -DCMAKE_C_COMPILER_LAUNCHER="$launcher" -DCMAKE_CXX_COMPILER_LAUNCHER="$launcher" >/dev/null
# Fetch the emdawnwebgpu port once before the parallel build: concurrent compilers race to unpack it and fail.
echo 'int main() { return 0; }' > "$build/port-probe.c"
emcc --use-port=emdawnwebgpu:cpp_bindings=false -c "$build/port-probe.c" -o "$build/port-probe.o"
ninja -C "$build" progpu_native_text progpu_native_scene_builder progpu_native_mil progpu_native_direct2d_core \
  progpu_native_compression progpu_native_hit_testing progpu_native_image progpu_native_browser_renderer_objects
rm -f "$build/progpu_native.a"
find "$build/CMakeFiles" -name '*.o' -print0 | xargs -0 "$tools/bin/llvm-ar" qcs "$build/progpu_native.a"
ls -la "$build/progpu_native.a"
