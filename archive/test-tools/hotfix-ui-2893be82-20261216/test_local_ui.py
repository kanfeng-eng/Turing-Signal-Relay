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
env={**os.environ,'ASPNETCORE_ENVIRONMENT':'Production','TSR_DATA':str(fixture/'db'),'TSR_REPOSITORY':str(fixture),'ASPNETCORE_URLS':url,'Registration__AllowHttp':'true','OfficialAi__Enabled':'true','Dossier__Enabled':'false','TrialCatalog__Enabled':'false','Rematch__Enabled':'false'}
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
with sync_playwright() as p:
    browser=p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True,args=['--disable-background-networking','--disable-default-apps','--disable-sync','--no-first-run'])
    try:
        for stage in ('before','after'):
            if stage=='after':shutil.copytree(www,fixture/'wwwroot',dirs_exist_ok=True)
            with server():
                context=browser.new_context(viewport={'width':1440,'height':950},locale='zh-CN',service_workers='block')
                context.route('**/*',lambda r:r.continue_() if r.request.url.startswith(url+'/') else r.abort())
                page=context.new_page();page.set_default_timeout(5000)
                bad=set();exceptions=[]
                page.on('response',lambda r: bad.add((r.status,urlsplit(r.url).path)) if r.status>=400 else None)
                page.on('pageerror',lambda e:exceptions.append(str(e)[:100]))
                page.goto(url+'/Login');page.wait_for_timeout(160)
                page.screenshot(path=here/(stage+'-login.png'))
                if stage=='before':
                    page.goto(url+'/Register');page.fill('#Username',login);page.fill('#Password',pw);page.fill('#ConfirmPassword',pw);page.fill('#TeamName','回归验证队');page.click('form button[type=submit]')
                else:
                    page.fill('#Username',login);page.fill('#Password',pw);page.click('form button[type=submit]')
                page.wait_for_selector('.relay-sidebar',state='attached')
                for path in ('/','/Lobby','/History','/Results','/AiVersions'):
                    page.goto(url+path);page.wait_for_timeout(180)
                    shape=page.evaluate("""()=>({close:getComputedStyle(document.querySelector('.sidebar-close')).display,overflow:document.documentElement.scrollWidth>window.innerWidth,sidebar:document.querySelector('.relay-sidebar').getBoundingClientRect().width,official:!!document.querySelector('#official-ai-card'),icons:document.querySelector('.relay-nav svg').getBBox().width})""")
                    if path in ('/','/Lobby'):page.screenshot(path=here/(stage+'-'+(path.strip('/') or 'index')+'.png'))
                    print(stage,path,shape,flush=True)
                    if stage=='after':
                        assert shape['close']=='none' and shape['icons']>0 and not shape['overflow']
                        if path=='/Lobby':assert shape['official']
                print('network',stage,sorted(bad),'js_errors',exceptions,flush=True)
                if stage=='after':
                    assert not bad and not exceptions
                    page.goto(url+'/Lobby')
                    page.set_viewport_size({'width':390,'height':844})
                    page.click('[data-action=toggle-nav]');page.wait_for_timeout(320)
                    assert page.get_attribute('[data-action=toggle-nav]','aria-expanded')=='true'
                    assert page.is_visible('.sidebar-close')
                    page.screenshot(path=here/'after-lobby-mobile.png')
                    page.click('.sidebar-close')
                    assert page.get_attribute('[data-action=toggle-nav]','aria-expanded')=='false'
                    print('MOBILE_NAV_PASS',flush=True)
                    for line in (here/'static-only.sha256').read_text().splitlines():
                        sha,rel=line.split('  ')
                        if rel.endswith('/LICENSE'):continue
                        response=context.request.get(url+'/'+rel)
                        assert response.status==200 and hashlib.sha256(response.body()).hexdigest()==sha,rel
                        expected={'.js':'javascript','.css':'text/css','.svg':'image/svg+xml','.json':'application/json'}[Path(rel).suffix]
                        assert expected in response.headers['content-type'],rel
                    print('STATIC_WEB_PASS',flush=True)
                context.close()
    finally:browser.close()
