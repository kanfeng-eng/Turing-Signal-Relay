"""Real production-shell/browser tests, with only same-origin synthetic fixtures."""
from pathlib import Path
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlsplit
from functools import partial
import gzip, hashlib, json, math, mimetypes, os, threading, sys, time
from playwright.sync_api import sync_playwright

base=Path(__file__).resolve().parent; repo=base/'源码'; stage=base/'产物'
dist=repo/'apps/web/dist'; observer=stage/'observer'; screenshots=base/'验收截图'
screenshots.mkdir(exist_ok=True)
assert (dist/'index.html').is_file() and (observer/'monitor-20261219.js').is_file()
def load(p):return json.loads(p.read_text('utf-8-sig'))
blob=gzip.decompress((repo/'observer/Assets/Game/Resources/ObserverDemo.bytes').read_bytes())
recording=json.loads(blob)
rows=[''.join(str(n) for n in recording['frames'][0]['terrain'][i:i+96]) for i in range(0,9216,96)]
data=[]
for f in recording['frames'][::10]:
    # Synthetic replay uses only already-visible entities, not visibility expansion.
    models=[{**e,'shortLabel':e.get('label','')} for e in f['entities'] if e['side']==0 or (e['visibleToMask'] & 1)]
    data.append(dict(tick=f['tick'],scores=f['scoreHalfPoints'],models=models,units=[[e['id'],e['side'],int(e['x']),int(e['y'])] for e in models]))
own=dict(type='tsr-view-replay-v1',ownSide=0,width=96,height=96,terrain=rows,frames=data)
mid='synthetic-match'; view=f'/api/matches/{mid}/view-replay/1'
csp_spa="default-src 'self'; style-src 'self'; script-src 'self'; frame-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'"
csp_observer="default-src 'self'; style-src 'self'; script-src 'self' 'wasm-unsafe-eval'; worker-src 'self' blob:; img-src 'self' data: blob:; connect-src 'self'; frame-ancestors 'self'; base-uri 'self'; form-action 'self'"
args=sys.argv[1:]
public_requests=[]
detail={'match':{'id':mid,'teamAName':'红队演示','teamBName':'蓝队演示','teamAId':'team-a','teamBId':'team-b','kind':'practice','status':'completed','createdUtc':'2026-12-19T00:00:00Z','teamAVersionLabel':'A-示例','teamBVersionLabel':'B-示例'},'rounds':[{'game':1,'ownSide':0,'redSeat':'A','blueSeat':'B','redVersionLabel':'A-示例','blueVersionLabel':'B-示例','viewReplayUrl':view}], 'result':{'games':[{'scoreHalfPoints':[30,22]}],'totalScoreHalfPoints':[30,22]}}
files={ '/observer/'+p.relative_to(observer).as_posix():p for p in observer.rglob('*') if p.is_file() }
files.update({ '/'+p.relative_to(dist).as_posix():p for p in dist.rglob('*') if p.is_file() })
class Handler(BaseHTTPRequestHandler):
 def log_message(self,*a):pass
 def do_GET(self):
    p=urlsplit(self.path).path; public_requests.append(p); encoding=False; n=200
    if p=='/api/session':payload={'username':'synthetic-test','teamId':'team-a','isJudge':False,'teamName':'演示红队'}
    elif p==f'/api/matches/{mid}':payload=detail
    elif p==view:payload=own
    elif p=='/api/matches/synthetic-full/artifacts/replay-1':out,mime=blob,'application/json'; payload=None
    elif p=='/api/lobby/eligibility':payload={'rematchEnabled':False}
    elif p=='/api/matches/synthetic-denied/view-replay/1':payload={};n=403
    elif p.startswith('/api/'):payload={};n=404
    else:
        payload=None
        if p=='/favicon.ico': self.send_response(204);self.end_headers();return
        if p in ('/','/Results','/matches/'+mid): f=dist/'index.html'
        elif p in files:f=files[p]
        else:self.send_error(404);return
        out=f.read_bytes();name=f.name
        if name.endswith('.gz'):encoding=True;name=name[:-3]
        mime='application/wasm' if name.endswith('.wasm') else 'application/javascript' if name.endswith('.js') else 'text/css' if name.endswith('.css') else mimetypes.guess_type(name)[0] or 'application/octet-stream'
    if payload is not None:out=json.dumps(payload,ensure_ascii=False).encode();mime='application/json'
    self.send_response(n)
    self.send_header('Content-Type',mime)
    self.send_header('Content-Length',str(len(out)))
    self.send_header('Content-Security-Policy',csp_observer if p.startswith('/observer/') else csp_spa)
    self.send_header('X-Content-Type-Options','nosniff')
    if encoding:self.send_header('Content-Encoding','gzip')
    self.end_headers()
    try:self.wfile.write(out)
    except (ConnectionResetError,BrokenPipeError):pass
