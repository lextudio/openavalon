#!/bin/bash
# A desktop project must not make the restore download the Windows Desktop targeting pack, and must still know the
# other frameworks a package may need. Evaluates the SDK's files in this repository; restores and builds nothing.
set -euo pipefail
export MSBUILDDISABLENODEREUSE=1
cd "$(dirname "$0")"
dotnet=${DOTNET:-dotnet}
known() { "$dotnet" msbuild SdkRestore.csproj -nologo -getItem:KnownFrameworkReference "$@" | grep -o '"Identity": "[^"]*"' | sort -u; }
now=$(known)
kept=$(known -p:OpenAvalonKeepWindowsDesktopTargetingPack=true)
fail() { echo "SDKRESTORE FAIL: $1"; exit 1; }
[ -n "$now" ] || fail "no known framework references were read"
echo "$now" | grep -q 'Microsoft.WindowsDesktop' && fail "the Windows Desktop frameworks are still known"
echo "$now" | grep -q '"Microsoft.AspNetCore.App"' || fail "Microsoft.AspNetCore.App is no longer known"
echo "$now" | grep -q '"Microsoft.NETCore.App"' || fail "Microsoft.NETCore.App is no longer known"
echo "$kept" | grep -q '"Microsoft.WindowsDesktop.App.WPF"' || fail "OpenAvalonKeepWindowsDesktopTargetingPack does not keep them"
echo "SDKRESTORE PASS"
