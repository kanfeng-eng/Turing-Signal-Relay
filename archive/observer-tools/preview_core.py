"""Local-only Unity WebGL observer server and repeatable Edge acceptance."""
import argparse, gzip, hashlib, json, math, mimetypes, os, statistics, threading, time
from datetime import datetime
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlsplit
from urllib.request import urlopen
import io, webbrowser

EDGE = Path(r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe")
HERE = Path(__file__).resolve().parent
HTML = b"""<!doctype html><html><head><meta charset=utf-8><title>Local observer acceptance</title><style>body{margin:0}iframe{border:0;width:100vw;height:100vh;display:block}</style></head><body><iframe title="Unity Observer" src="/index.html?match=synthetic-demo&game=1"></iframe><script>
window.latest = null; addEventListener('message', e => {if(e.origin === location.origin && e.source === document.querySelector('iframe').contentWindow && e.data?.type === 'tsr-observer') window.latest=e.data;});
window.cmd = (command,tick) => document.querySelector('iframe').contentWindow.postMessage({type:'tsr-observer-command',command,tick},location.origin);
</script></body></html>"""

class Handler(SimpleHTTPRequestHandler):
    def __init__(self, *a, directory, fixture, **kw):
        self.fixture = fixture
        super().__init__(*a, directory=directory, **kw)

    def do_GET(self):
        route = urlsplit(self.path).path
        if route == "/qa.html":
            name=Path(self.directory).parent.name.replace("运行-", "")
            return self.blob(HTML.replace(b"Local observer acceptance", ("Turing Relay · "+name).encode("utf-8")), "text/html; charset=utf-8")
        if route == "/favicon.ico":
            self.send_response(204); self.end_headers(); return
        if route == "/api/matches/synthetic-demo/artifacts/replay-1":
            return self.blob(self.fixture, "application/json")
        return super().do_GET()

    def blob(self, content, media):
        self.send_response(200)
        self.send_header("Content-Type", media)
        self.send_header("Content-Length", str(len(content)))
        self.end_headers()
        self.wfile.write(content)

    def guess_type(self, path):
        if path.endswith(".gz"):
            return {".wasm":"application/wasm", ".js":"application/javascript", ".data":"application/octet-stream"}.get(Path(path[:-3]).suffix, "application/octet-stream")
        return mimetypes.guess_type(path)[0] or "application/octet-stream"

    def end_headers(self):
        if urlsplit(self.path).path.endswith(".gz"):
            self.send_header("Content-Encoding", "gzip")
        self.send_header("Cache-Control", "no-store")
        super().end_headers()

    def log_message(self, *args):
        if getattr(self.server, "verbose", False):
            super().log_message(*args)

def server(site, fixture, port):
    if not (site/"observer-config.json").is_file():
        raise FileNotFoundError(site/"observer-config.json")
    payload = gzip.decompress(fixture.read_bytes())
    obj = json.loads(payload)
    assert obj["type"] == "observer-recording" and len(obj["frames"]) > 10
    return ThreadingHTTPServer(("127.0.0.1", port), partial(Handler, directory=str(site), fixture=payload))

JS = r"""
(() => {
  let ctx; let frames = []; let drawing = null;
  for (const K of [window.WebGL2RenderingContext, window.WebGLRenderingContext]) {
    if (!K) continue;
    for (const name of ['drawArrays','drawElements','drawArraysInstanced','drawElementsInstanced','drawRangeElements']) {
      if (!Object.prototype.hasOwnProperty.call(K.prototype,name)) continue;
      const old = K.prototype[name];
      K.prototype[name] = function (...args) {
        if (drawing && this === ctx) { drawing.draws++; drawing.triIndices += name==='drawRangeElements' ? args[3] : (name.startsWith('drawElements')?args[1]:args[2]); }
        return old.apply(this, args);
      }
    }
  }
  const orig = HTMLCanvasElement.prototype.getContext;
  HTMLCanvasElement.prototype.getContext = function(type,...args) {
    const out = orig.call(this,type,...args);
    if (this.id==='unity-canvas' && /^webgl/.test(type) && out) ctx=out;
    return out;
  };
  let last;
  function frame(ts) {
    if (last !== undefined && drawing) frames.push([ts-last,drawing.draws,drawing.triIndices]);
    last=ts;
    if (drawing) drawing = {draws:0,triIndices:0};
    requestAnimationFrame(frame);
  }
  requestAnimationFrame(frame);
  window.__metrics = {
    start(){frames=[]; last=undefined; drawing={draws:0,triIndices:0}},
    stop(){drawing=null; return frames},
    gpu(){
      if (!ctx) return null;
      const ext=ctx.getExtension('WEBGL_debug_renderer_info');
      return {version:ctx.getParameter(ctx.VERSION), vendor:ext?ctx.getParameter(ext.UNMASKED_VENDOR_WEBGL):null, renderer:ext?ctx.getParameter(ext.UNMASKED_RENDERER_WEBGL):ctx.getParameter(ctx.RENDERER), contextLost:ctx.isContextLost(), canvas:[ctx.canvas.width,ctx.canvas.height]};
    }
  };
})();
"""

def shot_png(r: bytes):
    from PIL import Image
    img = Image.open(io.BytesIO(r)).convert("RGB")
    assert img.getbbox() and len(img.resize((100,65)).getcolors(6500)) > 100, "Screenshot is unexpectedly blank"
    return {"width":img.width,"height":img.height,"sha256":hashlib.sha256(r).hexdigest()}

def run(a, site, fixture):
    from playwright.sync_api import sync_playwright
    sv = server(site, fixture, 0)
    th = threading.Thread(target=sv.serve_forever, daemon=True)
    th.start()
    port = sv.server_address[1]
    output = HERE/"截图与测试"/a.variant
    output.mkdir(exist_ok=True, parents=True)
    cfg = json.loads((site/"observer-config.json").read_text("utf-8-sig"))
    paths = [cfg[k] for k in ("loaderUrl","dataUrl","frameworkUrl","codeUrl")]
    expected = {"/"+x for x in paths}
    fixture_sha = hashlib.sha256(gzip.decompress(fixture.read_bytes())).hexdigest()
    result = {"variant":a.variant,"recorded_at":datetime.now().astimezone().isoformat(),
              "fixture_sha256":fixture_sha,"browser_path":str(EDGE), "gpu_process_mode":"headless Edge default ANGLE (SwiftShader fallback allowed)", "cases":[]}
    try:
        for x in paths:
            with urlopen(f"http://127.0.0.1:{port}/{x}",timeout=20) as response:
                assert response.status==200
                if x.endswith(".gz"):
                    assert response.headers["Content-Encoding"]=="gzip"
                    raw=gzip.decompress(response.read())
                    assert raw
                    if x.endswith(".wasm.gz"):
                        assert raw[:4]==b"\0asm" and response.headers["Content-Type"]=="application/wasm"
        with sync_playwright() as ph:
            browser = ph.chromium.launch(executable_path=str(EDGE), headless=True, timeout=45000, args=["--enable-unsafe-swiftshader","--disable-background-timer-throttling","--disable-renderer-backgrounding","--disable-backgrounding-occluded-windows","--disable-component-update"])
            result["browser_version"]=browser.version
            try:
                for width,height in (tuple(map(int, x.split("x"))) for x in a.sizes.split(",")):
                    ctx = browser.new_context(viewport={"width":width,"height":height},device_scale_factor=1)
                    ctx.add_init_script(JS)
                    page = ctx.new_page()
                    errors, console, assets, states = [], [], {}, []
                    page.on("console", lambda m: console.append({"type":m.type,"text":m.text[:450]}) if m.type in ("error","warning") else None)
                    page.on("pageerror", lambda exc: errors.append(str(exc)))
                    page.on("requestfailed", lambda req: errors.append(f"{req.failure}: {req.url}"))
                    page.on("response",lambda r: assets.update({urlsplit(r.url).path:r.status}) if r.url.startswith(f"http://127.0.0.1:{port}/") else None)
                    try:
                        page.goto(f"http://127.0.0.1:{port}/qa.html", wait_until="domcontentloaded")
                        page.wait_for_function("['loaded','error'].includes(window.latest?.state)",timeout=180000)
                        state = page.evaluate("window.latest")
                        assert state["state"] == "loaded", state
                        assert state["frames"] > 10 and expected <= assets.keys(), (state,assets)
                        frame=page.frames[1]
                        gpu=frame.evaluate("window.__metrics.gpu()")
                        assert gpu and not gpu["contextLost"] and "WebGL 2" in gpu["version"], gpu
                        if width == 1440 and not a.capture_only:
                            # Exercise the real in-canvas Unity HUD through the mouse:
                            # dock is 123 UI px above bottom and left = 16; canvas scales with width/1280.
                            page.evaluate("window.cmd('seek', 0)")
                            page.wait_for_function("window.latest?.tick===0 && window.latest?.playing===false", timeout=30000)
                            ui=width/1280
                            page.mouse.click(68*ui, height-40*ui)
                            page.wait_for_function("window.latest?.playing===true", timeout=30000)
                            page.wait_for_function("window.latest?.tick>=8", timeout=30000)
                            page.mouse.click(68*ui, height-40*ui)
                            page.wait_for_function("window.latest?.playing===false", timeout=30000)
                            page.mouse.click(width*.52, height-76*ui)
                            page.wait_for_function("window.latest?.tick>=50 && window.latest?.playing===false", timeout=30000)
                            states.append("Unity HUD mouse play, pause and timeline click")
                        page.evaluate("window.cmd('seek', 120)")
                        page.wait_for_function("window.latest?.state==='playback' && !window.latest.playing && Math.abs(window.latest.tick-120)<=1",timeout=30000)
                        states.append("same-origin shell seek to fixed tick")
                        page.wait_for_timeout(1050)
                        png=page.screenshot(path=str(output/f"{width}x{height}.png"))
                        shot=shot_png(png)
                        zoom_shot=None
                        if width==1440 and not a.capture_only:
                            from PIL import Image,ImageChops
                            page.mouse.move(width*.38,height*.5)
                            page.mouse.wheel(0,450)
                            page.wait_for_timeout(650)
                            zoom_png=page.screenshot(path=str(output/"1440x900-外景.png"))
                            roi=(50,185,1010,720)
                            x=Image.open(io.BytesIO(png)).convert("RGB").crop(roi)
                            y=Image.open(io.BytesIO(zoom_png)).convert("RGB").crop(roi)
                            assert ImageChops.difference(x,y).getbbox(), "Unity mouse-wheel scene did not change"
                            zoom_shot=shot_png(zoom_png)
                            states.append("real Unity mouse-wheel zoom and environment screenshot")
                            ui=width/1280
                            page.mouse.click(377*ui,104*ui)
                            page.wait_for_timeout(500)
                        # Keep all measurement runs in the same state/size and do not run two contexts concurrently.
                        batches=[]
                        if width == 1440 and not a.capture_only:
                            for _ in range(3):
                                page.evaluate("window.cmd('seek', 0)")
                                page.wait_for_function("window.latest?.tick===0 && window.latest?.playing===false", timeout=30000)
                                page.evaluate("window.cmd('play')")
                                page.wait_for_function("window.latest?.tick>=6 && window.latest?.playing===true", timeout=30000)
                                frame.evaluate("window.__metrics.start()")
                                actual=page.evaluate("performance.now()")
                                page.wait_for_timeout(4200)
                                actual=page.evaluate("performance.now()")-actual
                                vals=frame.evaluate("window.__metrics.stop()")
                                page.evaluate("window.cmd('pause')")
                                page.wait_for_function("window.latest?.playing===false", timeout=30000)
                                dt=sorted(v[0] for v in vals if v[0]>0)
                                active=[v[1] for v in vals if v[1]>0]
                                assert len(dt)>=4 and len(active)>=4, (dt,active)
                                batches.append({"elapsed_ms":round(actual,2),"raf_count":len(dt),"drawn_frames":len(active),
                                     "render_fps":round(len(active)*1000/sum(dt),2),
                                     "p50_raf_ms":round(statistics.median(dt),2),
                                     "p90_raf_ms":round(dt[max(0,math.ceil(len(dt)*.90)-1)],2),
                                     "p50_draw_calls_per_active_frame":statistics.median(active)})
                            states.append("three timed active playback samples and stable pause")
                        hard = [str(x) for x in console if x["type"]=="error"]
                        assert not errors and not hard and not any(c>=400 for c in assets.values()), (errors,hard,assets)
                        result["cases"].append({"size":[width,height],"gpu":gpu,"checks":states,"screenshot":shot,"zoom_screenshot":zoom_shot,
                                                "assets_http":assets,"console":console,"page_errors":errors,"samples":batches})
                    except BaseException as exc:
                        result["cases"].append({"size":[width,height],"failure":str(exc),"console":console,"assets_http":assets,"page_errors":errors})
                        try:
                            page.screenshot(path=str(output/f"{width}x{height}-diagnostic.png"))
                        except Exception:
                            pass
                        raise
                    finally:
                        ctx.close()
            finally:
                browser.close()
    finally:
        (output/"证据.json").write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding="utf-8")
        sv.shutdown()
        sv.server_close()
    return result

