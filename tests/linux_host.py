"""Run inside a disposable Xvfb display with a private PulseAudio null-sink monitor."""
import asyncio
import ctypes as c
import http.client
import json
import os
from pathlib import Path
import re
import secrets
import ssl
import struct
import subprocess
import tempfile
import time
from websockets.asyncio.client import connect

HOST = Path(os.getenv("RG_TEST_HOST", "src/Host/bin/Debug/net10.0/Host.dll")).resolve()
ORIGIN = "https://localhost:17443"
assert os.environ.get("RG_TEST_DISPOSABLE_DISPLAY") == "1"
assert os.environ["RemoteGamePulseMonitor"] == "rg_test.monitor"


async def check(ctx, post, event_log):
    login, session = post("login", {"password": password}, 200)
    assert login["linuxHost"] and login["linuxAudio"]
    settings = dict(mode="WSS", codec="H264", height=720, fps=30, min=2,
                    target=4, max=6, auto=False, audio=True, display=0)
    post("start", settings | {"codec": "H265"}, 400, session)
    stream, _ = post("start", settings, 200, session)
    def socket(role):
        return connect(f"wss://localhost:17443/api/ws/{role}", ssl=ctx,
                       origin=ORIGIN, additional_headers={"Cookie": session}, proxy=None)
    async with socket("control") as control, socket("video") as video, socket("audio") as audio:
        for role, ws in [("control", control), ("video", video), ("audio", audio)]:
            await ws.send(stream["tickets"][role])
        assert json.loads(await asyncio.wait_for(control.recv(), 10))["ready"] is True
        await control.send(json.dumps(dict(ping=0, rtt=0, queue=0, loss=0)))
        await control.send(bytes([1, 1]))
        await control.send(bytes([1, 6, 0, 0, 128, 0, 128]))
        await control.send(bytes([1, 5, 0, 1]))
        await control.send(bytes([1, 5, 0, 0]))
        await control.send(bytes([1, 4, 65, 1]))
        # No heartbeat or explicit keyup. The watchdog must release the key.
        await asyncio.sleep(0.65)
        log = event_log.read_text()
        for name in ("MotionNotify", "ButtonPress", "ButtonRelease", "KeyPress", "KeyRelease"):
            assert name in log, (name, log[-700:])
        assert re.search(r"keycode \d+ \(keysym 0x61, a\)", log)
        frames = []
        for _ in range(6):
            packet = await asyncio.wait_for(video.recv(), 3)
            assert packet[:2] == bytes([1, 1])
            frames.append(packet[28:])
        subprocess.run(["ffmpeg", "-v", "error", "-xerror", "-f", "h264", "-i", "pipe:0",
                        "-frames:v", "1", "-f", "null", "-"], input=b"".join(frames), check=True)
        opus = c.CDLL("libopus.so.0")
        opus.opus_decoder_create.restype = c.c_void_p
        opus.opus_decode.argtypes = [c.c_void_p, c.c_char_p, c.c_int, c.POINTER(c.c_short), c.c_int, c.c_int]
        opus.opus_decoder_destroy.argtypes = [c.c_void_p]
        decoder = opus.opus_decoder_create(48000, 2, None)
        assert decoder
        peak = 0
        try:
            for _ in range(25):
                packet = await asyncio.wait_for(audio.recv(), 3)
                assert packet[:2] == bytes([1, 2])
                pcm = (c.c_short * 1920)()
                payload = packet[28:]
                assert opus.opus_decode(decoder, payload, len(payload), pcm, 960, 0) == 960
                peak = max(peak, max(map(abs, pcm)))
        finally:
            opus.opus_decoder_destroy(decoder)
        assert peak > 100, peak
        post("logout", {}, 200, session)
    print("X11 H.264, PulseAudio Opus tone, keyboard, mouse and timeout release passed")


