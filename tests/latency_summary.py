"""Summarize tests/compare_latency.py results. Small CI runs are smoke tests only."""
import csv
import math
import statistics
import sys
from collections import defaultdict

samples = defaultdict(lambda: defaultdict(list))
seen = set()
paired = defaultdict(set)
for row in csv.DictReader(sys.stdin):
    key = (row["scene"], row["profile"], row["fps"])
    point = (key, row["launch"], row["sample"])
    ms = float(row["ms"])
    if not math.isfinite(ms) or ms <= 0 or point in seen:
        raise ValueError("Duplicate or invalid observation")
    seen.add(point)
    version = row["version"]
    expected = "desktop" if row["profile"].startswith("desktop") else "web"
    if row["client"] != expected or version not in {"old", "new"}:
        raise ValueError("Unexpected client or version")
    pair = (key, row["seed"], row["sample"])
    if version in paired[pair]:
        raise ValueError("Duplicate version for the same sample and seed")
    paired[pair].add(version)
    samples[key][version].append(ms)
if not samples:
    raise ValueError("No observations")
if any(len(versions) != 2 for versions in paired.values()):
    raise ValueError("Missing matching sample and seed")


def stats(values):
    values = sorted(values)
    return (statistics.median(values), *(values[math.ceil(len(values)*p)-1] for p in (.95, .99, 1)))


print("|画面|方式|設定fps|各件数|中央値 ms|P95 ms|P99 ms|最大 ms|中央値の短縮率|")
print("|---|---|---:|---:|---:|---:|---:|---:|---:|")
for key, group in samples.items():
    n = len(group["old"])
    if not n or n != len(group["new"]) or set(group) != {"old", "new"}:
        raise ValueError("Unpaired runs")
    a, b = stats(group["old"]), stats(group["new"])
    changes = [f"{x:.2f} → {y:.2f}" for x, y in zip(a, b)]
    print("|"+"|".join([*key, str(n), *changes, f"{100*(1-b[0]/a[0]):.1f}%"])+"|")
if min(len(g["old"]) for g in samples.values()) < 100:
    print("\n少数標本のため動作確認用です。P95・P99 は参考値です。")
if any(profile == "worker-choice" for _, profile, _ in samples):
    print("\nworker-choice は Worker を選んだ場合の結果です。自動で Canvas2D に戻った起動は診断 CSV の renderer 欄で確認してください。")
