#!/usr/bin/env bash
# Cross-link the desktop D3D11VA presentation plugin against the FFmpeg 8 ABI.
set -euo pipefail
cd "$(dirname "$0")/.."
: "${FFMPEG_INCLUDE:?FFmpeg 8 include directory required}"
out="$PWD/artifacts/video-win"
target=${1:-"$PWD/artifacts/desktop"}
mkdir -p "$out" "$target"
zig c++ -target x86_64-windows-gnu -std=c++20 -O2 -I"$FFMPEG_INCLUDE" -c src/Desktop/Video/decoder.cpp -o "$out/decoder.obj"
imports() {
  { echo "LIBRARY $1.dll"; echo EXPORTS
    nm -u "$out/decoder.obj" | awk '{print $NF}' | grep -E "$2"
  } > "$out/$1.def"
  zig dlltool -m i386:x86-64 -D "$1.dll" -d "$out/$1.def" -l "$out/$1.lib"
}
imports avcodec-62 '^av(codec_|_packet_|_new_packet|_grow_packet|_shrink_packet)'
imports avutil-60 '^av_(buffer_|frame_|hwdevice_)'
zig c++ -target x86_64-windows-gnu -shared "$out/decoder.obj" "$out"/avcodec-62.lib "$out"/avutil-60.lib \
  -ld3d11 -ldxgi -luser32 -o "$out/RemoteVideo-62.dll"
cp "$out/RemoteVideo-62.dll" "$target/"
