#!/usr/bin/env bash
# Pushes the OpenAvalon.* packages of one version from a folder to lextudio GitHub Packages.
# GitHub Packages versions are immutable: an earlier attempt's package at this version is deleted first, so a re-run
# replaces it. Needs GITHUB_TOKEN (push) and GH_TOKEN (package API) with packages:write.
set -euo pipefail
feed="$1"; version="$2"
required=(OpenAvalon.Runtime OpenAvalon.Wpf OpenAvalon.WinForms OpenAvalon.WindowsFormsIntegration
  OpenAvalon.Xaml.SourceGenerator OpenAvalon.iOS OpenAvalon.Android OpenAvalon.Browser OpenAvalon.Sdk OpenAvalon.Templates)
for id in "${required[@]}"; do
  [[ -f "${feed}/${id}.${version}.nupkg" ]] || { echo "Missing ${id}.${version}.nupkg in ${feed}" >&2; exit 1; }
done
shopt -s nullglob
packages=("${feed}"/OpenAvalon.*."${version}".nupkg)
for package in "${packages[@]}"; do
  id="$(basename "${package}" ".${version}.nupkg")"
  if ids="$(gh api --paginate "/orgs/lextudio/packages/nuget/${id}/versions?per_page=100" \
      --jq '.[] | select(.name == "'"${version}"'") | .id' 2>/dev/null)"; then
    for vid in ${ids}; do
      gh api --method DELETE "/orgs/lextudio/packages/nuget/${id}/versions/${vid}"
    done
  fi
done
for package in "${packages[@]}"; do
  dotnet nuget push "${package}" --source https://nuget.pkg.github.com/lextudio/index.json --api-key "${GITHUB_TOKEN}"
done
echo "Published ${#packages[@]} OpenAvalon packages at ${version}."
