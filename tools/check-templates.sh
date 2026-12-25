#!/usr/bin/env bash
# Creates a project from every template of OpenAvalon.Templates and builds it against the packages of the same folder.
# With --run it also starts each program and expects it to be running after some seconds (needs a display).
# TEMPLATE_FRAMEWORK selects the target framework, net10.0 by default.
# Usage: check-templates.sh [--run] <feed folder> <version> [package cache folder]
set -euo pipefail
run=0; if [[ "${1:-}" == --run ]]; then run=1; shift; fi
framework="${TEMPLATE_FRAMEWORK:-net10.0}"
feed="$(cd "$1" && pwd)"; version="$2"
work="$(mktemp -d)"; trap 'rm -rf "${work}" || true' EXIT
# Git Bash on Windows: nuget.config needs a path that Windows knows.
if command -v cygpath > /dev/null; then feed="$(cygpath -m "${feed}")"; work="$(cygpath -m "${work}")"; fi
packages="${3:-${work}/packages}"
cat > "${work}/nuget.config" <<XML
<configuration><packageSources><clear />
  <add key="local" value="${feed}" />
  <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
</packageSources></configuration>
XML
# A hive of its own: the templates of the person who runs this stay as they are.
hive=(--debug:custom-hive "${work}/hive")
dotnet new install "${feed}/OpenAvalon.Templates.${version}.nupkg" "${hive[@]}"
cd "${work}"
failed=0
for template in openavalon.wpf openavalon.winforms; do
  for language in 'C#' VB 'F#'; do
    # The dash tests how a name that is no identifier ends up in the sources. (dotnet run and build take a name in .cs
    # for a source file.)
    case "${language}" in 'C#') suffix=CSharp;; 'F#') suffix=FSharp;; *) suffix=VisualBasic;; esac
    name="My-App.${template#openavalon.}.${suffix}"
    dotnet new "${template}" -lang "${language}" -f "${framework}" -n "${name}" --no-restore "${hive[@]}" > /dev/null
    if grep -rnE 'OpenAvalonApp1|\{VERSION\}' "${name}" || ! grep -rq "OpenAvalon.Sdk/${version}\"" "${name}"; then
      echo "FAIL ${template} ${language}: a placeholder is left" >&2; failed=1
    fi
    if ! NUGET_PACKAGES="${packages}" dotnet build "./${name}" -v:q -nologo -nodeReuse:false > "${work}/build.log" 2>&1; then
      cat "${work}/build.log"; echo "FAIL ${template} ${language}: does not build" >&2; failed=1; continue
    fi
    if [[ "${run}" == 1 ]]; then
      dotnet "${name}/bin/Debug/${framework}/${name}.dll" > "${work}/run.log" 2>&1 & pid=$!
      sleep 8
      if kill -0 "${pid}" 2>/dev/null; then
        kill "${pid}"; wait "${pid}" 2>/dev/null || true
      else
        cat "${work}/run.log"; echo "FAIL ${template} ${language}: ended by itself" >&2; failed=1; continue
      fi
    fi
    echo "ok ${template} ${language}"
  done
done
exit "${failed}"
