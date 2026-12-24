import csv,json,pathlib,sys,time,statistics,threading,urllib.parse,functools
from http.server import ThreadingHTTPServer,SimpleHTTPRequestHandler
from playwright.sync_api import sync_playwright
qa=pathlib.Path(__file__).parent
web=pathlib.Path(str(qa)+'-web')/sys.argv[1]
out=qa/'artifacts/p2'
def slim_for(target):
    obj=json.loads((qa/'artifacts/motion/sampled.json').read_bytes())
    for row in obj['frames']:
        units=[]
        for e in row['models']:
            own=target=='view-replay' and e['side']==0
            model={k:e[k] for k in ('id','side','kind','x','y')}
            model.update(activity=e['activity'] if own else ('move' if e['activity']=='move' else 'idle'),suppressed=own and e['suppressed'],shortLabel=e['shortLabel'] if own else None)
            units.append(model)
        row['models']=units
    return json.dumps(obj,ensure_ascii=False).encode('utf8')
class Local(SimpleHTTPRequestHandler):
    def do_GET(self):
        if self.path=='/favicon.ico':
            self.send_response(204);self.end_headers();return
        if self.path.startswith('/api/matches/local/'):
            target=self.path.split('/')[-2]
            if target not in ['artifacts','public-replay','view-replay']: self.send_error(404);return
            data=(out/'regular.replay.json').read_bytes() if target=='artifacts' else slim_for(target)
            self.send_response(200)
            self.send_header('Content-Type','application/json')
            self.send_header('Content-Length',str(len(data)))
            self.end_headers()
            self.wfile.write(data)
        else: super().do_GET()
    def guess_type(self,path):
        if path.endswith('.wasm.gz'):return 'application/wasm'
        if path.endswith('.js.gz'):return 'application/javascript'
        return super().guess_type(path)
    def end_headers(self):
        if self.path.endswith('.gz'):self.send_header('Content-Encoding','gzip')
        super().end_headers()
    def log_message(self,*args): pass

instrument="""(()=>{
let result=[],calls=0,tris=0,prev=0,created=0,deleted=0;
window.probe=result;
let proto=WebGL2RenderingContext.prototype;
for(const name of ['drawArrays','drawElements','drawArraysInstanced','drawElementsInstanced']) {
 const orig=proto[name];
 proto[name]=function(...a){
  const n=name.includes('Arrays')?a[2]:a[1];
  const instances=name.includes('Instanced')?a[a.length-1]:1;
  const triangles=a[0]==4?Math.floor(n/3):a[0]==5||a[0]==6?Math.max(n-2,0):0;
  calls++; tris+=instances*triangles;
  return orig.apply(this,a);
 }
}
for(const name of ['createTexture','deleteTexture']){
 const orig=proto[name];proto[name]=function(...a){if(name=='createTexture')created++;else deleted++;return orig.apply(this,a)}
}
function frame(t){
 const e=document.getElementById('observer-shell');
 if(calls&&e&&e.dataset.frames=='9001'){
   if(e.dataset.playing=='true' && prev) result.push([Number(e.dataset.tick),calls,tris,Number((t-prev).toFixed(3)),created-deleted,t,e.dataset.viewport,e.dataset.tier,e.dataset.lod]);
   prev=t;
 }
 calls=tris=0; requestAnimationFrame(frame);
}
window.addEventListener('tsr-unity-message',ev=>{if(ev.detail.state!='radar')window.relayEvent=ev.detail;});
requestAnimationFrame(frame);
})();"""
assert (web/'observer-config.json').exists()
server=ThreadingHTTPServer(('127.0.0.1',0),functools.partial(Local,directory=str(web)))
threading.Thread(target=server.serve_forever,daemon=True).start()
base=f'http://127.0.0.1:{server.server_port}/index.html?match=local&game=1'
perf=qa/'tactical'/'edge';perf.mkdir(exist_ok=True)
def browser(p):
    return p.chromium.launch(executable_path='C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',headless=True,args=['--enable-webgl','--ignore-gpu-blocklist','--disable-background-timer-throttling'])
def page_for(b,dpr=1):
    page=b.new_page(viewport={'width':1600,'height':900},device_scale_factor=dpr)
    page.add_init_script(instrument)
    page.on('console',lambda m:print(m.text[:245],flush=True) if m.type=='error' or 'Exception' in m.text or 'Shader error' in m.text else None)
    page.on('pageerror',lambda m:print('Error',str(m)[:300],flush=True))
    return page
def ready(page,frames,mode):
    page.wait_for_function(f"""() => {{
      const d=document.querySelector('#observer-shell').dataset;
      return d.state=='error'||(d.frames=='{frames}'&&d.viewport&&d.finals=='{int(mode=='finals')}');
    }}""",timeout=240000)
    if page.locator('#observer-shell').get_attribute('data-state')=='error':raise Exception(page.locator('#loading-message').text_content())
    page.evaluate('new Promise(ok=>requestAnimationFrame(()=>requestAnimationFrame(ok)))')
def command(page,cmd):
    page.evaluate("obj=>window.postMessage({type:'tsr-observer-command',...obj},location.origin)",cmd)
def run(p):
    for mode in ('ordinary',):
      for i in [3]:
        path=perf/f'{mode}-{i}'
        if path.with_suffix('.json').exists() and (i<3 or path.with_suffix('.csv').exists()):continue
        start=time.perf_counter()
        with browser(p) as b:
            page=page_for(b)
            page.goto(base+'&quality='+mode)
            ready(page,9001,mode)
            ms=(time.perf_counter()-start)*1000
            state=page.evaluate("Object.assign({},document.querySelector('#observer-shell').dataset)")
            print(mode,i,round(ms),state,flush=True)
            renderer=page.evaluate("""() => {const g=document.querySelector('#unity-canvas').getContext('webgl2');const e=g.getExtension('WEBGL_debug_renderer_info');return e?g.getParameter(e.UNMASKED_RENDERER_WEBGL):'unknown';}""")
            path.with_suffix('.json').write_text(json.dumps(dict(ms=ms,browser=b.version,renderer=renderer,state=state),indent=2))
            if i<3:continue
            command(page,dict(command='seek',tick=1690))
            page.wait_for_function("document.querySelector('#observer-shell').dataset.tick=='1690'",timeout=20000)
            page.wait_for_timeout(550)
            if i==3:page.screenshot(path=str(perf/(mode+'.png')))
            command(page,dict(command='play'))
            page.wait_for_function("window.probe.length>=2",timeout=15000)
            page.wait_for_timeout(2000)
            page.evaluate('window.probe.length=0')
            page.wait_for_function("window.probe.length>2 && window.probe.at(-1)[5]-window.probe[0][5]>=60000",timeout=90000)
            rows=page.evaluate("window.probe")
            command(page,dict(command='pause'))
            print('sample',mode,i,len(rows),rows[0],rows[-1],flush=True)
            assert rows[-1][0]-rows[0][0]>550
            with path.with_suffix('.csv').open('w',newline='') as handle:
                w=csv.writer(handle);w.writerow(['tick','draws','triangles','frameMs','textureHandles','timestampMs','rt','step','low']);w.writerows(rows)
if __name__=='__main__':
    try:
        with sync_playwright() as p:run(p)
    finally:
        server.shutdown()
