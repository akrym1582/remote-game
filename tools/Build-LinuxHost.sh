#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."
if [[ ${1:-} != --use-built-web ]]; then
  (cd src/Web && npm ci && npm run check)
fi
test -f src/Web/dist/index.html
mkdir -p artifacts
stage=$(mktemp -d "$PWD/artifacts/linux-host.XXXXXXXX")
dotnet publish src/Host -c Release --no-self-contained -p:UseAppHost=false -p:RestoreLockedMode=true -o "$stage"
(cd src/Rtc && go test ./... && CGO_ENABLED=0 go build -trimpath -o "$stage/rtc" .)
./tools/Build-LinuxMedia.sh host "$stage"
cp src/Host/wayland.py "$stage/"
mkdir -p "$stage/wwwroot"
cp -R src/Web/dist/. "$stage/wwwroot/"
cp LICENSE THIRD_PARTY_NOTICES.md docs/{LinuxHost,Desktop,Realtime,Latency,Benchmark,Controllers,CodecAndTransport}.md tools/Run-LinuxHost.sh "$stage/"
mkdir -p "$stage/results"
cp docs/results/*.csv docs/results/appservice-wss.txt "$stage/results/"
tar -C "$stage" -czf artifacts/remote-game-linux-host.tar.gz .
printf '%s\n' "$PWD/artifacts/remote-game-linux-host.tar.gz"
