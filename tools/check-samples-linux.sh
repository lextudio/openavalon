#!/usr/bin/env bash
# Opens the window of built samples (WpfHello, WinFormsHello, WpfWinFormsHello, WpfXsgHello, VbWpfHello, VbWpfXsgHello,
# FSharpWpfHello) on Linux and fails unless each run shows its window and closes by itself: on Wayland (headless sway),
# on X11 (Xvfb), on X11 with the runtime identifier that a distribution's own .NET reports, and on X11 while another
# thread is inside the framework's module initializer (tools/startup-race). Needs sway, Xvfb, a software Vulkan driver
# and dotnet.
# Usage: check-samples-linux.sh <StartupRaceHook.dll, full path> <output folder>/<sample>.dll...
set -euo pipefail
race_hook="$1"; shift
samples=("$@")
work="$(mktemp -d)"
export XDG_RUNTIME_DIR="${work}/runtime"
for sample in "${samples[@]}"; do # Each sample closes itself a second after its window shows: <SAMPLE>_EXIT_AFTER_MS.
  name="$(basename "${sample}" .dll)"; export "${name^^}_EXIT_AFTER_MS=1000"
done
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
  local name="$1" sample status log expected; shift
  for sample in "${samples[@]}"; do
    status=0; log="${work}/$(basename "${sample}" .dll)-${name}.out"
    timeout --kill-after=5 60 env -u DISPLAY -u WAYLAND_DISPLAY "$@" dotnet "${sample}" >"${log}" 2>&1 || status=$?
    cat "${log}"
    expected="HELLO (rendered|shown)"
    [[ "${sample}" != */WpfWinFormsHello.dll ]] || expected="WPFWINFORMSHELLO form shown"
    if [[ "${status}" == 0 ]] && grep -qE "${expected}" "${log}" &&
       { [[ "${name}" != race-* ]] || grep -q "^RACE .* is initializing" "${log}"; }; then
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
for framework in PresentationFramework System.Windows.Forms; do
  all=("${samples[@]}"); samples=()
  for sample in "${all[@]}"; do # Each sample with the frameworks it uses.
    case "${framework}/$(basename "${sample}")" in
      PresentationFramework/WinFormsHello.dll) ;;
      System.Windows.Forms/*WinForms*.dll) samples+=("${sample}") ;;
      System.Windows.Forms/*) ;;
      *) samples+=("${sample}") ;;
    esac
  done
  run_all "race-${framework}" DISPLAY=:97 "DOTNET_STARTUP_HOOKS=${race_hook}" "STARTUP_RACE_ASSEMBLY=${framework}"
  samples=("${all[@]}")
done
exit "${failed}"
