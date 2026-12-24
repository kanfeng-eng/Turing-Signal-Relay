import csv,json,pathlib,sys,time,statistics,threading,urllib.parse,functools
from http.server import ThreadingHTTPServer,SimpleHTTPRequestHandler
from playwright.sync_api import sync_playwright
qa=pathlib.Path(__file__).parent
web=pathlib.Path(str(qa)+'-web')/sys.argv[1]
out=qa/'artifacts/p2'
class Local(SimpleHTTPRequestHandler):
    def do_GET(self):
        if self.path=='/favicon.ico':
            self.send_response(204);self.end_headers();return
        if self.path=='/api/matches/local/artifacts/replay-1':
            data=(out/'regular.replay.json').read_bytes()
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
 if(calls&&e&&e.dataset.frames=='9001'&&e.dataset.playing=='true') result.push([Number(e.dataset.tick),calls,tris,Number((t-prev).toFixed(3)),created-deleted]);
 calls=tris=0; prev=t; requestAnimationFrame(frame);
}
window.addEventListener('tsr-unity-message',ev=>{window.relayEvent=ev.detail;});
requestAnimationFrame(frame);
})();"""
assert (web/'observer-config.json').exists()
server=ThreadingHTTPServer(('127.0.0.1',0),functools.partial(Local,directory=str(web)))
threading.Thread(target=server.serve_forever,daemon=True).start()
try:
 with sync_playwright() as p:
    b=p.chromium.launch(executable_path='C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',headless=True,args=['--enable-webgl','--ignore-gpu-blocklist','--disable-background-timer-throttling'])
    page=b.new_page(viewport={'width':1600,'height':900})
    page.add_init_script(instrument)
    def message(msg):
        if msg.type=='error' or 'Exception' in msg.text or 'Renderer:' in msg.text or 'Shader error' in msg.text:print(msg.text[:260],flush=True)
    page.on('console',message)
    page.on('pageerror',lambda msg:print('Error',str(msg)[:300],flush=True))
    page.goto(f'http://127.0.0.1:{server.server_port}/index.html?match=local&game=1')
    print('Edge',b.version,'renderer',page.evaluate("""() => {const g=document.createElement('canvas').getContext('webgl2');const e=g.getExtension('WEBGL_debug_renderer_info');return e?g.getParameter(e.UNMASKED_RENDERER_WEBGL):'unknown';}"""),flush=True)
    page.wait_for_function("document.querySelector('#observer-shell').dataset.frames=='9001'||document.querySelector('#observer-shell').dataset.state=='error'",timeout=240000)
    print(page.evaluate("document.querySelector('#observer-shell').dataset"),flush=True)
    if page.evaluate("document.querySelector('#observer-shell').dataset.frames!='9001'"):raise Exception(page.locator('#loading-message').text_content())
    page.evaluate("window.postMessage({type:'tsr-observer-command',command:'seek',tick:1690},location.origin)")
    page.wait_for_function("document.querySelector('#observer-shell').dataset.tick=='1690'",timeout=15000)
    page.wait_for_timeout(750)
    label='webgl'
    if len(sys.argv)>2 and sys.argv[2]=='old':
        label='webgl-old'
        page.mouse.click(986,247)
        page.wait_for_timeout(1400)
    page.screenshot(path=str(out/(label+'.png')))
    page.evaluate("window.postMessage({type:'tsr-observer-command',command:'play'},location.origin)")
    page.wait_for_function("Number(document.querySelector('#observer-shell').dataset.tick)>=1851",timeout=85000)
    page.evaluate("window.postMessage({type:'tsr-observer-command',command:'pause'},location.origin)")
    rows=page.evaluate("window.probe")
    print('Samples',len(rows),rows[:3],rows[-3:],page.evaluate("window.relayEvent"),flush=True)
    rows=[row for row in rows if 1700<=row[0]<1850]
    assert len(rows)>10
    with (out/(label+'.csv')).open('w',newline='') as f:
        w=csv.writer(f);w.writerow(['tick','draw_calls','triangles','frame_ms','live_texture_handles']);w.writerows(rows)
    for i in range(1,5):
        col=sorted(row[i] for row in rows);print(i,statistics.median(col),col[int(len(col)*.95)],max(col))
    b.close()
finally:server.shutdown();server.server_close()
