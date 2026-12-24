#!/usr/bin/env bash
# Inner-loop shortcut: rebuild individual LibreWPF assemblies and overlay them onto a consumer's
# build output (for example OpenDevelop's bin), so a one-file change can be tried in minutes
# instead of waiting for a publish run. This is for local iteration ONLY - it never touches the feed,
# and the next restore/build of the consumer from the feed replaces the overlaid files. Ship the
# change by pushing it to this repository once it is right: publish-librewpf-github-packages.yml builds
# the closure and publishes the OpenAvalon packages to GitHub Packages. To try a fix through a consumer's project-local feed
# (OpenDevelop's artifacts/openavalon-feed) use ./dev-patch-feed.sh instead.
#
#   ./dev-overlay.sh <consumer-bin-dir> <AssemblyName>...   overlay (e.g. PresentationCore)
#   ./dev-overlay.sh --restore <consumer-bin-dir>           put the original files back
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
wpf_root="${repo_root}/LibreWPF"
wpf_dotnet="${wpf_root}/.dotnet/dotnet"
[[ -x "${wpf_dotnet}" ]] || { [[ -x "${wpf_dotnet}.exe" ]] && wpf_dotnet="${wpf_dotnet}.exe"; } || wpf_dotnet=dotnet

usage() {
  echo "Usage: $0 <consumer-bin-dir> <AssemblyName>... | $0 --restore <consumer-bin-dir>" >&2
  exit 1
}

restore=0
if [[ "${1:-}" == "--restore" ]]; then
  restore=1
  shift
fi
[[ $# -ge 1 ]] || usage
bin_dir="$(cd "$1" && pwd)"
shift
backup_dir="${bin_dir}/.librewpf-overlay"

if [[ "${restore}" == 1 ]]; then
  [[ -d "${backup_dir}" ]] || { echo "Nothing to restore in ${bin_dir}."; exit 0; }
  for original in "${backup_dir}"/*.dll; do
    [[ -e "${original}" ]] || continue
    cp -f "${original}" "${bin_dir}/"
    echo "restored $(basename "${original}")"
  done
  rm -rf "${backup_dir}"
  exit 0
fi
[[ $# -ge 1 ]] || usage

probe_pe_machine() {
  local off
  off="$(od -An -tu4 -j 60 -N 4 "$1" | tr -d ' ')"
  od -An -tx2 -j $((off + 4)) -N 2 "$1" | tr -d ' '
}

for name in "$@"; do
  target="${bin_dir}/${name}.dll"
  # Overlay only replaces what the consumer already loads; adding a new file would hide a
  # packaging gap that the real feed build would then expose.
  [[ -f "${target}" ]] || { echo "${target} does not exist; overlay replaces existing files only." >&2; exit 1; }
  project="$(cd "${wpf_root}" && git ls-files "src/*/${name}.csproj" "src/*/${name}/${name}.csproj" | grep -v -e '/ref/' -e '/tests/' | head -n 1 || true)"
  # ProGPU assemblies (ProGPU.Text, ProGPU.Scene, ...) build from the pinned external/ProGPU checkout.
  if [[ -z "${project}" && -f "${wpf_root}/external/ProGPU/src/${name}/${name}.csproj" ]]; then
    project="external/ProGPU/src/${name}/${name}.csproj"
  fi
  # The OpenAvalon.* assemblies (OpenAvalon.Wpf, ...) are compiled in this repository from the same sources.
  if [[ -z "${project}" && -f "${repo_root}/src/${name}/${name}.csproj" ]]; then
    echo "== Building src/${name}/${name}.csproj =="
    # Into a folder of its own: the project's bin may hold what another build is using.
    overlay_out="$(mktemp -d)"
    "${OPENAVALON_DOTNET:-dotnet}" build "${repo_root}/src/${name}/${name}.csproj" -c Release -v:minimal \
      "-p:OutDir=${overlay_out}/"
    built="${overlay_out}/${name}.dll"
  else
  [[ -n "${project}" ]] || { echo "No LibreWPF, ProGPU or OpenAvalon project found for ${name}." >&2; exit 1; }

  echo "== Building ${project} =="
  # The same switches dist.local.sh's local-feed lane uses for the validation graph.
  "${wpf_dotnet}" build "${wpf_root}/${project}" -c Release -v:minimal \
    -p:RunNetFrameworkApiCompat=false -p:RunRefApiCompat=false
  # The WPF assemblies build into artifacts/bin; the ProGPU ones into their project's own bin.
  built="${wpf_root}/artifacts/bin/${name}/Release/net10.0/${name}.dll"
  [[ -f "${built}" ]] || built="${wpf_root}/$(dirname "${project}")/bin/Release/net10.0/${name}.dll"
  fi
  [[ -f "${built}" ]] || { echo "The build did not produce ${name}.dll in artifacts/bin or the project's bin." >&2; exit 1; }

  # A wrong-architecture managed assembly fails to load rather than falling back to JIT.
  if [[ "$(probe_pe_machine "${built}")" != "$(probe_pe_machine "${target}")" ]]; then
    echo "${name}.dll: built machine 0x$(probe_pe_machine "${built}") differs from the consumer's 0x$(probe_pe_machine "${target}"); refusing." >&2
    exit 1
  fi

  mkdir -p "${backup_dir}"
  # Keep the very first original only, so repeated overlays still restore the feed's file.
  [[ -e "${backup_dir}/${name}.dll" ]] || cp -p "${target}" "${backup_dir}/${name}.dll"
  cp -f "${built}" "${target}"
  echo "overlaid ${name}.dll (restore with: $0 --restore ${bin_dir})"
  [[ -z "${overlay_out:-}" ]] || rm -rf "${overlay_out}"
  overlay_out=""
done
