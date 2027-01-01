"""Alternate released and candidate builds on disposable Xvfb displays. CSV on stdout."""
import argparse
import csv
import io
import os
from pathlib import Path
import subprocess
import sys

parser = argparse.ArgumentParser(description=__doc__)
for version in ("old", "new"):
    parser.add_argument(f"--{version}-host", type=Path, required=True)
    parser.add_argument(f"--{version}-desktop", type=Path, required=True)
parser.add_argument("--samples", type=int, default=25)
parser.add_argument("--fps", type=int, choices=(30, 60), default=60)
args = parser.parse_args()
if not 1 <= args.samples <= 50:
    parser.error("Choose 1 to 50 samples per launch")
for path in (args.old_host, args.new_host, args.old_desktop, args.new_desktop):
    if not path.is_file():
        parser.error(f"Missing build: {path}")

writer = csv.writer(sys.stdout, lineterminator="\n")
writer.writerow(["launch", "version", "client", "sample", "ms"])
pairs = [(version, client) for client in ("web", "desktop") for version in ("old", "new")]
for launch, (version, client) in enumerate(pairs + pairs[::-1], 1):
    print(f"Launch {launch} {version} {client}", file=sys.stderr)
    env = dict(os.environ, RTC="0", GPU="0", SAMPLES=str(args.samples), FPS=str(args.fps),
               RG_TEST_HOST=str(getattr(args, version + "_host").resolve()),
               RG_TEST_DESKTOP=str(getattr(args, version + "_desktop").resolve()),
               WEB_ONLY=str(int(client == "web")), DESKTOP_ONLY=str(int(client == "desktop")))
    result = subprocess.run([sys.executable, "tests/desktop_latency.py"], check=True,
                            env=env, stdout=subprocess.PIPE, text=True)
    rows = list(csv.DictReader(io.StringIO(result.stdout)))
    if len(rows) != args.samples or any(row["client"] != client for row in rows):
        raise RuntimeError("Unexpected trial result")
    for row in rows:
        writer.writerow([launch, version, client, row["sample"], row["ms"]])
    sys.stdout.flush()
