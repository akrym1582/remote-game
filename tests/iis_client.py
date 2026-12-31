"""Exercise the local IIS site on disposable CI runners."""
import http.client
import json
import os
import secrets
import ssl
import subprocess
import time
from websockets.sync.client import connect

if os.environ.get("GITHUB_ACTIONS") != "true" or os.environ.get("RUNNER_ENVIRONMENT") != "github-hosted":
    raise SystemExit("CI only")
origin = "https://localhost:7543"
ctx = ssl.create_default_context()
host = ["dotnet", "src/Host/bin/Debug/net10.0/Host.dll"]
password = secrets.token_urlsafe(24)
subprocess.run(host + ["password"], input=password.encode(), check=True)
headers = {"Origin": origin, "Content-Type": "application/json"}


def post(route, data):
    conn = http.client.HTTPSConnection("localhost", 7543, context=ctx, timeout=30)
    try:
        conn.request("POST", "/api/" + route, json.dumps(data), headers)
        response = conn.getresponse()
        print(route, response.status)
        if not 200 <= response.status < 300:
            raise RuntimeError(route)
        if route == "login":
            headers["Cookie"] = response.getheader("Set-Cookie").split(";")[0]
        return response.read()
    finally:
        conn.close()


server = subprocess.Popen(host + ["--IisBackend=true", "--Origin=" + origin])
try:
    time.sleep(4)
    post("login", dict(password=password))
    stream = json.loads(post("start", dict(mode="WSS", codec="H264", height=720, fps=30,
                                          min=2, target=4, max=6, auto=True, audio=False, display=0)))
    with connect("wss://localhost:7543/api/ws/video", ssl=ctx, origin=origin, proxy=None,
                 additional_headers={"Cookie": headers["Cookie"]}) as ws:
        ws.send(stream["tickets"]["video"])
    post("logout", {})
finally:
    server.terminate()
    server.wait(timeout=10)
