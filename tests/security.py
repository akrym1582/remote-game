"""Linux Kestrel smoke test. Isolated user data and a per-run localhost CA."""
import http.client
import json
import os
import secrets
import ssl
import subprocess
import tempfile
import time

with tempfile.TemporaryDirectory() as directory:
    env = dict(os.environ, XDG_DATA_HOME=directory, HOME=directory,
               ASPNETCORE_URLS='https://localhost:7443',
               ASPNETCORE_Kestrel__Certificates__Default__Path=directory+'/cert.pem',
               ASPNETCORE_Kestrel__Certificates__Default__KeyPath=directory+'/key.pem')
    subprocess.run(['openssl','req','-x509','-nodes','-newkey','rsa:2048','-days','1',
                    '-subj','/CN=localhost','-addext','subjectAltName=DNS:localhost',
                    '-keyout',directory+'/key.pem','-out',directory+'/cert.pem'],check=True,stderr=subprocess.DEVNULL)
    context = ssl.create_default_context(cafile=directory+'/cert.pem')
    command = ['dotnet','src/Host/bin/Debug/net10.0/Host.dll']
    login = dict(password=secrets.token_urlsafe(22))
    subprocess.run(command+['password'],input=login['password'],text=True,env=env,check=True)
    server = subprocess.Popen(command,env=env)
    origin='https://localhost:7443'
    def request(path,body,status,cookie='',source=origin):
        conn=http.client.HTTPSConnection('localhost',7443,context=context,timeout=4)
        conn.request('POST','/api/'+path,json.dumps(body),{'Content-Type':'application/json','Origin':source,'Cookie':cookie})
        response=conn.getresponse()
        data=response.read()
        assert response.status==status,(path,response.status,status)
        conn.close()
        return response.getheader('Set-Cookie'),data
    try:
        for i in range(80):
            try:
                request('login',login,403,source='https://invalid.test')
                break
            except ConnectionRefusedError:
                time.sleep(.1)
        settings=dict(mode='WSS',codec='AV1',height=720,fps=30,min=2,target=4,max=6,auto=True,audio=True,display=0)
        request('start',settings,401)
        request('login',dict(password='invalid'),401)
        header,_=request('login',login,200)
        assert all(k in header.lower() for k in ('secure','httponly','samesite=strict'))
        token=header.split(';')[0]
        request('login',login,409)
        request('start',dict(settings,max=999),400,token)
        _,data=request('start',settings,200,token)
        assert len(set(json.loads(data)['tickets'].values()))==3
        request('logout',{},200,token)
        request('start',settings,401,token)
        for _ in range(5):
            request('login',dict(password='invalid'),401)
        request('login',login,429)
        print('Kestrel auth, origin, exclusivity, bounds, logout, throttling OK')
    finally:
        server.terminate()
        server.wait(timeout=10)
