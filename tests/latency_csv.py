"""Validate a single Xvfb launch before adding it to a comparison."""
import math


def trial_rows(output, client, expected):
    # Subprocess launchers may add status messages to stdout. Never copy those
    # messages to the result or logs. Only the probe can supply sample rows.
    header = "client,run,sample,ms"
    lines = [s.strip() for s in output.splitlines() if s.strip()]
    rows = []
    headers = 0
    for line in lines:
        if line == header:
            headers += 1
            continue
        if not line.startswith(("web,", "desktop,")):
            continue
        cells = line.split(",")
        if headers != 1 or len(cells) != 4 or cells[:3] != [client, "1", str(len(rows)+1)]:
            raise RuntimeError(f"Unexpected {client} trial row at sample {len(rows)+1}")
        try:
            ms = float(cells[3])
        except ValueError:
            raise RuntimeError("Non-numeric latency") from None
        if not 0 < ms < math.inf:
            raise RuntimeError("Invalid latency")
        rows.append({"sample": cells[2], "ms": f"{ms:.3f}"})
    if headers != 1 or len(rows) != expected:
        raise RuntimeError(f"Expected {expected} {client} samples, got {len(rows)} "
                           f"({headers} headers in {len(lines)} lines)")
    return rows
