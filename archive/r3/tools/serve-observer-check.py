"""Local-only WebGL acceptance host; serves supplied replays without production accounts.

Use --site PATH --replays PATH, then open http://127.0.0.1:5197/check.html.
The page exercises the same iframe contract, CSP, gzip MIME and replay routes.
"""
import argparse
import functools
import gzip
import json
import mimetypes
import re
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlsplit

CSP = "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; connect-src 'self'; worker-src 'self' blob:; img-src 'self' data: blob:; frame-ancestors 'self'; base-uri 'self'; form-action 'self'"

PAGE = b'''<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><title>Observer browser checks</title><script src="/check.js" defer></script></head><body><h1>Observer browser checks</h1><p><a href="/check.html?match=short&game=1">Short replay</a> | <a href="/check.html?match=full&game=1">Full game 1</a> | <a href="/check.html?match=full&game=2">Full game 2</a> | <a href="/check.html?match=denied&game=1">HTTP 401</a></p><button id="play">Play</button><button id="pause">Pause</button><button id="middle">Seek middle</button><button id="final">Seek final</button><pre id="state" role="status">Waiting for Unity</pre><iframe id="observer" title="3D observer" width="1280" height="800" allow="fullscreen"></iframe></body></html>'''
SCRIPT = b'''"use strict"; const frame=document.getElementById('observer');let duration=0;const params=new URLSearchParams(location.search);params.set('match',params.get('match')||'short');params.set('game',params.get('game')||'1');frame.src='/observer/index.html?'+params;window.addEventListener('message',event=>{if(event.origin!==location.origin||event.source!==frame.contentWindow||event.data?.type!=='tsr-observer')return;document.getElementById('state').textContent=JSON.stringify(event.data,null,2);if(event.data.durationTicks)duration=event.data.durationTicks;});for(const id of ['play','pause','middle','final'])document.getElementById(id).addEventListener('click',()=>frame.contentWindow.postMessage({type:'tsr-observer-command',command:id==='middle'||id==='final'?'seek':id,tick:id==='middle'?Math.floor(duration/2):duration},location.origin));'''


class Handler(SimpleHTTPRequestHandler):
    def __init__(self, *args, site, replays, demo, decisive_replays=None, **kwargs):
        self.site, self.replays, self.demo = site, replays, demo
        self.decisive_replays = decisive_replays
        super().__init__(*args, directory=str(site.parent), **kwargs)

    def end_headers(self):
        self.send_header("Content-Security-Policy", CSP)
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        super().end_headers()

    def content(self, body, kind, status=200, compressed=False):
        self.send_response(status)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(body)))
        if compressed:
            self.send_header("Content-Encoding", "gzip")
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        path = urlsplit(self.path).path
        if path == "/favicon.ico":
            return self.content(b"", "image/x-icon", 204)
        if path == "/check.html":
            return self.content(PAGE, "text/html; charset=utf-8")
        if path == "/check.js":
            return self.content(SCRIPT, "application/javascript")
        match = re.fullmatch(r"/api/matches/(short|full|denied|duel-attack|duel-defense)/artifacts/replay-([123])", path)
        if match:
            if match[1] == "denied":
                return self.content(b'{"error":"unauthorized"}', "application/json", 401)
            if match[1].startswith("duel-"):
                if self.decisive_replays is None or match[2] != "3":
                    return self.send_error(404)
                data = (self.decisive_replays / (match[1] + ".replay.json")).read_bytes()
            elif match[1] == "short":
                data = gzip.decompress(self.demo.read_bytes())
            else:
                data = (self.replays / ("showcase-" + match[2] + ".replay.json")).read_bytes()
            return self.content(data, "application/json")
        if not path.startswith("/observer/"):
            return self.send_error(404)
        relative = path[len("/observer/"):]
        target = (self.site / relative).resolve()
        if not target.is_relative_to(self.site) or not target.is_file():
            return self.send_error(404)
        plain = target.name.removesuffix(".gz")
        kind = "application/wasm" if plain.endswith(".wasm") else "application/octet-stream" if plain.endswith(".data") else mimetypes.guess_type(plain)[0] or "application/octet-stream"
        if plain.endswith(".js"):
            kind = "application/javascript"
        return self.content(target.read_bytes(), kind, compressed=target.suffix == ".gz")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--site", required=True, type=Path)
    parser.add_argument("--replays", required=True, type=Path)
    parser.add_argument("--decisive-replays", type=Path)
    parser.add_argument("--port", type=int, default=5197)
    args = parser.parse_args()
    root = Path(__file__).resolve().parent.parent
    handler = functools.partial(Handler, site=args.site.resolve(), replays=args.replays.resolve(), demo=root / "game/Assets/Game/Resources/ObserverDemo.bytes",
                                decisive_replays=args.decisive_replays.resolve() if args.decisive_replays else None)
    server = ThreadingHTTPServer(("127.0.0.1", args.port), handler)
    print("Observer acceptance host: http://127.0.0.1:%d/check.html" % args.port, flush=True)
    server.serve_forever()


if __name__ == "__main__":
    main()
