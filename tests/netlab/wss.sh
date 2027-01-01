#!/usr/bin/env bash
# Local control experiment for the browser's default WSS renderer.
set -eu
mkdir "$1"
export WEB_ONLY=1 CHECK_WORKER_SOCKET=1 RTC=0 RG_TEST_RELAY=0 STAGES=1 FPS=60 MOTION=1 SAMPLES=50 RENDERER=自動
for LATENCY_SEED in 42 43 44 45; do
  export LATENCY_SEED
  versions="old new"
  if [[ $LATENCY_SEED == 43 || $LATENCY_SEED == 44 ]]; then versions="new old"; fi
  for version in $versions; do
    if [[ $version == old ]]; then host=$2; else host=$3; fi
    base="$1/$version-$LATENCY_SEED"
    RG_TEST_HOST="$host/Host.dll" python3 tests/desktop_latency.py >"$base.csv" 2>"$base.log"
  done
done