def site_for(variant):
    variant_dir=HERE/f"运行-{variant}"
    if variant=="A" and (variant_dir/"精修已验收.json").is_file():
        selected=variant_dir/"observer-精修"
        if (selected/"observer-config.json").is_file():
            return selected
    return variant_dir/"observer"

def main():
    p=argparse.ArgumentParser()
    p.add_argument("mode", choices=("serve","check","compare")); p.add_argument("variant",nargs="?",choices=("A","B","基线"))
    p.add_argument("--port",type=int,default=8765); p.add_argument("--site",type=Path)
    p.add_argument("--sizes",default="1440x900,1024x768,720x900")
    p.add_argument("--capture-only",action="store_true")
    a=p.parse_args()
    if a.mode == "compare":
        servers=[]
        try:
            for variant in ("A","B"):
                root=site_for(variant)
                fixture=HERE/f"源码-{variant}"/"observer"/"Assets"/"Game"/"Resources"/"ObserverDemo.bytes"
                sv=server(root,fixture,0); servers.append(sv)
                threading.Thread(target=sv.serve_forever,daemon=True).start()
            for variant,sv in zip(("A","B"),servers):
                url=f"http://127.0.0.1:{sv.server_address[1]}/qa.html"
                print(f"{variant}: {url}",flush=True)
                webbrowser.open_new_tab(url)
            print("Keep this window open. Press Ctrl+C to stop both local previews.",flush=True)
            while True: time.sleep(1)
        except KeyboardInterrupt:
            pass
        finally:
            for sv in servers: sv.shutdown(); sv.server_close()
        return
    if a.variant is None: p.error("A, B or 基线 is required except in compare mode")
    site=(a.site or site_for(a.variant)).resolve()
    fixture=HERE/("源码-B" if a.variant=="B" else "源码-A")/"observer"/"Assets"/"Game"/"Resources"/"ObserverDemo.bytes"
    if a.mode == "serve":
        sv=server(site,fixture,a.port); sv.verbose=True
        print(f"Local only: http://127.0.0.1:{sv.server_address[1]}/qa.html",flush=True)
        try: sv.serve_forever()
        except KeyboardInterrupt: pass
        finally: sv.server_close()
    else:
        result=run(a,site,fixture)
        print(json.dumps([{"size":x["size"],"render_fps":[k["render_fps"] for k in x["samples"]],
                          "draw_calls":[k["p50_draw_calls_per_active_frame"] for k in x["samples"]],
                          "gpu":x["gpu"]} for x in result["cases"]],ensure_ascii=True))
if __name__=="__main__":
    main()
