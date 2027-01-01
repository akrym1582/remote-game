#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
out=${1:-"$PWD/artifacts/desktop"}
mkdir -p "$out"
out=$(cd "$out" && pwd)
dotnet publish src/Desktop -c Release --no-restore -p:UseAppHost=false -o "$out"
./tools/Build-LinuxMedia.sh desktop "$out"
if [[ -n ${FFMPEG_INCLUDE:-} ]]; then ./tools/cross-video.sh "$out"; fi
cd src/Rtc
export CGO_ENABLED=0 GOARCH=amd64
GOOS=linux go build -trimpath -o "$out/receiver" ./cmd/receiver
GOOS=windows go build -trimpath -o "$out/receiver.exe" ./cmd/receiver
