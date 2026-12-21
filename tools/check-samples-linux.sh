#!/usr/bin/env bash
# Opens the window of built samples (WpfHello, WinFormsHello) on Linux and fails unless each run shows its window and
# closes by itself: on Wayland (headless sway), on X11 (Xvfb), and on X11 again with the runtime identifier that a
# distribution's own .NET reports. Needs sway, Xvfb, a software Vulkan driver and dotnet.
# Usage: check-samples-linux.sh <output folder>/<sample>.dll...
set -euo pipefail
samples=("$@")
work="$(mktemp -d)"
export XDG_RUNTIME_DIR="${work}/runtime" WPFHELLO_EXIT_AFTER_MS=1000 WINFORMSHELLO_EXIT_AFTER_MS=1000
mkdir -m 700 "${XDG_RUNTIME_DIR}"
servers=()
trap 'kill "${servers[@]}" 2>/dev/null || true' EXIT

wait_for() { # <what> <command...>: up to 20 seconds
  local what="$1"; shift
  for _ in $(seq 1 80); do "$@" && return 0; sleep 0.25; done
  echo "${what} did not start." >&2; cat "${work}"/*.log >&2 || true; return 1
}

failed=0
run_all() { # <name> <NAME=value>...
  local name="$1" sample status log; shift
  for sample in "${samples[@]}"; do
    status=0; log="${work}/$(basename "${sample}" .dll)-${name}.out"
    timeout --kill-after=5 60 env -u DISPLAY -u WAYLAND_DISPLAY "$@" dotnet "${sample}" >"${log}" 2>&1 || status=$?
    cat "${log}"
    if [[ "${status}" == 0 ]] && grep -qE "HELLO (rendered|shown)" "${log}"; then
      echo "$(basename "${sample}") on ${name}: the window opened and closed."
    else
      echo "$(basename "${sample}") on ${name}: failed (exit ${status})." >&2; failed=1
    fi
  done
}

# Without input devices of its own, headless sway still offers a seat; headless weston does not.
echo "output HEADLESS-1 resolution 1280x1024" >"${work}/sway.conf"
WLR_BACKENDS=headless WLR_LIBINPUT_NO_DEVICES=1 WLR_RENDERER=pixman \
  sway -c "${work}/sway.conf" >"${work}/sway.log" 2>&1 &
servers+=($!)
wayland_socket() { compgen -G "${XDG_RUNTIME_DIR}/wayland-[0-9]" >/dev/null; }
wait_for sway wayland_socket
run_all wayland "WAYLAND_DISPLAY=$(basename "$(compgen -G "${XDG_RUNTIME_DIR}/wayland-[0-9]" | head -1)")"

Xvfb :97 -screen 0 1280x1024x24 >"${work}/xvfb.log" 2>&1 &
servers+=($!)
wait_for Xvfb test -S /tmp/.X11-unix/X97
run_all x11 DISPLAY=:97
case "$(uname -m)" in aarch64) arch=arm64 ;; *) arch=x64 ;; esac
run_all distribution-rid DISPLAY=:97 "DOTNET_RUNTIME_ID=ubuntu.24.04-${arch}"
exit "${failed}"
