from pathlib import Path
from cryptography import x509
from cryptography.hazmat.primitives.asymmetric import rsa
from cryptography.hazmat.primitives import hashes,serialization
from cryptography.hazmat.primitives.serialization import pkcs12
from cryptography.x509.oid import NameOID
from datetime import datetime, timedelta, timezone
from ipaddress import ip_address
import contextlib, socket, tempfile, os, json, sys, subprocess, shutil, time, sqlite3, secrets
import requests
from bs4 import BeautifulSoup
here=Path(__file__).resolve().parent
base=Path.home()/'AppData/Local/Temp/tsr-full-src-dqv4flye'
exe=base/'runtime-win-10.0.16/dotnet.exe'
dll=base/'Platform-patched/Platform.dll'
historical=json.loads((here.parent.parent/'deploy/tsr-registration-http.json').read_text(encoding='utf-8-sig'))
assert historical=={'Registration':{'AllowHttp':True}}
def url(kind):
    with contextlib.closing(socket.socket()) as s:
        s.bind(('127.0.0.1',0));return kind+'://127.0.0.1:'+str(s.getsockname()[1])
http=url("http");https=url("https")
with tempfile.TemporaryDirectory(prefix="tsr-registration-local-") as d:
    fixture=Path(d)
    key=rsa.generate_private_key(public_exponent=65537,key_size=2048)
    now=datetime.now(timezone.utc)
    name=x509.Name([x509.NameAttribute(NameOID.COMMON_NAME,'TSR local fixture only')])
    cert=x509.CertificateBuilder().subject_name(name).issuer_name(name).public_key(key.public_key()).serial_number(x509.random_serial_number()).not_valid_before(now-timedelta(minutes=1)).not_valid_after(now+timedelta(minutes=30)).add_extension(x509.SubjectAlternativeName([x509.IPAddress(ip_address('127.0.0.1'))]),critical=False).add_extension(x509.BasicConstraints(ca=True,path_length=0),critical=True).sign(key,hashes.SHA256())
    passphrase=secrets.token_urlsafe(30)
    (fixture/'loopback.pfx').write_bytes(pkcs12.serialize_key_and_certificates(b'local',key,cert,None,serialization.BestAvailableEncryption(passphrase.encode())))
    (fixture/'loopback.pem').write_bytes(cert.public_bytes(serialization.Encoding.PEM))
    shutil.copytree(here/'candidate/Turing-Signal-Relay/platform-release/server/Platform/wwwroot',fixture/'wwwroot')
    config=fixture/'appsettings.Production.json'
    approved={'OfficialAi':{'Enabled':True}}
    config.write_text(json.dumps(approved),encoding='utf-8')
    env={**{k:v for k,v in os.environ.items() if not k.lower().startswith(('officialai__','registration__','kestrel__','tsr_'))},'ASPNETCORE_ENVIRONMENT':'Production','DOTNET_ENVIRONMENT':'Production','TSR_DATA':str(fixture/'db'),'TSR_REPOSITORY':str(fixture),'ASPNETCORE_URLS':http+';'+https,'Kestrel__Certificates__Default__Path':str(fixture/'loopback.pfx'),'Kestrel__Certificates__Default__Password':passphrase}
    def session():
        s=requests.Session();s.trust_env=False;s.verify=str(fixture/'loopback.pem');return s
    def read(s,base,path='/Register'):
        response=s.get(base+path,allow_redirects=False,timeout=8)
        assert response.status_code==200,(path,response.status_code)
        return BeautifulSoup(response.content,'html.parser')
    def token(page):
        return page.select_one('[name="__RequestVerificationToken"]')['value']
    def post(s,page,data,path='/Register',base=http):
        return s.post(base+path,data={**data,'__RequestVerificationToken':token(page)},allow_redirects=False,timeout=10)
    def set_registration(enabled,reader):
        tmp=fixture/'appsettings.pending'
        payload=json.loads(config.read_text(encoding='utf-8'))
        if enabled:payload.update(historical)
        else:payload.pop('Registration',None)
        assert payload.get("OfficialAi")==approved["OfficialAi"]
        tmp.write_text(json.dumps(payload),encoding='utf-8')
        start=time.monotonic();tmp.replace(config)
        for _ in range(50):
            view=read(reader,http)
            if bool(view.select_one('#Username'))==enabled:
                print('HTTP Registration',enabled,'hot-change',round(time.monotonic()-start,2),'s',flush=True);return view
            time.sleep(.2)
        raise RuntimeError("Hot change timeout")
    with (fixture/'test.log').open('ab') as log:
        p=subprocess.Popen([exe,dll],cwd=fixture,env=env,stdout=log,stderr=subprocess.STDOUT)
        try:
            s=session();s2=session();s3=session()
            for _ in range(100):
                if p.poll()!=None:raise RuntimeError('Synthetic server failed to launch')
                try:
                    if s.get(http+'/health',timeout=.5).status_code==200:break
                except requests.RequestException:pass
                time.sleep(.2)
            else:raise RuntimeError('local server startup timeout')
            before=read(s,http);tls=read(s2,https)
            assert before.select_one('.transport-note') and not before.select_one('#Username')
            assert tls.select_one('#Username') and not tls.select_one('.transport-note')
            assert read(s,http,'/Login').select_one('a[href="/Register"]')
            print("BEFORE HTTP blocked, actual local TLS form visible, login link visible",flush=True)
            enabledPage=set_registration(True,s)
            assert enabledPage.select_one('#TeamName') and not enabledPage.select_one('.transport-note')
            fresh=read(s3,http)
            pw='TestOnly@'+secrets.token_urlsafe(16)+'3b'
            user='local'+secrets.token_hex(6)
            data={'Username':user,'Password':pw,'ConfirmPassword':pw,'TeamName':''}
            created=post(s,enabledPage,data)
            assert created.status_code==302,(created.status_code,created.headers.get('Location'))
            assert read(s,http,'/Team').select_one('#create-team-section')
            assert s.get(http+'/api/official-ai',timeout=8).status_code==200
            assert s.get(http+'/Judge',allow_redirects=False,timeout=8).status_code==403
            assert s.get(http+'/TrialCatalog',allow_redirects=False,timeout=8).status_code==404
            assert s.get(http+'/Dossier',allow_redirects=False,timeout=8).status_code==404
            print('HTTP synthetic registration + auto-login passed; old OfficialAi 200; Judge 403; Trial and Dossier 404',flush=True)
            set_registration(False,s3)
            assert not read(s,http,'/Team').select_one('#create-team-section')
            assert post(s3,fresh,{**data,'Username':'blocked'+secrets.token_hex(4)}).status_code==403
            assert read(s2,https).select_one('#Username')
            print('HTTP blocked valid-token POST 403, HTTP team creation hidden, TLS still available',flush=True)
            set_registration(True,s3)
            team=read(s,http,'/Team')
            form=team.select_one('#create-team-section form')
            result=post(s,form,{'TeamName':'合成队伍'},form['action'])
            assert result.status_code==302,result.status_code
            assert not read(s,http,'/Team').select_one('#create-team-section')
            assert post(s3,read(s3,http),{**data,'Username':'local'+secrets.token_hex(6),'TeamName':'注册同步建队'}).status_code==302
            s4=session()
            assert post(s4,read(s4,http,'/Login'),{'Username':user,'Password':pw},'/Login').status_code==302
            assert s4.get(http+'/api/official-ai',timeout=8).status_code==200
            print('Deferred + immediate team creation and re-login passed',flush=True)
            s5=session();form=read(s5,http)
            assert s5.post(http+'/Register',data=data,allow_redirects=False,timeout=8).status_code==400
            duplicate=post(s5,form,data)
            assert duplicate.status_code==200 and BeautifulSoup(duplicate.content,'html.parser').select_one('[role="alert"]')
            weak=post(s5,form,{**data,'Username':'weak'+secrets.token_hex(3),'Password':'a'*13,'ConfirmPassword':'a'*13})
            assert weak.status_code==200 and BeautifulSoup(weak.content,'html.parser').select_one('[role="alert"]')
            limit=post(s5,form,data)
            assert limit.status_code==429 and int(limit.headers['Retry-After'])>0
            assert read(s5,http).select_one('#Username')
            with contextlib.closing(sqlite3.connect(fixture/'db/contest.db')) as c:
                assert c.execute('select count(*) from AspNetUsers').fetchone()[0]==2
                assert c.execute('select count(*) from Teams t join AspNetUsers u on t.CaptainUserId=u.Id and u.TeamId=t.Id').fetchone()[0]==2
                assert c.execute('select count(*) from Matches').fetchone()[0]==0
                assert c.execute('pragma foreign_key_check').fetchall()==[]
            assert p.poll()==None
            print('PASS same process: valid registration, duplicates and weak passwords rejected, no token 400, seventh POST 429 with retry; 2 fixture users and 2 captains; 0 matches',flush=True)
        finally:
            p.terminate();p.wait(timeout=12)
