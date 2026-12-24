from pathlib import Path
import os, socket, tempfile, urllib.request, time, subprocess, contextlib, json, sqlite3, hashlib, shutil, sys, secrets
from playwright.sync_api import sync_playwright
from urllib.parse import urlsplit
here=Path(__file__).resolve().parent
bdir=Path.home()/'AppData/Local/Temp/tsr-full-src-dqv4flye'
exe=bdir/'runtime-win-10.0.16/dotnet.exe'
dll=bdir/'Platform-patched/Platform.dll'
fixture=Path(tempfile.mkdtemp(prefix='tsr-uifixed-'))
www=here/'candidate/Turing-Signal-Relay/platform-release/server/Platform/wwwroot'
assert dll.exists() and exe.exists()
initial=bdir/'full-source-branch/platform-release/server/Platform/wwwroot'
shutil.copytree(initial,fixture/'wwwroot')
login='fixture'+secrets.token_hex(2);pw='Synth1!_'+secrets.token_hex(12)
with contextlib.closing(socket.socket()) as s:
    s.bind(('127.0.0.1',0));url='http://127.0.0.1:'+str(s.getsockname()[1])
env={**{k:v for k,v in os.environ.items() if k.lower()!="officialai__enabled"},'ASPNETCORE_ENVIRONMENT':'Production','TSR_DATA':str(fixture/'db'),'TSR_REPOSITORY':str(fixture),'ASPNETCORE_URLS':url,'Registration__AllowHttp':'true','Dossier__Enabled':'false','TrialCatalog__Enabled':'false','Rematch__Enabled':'false'}
print('fixture',fixture,flush=True)
@contextlib.contextmanager
def server():
    with (fixture/'server.log').open('ab') as log:
        child=subprocess.Popen([str(exe),str(dll)],cwd=fixture,env=env,stdout=log,stderr=subprocess.STDOUT)
        try:
            op=urllib.request.build_opener(urllib.request.ProxyHandler({}))
            for _ in range(65):
                try:
                    if op.open(url+'/health',timeout=1).status==200:break
                except OSError:pass
                if child.poll()!=None:raise RuntimeError('local startup failed')
                time.sleep(.2)
            else:raise RuntimeError('startup timeout')
            yield
        finally:
            child.terminate()
            try:child.wait(timeout=10)
            except subprocess.TimeoutExpired:child.kill();child.wait()

import tarfile
shutil.copytree(www,fixture/'wwwroot',dirs_exist_ok=True)
archive=here.parent/'full-platform-source-20261216/Turing-Signal-Relay-2893be82-linux-complete-offline.tar.gz'
assert hashlib.sha256(archive.read_bytes()).hexdigest()=='4fbdf669315fe2c6a8018cd50f82fba7b0659185673e2bd6033d842863fe3573'
with tarfile.open(archive) as tar:
    for m in tar.getmembers():
        if m.isfile() and m.name.startswith('platform/wwwroot/observer/') and '..' not in m.name:
            output=fixture/m.name.removeprefix('platform/')
            output.parent.mkdir(exist_ok=True,parents=True);output.write_bytes(tar.extractfile(m).read())
synthetic=bdir.parent/'tsr-full-browser-nu_cyb52/data/matches/fixture'
for rel in ('series.result.json','game-1/relay.replay.json','game-2/relay.replay.json'):
    target=fixture/'db/matches/synthetic-demo'/rel;target.parent.mkdir(exist_ok=True,parents=True)
    shutil.copyfile(synthetic/rel,target)
