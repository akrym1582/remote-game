#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
for cmd in node npm dotnet go cmake; do command -v "$cmd"; done
test "$(node -v)" = v24.22.3
dotnet restore --locked-mode
(cd src/Rtc && go mod download && go mod verify)
(cd src/Web && npm ci)
