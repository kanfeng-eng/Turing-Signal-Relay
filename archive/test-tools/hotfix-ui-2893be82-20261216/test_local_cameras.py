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
        api=url+'/api/matches/'+mid
        for game,side in ((1,0),(2,1)):
            info=context.request.get(api+'/view-replay/'+str(game),timeout=50000)
            print('view-replay',game,info.status,flush=True)
            assert info.status==200
            data=info.json();assert data['ownSide']==side
            redblue={team:{tuple((e['id'],e['x'],e['y'])) for f in data['frames'] for e in f['models'] if e['side']==team} for team in (0,1)}
            assert all(len(p)>10 for p in redblue.values())
            assert all(e['shortLabel'] is None and not e['suppressed'] for f in data['frames'] for e in f['models'] if e['side']!=side)
            ownReplay=context.request.get(api+'/own-replay/'+str(game)+'/download',timeout=50000).json()
            assert all(not f['models'] and all(u[1]==side for u in f['units']) for f in ownReplay['frames'])
            assert context.request.get(api+'/artifacts/replay-'+str(game)).status==403
            assert anon.request.get(api+'/view-replay/'+str(game)).status==401
            print('side, unique red/blue positions',side,[len(p) for p in redblue.values()],'ACL OK',flush=True)
        with context.expect_page() as new:
            page.click('#own-replay-3d')
        view=new.value;view.on('pageerror',lambda e:print('WebGL JS error',str(e)[:100],flush=True))
        view.wait_for_selector('#observer-shell[data-state="loaded"],#observer-shell[data-state="error"]',state='attached',timeout=65000)
        print('3D state',view.locator('#observer-shell').evaluate('el=>({...el.dataset})'),view.locator('#loading-message').inner_text(),flush=True)
        assert view.get_attribute('#observer-shell','data-state')=='loaded'
        view.wait_for_timeout(1100); view.screenshot(path=here/'3d-one.png')
        start=int(view.get_attribute('#observer-shell','data-tick'))
        if view.get_attribute('#observer-shell','data-playing')!='true':
            view.evaluate("""()=>window.postMessage({type:'tsr-observer-command',command:'play'},location.origin)""")
        view.wait_for_timeout(3200);view.screenshot(path=here/'3d-two.png')
        end=int(view.get_attribute('#observer-shell','data-tick'))
        print('3D_PLAYBACK',start,end,flush=True)
        assert end>start
        def cmd(k,n=0):
            view.evaluate("""([k,n])=>window.postMessage({type:'tsr-observer-command',command:k,tick:n},location.origin)""",[k,n])
            view.wait_for_timeout(380)
        cmd('pause');cmd('seek',4500)
        view.screenshot(path=here/'3d-mid.png')
        view.mouse.move(440,420)
        for i in range(13):
            view.mouse.wheel(0,-120);view.wait_for_timeout(100)
        view.wait_for_timeout(400)
        view.screenshot(path=here/'3d-near-mid.png')
        print('CAMERAS',flush=True)
        cmd('seek',100)
        for label,x,y in [('red',1125,502),('blue',1233,402)]:
            view.mouse.move(x,y);view.wait_for_timeout(200);view.mouse.down();view.wait_for_timeout(200);view.mouse.up();view.wait_for_timeout(650)
            view.screenshot(path=here/('3d-near-'+label+'.png'))
        cmd('seek',1300)
        cmd('play')
        for factor,x in [(1,212),(1.5,256),(2,300),(3,344)]:
            view.mouse.move(x,809);view.wait_for_timeout(150);view.mouse.down();view.wait_for_timeout(180);view.mouse.up();view.wait_for_timeout(250)
            start=int(view.get_attribute('#observer-shell','data-tick')); t=time.monotonic()
            view.wait_for_timeout(2400); end=int(view.get_attribute('#observer-shell','data-tick'))
            print('SPEED',factor, 'delta',end-start,'elapsed',round(time.monotonic()-t,2),flush=True)
        cmd('pause')
        view.screenshot(path=here/'3d-speed.png')
    finally:browser.close()
