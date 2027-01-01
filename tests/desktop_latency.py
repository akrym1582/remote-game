"""Run only on disposable Xvfb displays. CSV goes to stdout."""
import ctypes as c
import os
from pathlib import Path
import random
import secrets
import signal
import subprocess as sp
import sys
import tempfile
import threading
import time

xvfb = ["xvfb-run", "-a", "-s", "-screen 0 1280x720x24 -nolisten tcp"]
if os.getenv("FPS", "30") not in ("30", "60"):
    raise ValueError("FPS must be 30 or 60")
if len(sys.argv) == 1:
    os.environ.update(RG_TEST_DISPOSABLE_DISPLAY="1", SDL_VIDEODRIVER="x11", RemoteGameWayland="0")
    os.environ.pop("WAYLAND_DISPLAY", None)
    sys.exit(sp.call(xvfb + [sys.executable, __file__, "host"]))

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
    while True:
        x.XSetWindowBackground(d, root, color)
        x.XClearWindow(d, root)
        x.XFlush(d)
        x.XWindowEvent(d, root, 1, event)
        color ^= 0xc0c0c0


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
    if client == "desktop" and os.getenv("PAD") == "1":
        command.append("--pad")
    if client == "desktop" and os.getenv("RTC") == "1":
        command.append("--rtc")
    if client == "desktop" and os.getenv("GPU") == "1":
        command.append("--gpu")
    if client == "desktop" and os.getenv("FPS") == "60":
        command.append("--60fps")
    with sp.Popen(command, stdin=sp.PIPE, stdout=sp.PIPE, start_new_session=True) as app:
        try:
            app.stdin.write(sys.stdin.buffer.read())
            app.stdin.close()
            if client == "web" and app.stdout.readline().strip() != b"READY":
                raise RuntimeError("Chromium startup")
            time.sleep(4)
            xt.XTestFakeMotionEvent(d, -1, 640, 360, 0)
            for state in (1, 0):
                xt.XTestFakeButtonEvent(d, 1, state, 0)
            x.XSync(d, 0)
            rng = random.Random(42)
            for i in range(-4, int(os.getenv("SAMPLES", "25"))):
                time.sleep(rng.uniform(.08, .16))
                before = bright()
                start = time.monotonic_ns()
                for state in (1, 0):
                    xt.XTestFakeKeyEvent(d, 38, state, 0)
                x.XFlush(d)
                while bright() == before:
                    if app.poll() is not None or time.monotonic_ns() - start > 2e9:
                        raise RuntimeError(f"{client} no response at {i}")
                    time.sleep(.001)
                ms = (time.monotonic_ns() - start) / 1e6
                if i >= 0:
                    print(f"{client},{run},{i+1},{ms:.3f}", flush=True)
        finally:
            if app.poll() is None:
                os.killpg(app.pid, signal.SIGINT if client == "desktop" else signal.SIGTERM)
                try:
                    app.wait(5)
                except sp.TimeoutExpired:
                    os.killpg(app.pid, signal.SIGKILL)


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
    with sp.Popen(["dotnet", host], cwd=host.parent, env=env, start_new_session=True,
                  stdout=sp.DEVNULL) as server:
        try:
            time.sleep(2)
            if server.poll() is not None:
                raise RuntimeError("Host startup")
            sp.run(xvfb + [sys.executable, __file__, client, str(run)], input=password,
                   env=dict(os.environ, SSL_CERT_FILE=str(cert)), check=True, timeout=90)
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
