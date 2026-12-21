#!/usr/bin/env bash
# Opens a built samples/WpfHello window on Linux, once on Wayland (headless sway) and once on X11 (Xvfb), and fails
# unless each run renders and closes by itself. Needs sway, Xvfb, a software Vulkan driver and dotnet.
# Usage: check-wpf-sample-linux.sh <folder with WpfHello.dll>
set -euo pipefail
cd "$1"
work="$(mktemp -d)"
export XDG_RUNTIME_DIR="${work}/runtime" WPFHELLO_EXIT_AFTER_MS=1000
mkdir -m 700 "${XDG_RUNTIME_DIR}"
servers=()
trap 'kill "${servers[@]}" 2>/dev/null || true' EXIT

wait_for() { # <what> <command...>: up to 20 seconds
  local what="$1"; shift
  for _ in $(seq 1 80); do "$@" && return 0; sleep 0.25; done
  echo "${what} did not start." >&2; cat "${work}"/*.log >&2 || true; return 1
}

failed=0
run() { # <name> <NAME=value>
  local status=0
  timeout --kill-after=5 60 env -u DISPLAY -u WAYLAND_DISPLAY "$2" dotnet WpfHello.dll >"${work}/$1.out" 2>&1 || status=$?
  cat "${work}/$1.out"
  if [[ "${status}" == 0 ]] && grep -q "WPFHELLO rendered" "${work}/$1.out"; then
    echo "$1: the window opened and closed."
  else
    echo "$1: the sample failed (exit ${status})." >&2; failed=1
  fi
}

# Without input devices of its own, headless sway still offers a seat; headless weston does not.
echo "output HEADLESS-1 resolution 1280x1024" >"${work}/sway.conf"
WLR_BACKENDS=headless WLR_LIBINPUT_NO_DEVICES=1 WLR_RENDERER=pixman \
  sway -c "${work}/sway.conf" >"${work}/sway.log" 2>&1 &
servers+=($!)
wayland_socket() { compgen -G "${XDG_RUNTIME_DIR}/wayland-[0-9]" >/dev/null; }
wait_for sway wayland_socket
run wayland "WAYLAND_DISPLAY=$(basename "$(compgen -G "${XDG_RUNTIME_DIR}/wayland-[0-9]" | head -1)")"

Xvfb :97 -screen 0 1280x1024x24 >"${work}/xvfb.log" 2>&1 &
servers+=($!)
wait_for Xvfb test -S /tmp/.X11-unix/X97
run x11 DISPLAY=:97
exit "${failed}"
