"""Compare WSS renderers in one build. Run from the repository root."""
import argparse
import csv
import io
import json
import math
import os
from pathlib import Path
import statistics
import subprocess
import sys


def describe(data):
    print("|画面|描画|件数|中央値 ms|P95 ms|P99 ms|最大 ms|", file=sys.stderr)
    print("|---|---|---:|---:|---:|---:|---:|", file=sys.stderr)
    for (scene, renderer), values in data.items():
        v = sorted(values)
        p = [statistics.median(v), *(v[math.ceil(len(v)*q)-1] for q in (0.95, 0.99, 1))]
        print(f"|{scene}|{renderer}|{len(v)}|"+"|".join(f"{x:.2f}" for x in p)+"|", file=sys.stderr)


def trial(host, choice, scene, seed, n):
    env = dict(os.environ, RTC="0", CHECK_WORKER_SOCKET="1", REQUIRE_WEBGPU="1",
               PAD="0", GPU="0", STAGES="1", SAMPLES=str(n), FPS="60", LATENCY_SEED=str(seed),
               RENDERER=choice, MOTION=str(int(scene == "motion")), SWITCH_RENDERER="0",
               RG_TEST_HOST=str(host.resolve()), WEB_ONLY="1", DESKTOP_ONLY="0", RG_TEST_RELAY="0")
    run = subprocess.run([sys.executable, "tests/desktop_latency.py"], env=env,
                         stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    print(run.stderr, file=sys.stderr, end="")
    run.check_returncode()
    stages = [json.loads(line) for line in run.stderr.splitlines() if line.startswith('{"route"')]
    rows = list(csv.DictReader(io.StringIO(run.stdout)))
    if len(stages) != 2 or stages[0]["renderer"] != stages[1]["renderer"]:
        raise RuntimeError("Renderer changed during playback")
    if len(rows) != n or any(r["client"] != "web" or not 0 < float(r["ms"]) < math.inf for r in rows):
        raise RuntimeError("Missing or invalid measurements")
    return stages[1], rows


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--host", required=True, type=Path)
parser.add_argument("--samples", type=int, default=25)
parser.add_argument("--scenes", nargs="+", choices=["idle", "motion"], default=["idle", "motion"])
args = parser.parse_args()
if not args.host.is_file() or not 1 <= args.samples <= 100:
    parser.error("Specify the Host.dll path and a sample count from 1 to 100")

writer = csv.writer(sys.stdout, lineterminator="\n")
writer.writerow(["launch", "scene", "choice", "renderer", "seed", "sample", "ms", "meanRenderFPS", "drops"])
choices = ["Canvas2D", "Worker", "WebGPU", "WebGL2"]
data = {}
launch = 0
for scene in args.scenes:
    # Balanced order. Each renderer occupies each position once and follows
    # each of the other renderers once. Use the same seed for all four.
    for offset in range(4):
        for index in (0, 1, 3, 2):
            launch += 1
            choice = choices[(index+offset) % 4]
            seed = 42 + offset
            print(f"Launch {launch} {scene} {choice} seed {seed}", file=sys.stderr)
            stats, rows = trial(args.host, choice, scene, seed, args.samples)
            for row in rows:
                writer.writerow([launch, scene, choice, stats["renderer"], seed, row["sample"],
                                 row["ms"], stats["meanRenderFPS"], stats["drops"]])
                data.setdefault((scene, choice), []).append(float(row["ms"]))
            sys.stdout.flush()
describe(data)
