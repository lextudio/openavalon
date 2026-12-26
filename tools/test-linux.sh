#!/usr/bin/env bash
# Builds and runs the unit tests that need no window: LibreWPF's ProGPU.Wpf.Tests, the tests that came with dotnet/wpf, and
# ProGPU.Tests. A test that fails counts only if tools/linux-known-failures/<suite>.txt does not name it.
#
# Usage: tools/test-linux.sh build
#        tools/test-linux.sh run <folder with libprogpu_native.so, libprogpu_native_dawn.so and libwgpu_native.so> [suite...]
#        UPDATE_KNOWN_FAILURES=1 tools/test-linux.sh run ... writes the lists instead of comparing with them.
set -euo pipefail
cd "$(dirname "$0")/.."
root="$PWD"
wpf="$root/LibreWPF"
microsoft=(WindowsBase System.Xaml PresentationCore PresentationFramework)
results="$root/artifacts/linux-tests"
case "$(uname -m)" in aarch64|arm64) rid=linux-arm64 ;; *) rid=linux-x64 ;; esac
mkdir -p "$results" "$root/tools/linux-known-failures"

build() {
  # ProGPU's tests build against, and read, the framework sources that ProGPU pins.
  python3 "$wpf/external/ProGPU/eng/progpu-prepare-framework-sources.py"
  # The projects write some of the same files, so one project builds at a time.
  local project
  for project in \
    "$wpf/src/ProGPU.Wpf.Tests/ProGPU.Wpf.Tests.csproj" \
    "$wpf/external/ProGPU/src/ProGPU.Tests/ProGPU.Tests.csproj"; do
    echo "== build ${project#"$root"/}"
    # From this folder: the test project's own global.json asks for an older SDK.
    (cd "$wpf" && dotnet build "$project" -c Release -v q -nologo -nodeReuse:false)
  done
  # A tool of the build that no project references, so nothing else restores it.
  (cd "$wpf" && dotnet restore src/Microsoft.DotNet.Wpf/src/PresentationBuildTasks/PresentationBuildTasks.csproj -v q -nologo)
  local suite
  for suite in "${microsoft[@]}"; do
    echo "== build $suite.Tests"
    (cd "$wpf" && dotnet build "src/Microsoft.DotNet.Wpf/tests/UnitTests/$suite.Tests/$suite.Tests.csproj" \
      -c Release -v q -nologo -nodeReuse:false -p:EnforceCodeStyleInBuild=false)
  done
}

failed=0

# The names of the failed tests in a log.
failures() { # suite log
  case "$1" in
    ProGPU*) sed -nE 's/^ +Failed (.*) \[[^]]*\]$/\1/p' "$2" ;;
    *) { grep -E '^failed ' "$2" || true; } | sed -E 's/^failed //; s/ \([0-9hms. ]+\)$//' ;;
  esac
}

# Runs each of the tests on standard input once more, without the others, and prints those that did not pass then. A
# test that measures time or memory fails now and then on a busy runner. More than a few are no accident.
again() { # suite folder
  local suite="$1" folder="$2" names method log="$results/$1.again.log"
  names="$(cat)"
  if [ "$(wc -l <<< "$names")" -gt 10 ]; then
    echo "$names"
    return
  fi
  sed 's/(.*//' <<< "$names" | sort -u | while read -r method; do
    case "$suite" in
      ProGPU*) (cd "$results" && dotnet vstest "$folder/$suite.dll" --TestCaseFilter:"FullyQualifiedName=$method") ;;
      *) (cd "$folder" && dotnet exec "$suite.dll" --no-progress --filter-method "$method") ;;
    esac < /dev/null > "$log" 2>&1 || true
    plain "$log"
    cat "$log" >> "$results/$suite.log"
    if grep -qE '^Passed! |^Test run summary: Passed!' "$log"; then
      continue
    fi
    # Without a failure by name the run itself went wrong.
    failures "$suite" "$log" | grep . || awk -v method="$method" '{ name = $0; sub(/\(.*/, "", name) } name == method' <<< "$names"
  done | sort -u
}

# On GitHub's runners the output has colours.
plain() { # log
  sed -i.bak $'s/\033\\[[0-9;]*m//g' "$1" && rm "$1.bak"
}