async def adaptive(ctx, post):
    login, session = post("login", {"password": password}, 200)
    assert 540 in login["heights"] and {90, 120}.issubset(login["fps"])
    settings = dict(mode="WSS", codec="H264", height=720, fps=60, min=2,
                    target=4, max=6, auto=True, audio=True, display=0,
                    shortAudio=True, adaptiveResolution=True)
    stream, _ = post("start", settings, 200, session)

    def socket(role):
        return connect(f"wss://localhost:17443/api/ws/{role}", ssl=ctx,
                       origin=ORIGIN, additional_headers={"Cookie": session}, proxy=None)

    async with socket("control") as control, socket("video") as video, socket("audio") as audio:
        for role, ws in [("control", control), ("video", video), ("audio", audio)]:
            await ws.send(stream["tickets"][role])
        assert json.loads(await control.recv())["ready"]
        opus = c.CDLL("libopus.so.0")
        opus.opus_decoder_create.restype = c.c_void_p
        opus.opus_decode.argtypes = [c.c_void_p, c.c_char_p, c.c_int, c.POINTER(c.c_short), c.c_int, c.c_int]
        opus.opus_decoder_destroy.argtypes = [c.c_void_p]
        decoder = opus.opus_decoder_create(48000, 2, None)
        assert decoder
        try:
            for _ in range(5):
                packet = await audio.recv()
                assert packet[:2] == bytes([1, 2]) and struct.unpack_from("<i", packet, 20)[0] == 10000
                payload = packet[28:]
                assert opus.opus_decode(decoder, payload, len(payload), (c.c_short * 960)(), 480, 0) == 480
        finally:
            opus.opus_decoder_destroy(decoder)

        async def dimensions():
            while True:
                packet = await video.recv()
                assert packet[:2] == bytes([1, 1]) and struct.unpack_from("<i", packet, 20)[0] == 16666
                if packet[2] == 1:
                    return subprocess.check_output(
                        ["ffprobe", "-v", "error", "-f", "h264", "-show_entries", "stream=width,height",
                         "-of", "csv=p=0", "pipe:0"], input=packet[28:]).strip()

        assert await dimensions() == b"1280,720"
        for step in range(3):
            await control.send(json.dumps(dict(ping=step, rtt=10, queue=4, loss=5, jitter=35)))
            response = json.loads(await control.recv())
            assert response["pong"] == step
            assert response["height"] == (540 if step == 2 else 720)
            if step < 2:
                await asyncio.sleep(0.6)
        assert response["mbps"] == 2
        metrics = response["hostMs"]
        native = "XDamage" in response["gpu"]
        if os.getenv("RG_REQUIRE_NATIVE") == "1":
            assert native
        for stage in ("grab", "encode", "read", "send") if native else ("read", "send"):
            stats = metrics[stage]
            assert 0 < stats["Count"] <= 240 and 0 <= stats["P50"] <= stats["P95"] <= stats["P99"]
        size = await dimensions()
        while size == b"1280,720":
            size = await dimensions()
        assert size == b"960,540"
        # Verify a second IDR after the size change and a client key request.
        await control.send('{"key":true}')
        assert await dimensions() == b"960,540"
        post("logout", {}, 200, session)
    print("10 ms Opus, stage percentiles and sustained congestion 720p60 -> 540p60 passed")


with tempfile.TemporaryDirectory() as temp:
    root = Path(temp)
    subprocess.run(["openssl", "req", "-x509", "-nodes", "-newkey", "rsa:2048", "-days", "1",
                    "-subj", "/CN=localhost", "-addext", "subjectAltName=DNS:localhost",
                    "-out", "cert.pem", "-keyout", "key.pem"], cwd=root, check=True, stderr=subprocess.DEVNULL)
    ctx = ssl.create_default_context(cafile=str(root/"cert.pem"))
    env = dict(os.environ, XDG_DATA_HOME=temp, RemoteGameLinux="1", RTC_LOCAL_TEST="1", Origin=ORIGIN,
               ASPNETCORE_URLS=ORIGIN, ASPNETCORE_Kestrel__Certificates__Default__Path=str(root/"cert.pem"),
               ASPNETCORE_Kestrel__Certificates__Default__KeyPath=str(root/"key.pem"))
    password = secrets.token_urlsafe(24)
    subprocess.run(["dotnet", str(HOST), "password"], env=env, input=password.encode(), check=True)
    def post(route, data, expected, cookie=""):
        conn = http.client.HTTPSConnection("localhost", 17443, context=ctx, timeout=5)
        try:
            conn.request("POST", "/api/" + route, json.dumps(data),
                         {"Content-Type": "application/json", "Origin": ORIGIN, "Cookie": cookie})
            response = conn.getresponse()
            body = response.read()
            assert response.status == expected, (route, response.status, body)
            return (json.loads(body) if body else {}, response.getheader("Set-Cookie", "").split(";")[0])
        finally:
            conn.close()
    event_log = root/"events"
    with event_log.open("w") as log:
        procs = []
        try:
            if os.environ.get("RG_TEST_HOST"):
                relay = subprocess.Popen(["src/Rtc/relay"], stdin=subprocess.PIPE, stdout=subprocess.PIPE)
                procs.append(relay)
                server = json.loads(relay.stdout.readline())
                server["urls"] = [server["urls"]]
                env["Ice"] = json.dumps([server])
            procs.append(subprocess.Popen(["dotnet", str(HOST)], env=env, cwd=HOST.parent))
            procs.append(subprocess.Popen(["stdbuf", "-oL", "xev", "-root", "-event", "keyboard", "-event", "mouse"], stdout=log))
            procs.append(subprocess.Popen(["ffmpeg", "-v", "error", "-re", "-f", "lavfi",
                                           "-i", "sine=frequency=440:sample_rate=48000",
                                           "-f", "pulse", "rg_test"]))
            time.sleep(2)
            asyncio.run(asyncio.wait_for(check(ctx, post, event_log), 35))
            asyncio.run(asyncio.wait_for(adaptive(ctx, post), 25))
            if os.environ.get("RG_TEST_HOST"):
                subprocess.run(["node", "tests/linux_rtc.cjs"], input=password.encode(), check=True, timeout=135)
        finally:
            for proc in procs:
                if proc.poll() is None:
                    proc.kill()
                proc.wait()
