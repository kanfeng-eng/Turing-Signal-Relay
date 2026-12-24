"""Exact-target WebGL smoke. Synthetic fixtures only; no database/network services."""
import json, gzip, hashlib, threading, mimetypes, sys, os
from pathlib import Path
from http.server import ThreadingHTTPServer, BaseHTTPRequestHandler
from urllib.parse import urlsplit
from playwright.sync_api import sync_playwright
base=Path(__file__).resolve().parent
site=base/'WebGL'/'observer'; repo=base/'源码'
full=gzip.decompress((repo/'observer/Assets/Game/Resources/ObserverDemo.bytes').read_bytes())
rows=json.loads((repo/'fixtures/world/map-v1.json').read_text(encoding='utf-8-sig'))['rows']
own=json.dumps(dict(type='tsr-view-replay-v1',ownSide=0,width=96,height=96,terrain=rows,frames=[dict(tick=t,scores=[0,0],models=[]) for t in range(0,151,10)])).encode()
resources={ '/observer/'+p.relative_to(site).as_posix():p for p in site.rglob('*') if p.is_file() }
assert '/observer/index.html' in resources
requests=[]
class H(BaseHTTPRequestHandler):
    def do_GET(self):
        path=urlsplit(self.path).path
        requests.append(path)
        enc=False
        if path=='/api/matches/synthetic-own/view-replay/1': blob,mime=own,'application/json'
        elif path=='/api/matches/synthetic-demo/artifacts/replay-1':blob,mime=full,'application/json'
        elif path in resources:
            f=resources[path]; blob=f.read_bytes(); name=f.name
            if name.endswith('.gz'): enc=True; name=name[:-3]
            mime='application/wasm' if name.endswith('.wasm') else ('application/javascript' if name.endswith('.js') else mimetypes.guess_type(name)[0] or 'application/octet-stream')
        elif path=='/favicon.ico':self.send_response(204);self.end_headers();return
        else:self.send_error(404);return
        self.send_response(200); self.send_header('Content-Type',mime);self.send_header('Content-Length',str(len(blob)))
        if enc:self.send_header('Content-Encoding','gzip')
        self.end_headers();self.wfile.write(blob)
    def log_message(self,*a):pass
s=ThreadingHTTPServer(('127.0.0.1',0),H)
threading.Thread(target=s.serve_forever,daemon=True).start(); results=[]
try:
    with sync_playwright() as pw:
        browser=pw.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True,args=['--enable-unsafe-swiftshader'])
        for variant,params in [('full','match=synthetic-demo&game=1'),('own','view=own&match=synthetic-own&game=1')]:
            p=browser.new_page(viewport={'width':1200,'height':800});errors=[];responses=[]
            p.on('pageerror',lambda e:errors.append(str(e)));p.on('response',lambda r:responses.append([urlsplit(r.url).path,r.status]))
            url=f'http://127.0.0.1:{s.server_address[1]}/observer/index.html?'+params
            p.goto(url); p.wait_for_function("document.querySelector('#observer-shell')?.dataset.state==='loaded' && Number(document.querySelector('#observer-shell').dataset.durationTicks)>=120",timeout=150000)
            p.evaluate("window.postMessage({type:'tsr-observer-command',command:'seek',tick:120},location.origin)")
            p.wait_for_function("document.querySelector('#observer-shell').dataset.tick==='120' && document.querySelector('#observer-shell').dataset.playing==='false'",timeout=20000)
            p.evaluate("window.postMessage({type:'tsr-observer-command',command:'play'},location.origin)")
            p.wait_for_function("Number(document.querySelector('#observer-shell').dataset.tick)>120",timeout=20000)
            p.evaluate("window.postMessage({type:'tsr-observer-command',command:'pause'},location.origin)")
            p.wait_for_function("document.querySelector('#observer-shell').dataset.playing==='false'",timeout=20000)
            assert not errors and all(v<400 for _,v in responses), (errors,responses)
            p.screenshot(path=str(base/f'Edge-{variant}-synthetic.png'))
            results.append(dict(variant=variant,route='/observer/index.html?'+params,matchedTick=120,finalDataset=p.locator('#observer-shell').evaluate('el=>({...el.dataset})'),requests=responses,errors=errors));p.close()
        version=browser.version;browser.close()
finally:s.shutdown();s.server_close()
assert '/api/matches/synthetic-own/view-replay/1' in requests and '/api/matches/synthetic-demo/artifacts/replay-1' in requests
report=dict(commit='5b022cf7a230ffc385862235e1a7acbb0f4981d3',browser=version,cases=results,limits='Fixture HTTP stubs; no production API, authorization or database; real target index and Unity runtime.')
(base/'WebGL-实际入口验收.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
print('PASS BOTH full/own release entrypoints; seek 120 and play/pause; real WebGL, synthetic data', version)