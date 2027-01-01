#!/usr/bin/env bash
# Arguments: fresh output directory, old host, old desktop, new host, new desktop
set -eu
mkdir "$1"
out=$(realpath "$1")
export RTC=1 DESKTOP_ONLY=1 STAGES=1 FPS=60 MOTION=1 SAMPLES=50
export WEB_ONLY=${WEB_ONLY:-0} GPU=0 PAD=0 RG_TEST_RELAY=${WEB_ONLY:-0}
for LATENCY_SEED in 42 43; do
  versions="old new"
  if [[ $LATENCY_SEED == 43 ]]; then versions="new old"; fi
  for profile in 0-0 20-0 20-10; do
    export LATENCY_SEED LINK_MS=${profile%-*} LOSS_PER_MILLE=${profile#*-}
    for version in $versions; do
      if [[ $version == old ]]; then host=$2; client=$3; else host=$4; client=$5; fi
      base="$out/$profile-$version-$LATENCY_SEED"
      echo "$base"
      export RG_TEST_HOST="$host/Host.dll" RG_TEST_DESKTOP="$client/RemoteGame.Desktop.dll" LINK_STATS="$base.link"
      python3 tests/desktop_latency.py >"$base.csv" 2>"$base.log"
      test -s "$LINK_STATS"
    done
  done
done
