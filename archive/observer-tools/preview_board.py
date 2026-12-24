"""Local-only launch and acceptance of the selected Long March WebGL build."""
import argparse, importlib.util, json, threading, time, webbrowser
from pathlib import Path
from urllib.request import urlopen

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("verified_local_observer", HERE/"preview_core.py")
verified = importlib.util.module_from_spec(spec); spec.loader.exec_module(verified)
verified.HERE = HERE
SITE = {"长征山岭精修": HERE/"运行"/"observer-长征-精修"}
FIXTURE = HERE/"源码"/"observer"/"Assets"/"Game"/"Resources"/"ObserverDemo.bytes"

class LabeledObserver(verified.Handler):
    def do_GET(self):
        if self.path.split("?",1)[0] == "/qa.html":
            local=Path(self.directory).resolve()
            name=next((v for v,site in SITE.items() if site.resolve()==local),"A")
            title=("电波接力 · "+name).encode("utf-8")
            return self.blob(verified.HTML.replace(b"Local observer acceptance",title),"text/html; charset=utf-8")
        return super().do_GET()

verified.Handler = LabeledObserver


def open_server(variant, port=0):
    return verified.server(SITE[variant], FIXTURE, port)

def launch(variants, open_tabs=True):
    servers=[]
    try:
        for v in variants:
            s=open_server(v); servers.append(s)
            threading.Thread(target=s.serve_forever,daemon=True).start()
            url=f"http://127.0.0.1:{s.server_address[1]}/qa.html"
            print(f"{v}: {url}",flush=True)
            if open_tabs: webbrowser.open_new_tab(url)
            else:
                for path in ("qa.html", "observer-config.json", "api/matches/synthetic-demo/artifacts/replay-1"):
                    with urlopen(url.rsplit("/",1)[0]+"/"+path,timeout=8) as r:
                        assert r.status==200 and r.read()
        if not open_tabs:
            assert len({s.server_address[1] for s in servers})==len(servers)
            return
        print("Keep the window open. Press Ctrl+C to stop.",flush=True)
        while True: time.sleep(1)
    except KeyboardInterrupt:
        pass
    finally:
        for s in servers: s.shutdown(); s.server_close()

def close_view(variant):
    from playwright.sync_api import sync_playwright
    out=HERE/"截图与测试"/variant
    s=open_server(variant)
    threading.Thread(target=s.serve_forever,daemon=True).start()
    try:
        with sync_playwright() as pw:
            b=pw.chromium.launch(executable_path=str(verified.EDGE),headless=True,args=["--enable-unsafe-swiftshader"])
            try:
                pg=b.new_page(viewport={"width":1440,"height":900},device_scale_factor=1)
                pg.goto(f"http://127.0.0.1:{s.server_address[1]}/qa.html")
                pg.wait_for_function("window.latest?.state==='loaded'",timeout=120000)
                pg.evaluate("window.cmd('seek', 120)")
                pg.wait_for_function("window.latest?.tick===120 && !window.latest.playing",timeout=20000)
                pg.wait_for_timeout(450)
                pg.mouse.move(532,450)
                for _ in range(3): pg.mouse.wheel(0,-225); pg.wait_for_timeout(210)
                pg.wait_for_timeout(650)
                raw=pg.screenshot(path=str(out/"1440x900-棋盘近景.png"))
                result=verified.shot_png(raw)
                (out/"近景证据.json").write_text(json.dumps(result),encoding="utf-8")
            finally:
                b.close()
    finally:
        s.shutdown(); s.server_close()

def main():
    parser=argparse.ArgumentParser(description="A 长征山岭精修版：仅本机运行")
    parser.add_argument("mode", choices=("mountain","probe-polished","check-polished"))
    mode=parser.parse_args().mode
    marker=json.loads((HERE/"运行"/"长征精修已验收.json").read_text(encoding="utf-8-sig"))
    if marker.get("status") != "verified" or marker.get("commit") != "b5464e8496e9f8c665abb72f83d73f5bea735e2a":
        raise RuntimeError("最终版本验收标记不符，未启动其他版本。")
    v="长征山岭精修"
    if mode in ("mountain","probe-polished"):
        return launch([v], open_tabs=mode=="mountain")
    result=verified.run(argparse.Namespace(variant=v,sizes="1440x900,1024x768,720x900",capture_only=False),SITE[v],FIXTURE)
    close_view(v)
    c=result["cases"][0]
    print(v, json.dumps({"browser":result["browser_version"],"gpu":c["gpu"],"fps":[s["render_fps"] for s in c["samples"]],"draw_calls":[s["p50_draw_calls_per_active_frame"] for s in c["samples"]]},ensure_ascii=False),flush=True)

if __name__=="__main__": main()
