#!/usr/bin/env bash
# Prints one hash of the files ProGPU's native libraries are built from, at the commit checked out in
# LibreWPF/external/ProGPU. The publish workflow keys its caches of native payloads with it, so a ProGPU change that
# touches only C#, documents or packaging reuses them.
#
#   tools/progpu-native-inputs.sh          the hash
#   tools/progpu-native-inputs.sh --list   the files behind it (mode, type, blob, path)
#
# A file missing here would publish a stale library. So everything under eng/ counts, except what is named below, and the
# script fails when a CMake file of ProGPU.Native names a sibling project that is not listed.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
progpu="${root}/LibreWPF/external/ProGPU"

inputs=(
  src/ProGPU.Native
  src/ProGPU.Backend/Shaders
  src/ProGPU.Compute/Shaders
  src/ProGPU.Scene/Shaders
  src/ProGPU.Vector/Shaders
  src/ProGPU.Text/UnicodeNormalizationData.bin
  src/ProGPU.Fonts.Inter/Fonts
  src/ProGPU.Fonts.Noto/Fonts
  eng
)
# Only the browser gallery, a sample no payload contains, copies this one.
not_inputs='src/ProGPU.Browser/BrowserAssets/'
# Managed packaging, its checks and the System.Drawing, SkiaSharp and WinUI comparisons.
excluded='eng/(fixtures/|avalonia/|SystemDrawing\.|system-drawing-|svg-|skiasharp-|winui-|winappsdk-probe/|uwp-probe/|progpu-pack(-npm\.mjs|\.sh)$|progpu-publish\.sh$|progpu-package-list\.sh$|progpu-verify-(docs|packages|package-list|package-sizes|npm-release|drawing-extension-package-consumer|skiasharp-api|system-drawing-api|upstream-system-drawing-tests)\.|progpu-test-)'

for input in "${inputs[@]}"; do
  git -C "${progpu}" cat-file -e "HEAD:${input}" 2>/dev/null ||
    { echo "progpu-native-inputs: ProGPU has no ${input}; update this script." >&2; exit 1; }
done

references="$(git -C "${progpu}" grep -hoE '\.\./ProGPU\.[A-Za-z0-9_./-]+' HEAD -- \
  src/ProGPU.Native/CMakeLists.txt 'src/ProGPU.Native/**/*.cmake' 'src/ProGPU.Native/**/CMakeLists.txt' | sort -u)"
[[ -n "${references}" ]] || { echo "progpu-native-inputs: found no reference in ProGPU.Native's CMake files." >&2; exit 1; }
while IFS= read -r reference; do
  path="src/${reference#../}"
  covered=0
  [[ "${path}" == "${not_inputs}"* ]] && covered=1
  for input in "${inputs[@]}"; do
    [[ "${path}" == "${input}" || "${path}" == "${input}/"* ]] && covered=1
  done
  [[ "${covered}" == 1 ]] ||
    { echo "progpu-native-inputs: ProGPU.Native's CMake files read ${path}, which is not in this script." >&2; exit 1; }
done <<<"${references}"

files="$(git -C "${progpu}" ls-tree -r HEAD -- "${inputs[@]}" | grep -vE "$(printf '\t')${excluded}")"
if [[ "${1:-}" == --list ]]; then
  printf '%s\n' "${files}"
else
  printf '%s\n' "${files}" | git hash-object --stdin
fi
