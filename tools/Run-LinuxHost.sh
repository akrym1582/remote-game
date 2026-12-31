#!/usr/bin/env bash
set -euo pipefail
if [[ ${XDG_SESSION_TYPE:-} == wayland || ! ${DISPLAY:-} =~ ^:[0-9]+(\.[0-9]+)?$ ]]; then
  echo 'Run as the desktop user in a local X11 session.' >&2
  exit 1
fi
if [[ ${EUID} == 0 ]]; then
  echo 'Run as the desktop user without sudo.' >&2
  exit 1
fi
if [[ ${1:-} == --audio ]]; then
  shift
  export RemoteGamePulseMonitor="$1"
  shift
  pactl list short sources | cut -f2 | grep -Fx -- "$RemoteGamePulseMonitor" >/dev/null
fi
export RemoteGameLinux=1
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"
exec dotnet Host.dll "$@"
