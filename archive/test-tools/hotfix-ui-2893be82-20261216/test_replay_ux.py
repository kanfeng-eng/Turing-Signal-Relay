from pathlib import Path
import hashlib, difflib
here=Path(__file__).resolve().parent
source=here/'candidate/Turing-Signal-Relay/platform-release/server/Platform/wwwroot/js/view-replay.js'
original=Path.home()/'AppData/Local/Temp/tsr-full-src-dqv4flye/full-source-branch/platform-release/server/Platform/wwwroot/js/view-replay.js'
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
assert sha(original).startswith('c9c295df')
base=original.read_text(encoding='utf-8')
js=base
def sub(old,new):
    global js
    assert js.count(old)==1, old
    js=js.replace(old,new)
sub("    const speed = id('view-replay-speed');","""    const speed = id('view-replay-speed');
    const load2d = id('view-replay-load'), open3d = id('own-replay-3d');
    const hint = () => open3d && !open3d.hidden
        ? '查看双方人物请打开 3D 回放（新标签页）；2D 简图只显示位置。'
        : '选择局次后加载 2D 简图，查看双方位置。';
    load2d.textContent = '加载 2D 简图';
    play.textContent = '播放 2D';
    speed?.setAttribute('aria-label', '2D 播放倍速');
    seek.setAttribute('aria-label', '2D 回放进度');
    status.textContent = hint();""")
sub("play.textContent = '暂停'","play.textContent = '暂停 2D'")
sub("play.textContent = '播放'","play.textContent = '播放 2D'")
sub("正在生成观战画面…","正在加载 2D 简图…")
sub("观战画面已载入。","2D 简图已载入。")
sub("回放暂时不可用，请稍后再点“加载回放”。","2D 简图暂时不可用，请稍后重试。")
sub("    const open3d = id('own-replay-3d');\n","")
sub("        .then(conf => { if (conf?.ownReplaySupported === true) { set3dLink(); open3d.hidden = false; } })","""        .then(conf => {
            if (conf?.ownReplaySupported !== true) return;
            const wasHint = status.textContent === hint();
            set3dLink();
            open3d.classList.replace('btn-outline-primary', 'btn-primary');
            open3d.setAttribute('aria-label', '打开 3D 回放，查看双方人物（新标签页）');
            open3d.hidden = false;
            load2d.classList.replace('btn-primary', 'btn-outline-primary');
            if (wasHint) status.textContent = hint();
        })""")
