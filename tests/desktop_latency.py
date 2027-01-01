"""Run only on disposable Xvfb displays. CSV goes to stdout."""
import ctypes as c
import os
import json
import contextlib
from pathlib import Path
import random
import secrets
import select
import signal
import subprocess as sp
import sys
import tempfile
import threading
import time

xvfb = ["xvfb-run", "-a", "-s", "-screen 0 1280x720x24 -nolisten tcp"]
if os.getenv("FPS", "30") not in ("30", "60", "90", "120"):
    raise ValueError("Unsupported FPS")
if len(sys.argv) == 1:
    os.environ.update(RG_TEST_DISPOSABLE_DISPLAY="1", SDL_VIDEODRIVER="x11", RemoteGameWayland="0")
    os.environ.pop("WAYLAND_DISPLAY", None)
    # Collect children orphaned by Xvfb/Chromium during repeated CI launches,
    # including on container hosts whose PID 1 does not perform this duty.
    if sys.platform == "linux":
        c.CDLL(None).prctl(36, 1, 0, 0, 0)  # PR_SET_CHILD_SUBREAPER
    result = sp.call(xvfb + [sys.executable, __file__, "host"])
    deadline = time.monotonic() + 1
    while time.monotonic() < deadline:
        try:
            if os.waitpid(-1, os.WNOHANG)[0] == 0:
                time.sleep(0.01)
        except ChildProcessError:
            break
    sys.exit(result)

if os.getenv("RG_TEST_DISPOSABLE_DISPLAY") != "1" or sys.argv[1] not in ("host", "desktop", "web"):
    raise SystemExit("Run without arguments to create disposable displays")

x = c.CDLL("libX11.so.6")
x.XOpenDisplay.restype = x.XGetImage.restype = c.c_void_p
d = c.c_void_p(x.XOpenDisplay(None))
root = x.XDefaultRootWindow(d)
origin = "https://localhost:17443"


def react():
    x.XSelectInput(d, root, 1)
    event = (c.c_long * 24)()
    color = 0x202020
    moving = os.getenv("MOTION") == "1"
    x.XCreateGC.restype = c.c_void_p
    gc = c.c_void_p(x.XCreateGC(d, root, 0, None))
    x.XSetWindowBackground(d, root, color)
    x.XClearWindow(d, root)
    x.XFlush(d)
    deadline = time.monotonic()
    while True:
        if moving:
            # Keep animating most of the desktop independently from the probe.
            # A fixed central band is changed *only* by key events.
            if not x.XPending(d):
                select.select([x.XConnectionNumber(d)], [], [], max(0, deadline-time.monotonic()))
            if time.monotonic() >= deadline:
                now = time.monotonic()
                deadline = max(deadline + 1/60, now)
                offset = int(now * 260) % 160
                for row in range(8):
                    if row in (2, 3, 4):
                        continue
                    for col in range(-1, 17):
                        x.XSetForeground(d, gc, 0x285878 if (col+row) % 2 else 0xc79535)
                        x.XFillRectangle(d, root, gc, col*80+offset, row*90, 80, 90)
                x.XFlush(d)
            if not x.XPending(d):
                continue
        if moving:
            x.XNextEvent(d, event)
            if event[0] & 0xffffffff != 2:  # KeyPress
                continue
        else:
            x.XWindowEvent(d, root, 1, event)
        color ^= 0xc0c0c0
        x.XSetWindowBackground(d, root, color)
        if moving:
            x.XClearArea(d, root, 0, 180, 1280, 270, 0)
        else:
            x.XClearWindow(d, root)
        x.XFlush(d)


def bright():
    image = c.c_void_p(x.XGetImage(d, root, 400, 300, 1, 1, c.c_ulong(-1), 2))
    pixel = x.XGetPixel(image, 0, 0)
    x.XDestroyImage(image)
    return (pixel & 255) >= 128


