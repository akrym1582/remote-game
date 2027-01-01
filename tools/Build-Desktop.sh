#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
out="$PWD/artifacts/desktop"
dotnet publish src/Desktop -c Release --no-restore -p:UseAppHost=false -o "$out"
cd src/Rtc
export CGO_ENABLED=0 GOARCH=amd64
GOOS=linux go build -trimpath -o "$out/receiver" ./cmd/receiver
GOOS=windows go build -trimpath -o "$out/receiver.exe" ./cmd/receiver