srv=ThreadingHTTPServer(('127.0.0.1',0),Handler);threading.Thread(target=srv.serve_forever,daemon=True).start()
origin=f'http://127.0.0.1:{srv.server_address[1]}'
results=[]
edge=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
def canvas_dims(target, selector, webgl=False):
    r=target.locator(selector).evaluate("""(c,webgl)=>{const gl=webgl?c.getContext('webgl2'):null; const b=c.getBoundingClientRect(); return {dpr:devicePixelRatio,scale:visualViewport?.scale||1, css:[b.width,b.height], backing:[c.width,c.height], gpu:gl?[gl.drawingBufferWidth,gl.drawingBufferHeight]:null}}""",webgl)
    assert all(v>0 for v in r['css']+r['backing']),r
    if webgl:assert r['gpu']==r['backing'], r
    return r
def wait(target, js, timeout=16000):
    stop=time.monotonic()+timeout/1000
    while time.monotonic()<stop:
        if target.evaluate(js):return
        target.wait_for_timeout(80) if hasattr(target,'wait_for_timeout') else time.sleep(.08)
    raise TimeoutError(js)
def screenshot(page,name):
    p=screenshots/(name+'.png')
    page.screenshot(path=str(p),timeout=19000)
    return str(p.relative_to(base))
def assert_sharp(target):
    return target.locator('#unity-canvas').evaluate("(c)=>{const b=c.getBoundingClientRect();return c.width/b.width}")
def unique_log(page):
    messages=[];errors=[]
    page.on('pageerror',lambda e:errors.append(str(e)))
    page.on('console',lambda m:messages.append(m.text) if ('Content Security Policy' in m.text or 'violates' in m.text or m.type=='error') else None)
    return messages,errors