def measure(client, run):
    xt = c.CDLL("libXtst.so.6")
    desktop = os.getenv("RG_TEST_DESKTOP", "src/Desktop/bin/Release/net10.0/RemoteGame.Desktop.dll")
    command = (["node", "tests/desktop_browser.cjs"] if client == "web" else
               ["dotnet", desktop, origin, "--mute"])
    if client == "desktop" and os.getenv("STAGES") == "1":
        command.append("--stats")
    if client == "desktop" and os.getenv("PAD") == "1":
        command.append("--pad")
    if client == "desktop":
        transport = os.getenv("DESKTOP_TRANSPORT", "rtc" if os.getenv("RTC") == "1" else "wss")
        if transport == "rtc":
            command.append("--rtc")
        elif transport == "wss":
            # Older WSS baselines predate the transport flag and default to WSS.
            help_text = sp.run(["dotnet", desktop], capture_output=True, check=False, timeout=10)
            if b"--wss" in help_text.stderr:
                command.append("--wss")
        elif transport != "auto":
            raise ValueError("Invalid DESKTOP_TRANSPORT")
    if client == "desktop" and os.getenv("GPU") == "1":
        command.append("--gpu")
    if client == "desktop" and os.getenv("FPS", "30") != "30":
        command.append("--" + os.environ["FPS"] + "fps")
    expected_route = os.getenv("EXPECT_DESKTOP_ROUTE") if client == "desktop" else None
    with sp.Popen(command, stdin=sp.PIPE, stdout=sp.PIPE,
                  stderr=sp.PIPE if expected_route else None, start_new_session=True) as app:
        try:
            app.stdin.write(sys.stdin.buffer.read())
            app.stdin.close()
            if client == "web" and app.stdout.readline().strip() != b"READY":
                raise RuntimeError("Chromium startup")
            if expected_route:
                deadline = time.monotonic() + 25
                output = bytearray()
                while time.monotonic() < deadline:
                    if not select.select([app.stderr], [], [], max(0, deadline - time.monotonic()))[0]:
                        break
                    chunk = os.read(app.stderr.fileno(), 4096)
                    if not chunk:
                        break
                    output.extend(chunk)
                    lines = output.splitlines()
                    if f"Transport: {expected_route}".encode() in lines:
                        if os.getenv("EXPECT_DESKTOP_FALLBACK") == "1" and not any(
                            line.startswith(b"WebRTC unavailable. Switching to WSS.") for line in lines
                        ):
                            raise RuntimeError("WSS started without attempting WebRTC")
                        prior_route = os.getenv("EXPECT_DESKTOP_PRIOR_ROUTE")
                        if prior_route and f"Transport: {prior_route}".encode() not in lines:
                            raise RuntimeError(f"Desktop did not first use {prior_route}")
                        break
                if f"Transport: {expected_route}".encode() not in output.splitlines():
                    raise RuntimeError(f"Desktop did not start on {expected_route}: {output.decode(errors='replace')}")
                print(f"Desktop selected {expected_route}", file=sys.stderr)
            time.sleep(4)
            xt.XTestFakeMotionEvent(d, -1, 640, 360, 0)
            for state in (1, 0):
                xt.XTestFakeButtonEvent(d, 1, state, 0)
            x.XSync(d, 0)
            rng = random.Random(int(os.getenv("LATENCY_SEED", "42")))
            for i in range(-4, int(os.getenv("SAMPLES", "25"))):
                time.sleep(rng.uniform(.08, .16))
                before = bright()
                start = time.monotonic_ns()
                for state in (1, 0):
                    xt.XTestFakeKeyEvent(d, 38, state, 0)
                x.XFlush(d)
                while bright() == before:
                    if app.poll() is not None or time.monotonic_ns() - start > 2e9:
                        # Request the same numeric snapshot as at normal exit.
                        # The timed-out input still fails the entire launch.
                        if client == "web" and app.poll() is None and os.getenv("STAGES") == "1":
                            app.send_signal(signal.SIGUSR2)
                            select.select([app.stdout], [], [], 4)
                        raise RuntimeError(f"{client} no response at {i}")
                    time.sleep(.001)
                ms = (time.monotonic_ns() - start) / 1e6
                if i >= 0:
                    print(f"{client},{run},{i+1},{ms:.3f}", flush=True)
            # Probe visible frame pacing in a separate period. Never poll the
            # moving strip while measuring input-to-display latency.
            seconds = int(os.getenv("VISIBLE_SECONDS", "0"))
            if seconds:
                from visible_intervals import observe
                time.sleep(.25)
                visible = observe(x, d, root, seconds)
                print(json.dumps({"visible": visible}), file=sys.stderr, flush=True)
            if client == "web":
                app.send_signal(signal.SIGUSR2)
                if app.stdout.readline().strip() != b"VERIFIED":
                    raise RuntimeError("Renderer changed or stopped during measurement")
        finally:
            if app.poll() is None:
                os.killpg(app.pid, signal.SIGINT if client == "desktop" else signal.SIGTERM)
                try:
                    app.wait(5)
                except sp.TimeoutExpired:
                    os.killpg(app.pid, signal.SIGKILL)


@contextlib.contextmanager
def local_relay(env):
    if os.getenv("RG_TEST_RELAY") != "1":
        yield
        return
    with sp.Popen(["src/Rtc/relay"], stdin=sp.PIPE, stdout=sp.PIPE) as relay:
        try:
            server = json.loads(relay.stdout.readline())
            server["urls"] = [server["urls"]]
            env["Ice"] = json.dumps([server])
            yield
        finally:
            relay.stdin.close()


def trial(client, run, folder):
    host = Path(os.environ["RG_TEST_HOST"]).resolve()
    cert, key = folder/"cert.pem", folder/"key.pem"
    sp.run(["openssl", "req", "-x509", "-nodes", "-newkey", "rsa:2048", "-days", "1",
            "-subj", "/CN=localhost", "-addext", "subjectAltName=DNS:localhost",
            "-out", cert, "-keyout", key], check=True, stderr=sp.DEVNULL)
    env = dict(os.environ, XDG_DATA_HOME=str(folder), RemoteGameLinux="1", RTC_LOCAL_TEST="1", Origin=origin,
               ASPNETCORE_URLS=origin, ASPNETCORE_Kestrel__Certificates__Default__Path=str(cert),
               ASPNETCORE_Kestrel__Certificates__Default__KeyPath=str(key))
    password = secrets.token_urlsafe(24).encode()
    sp.run(["dotnet", host, "password"], env=env, input=password, check=True, stdout=sp.DEVNULL)
    with local_relay(env), sp.Popen(["dotnet", host], cwd=host.parent, env=env, start_new_session=True,
                  stdout=sp.DEVNULL) as server:
        try:
            time.sleep(2)
            if server.poll() is not None:
                raise RuntimeError("Host startup")
            sp.run(xvfb + [sys.executable, __file__, client, str(run)], input=password,
                   env=dict(os.environ, SSL_CERT_FILE=str(cert)), check=True, timeout=150)
        finally:
            if server.poll() is None:
                os.killpg(server.pid, signal.SIGTERM)


if sys.argv[1] == "host":
    threading.Thread(target=react, daemon=True).start()
    print("client,run,sample,ms", flush=True)
    clients = ["desktop"] if os.getenv("DESKTOP_ONLY") == "1" else ["desktop", "web", "web", "desktop"]
    if os.getenv("WEB_ONLY") == "1":
        clients = ["web"]
    for run, client in enumerate(clients, 1):
        with tempfile.TemporaryDirectory() as temp:
            trial(client, run, Path(temp))
else:
    measure(*sys.argv[1:])
