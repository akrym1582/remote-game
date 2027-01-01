"""Summarize input-to-display times and sampled transport counters."""
import csv
import json
import math
from pathlib import Path
import sys

root = Path(sys.argv[1])
writer = csv.writer(sys.stdout, lineterminator="\n")
writer.writerow(("delay_ms", "loss_per_mille", "version", "seed", "input", "ms"))
for delay, loss in ((0, 0), (20, 0), (20, 10)):
    for version in ("old", "new"):
        data = []
        packets = dropped = 0
        for seed in (42, 43):
            base = root / f"{delay}-{loss}-{version}-{seed}"
            n, d = map(int, base.with_suffix(".link").read_text().splitlines()[-1].split())
            if not n or (d > 0) != bool(loss):
                raise ValueError(f"Impairment not verified: {base}")
            packets += n
            dropped += d
            with base.with_suffix(".csv").open() as f:
                rows = list(csv.DictReader(f))
            if len(rows) != 50:
                raise ValueError(f"Incomplete trial: {base}")
            if rows[0]["client"] == "web":
                stages = [json.loads(line) for line in base.with_suffix(".log").read_text().splitlines()
                          if line.startswith('{"route":')]
                if not stages or stages[-1]["route"] != "TURN":
                    raise ValueError(f"TURN WebRTC not confirmed: {base}")
            for row in rows:
                data.append(float(row["ms"]))
                writer.writerow((delay, loss, version, seed, row["sample"], row["ms"]))
        data.sort()
        percentiles = [data[math.ceil(len(data)*p/100)-1] for p in (50, 95, 99)]
        print(delay, loss, version, *percentiles, sum(t > 100 for t in data),
              dropped, packets, file=sys.stderr)
