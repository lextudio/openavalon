#!/bin/bash
# Usage: test.sh [openavalon-dialogs.js]. Needs .NET SDK 11 with the wasm-tools workload, whose Node.js it uses.
set -euo pipefail
export MSBUILDDISABLENODEREUSE=1
cd "$(dirname "$0")"
dialogs=$(realpath "${1:-../../src/OpenAvalon.Sdk/targets/heads/browser/openavalon-dialogs.js}")
dotnet=${DOTNET:-dotnet}
"$dotnet" publish PageWait.csproj -c Release -v q -nologo
root=$(dirname "$("$dotnet" --list-sdks | tail -1 | sed 's/.*\[\(.*\)\]/\1/')")
node=$(ls -d "$root"/packs/Microsoft.NET.Runtime.Emscripten.*.Node.*/11.*/tools/bin/node | sort -V | tail -1)
"$node" --experimental-wasm-jspi run.mjs "$PWD/bin/Release/net11.0/publish/wwwroot" "$dialogs" 1 1000 > bin/output.txt 2>&1 || true
cut -c1-200 bin/output.txt | tail -20
grep -q '^PAGEWAIT PASS' bin/output.txt
