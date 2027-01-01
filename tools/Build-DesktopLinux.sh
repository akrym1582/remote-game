#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
out=${1:-"$PWD/artifacts/desktop-linux-x64"}
mkdir -p "$out"
out=$(realpath "$out")
dotnet publish src/Desktop -c Release -r linux-x64 --self-contained true \
  -p:PortableDesktop=true -p:NuGetLockFilePath=packages.portable.lock.json \
  -p:RestoreLockedMode=true -o "$out"
dotnet_root=$(dirname "$(realpath "$(command -v dotnet)")")
cp "$dotnet_root/LICENSE.txt" "$out/LICENSE-dotnet.txt"
cp "$dotnet_root/ThirdPartyNotices.txt" "$out/ThirdPartyNotices-dotnet.txt"
RG_REQUIRE_NATIVE=1 ./tools/Build-LinuxMedia.sh desktop "$out"
(cd src/Rtc && CGO_ENABLED=0 GOARCH=amd64 GOOS=linux go build -mod=readonly -trimpath -o "$out/receiver" ./cmd/receiver)
