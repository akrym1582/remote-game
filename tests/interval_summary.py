"""Summarize visible motion intervals from compare_renderers.py --intervals."""
from collections import defaultdict
import csv
import math
import statistics
import sys

trials = defaultdict(list)
metadata = {}
for row in csv.DictReader(sys.stdin):
    key = (row["renderer"], row["launch"])
    elapsed, poll, gap = (float(row[name]) for name in ("elapsedMs", "pollP99Ms", "gapMs"))
    if not all(0 < n < math.inf for n in (elapsed, poll, gap)):
        raise ValueError("Invalid timing")
    settings = (row["seed"], elapsed, poll)
    if (metadata.setdefault(key, settings) != settings or
            int(row["sample"]) != len(trials[key])+1):
        raise ValueError("Inconsistent sample sequence")
    trials[key].append(gap)

if not trials:
    raise ValueError("No visible intervals")

data = defaultdict(list)
for key, gaps in trials.items():
    seed, elapsed, poll = metadata[key]
    if sum(gaps) > elapsed + 0.001*len(gaps):
        raise ValueError("Intervals exceed the observation time")
    data[key[0]].append((seed, 1000*(len(gaps)+1)/elapsed, poll, gaps))
if len({tuple(sorted(t[0] for t in group)) for group in data.values()}) != 1:
    raise ValueError("Renderer groups use different trial seeds")

print("|描画|起動数|画面変化/秒|間隔の中央値 ms|P95 ms|P99 ms|50 ms 超|確認間隔 P99 の最大 ms|")
print("|---|---:|---:|---:|---:|---:|---:|---:|")
for renderer, group in data.items():
    hz = statistics.median(t[1] for t in group)
    poll = max(t[2] for t in group)
    gaps = sorted(gap for t in group for gap in t[3])
    p95, p99 = (gaps[math.ceil(p*len(gaps))-1] for p in (0.95, 0.99))
    slow = sum(gap > 50 for gap in gaps)
    print(f"|{renderer}|{len(group)}|{hz:.1f}|{statistics.median(gaps):.2f}|{p95:.2f}|"
          f"{p99:.2f}|{slow} / {len(gaps)}|{poll:.2f}|")
