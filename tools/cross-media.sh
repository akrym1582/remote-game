#!/usr/bin/env bash
# Cross-link against FFmpeg 8 shared ABI. No third-party DLLs are bundled.
set -euo pipefail
cd "$(dirname "$0")/.."
: "${FFMPEG_INCLUDE:?FFmpeg 8 include directory required}"
out=artifacts/cross
mkdir -p "$out" artifacts/host
zig c++ -target x86_64-windows-gnu -std=c++20 -O2 -I"$FFMPEG_INCLUDE" -c src/Media/capture.cpp -o "$out/capture.obj"
imports() {
  { echo "LIBRARY $1.dll"; echo EXPORTS
    nm -u "$out/capture.obj" | awk '{print $NF}' | grep -E "$2"
  } > "$out/$1.def"
  zig dlltool -m i386:x86-64 -D "$1.dll" -d "$out/$1.def" -l "$out/$1.lib"
}
imports avcodec-62 '^av(codec_|_packet_)'
imports avutil-60 '^av_(buffer_|frame_|hwframe_|opt_)'
imports avfilter-11 '^av(filter_|_buffersink_)'
zig c++ -target x86_64-windows-gnu -shared "$out/capture.obj" "$out"/*.lib -ld3d11 -ldxgi -luser32 -o artifacts/host/RemoteMedia.dll
