"""Synthetic WSS round trips on an isolated Linux test machine. No Azure calls."""
import asyncio
import base64
import math
import os
from pathlib import Path
import ssl
import statistics
import subprocess
import tempfile
import zipfile
from websockets.asyncio.client import connect
from websockets.asyncio.server import serve

ip = os.environ["TEST_APP_PRIVATE_IP"]
origin = "https://localhost:7543"
owner = "22222222-1111-1111-1111-111111111111"
headers = {"X-MS-CLIENT-PRINCIPAL-IDP":"aad", "X-MS-CLIENT-PRINCIPAL-ID":owner,
           "Cookie":"AppServiceAuthSession=fake; __Host-rg=test", "Authorization":"Bearer fake"}


async def echo(ws):
    if ws.request.headers.get("Cookie") != "__Host-rg=test" or any(
            name in ws.request.headers for name in ["Authorization", "X-MS-CLIENT-PRINCIPAL-ID"]):
        await ws.close(1008)
        return
    async for data in ws:
        await ws.send(data)


async def relay(reader, writer, upstream, ms):
    other, target = await asyncio.open_connection(*upstream)
    async def copy(r, w):
        try:
            while data := await r.read(65536):
                if ms:
                    await asyncio.sleep(ms / 2000)
                w.write(data)
                await w.drain()
        except ConnectionError:
            pass
        finally:
            w.close()
    await asyncio.gather(copy(reader, target), copy(other, writer))


async def measure(front, ms, ctx):
    upstream = ("127.0.0.1", 7543) if front else (ip, 7444)
    server = await asyncio.start_server(lambda r,w: relay(r,w,upstream,ms), "127.0.0.1", 0)
    port = server.sockets[0].getsockname()[1]
    async with server, connect(f"wss://localhost:{upstream[1]}/api/ws/control", host="127.0.0.1", port=port, ssl=ctx, origin=origin,
                              additional_headers=headers if front else {"Cookie":"__Host-rg=test"},
                              compression=None, ping_interval=None, proxy=None, close_timeout=1) as ws:
        samples = []
        clock = asyncio.get_running_loop().time
        for i in range(110):
            payload = i.to_bytes(32,"little")
            start = clock()
            await ws.send(payload)
            assert await asyncio.wait_for(ws.recv(),3) == payload
            samples.append((clock()-start)*1000)
        values = sorted(samples[10:])
        print(ms, "proxy" if front else "direct", len(values),
              round(statistics.median(values),3), round(values[math.ceil(.95*len(values))-1],3), flush=True)


async def run(root):
    with zipfile.ZipFile("artifacts/remote-game-appservice.zip") as package:
        package.extractall(root)
    for name in ["front","back"]:
        subprocess.run(["openssl","req","-x509","-nodes","-newkey","rsa:2048","-days","1",
                        "-subj","/CN=localhost","-addext",f"subjectAltName=DNS:localhost,IP:{ip}",
                        "-keyout",name+".key","-out",name+".pem"],cwd=root,check=True,stderr=subprocess.DEVNULL)
    der = ssl.PEM_cert_to_DER_cert((root/"back.pem").read_text())
    env = dict(os.environ, PublicOrigin=origin, OwnerObjectId=owner, WEBSITE_AUTH_ENABLED="True",
               BackendIp=ip, BackendCertificate=base64.b64encode(der).decode(), ASPNETCORE_URLS=origin,
               ASPNETCORE_Kestrel__Certificates__Default__Path=str(root/"front.pem"),
               ASPNETCORE_Kestrel__Certificates__Default__KeyPath=str(root/"front.key"))
    tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    tls.load_cert_chain(root/"back.pem", root/"back.key")
    async with serve(echo, ip, 7444, ssl=tls, compression=None):
        app = subprocess.Popen(["dotnet","AppService.dll"],env=env,cwd=root)
        try:
            await asyncio.sleep(2)
            print("added_RTT_ms route n median_ms p95_ms")
            for ms in [0,20,50,100]:
                for front in [False,True]:
                    ctx = ssl.create_default_context(cafile=str(root/("front.pem" if front else "back.pem")))
                    await measure(front,ms,ctx)
        finally:
            app.terminate()
            app.wait(timeout=10)


with tempfile.TemporaryDirectory() as temp:
    asyncio.run(run(Path(temp)))