try:
 with sync_playwright() as pw:
  browser=pw.chromium.launch(executable_path=edge,headless=True,args=['--enable-unsafe-swiftshader'])
  if not args or '2d' in args:
    ctx=browser.new_context(viewport={'width':1440,'height':900},device_scale_factor=1)
    page=ctx.new_page(); msgs,errs=unique_log(page)
    page.goto(origin+'/Results?id='+mid+'&game=1')
    page.get_by_test_id('open-2d').click(timeout=10000)
    can=page.get_by_test_id('replay-2d-canvas')
    can.wait_for()
    wait(page, "document.querySelector('[data-testid=replay-2d-canvas]').width===Math.floor(document.querySelector('[data-testid=replay-2d-canvas]').getBoundingClientRect().width)")
    dims=canvas_dims(page,'[data-testid=replay-2d-canvas]')
    can.scroll_into_view_if_needed(); normal=screenshot(page,'2D-正常')
    page.get_by_role('button',name='放大地图').click();page.get_by_role('button',name='放大地图').click()
    assert '2.0×' in page.locator('.flat-fps-pill').inner_text()
    page.get_by_role('button',name='全屏',exact=True).click()
    wait(page, "document.fullscreenElement?.dataset.testid==='replay-2d'")
    wait(page, "document.querySelector('[data-testid=replay-2d-canvas]').width===Math.floor(document.querySelector('[data-testid=replay-2d-canvas]').getBoundingClientRect().width)")
    full=screenshot(page,'2D-放大和全屏'); frame=canvas_dims(page,'[data-testid=replay-2d-canvas]')
    page.get_by_role('button',name='退出全屏',exact=True).click()
    wait(page, "!document.fullscreenElement")
    # Standard unsupported/rejected branch, not bypassing browser security.
    page.get_by_test_id('replay-2d').evaluate("el=>{el.requestFullscreen=()=>Promise.reject(new DOMException('QA denied','NotAllowedError'))}")
    page.get_by_role('button',name='全屏',exact=True).click()
    page.locator('.flat-replay[data-fullscreen=focus]').wait_for()
    page.keyboard.press('Escape')
    page.locator('.flat-replay[data-fullscreen=off]').wait_for()
    page.get_by_role('button',name='播放',exact=True).click(); page.get_by_role('button',name='暂停',exact=True).wait_for();page.get_by_role('button',name='暂停',exact=True).click()
    assert not msgs and not errs, (msgs,errs)
    results.append(dict(case='React 2D normal, camera x2, native fullscreen exit, rejection fallback Escape, playback',dimensions=dims,fullscreen=frame,images=[normal,full]));ctx.close()

  if not args or '3d' in args:
    ctx=browser.new_context(viewport={'width':1440,'height':900},device_scale_factor=2)
    page=ctx.new_page(); msgs,errs=unique_log(page)
    rr=page.goto(origin+'/matches/'+mid+'?game=1')
    assert rr.headers['content-security-policy']==csp_spa
    page.get_by_test_id('open-3d').click(timeout=12000)
    frame=page.frame_locator('[data-testid=observer-frame]')
    tag=frame.locator("#observer-shell[data-state=loaded]")
    tag.wait_for(timeout=130000)
    ff=next(f for f in page.frames if '/observer/index.html' in f.url)
    assert 'view=own&match='+mid in ff.url, ff.url
    wait(ff, """()=>{const c=document.querySelector('#unity-canvas'); const b=c.getBoundingClientRect();return c.width/b.width>1.7}""")
    normal=canvas_dims(ff,'#unity-canvas',True)
    tag.scroll_into_view_if_needed(); img=screenshot(page,'3D-嵌入-DPR2')
    ff.evaluate("window.parent.postMessage({type:'test-ignored'},location.origin)")
    page.evaluate("document.querySelector('[data-testid=observer-frame]').contentWindow.postMessage({type:'tsr-observer-command',command:'seek',tick:120},location.origin)")
    wait(ff, "document.querySelector('#observer-shell').dataset.tick==='120'")
    assert ff.locator('#session-clock').inner_text().startswith('00:12')
    button=frame.get_by_role('button',name='全屏',exact=True)
    button.click()
    wait(ff, "document.fullscreenElement?.id==='observer-shell' && document.querySelector('#observer-shell').dataset.fullscreen==='native'",timeout=8000)
    wait(ff, """()=>{const c=document.querySelector('#unity-canvas');return c.getContext('webgl2').drawingBufferWidth===c.width&&c.width/c.getBoundingClientRect().width>1.7}""")
    full=canvas_dims(ff,'#unity-canvas',True)
    fullimg=screenshot(page,'3D-原生全屏-DPR2')
    frame.get_by_role('button',name='退出全屏').click()
    wait(ff, "!document.fullscreenElement && document.querySelector('#observer-shell').dataset.fullscreen==='off'")
    button.click()
    wait(ff, "document.fullscreenElement?.id==='observer-shell'")
    page.keyboard.press('Escape')
    wait(ff, "!document.fullscreenElement",timeout=12000)
    ff.locator('#observer-shell').evaluate("el=>{el.requestFullscreen=()=>Promise.reject(new DOMException('QA denied','NotAllowedError'))}")
    button.click()
    page.locator('.viewer-focus-3d').wait_for()
    full_rect=page.locator('.viewer-focus-3d').bounding_box()
    assert full_rect and abs(full_rect['width']-1440)<3 and abs(full_rect['height']-900)<3,full_rect
    fallback=screenshot(page,'3D-放大回退')
    frame.get_by_role('button',name='退出放大').click()
    page.locator('.viewer-focus-3d').wait_for(state='detached')
    button.click()
    frame.get_by_role('button',name='退出放大').press('Escape')
    page.locator('.viewer-focus-3d').wait_for(state='detached')
    assert not msgs and not errs, (msgs,errs)
    results.append(dict(case='React to true Unity own replay; native fullscreen button & Escape; iframe fallback top-level and exit; correct real WebGL dimensions',normal=normal,fullscreen=full,images=[img,fullimg,fallback]));ctx.close()

  if not args or 'full' in args:
    ctx=browser.new_context(viewport={'width':1180,'height':780},device_scale_factor=1)
    page=ctx.new_page();msgs,errs=unique_log(page)
    page.goto(origin+'/observer/index.html?match=synthetic-full&game=1')
    page.locator("#observer-shell[data-state=loaded]").wait_for(timeout=130000)
    wait(page, """()=>{const c=document.querySelector('#unity-canvas');return c.getContext('webgl2').drawingBufferWidth===c.width}""")
    d0=canvas_dims(page,'#unity-canvas',True)
    cdp=ctx.new_cdp_session(page);cdp.send('Emulation.setPageScaleFactor',{'pageScaleFactor':1.25})
    wait(page, """()=>{const c=document.querySelector('#unity-canvas');return visualViewport.scale>=1.24&&c.width/c.getBoundingClientRect().width>1.24&&c.getContext('webgl2').drawingBufferWidth===c.width}""")
    d1=canvas_dims(page,'#unity-canvas',True); scaled=screenshot(page,'3D-独立完整-页面放大125')
    cdp.send('Emulation.setPageScaleFactor',{'pageScaleFactor':1})
    assert '完整回放' in page.locator('#scope-label').inner_text()
    assert not msgs and not errs,(msgs,errs)
    results.append(dict(case='standalone real full replay; browser page scale 125% increases drawing buffer dynamically',base=d0,zoom=d1,images=[scaled]))
    page.goto(origin+'/observer/index.html?view=own&match=synthetic-denied&game=1')
    page.locator('#observer-shell[data-state=error]').wait_for()
    assert '权限' in page.locator('#loading-message').inner_text()
    results.append(dict(case='403 denied own replay remains denied; no full-replay fallback'));ctx.close()
  version=browser.version; browser.close()
finally:srv.shutdown();srv.server_close()
summary=dict(edge=version,csp={'spa':csp_spa,'observer':csp_observer},actualProvisionalRoute='/matches/'+mid,scope='Synthetic HTTP fixtures only; loaded real React build and exact 5b022cf Unity WebGL compiled resources.',results=results,observedApi=sorted(set(p for p in public_requests if p.startswith('/api/'))))
(base/('验收-'+('-'.join(args) or '全套')+'.json')).write_text(json.dumps(summary,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps(summary,ensure_ascii=False,indent=2))