# Compares the names of the failed tests with the known ones.
judge() { # suite folder
  local suite="$1" folder="$2" known="$root/tools/linux-known-failures/$1.txt" now="$results/$1.failed"
  sort -u -o "$now" "$now"
  if [ -n "${UPDATE_KNOWN_FAILURES:-}" ]; then
    cp "$now" "$known"
    return
  fi
  # Lines that begin with # say why a test is in the list.
  { grep -v '^#' "$known" 2>/dev/null || true; } > "$results/$suite.known"
  known="$results/$suite.known"
  local new gone still passed
  new="$(LC_ALL=C comm -13 <(LC_ALL=C sort -u "$known") <(LC_ALL=C sort -u "$now"))"
  gone="$(LC_ALL=C comm -23 <(LC_ALL=C sort -u "$known") <(LC_ALL=C sort -u "$now"))"
  if [ -n "$gone" ]; then
    echo "$suite: no longer fail, or no longer exist; take them out of the list:"
    sed 's/^/  /' <<< "$gone"
  fi
  [ -n "$new" ] || return 0
  # A method with several cases runs with all of them, also those in the list.
  still="$(LC_ALL=C comm -12 <(LC_ALL=C sort -u <<< "$new") <(again "$suite" "$folder" <<< "$new" | LC_ALL=C sort -u))"
  passed="$(LC_ALL=C comm -23 <(LC_ALL=C sort -u <<< "$new") <(LC_ALL=C sort -u <<< "$still"))"
  if [ -n "$passed" ]; then
    echo "::warning::$suite: failed among the others and passed alone:"
    sed 's/^/  /' <<< "$passed"
  fi
  if [ -n "$still" ]; then
    echo "::error::$suite: $(wc -l <<< "$still" | tr -d ' ') test(s) fail that did not before:"
    sed 's/^/  /' <<< "$still"
    failed=1
  fi
}

# A run that ends without its summary did not run every test.
incomplete() { # suite
  echo "::error::$1: the run did not finish; the end of its log:"
  grep -v XDG_RUNTIME_DIR "$results/$1.log" | tail -n 40
  failed=1
}

run_vstest() { # suite folder
  local suite="$1" folder="$2" log="$results/$1.log"
  # Also in place of the wgpu that Silk.NET brings: with two of them the engine gets handles of the other one and crashes.
  local target
  for target in "$folder" "$folder/runtimes/$rid/native"; do
    mkdir -p "$target"
    cp "$native"/libprogpu_native.so "$native"/libprogpu_native_dawn.so "$native"/libwgpu_native.so "$target/"
  done
  # The tests of macOS's accessibility bridge call libSystem, on a thread of their own too, and then end the whole process.
  # Not from the test project's folder: its global.json asks for an older SDK.
  (cd "$results" && dotnet vstest "$folder/$suite.dll" --Blame \
    --TestCaseFilter:"FullyQualifiedName!~CocoaAccessibility" --ResultsDirectory:"$results") > "$log" 2>&1 || true
  grep -E '^(Passed|Failed)! ' "$log" || { incomplete "$suite"; return; }
  # A crash ends the run with a summary too; --Blame names the test that was running.
  if grep -q '^The active test run was aborted' "$log"; then
    grep -A 12 '^The active test run was aborted' "$log" | grep -v XDG_RUNTIME_DIR || true
    incomplete "$suite"
    return
  fi
  failures "$suite" "$log" > "$results/$suite.failed"
  judge "$suite" "$folder"
}

run_microsoft() { # suite
  local suite="$1.Tests" log="$results/$1.Tests.log" folder
  folder="$(ls -d "$wpf/artifacts/bin/$1.Tests/Release/net10.0"* | head -1)"
  (cd "$folder" && dotnet exec "$suite.dll" --no-progress) > "$log" 2>&1 || true
  plain "$log"
  grep -qE '^ +total: [1-9]' "$log" || { incomplete "$suite"; return; }
  echo "$suite: $(grep -E '^ +(total|failed|succeeded|skipped):' "$log" | tr -s ' \n' ' ')"
  failures "$suite" "$log" > "$results/$suite.failed"
  judge "$suite" "$folder"
}

case "${1:-}" in
  build) build ;;
  run)
    native="$(cd "$2" && pwd)"
    shift 2
    suites=("$@")
    [ ${#suites[@]} -gt 0 ] || suites=(ProGPU.Wpf.Tests ProGPU.Tests "${microsoft[@]}")
    for suite in "${suites[@]}"; do
      echo "== run $suite"
      case "$suite" in
        ProGPU.Wpf.Tests) run_vstest "$suite" "$wpf/src/ProGPU.Wpf.Tests/bin/Release/net10.0" ;;
        ProGPU.Tests) run_vstest "$suite" "$wpf/external/ProGPU/src/ProGPU.Tests/bin/Release/net10.0" ;;
        *) run_microsoft "$suite" ;;
      esac
    done
    exit "$failed" ;;
  *) sed -n '2,8p' "$0" >&2; exit 40 ;;
esac
