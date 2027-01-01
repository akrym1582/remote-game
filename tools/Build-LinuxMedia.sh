#!/usr/bin/env bash
# Optional, distribution-specific FFmpeg plugins. Portable clients keep the
# FFmpeg CLI/SDL fallback when the matching shared libraries aren't installed.
set -euo pipefail
cd "$(dirname "$0")/.."
kind=${1:?host or desktop}
target=${2:?output directory}
mkdir -p "$target"
case "$kind" in
  host) libs=(libavcodec libavutil libswscale x11 xext xdamage xfixes) ;;
  desktop) libs=(libavcodec libavutil x11 libva egl glesv2) ;;
  *) exit 2 ;;
esac
if ! command -v g++ >/dev/null || ! command -v pkg-config >/dev/null || ! pkg-config --exists "${libs[@]}"; then
  echo "Optional native $kind backend unavailable: install development packages for ${libs[*]}" >&2
  if [[ ${RG_REQUIRE_NATIVE:-0} == 1 ]]; then exit 1; fi
  exit 0
fi
read -ra flags <<<"$(pkg-config --cflags --libs "${libs[@]}")"
major=$(pkg-config --modversion libavcodec | cut -d. -f1)
if [[ $kind == host ]]; then
  g++ -std=c++20 -O3 -Wall -Wextra src/Media/x11.cpp -o "$target/x11-capture" "${flags[@]}"
else
  g++ -std=c++20 -O2 -fPIC -shared -Wall -Wextra -fvisibility=hidden -Wl,--no-undefined \
    src/Desktop/Video/decoder.cpp -o "$target/libRemoteVideo-$major.so" "${flags[@]}"
fi
