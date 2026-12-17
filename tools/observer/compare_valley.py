"""Local A/B versus frozen observer with generated contract replays only, never a service."""
import argparse, json, hashlib, mimetypes, threading, time, tempfile
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlsplit
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[2]
def proof(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()
def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--candidate',type=Path,required=True)
    p.add_argument('--browser',type=Path,required=True)
    size=p.add_mutually_exclusive_group()
    size.add_argument('--desktop-only',action='store_true')
    size.add_argument('--narrow-only',action='store_true')
    p.add_argument('--sample-seconds',type=int,default=0,choices=(0,60),help='0 quick visual; 60 capture three 60s rAF trials per view')
    a = p.parse_args()
    candidate=a.candidate.resolve(strict=True)
    if candidate.name!='observer' or not candidate.parent.name.startswith('tsr-r4-valley-final-') or not (candidate/'observer-config.json').is_file():
        p.error('Require a fresh isolated R4 candidate build')
    files={'regular': ROOT/'tests/contracts/.runs/engine-diff-6wx5reue/full-check-r3/relay.replay.json',
           'decisive': ROOT/'tests/contracts/.runs/engine-diff-6wx5reue/full-check-r3/duel-attack.replay.json'}
    builds={'r3':ROOT/'apps/api/wwwroot/observer','r4':candidate}
    payloads={k:v.read_bytes() for k,v in files.items()}
    report={'replays':{k:proof(v) for k,v in files.items()},'views':{}}
    evidence=Path(tempfile.mkdtemp(prefix='tsr-r4-valley-review-'))
    class Handler(BaseHTTPRequestHandler):
        def log_message(self,*_): pass
        def do_GET(self):
            path=urlsplit(self.path).path
            if path=='/favicon.ico':
                self.send_error(404); return
            if path in [f'/api/matches/{k}/artifacts/replay-1' for k in payloads]:
                self.response(payloads[path.split('/')[3]], 'application/json')
                return
            if path=='/wrapper':
                k=urlsplit(self.path).query
                if k not in [f'{b}={r}' for r in files for b in builds]:
                    self.send_error(400); return
                build,replay=k.split('=')
                self.response(f'<body style="margin:0"><iframe style="width:100vw;height:100vh;border:0" src="/{build}/index.html?match={replay}"></iframe>'.encode(),'text/html')
                return
            args=path.strip('/').split('/')
            if args[0] not in builds or len(args)<2 or any(x in ('','.','..') for x in args):
                self.send_error(404); return
            root=builds[args[0]]
            f=root.joinpath(*args[1:]).resolve()
            if not f.is_relative_to(root) or not f.is_file():
                self.send_error(404); return
            gz=f.suffix=='.gz'
            type_=mimetypes.guess_type(f.stem if gz else f.name)[0]
            if f.name.endswith(('.wasm','.wasm.gz')): type_='application/wasm'
            self.response(f.read_bytes(),type_ or 'application/octet-stream',gz)
        def response(self,data,type_,gz=False):
            self.send_response(200)
            self.send_header('Content-Type',type_)
            self.send_header('Content-Length',str(len(data)))
            if gz:self.send_header('Content-Encoding','gzip')
            self.end_headers(); self.wfile.write(data)
    with ThreadingHTTPServer(('127.0.0.1',0),Handler) as http:
        t=threading.Thread(target=http.serve_forever,daemon=True);t.start()
        origin=f'http://127.0.0.1:{http.server_port}'
        try:
            with sync_playwright() as pw:
                browser=pw.chromium.launch(executable_path=str(a.browser),headless=True,args=['--disable-background-networking','--disable-sync','--no-first-run','--enable-unsafe-swiftshader'])
                for b in builds:
                    compressed=list((builds[b]/'Build').glob('*'))
                    report[b]={'compressed_bytes':sum(f.stat().st_size for f in compressed if f.is_file()), 'build_sha256':{f.name:proof(f) for f in compressed if f.is_file()}}
                    for name in files:
                        for width,height in (((1366,768),) if a.desktop_only else ((390,844),) if a.narrow_only else ((1366,768),(390,844))):
                            page=browser.new_page(viewport={'width':width,'height':height})
                            page.route('**/*',lambda route: route.continue_() if route.request.url.startswith(origin+'/') else route.abort())
                            start=time.monotonic()
                            page.goto(f'{origin}/wrapper?{b}={name}')
                            frame=page.frame_locator('iframe')
                            shell=frame.locator('#observer-shell')
                            frame.locator('#observer-shell[data-state=loaded]').wait_for(timeout=180000)
                            seconds=round(time.monotonic()-start,3)
                            assert frame.locator('#unity-canvas').is_visible()
                            def order(command,tick=0):
                                page.locator('iframe').evaluate("(e,c)=>e.contentWindow.postMessage(c, location.origin)",
                                    {'type':'tsr-observer-command','command':command,'tick':tick})
                            order('pause')
                            dur=int(shell.get_attribute('data-duration-ticks') or 0)
                            expected=int(shell.get_attribute('data-frames') or 0)
                            assert expected>100 and dur>=260, ('not full replay',name,expected,dur)
                            # Capture safe, known in-range frames on each identical input.
                            for tick in ((0,180,260) if name=='decisive' else (0,1800,4500,7200,9000)):
                                order('seek',tick)
                                frame.locator(f'#observer-shell[data-tick="{tick}"]').wait_for(timeout=30000)
                                page.screenshot(path=str(evidence/f'{b}-{name}-{width}-{tick}.png'))
                            order('seek',0)
                            frame.locator('#observer-shell[data-tick="0"]').wait_for(timeout=30000)
                            order('play')
                            frame.locator('#observer-shell[data-playing="true"]').wait_for(timeout=10000)
                            page.wait_for_timeout(1200)
                            assert int(shell.get_attribute('data-tick') or 0)>0, 'paused or still image'
                            timing=[]
                            if a.sample_seconds:
                                page.set_default_timeout((a.sample_seconds+20)*1000)
                                for i in range(3):
                                    order('seek',0)
                                    result=frame.locator('#unity-canvas').evaluate("""(_el, ms) => new Promise(resolve => {
                                        let first, last; const values=[];
                                        function next(t) {
                                            if(last !== undefined) values.push(t-last);
                                            else first=t;
                                            last=t;
                                            if(t-first<ms) requestAnimationFrame(next); else resolve(values);
                                        }
                                        requestAnimationFrame(next);
                                    })""",1000*a.sample_seconds)
                                    sample=sorted(result)
                                    timing.append(round(sample[min(len(sample)-1,int(.95*len(sample)))],3))
                            key=f'{name}-{width}'
                            report['views'].setdefault(key,{})[b]={'frames':expected,'durationTicks':dur,'readySeconds':seconds,'browserP95Ms':timing}
                            (evidence/'receipt.json').write_text(json.dumps(report,indent=2),encoding='utf8')
                            print(b,key,expected,seconds,flush=True)
                            page.close()
                browser.close()
        finally: http.shutdown()
    for row in report['views'].values():
        assert all(row['r3'][key]==row['r4'][key] for key in ('frames','durationTicks')),'replay import frame count/duration'
    print('R4_VALLEY_LOCAL_AB_PASS',evidence,flush=True)
if __name__=='__main__':main()