with server(),sync_playwright() as p:
    browser=p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True,args=['--disable-background-networking','--disable-default-apps','--disable-sync','--no-first-run','--enable-unsafe-swiftshader','--use-angle=swiftshader'])
    try:
        context=browser.new_context(viewport={'width':1360,'height':850},locale='zh-CN',service_workers='block')
        context.route('**/*',lambda r:r.continue_() if r.request.url.startswith(url+'/') else r.abort())
        page=context.new_page();page.set_default_timeout(8000)
        page.on('pageerror',lambda e:print('JS error',str(e)[:130],flush=True))
        page.goto(url+'/Register');page.fill('#Username',login);page.fill('#Password',pw);page.fill('#ConfirmPassword',pw);page.fill('#TeamName','回归验证队');page.click('form button[type=submit]')
        page.wait_for_selector('.relay-sidebar',state='attached')
        official='0000000000000000000000000000a1ff'
        own=secrets.token_hex(16);other=secrets.token_hex(16)
        db=fixture/'db/contest.db'
        with sqlite3.connect(db) as c:
            tid,uid=c.execute('select Id,CaptainUserId from Teams').fetchone()
            c.execute('insert into Teams(Id,Disqualified,Name) values (?,0,?)',(official,'官方 AI 练习对手'))
            for sid,eid,name,owner in [(own,tid,'合成己方',uid),(other,official,'NPC',None)]:
                c.execute("insert into Submissions (Id,TeamId,Note,SourceHash,BinaryHash,Compiler,Status,Diagnostic,CreatedUtc,Attempts,DisplayName,Version,UploaderUserId) values (?,?,?,?,?,?,'ready','','2026-12-12 07:45:00',1,?,'1.2.0',?)",(sid,eid,'','1'*64,'2'*64,'synthetic',name,owner))
        page.goto(url+'/Lobby');assert not page.locator('#official-ai-card').count()
        assert context.request.get(url+'/api/official-ai').status==404
        assert not (fixture/'appsettings.Production.json').exists()
        temp=fixture/'appsettings.Production.json.new'; temp.write_text('{"OfficialAi":{"Enabled":true}}',encoding='utf-8')
        start=time.monotonic();temp.replace(fixture/'appsettings.Production.json')
        for _ in range(40):
            res=context.request.get(url+'/api/official-ai')
            if res.status==200:break
            time.sleep(.25)
        print('hot-reload',res.status,'after',round(time.monotonic()-start,2),flush=True)
        assert res.status==200 and res.json()[0]['id']==other
        anon=browser.new_context()
        assert anon.request.get(url+'/api/official-ai').status==401
        assert anon.request.post(url+'/api/official-ai/challenges',data={'ownSubmissionId':own,'opponentId':other,'requestKey':secrets.token_hex(16)}).status==401
        assert context.request.get(url+'/TrialCatalog').status==404 and context.request.get(url+'/Dossier').status==404
        page.reload()
        page.wait_for_selector('#official-ai-form',state='visible')
        page.select_option('#official-ai-own',own);page.select_option('#official-ai-opponent',other)
        page.screenshot(path=here/'official-enabled.png')
        with page.expect_response(lambda r:r.url.endswith('/api/official-ai/challenges')) as answer:
            page.click('#official-ai-form button[type=submit]')
        print('challenge status',answer.value.status,flush=True)
        assert answer.value.status in (200,201,202)
        page.wait_for_url('**/Results?id=*')
        with sqlite3.connect(db) as c:
            match=c.execute('SELECT Id,Kind,Status,TeamASubmissionId,TeamBSubmissionId,InitiatorUserId,SeriesRulesVersion FROM Matches').fetchall()
            assert len(match)==1 and match[0][1:6]==('official-ai','queued',own,other,uid)
            assert c.execute('pragma foreign_key_check').fetchall()==[]
            print('OFFICIAL_CHALLENGE_PASS 1 queued; rules',match[0][6],'no Worker, no matches executed',flush=True)
            mid=match[0][0]
            c.execute("update Matches set Status='completed', ResultDirectory='matches/synthetic-demo' where Id=?",(mid,))
        page.goto(url+'/Results?id='+mid)
        assert page.locator('[data-action=rematch-original]').count()==0
        page.wait_for_selector('#own-replay-3d',state='visible');page.screenshot(path=here/'result-before-3d.png')
        for label,width,height in [('desktop',1360,850),('laptop',1024,720),('mobile',390,844)]:
            page.set_viewport_size({'width':width,'height':height})
            page.wait_for_timeout(250)
            link=page.locator('#own-replay-3d')
            link.evaluate("el=>el.scrollIntoView({block:'center'})")
            page.wait_for_timeout(350)
            print(label,link.evaluate("""el=>[...el.parentElement.children].map(c=>[c.id,c.getBoundingClientRect().x,c.getBoundingClientRect().right,c.getBoundingClientRect().y,c.getBoundingClientRect().height])"""),page.locator('#view-replay-canvas').is_visible(),flush=True)
            page.screenshot(path=here/('3d-entry-'+label+'.png'))
        page.set_viewport_size({'width':1360,'height':850})
        page.locator('#view-replay-load').click()
        page.wait_for_selector('#view-replay-canvas:not([hidden])',state='visible',timeout=35000)
        page.locator('#view-replay-load').evaluate("el=>el.parentElement.parentElement.scrollIntoView({block:'start'})")
        page.wait_for_timeout(250);page.screenshot(path=here/'3d-entry-2d-map.png')
    finally:browser.close()