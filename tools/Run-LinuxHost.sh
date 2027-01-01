#!/usr/bin/env bash
set -euo pipefail
if [[ $EUID == 0 ]]; then
  echo 'Run as the desktop user without sudo.' >&2
  exit 1
fi
if [[ ${XDG_SESSION_TYPE:-} == wayland || -n ${WAYLAND_DISPLAY:-} ]]; then
  export RemoteGameWayland=1
  /usr/bin/python3 -c 'import gi, dbus; gi.require_version("Gst", "1.0"); from gi.repository import Gst'
elif [[ ! ${DISPLAY:-} =~ ^:[0-9]+(\.[0-9]+)?$ ]]; then
  echo 'Start in a local X11 or Wayland session.' >&2
  exit 1
fi
while (( $# )); do
  case "$1" in
    --encoder)
      case "${2:-}" in
        auto|x264|nvenc|vaapi) export RemoteGameEncoder="$2" ;;
        *) echo 'Use --encoder auto, x264, nvenc or vaapi.' >&2; exit 1 ;;
      esac
      shift 2 ;;
    --audio)
      export RemoteGamePulseMonitor="${2:?Specify the output monitor}"
      pactl list short sources | cut -f2 | grep -Fx -- "$RemoteGamePulseMonitor" >/dev/null
      shift 2 ;;
    --gamepad)
      if [[ ! -w /dev/uinput ]]; then
        echo 'Virtual controller needs write access to /dev/uinput.' >&2
        exit 1
      fi
      export RemoteGamePad=1
      shift ;;
    *) break ;;
  esac
done
if [[ ${RemoteGameWayland:-0} == 1 && ${RemoteGameEncoder:-auto} != auto && ${RemoteGameEncoder:-auto} != x264 ]]; then
  echo 'The Wayland portal uses x264. NVENC and VAAPI require X11.' >&2
  exit 1
fi
export RemoteGameLinux=1
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"
exec dotnet Host.dll "$@"
