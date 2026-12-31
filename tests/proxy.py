"""Run the actual .NET proxy and Host behind separate local HTTPS certificates."""
import base64
import zipfile
import http.client
import json
import os
from pathlib import Path
import secrets
import ssl
import subprocess
import tempfile
import time
import asyncio
from websockets.asyncio.client import connect
from websockets.exceptions import InvalidStatus

ip = os.environ.get("TEST_APP_PRIVATE_IP")
owner = "22222222-1111-1111-1111-111111111111"
auth = {"X-MS-CLIENT-PRINCIPAL-IDP":"aad", "X-MS-CLIENT-PRINCIPAL-ID":owner} if ip else {}
origin = "https://localhost:7543"
with tempfile.TemporaryDirectory() as tmp:
    root = Path(tmp)
    env = dict(os.environ, HOME=tmp, XDG_DATA_HOME=tmp)
    def tls(name):
        cert, key = root / (name + ".pem"), root / (name + ".key")
        subprocess.run(["openssl","req","-x509","-nodes","-newkey","rsa:2048","-days","1",
                        "-subj","/CN=localhost","-addext","subjectAltName=DNS:localhost" + (",IP:"+ip if ip else ""),
                        "-keyout",key,"-out",cert],check=True,stderr=subprocess.DEVNULL)
        return dict(env, ASPNETCORE_Kestrel__Certificates__Default__Path=str(cert),
                    ASPNETCORE_Kestrel__Certificates__Default__KeyPath=str(key))

    host = ["dotnet",str(Path("src/Host/bin/Debug/net10.0/Host.dll").resolve())]
    proxy = ["dotnet",str(Path("src/IisProxy/bin/Debug/net10.0/IisProxy.dll").resolve())]
    login = {"password": secrets.token_urlsafe(24)}
    subprocess.run(host+["password"],env=env,input=login["password"],text=True,check=True,cwd=root)
    backend = dict(tls("backend"), IisBackend="true", Origin=origin)
    frontend = dict(tls("front"), PublicOrigin=origin, ASPNETCORE_URLS=origin+";http://localhost:7544")
    if ip:
        proxy = ["dotnet", str(Path("src/AppService/bin/Debug/net10.0/AppService.dll").resolve())]
        if os.environ.get("TEST_APP_ZIP"):
            with zipfile.ZipFile(os.environ["TEST_APP_ZIP"]) as package:
                package.extractall(root/"site")
            proxy = ["dotnet", str(root/"site/AppService.dll")]
        backend.update(IisBackend="false", ASPNETCORE_URLS=f"https://{ip}:7444")
        frontend.update(OwnerObjectId=owner, BackendIp=ip, WEBSITE_AUTH_ENABLED="True")
    context = ssl.create_default_context(cafile=str(root/"front.pem"))
    (root/"wwwroot").mkdir()
    (root/"wwwroot/index.html").write_text("proxy-test")
    def request(path, status, body=None, **headers):
        conn = http.client.HTTPSConnection("localhost",7543,context=context,timeout=4)
        conn.request("POST" if body else "GET",path,json.dumps(body) if body else None,
                     {"Origin":origin,"Content-Type":"application/json",**auth,**headers})
        r = conn.getresponse()
        data = r.read()
        conn.close()
        assert r.status == status,(path,r.status,status)
        return r.getheader("Set-Cookie"),data

    server = subprocess.Popen(host,env=backend,cwd=root)
    try:
        for name, expected in [("front",502),("backend",200)]:
            subprocess.run(["openssl","x509","-in",root/(name+".pem"),"-outform","DER",
                            "-out",root/"backend.cer"],check=True)
            if ip:
                frontend["BackendCertificate"] = base64.b64encode((root/"backend.cer").read_bytes()).decode()
            app = subprocess.Popen(proxy,env=frontend,cwd=root/"site" if ip and os.environ.get("TEST_APP_ZIP") else root)
            try:
                for i in range(100):
                    try:
                        if ip:
                            request("/vm",503)
                            if expected == 502:
                                request("/api/login",502,login)
                        else:
                            _, data = request("/",expected)
                        break
                    except ConnectionRefusedError:
                        time.sleep(.1)
                else:
                    raise RuntimeError("Proxy unavailable")
                if expected == 502:
                    continue
                if ip:
                    if os.environ.get("TEST_APP_ZIP"):
                        request("/console.html",200)
                        request("/index.html",200)
                        request("/console.html",403,**{"X-MS-CLIENT-PRINCIPAL-ID":"invalid"})
                    request("/vm",403,**{"X-MS-CLIENT-PRINCIPAL-ID":""})
                    request("/vm/start",403,login,Origin="https://other.test")
                    request("/vm/deallocate",400,login)
                    request("/vm/start",503,login,**{"X-RG-Confirm":"start"})
                else:
                    assert data == b"proxy-test"
                request("/",403,Host="other.test")
                plain=http.client.HTTPConnection("localhost",7544)
                plain.request("GET","/",headers={"Host":"localhost:7543","X-Forwarded-Proto":"https"})
                assert plain.getresponse().status==403
                plain.close()
                request("/api/login",403,login,Origin="https://other.test")
                header,_=request("/api/login",200,login,**{"X-Forwarded-Host":"other.test"})
                assert "secure" in header.lower() and "httponly" in header.lower()
                token=header.split(";")[0]
                settings=dict(mode="WSS",codec="H264",height=720,fps=30,min=2,target=4,max=6,auto=True,audio=True,display=0)
                request("/api/start",401,settings)
                _,data=request("/api/start",200,settings,Cookie=token)
                tickets=json.loads(data)["tickets"]
                def ws(role,cookie):
                    return connect("wss://localhost:7543/api/ws/"+role,ssl=ssl.create_default_context(cafile=str(root/"front.pem")),origin=origin,
                                   proxy=None,additional_headers={"Cookie":cookie,**auth},close_timeout=1)
                async def upgrades():
                    try:
                        async with ws("video",""):
                            raise AssertionError("anonymous WS")
                    except InvalidStatus as error:
                        assert error.response.status_code==401
                    async with ws("control",token) as control, ws("video",token) as video, ws("audio",token) as audio:
                        for role, socket in [("control",control),("video",video),("audio",audio)]:
                            await socket.send(tickets[role])
                        # Linux must refuse capture after all three authenticated upgrades.
                        assert "Windows" in json.loads(await asyncio.wait_for(control.recv(),5))["error"]
                asyncio.run(upgrades())
                request("/api/logout",200,{"logout":True},Cookie=token)
                request("/api/start",401,settings,Cookie=token)
                print("HTTPS, pinning, Host, Origin, cookie, WSS x3 and logout OK")
            finally:
                app.terminate()
                app.wait(timeout=10)
    finally:
        server.terminate()
        server.wait(timeout=10)
