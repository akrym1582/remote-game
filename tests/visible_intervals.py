"""Observe changes to the moving test pattern on the disposable client Xvfb."""
import ctypes as c
import math
import os
import time


def observe(x, display, root, seconds):
    if (os.getenv("RG_TEST_DISPOSABLE_DISPLAY") != "1" or
            os.getenv("MOTION") != "1" or not 1 <= seconds <= 30):
        raise RuntimeError("Expected a moving pattern on the disposable display")

    def scan(y):
        # Count the transitions on just one line of the two-colour pattern.
        # The low and high red levels are 40 and 199 before compression.
        image = c.c_void_p(x.XGetImage(display, root, 420, y, 208, 1, c.c_ulong(-1), 2))
        if not image:
            raise RuntimeError("Could not read the synthetic motion strip")
        try:
            pixels = [x.XGetPixel(image, i, 0) for i in range(208)]
        finally:
            x.XDestroyImage(image)
        return bytes((p >> 16) & 255 for p in pixels)

    # Check both colours before choosing a row. This tolerates different
    # browser title bar heights and rejects a blank or occluded display.
    for y in (180, 210, 155, 604, 550):
        line = scan(y)
        if sum(v < 80 for v in line) > 50 and sum(v > 160 for v in line) > 50:
            break
    else:
        raise RuntimeError("Moving test pattern not found")

    # Ignore tiny changes at compression edges. At 60 Hz the pattern
    # advances by roughly four source pixels across each of 2–3 edges.
    threshold = bytes(int(v >= 120) for v in range(256))
    last = line.translate(threshold)
    first = previous = time.monotonic_ns()
    end = first + seconds*10**9
    updates = []
    polling = []
    while previous < end:
        time.sleep(0.002)
        current = scan(y).translate(threshold)
        now = time.monotonic_ns()
        polling.append((now-previous)/1e6)
        previous = now
        if sum(a != b for a, b in zip(current, last)) >= 4:
            updates.append(now)
            last = current
    if len(updates) < 2:
        raise RuntimeError("No continuous changes on the client display")
    # Emit only timings. No pixel data or input events leave this function.
    return {"elapsedMs": round((previous-first)/1e6, 3),
            "pollP99Ms": round(sorted(polling)[math.ceil(len(polling)*.99)-1], 3),
            "gapsMs": [round((b-a)/1e6, 3) for a, b in zip(updates, updates[1:])]}