sub("status.textContent = '请选择“加载回放”。';","status.textContent = hint();")
sub("id('view-replay-load').addEventListener","load2d.addEventListener")
out=here/'replay-ux-local';out.mkdir(exist_ok=True)
target=out/'view-replay.js';target.write_bytes(js.encode())
(out/'view-replay.diff').write_bytes(''.join(difflib.unified_diff(base.splitlines(True),js.splitlines(True),fromfile='a/server/Platform/wwwroot/js/view-replay.js',tofile='b/server/Platform/wwwroot/js/view-replay.js')).encode())
print('before',sha(original),original.stat().st_size)
print('after',sha(target),target.stat().st_size)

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
dux=here/'replay-ux-local'
shutil.copyfile(dux/'view-replay.js',fixture/'wwwroot/js/view-replay.js')
assert hashlib.sha256((fixture/'wwwroot/js/view-replay.js').read_bytes()).hexdigest() == hashlib.sha256((dux/'view-replay.js').read_bytes()).hexdigest()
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
        errors=[];page.on('pageerror',lambda e:errors.append(str(e)[:130]))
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
        page.screenshot(path=dux/'official-enabled.png')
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
        page.wait_for_selector('#own-replay-3d',state='visible');page.screenshot(path=dux/'result-before-3d.png')
        for label,width,height in [('desktop',1360,850),('laptop',1024,720),('mobile',390,844)]:
            page.set_viewport_size({'width':width,'height':height})
            page.wait_for_timeout(250)
            link=page.locator('#own-replay-3d')
            link.evaluate("el=>el.scrollIntoView({block:'center'})")
            page.wait_for_timeout(350)
            assert 'btn-primary' in link.get_attribute('class').split()
            assert link.get_attribute('target')=='_blank' and link.get_attribute('rel')=='noopener'
            assert page.locator('#view-replay-load').inner_text()=='加载 2D 简图'
            assert 'btn-outline-primary' in page.locator('#view-replay-load').get_attribute('class').split()
            assert link.evaluate('el=>[...el.parentElement.children].every(x=>x.getBoundingClientRect().x>=0 && x.getBoundingClientRect().right<=innerWidth)')
            assert '3D' in page.locator('#view-replay-status').inner_text()
            print(label,link.evaluate("""el=>[...el.parentElement.children].map(c=>[c.id,c.getBoundingClientRect().x,c.getBoundingClientRect().right,c.getBoundingClientRect().y,c.getBoundingClientRect().height])"""),page.locator('#view-replay-canvas').is_visible(),flush=True)
            page.screenshot(path=dux/('3d-entry-'+label+'.png'))
        page.select_option('#view-replay-game','2')
        assert link.get_attribute('href')=='/observer/index.html?view=own&match='+mid+'&game=2'
        assert page.locator('#own-replay-download').get_attribute('href')=='/api/matches/'+mid+'/own-replay/2/download'
        with context.expect_page() as new:
            link.focus();page.keyboard.press('Enter')
        view=new.value
        view.wait_for_selector('#observer-shell[data-state="loaded"],#observer-shell[data-state="error"]',state='attached',timeout=65000)
        assert view.get_attribute('#observer-shell','data-state')=='loaded'
        assert view.url.endswith('&game=2') and view.evaluate("()=>window.opener===null")
        print('PASS keyboard mobile-width, opener=null, switched to game 2, Unity loaded',flush=True)
        view.close()
        page.select_option('#view-replay-game','1')
        page.set_viewport_size({'width':1360,'height':850})
        page.locator('#view-replay-load').click()
        page.wait_for_selector('#view-replay-canvas:not([hidden])',state='visible',timeout=35000)
        page.locator('#view-replay-load').evaluate("el=>el.parentElement.parentElement.scrollIntoView({block:'start'})")
        page.wait_for_timeout(250);page.screenshot(path=dux/'3d-entry-2d-map.png')
        assert '2D 简图已载入' in page.locator('#view-replay-status').inner_text()
        page.locator('#view-replay-play').click()
        assert '暂停 2D'==page.locator('#view-replay-play').inner_text()
        page.select_option('#view-replay-speed','3');page.wait_for_timeout(1200)
        assert int(page.locator('#view-replay-seek').input_value())>=2 
        page.locator('#view-replay-play').click()
        assert '播放 2D'==page.locator('#view-replay-play').inner_text()
        print('PASS 2D controls',flush=True)
        cfg='**/observer/observer-config.json'
        for mode in ('feature_off','404','network_error'):
            def route(r):
                if mode=='feature_off':return r.fulfill(status=200,json={'ownReplaySupported':False})
                if mode=='404':return r.fulfill(status=404,body='')
                return r.abort()
            page.route(cfg,route);page.reload(wait_until='networkidle')
            assert not link.is_visible() and page.locator('#view-replay-load').is_visible()
            assert 'btn-primary' in page.locator('#view-replay-load').get_attribute('class').split()
            assert '3D' not in page.locator('#view-replay-status').inner_text()
            page.select_option('#view-replay-game','2')
            assert not link.is_visible()
            if mode=='network_error':
                page.locator('#view-replay-load').click()
                page.wait_for_selector('#view-replay-canvas:not([hidden])',state='visible',timeout=35000)
            page.unroute(cfg,route)
            print('PASS fallback',mode,flush=True)
        assert not errors,errors
        print('PASS no JS errors',flush=True)
    finally:browser.close()