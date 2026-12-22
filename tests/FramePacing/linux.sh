#!/usr/bin/env bash
# Runs FramePacing on Wayland: headless sway with an output of 120, 60 and 30 Hz. Needs sway, a software Vulkan driver and dotnet.
# Usage: linux.sh <folder>/FramePacing.dll [hertz...]
set -euo pipefail
program="$1"; shift
[[ $# -gt 0 ]] || set -- 120 60 30
work="$(mktemp -d)"
trap 'kill $(jobs -p) 2>/dev/null || true; rm -rf "${work}"' EXIT

failed=0
for hertz in "$@"; do
  export XDG_RUNTIME_DIR="${work}/${hertz}"
  mkdir -m 700 "${XDG_RUNTIME_DIR}"
  # Floating: a tiled window would share the output with the next one and change its size.
  printf 'output HEADLESS-1 mode --custom 1280x1024@%sHz\nfor_window [title=".*"] floating enable\n' "${hertz}" >"${work}/sway.conf"
  WLR_BACKENDS=headless WLR_LIBINPUT_NO_DEVICES=1 WLR_RENDERER=pixman sway -c "${work}/sway.conf" >"${work}/sway.log" 2>&1 &
  server=$!
  for _ in $(seq 1 80); do compgen -G "${XDG_RUNTIME_DIR}/wayland-[0-9]" >/dev/null && break; sleep 0.25; done
  socket="$(basename "$(compgen -G "${XDG_RUNTIME_DIR}/wayland-[0-9]" | head -1)")" || { cat "${work}/sway.log" >&2; exit 1; }
  echo "== ${hertz} Hz"
  env -u DISPLAY "WAYLAND_DISPLAY=${socket}" "FRAMEPACING_HERTZ=${hertz}" timeout --kill-after=5 120 dotnet "${program}" || failed=1
  kill "${server}"; wait "${server}" 2>/dev/null || true
done
exit "${failed}"
