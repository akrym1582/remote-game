"""Interleave two complete builds on disposable Xvfb displays. CSV on stdout."""
import argparse
import csv
import io
import json
import math
import os
from pathlib import Path
import subprocess
import sys

parser = argparse.ArgumentParser(description=__doc__)
for version in ("old", "new"):
    parser.add_argument(f"--{version}-host", type=Path, required=True)
    parser.add_argument(f"--{version}-desktop", type=Path, required=True)
parser.add_argument("--samples", type=int, default=25)
parser.add_argument("--rounds", type=int, default=1)
parser.add_argument("--diagnostics", type=Path, help="Optional numeric final snapshot per launch")
parser.add_argument("--fps", type=int, choices=(30, 60, 90, 120), default=60)
parser.add_argument("--profiles", choices=("web-auto", "web", "worker", "desktop", "web-rtc", "desktop-rtc"),
                    default=["web-auto", "desktop"], nargs="+")
parser.add_argument("--scenes", choices=("idle", "motion"), default=["idle"], nargs="+")
args = parser.parse_args()
if not 1 <= args.samples <= 150 or not 1 <= args.rounds <= 10:
    parser.error("Use 1 to 150 samples per launch, 1 to 10 rounds")
for path in (args.old_host, args.new_host, args.old_desktop, args.new_desktop):
    if not path.is_file():
        parser.error(f"Missing build: {path}")

writer = csv.writer(sys.stdout, lineterminator="\n")
writer.writerow(["launch", "version", "client", "sample", "ms", "scene", "profile", "fps", "seed"])
fields = ["renderFPS", "meanRenderFPS", "grabP95", "encodeP95", "readP95", "sendP95",
          "decodeP95", "drawP95", "rtcIntervalP95", "jitterBufferMs", "drops"]
if args.diagnostics:
    with args.diagnostics.open("x", newline="") as f:
        csv.writer(f, lineterminator="\n").writerow(["launch", "version", "scene", "profile", "fps", "seed", *fields])


def diagnostics(log):
    # Only allow numeric metrics. No screen, input, network, device or session identifiers.
    for line in reversed(log.splitlines()):
        if not line.startswith("{"):
            continue
        try:
            point = json.loads(line)
        except json.JSONDecodeError:
            continue
        if not isinstance(point, dict) or "renderFPS" not in point:
            continue
        for key, times in (point.get("hostMs") or {}).items():
            point[key+"P95"] = (times or {}).get("P95")
        for key in ("decode", "draw"):
            if key+"Ms" in point:
                point[key+"P95"] = (point[key+"Ms"] or {}).get("P95")
        if "skipped" in point:
            point["drops"] = point["skipped"]
        return [x if type(x) in (float, int) and math.isfinite(x) else "" for x in map(point.get, fields)]
    return [""] * len(fields)


launch = 0
for scene in args.scenes:
    for profile in args.profiles:
        client = "desktop" if profile.startswith("desktop") else "web"
        for cycle in range(args.rounds):
            order = ["old", "new", "new", "old"]
            if cycle % 2:
                order = ["new" if v == "old" else "old" for v in order]
            for index, version in enumerate(order):
                launch += 1
                seed = 42 + cycle * 2 + index // 2
                print(f"Launch {launch} {scene} {profile} {version} seed {seed}", file=sys.stderr)
                env = dict(os.environ, RTC=str(int(profile.endswith("-rtc"))),
                           RG_TEST_RELAY=str(int(profile == "web-rtc")), CHECK_WORKER_SOCKET=str(int(version == "new")),
                           PAD="0", GPU="0", STAGES=str(int(client == "web" or version == "new")),
                           SAMPLES=str(args.samples), FPS=str(args.fps), LATENCY_SEED=str(seed),
                           RENDERER={"worker":"Worker", "web-auto":"自動"}.get(profile, "Canvas2D"),
                           MOTION=str(int(scene == "motion")), SWITCH_RENDERER="0",
                           RG_TEST_HOST=str(getattr(args, version + "_host").resolve()),
                           RG_TEST_DESKTOP=str(getattr(args, version + "_desktop").resolve()),
                           WEB_ONLY=str(int(client == "web")), DESKTOP_ONLY=str(int(client == "desktop")))
                result = subprocess.run([sys.executable, "tests/desktop_latency.py"], env=env,
                                        stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
                print(result.stderr, file=sys.stderr, end="")
                result.check_returncode()
                rows = list(csv.DictReader(io.StringIO(result.stdout)))
                if len(rows) != args.samples or any(row["client"] != client for row in rows):
                    raise RuntimeError("Unexpected trial result")
                for row in rows:
                    writer.writerow([launch, version, client, row["sample"], row["ms"], scene, profile, args.fps, seed])
                sys.stdout.flush()
                if args.diagnostics:
                    with args.diagnostics.open("a", newline="") as f:
                        csv.writer(f, lineterminator="\n").writerow(
                            [launch, version, scene, profile, args.fps, seed, *diagnostics(result.stderr)])
