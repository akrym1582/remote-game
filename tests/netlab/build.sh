#!/usr/bin/env bash
# From repo root, supply an isolated copy of a Linux host package.
set -eu
out=$(realpath "$1")
test -f "$out/Host.dll"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cp "${2:-.}"/src/Rtc/{go.mod,go.sum,main.go,video.go} tests/netlab/link.go "$work/"
cd "$work"
sed -i '/var se webrtc.SettingEngine/a\ se.SetNet(newLink())' main.go
go build -mod=readonly -o "$out/rtc" .
