"""Offline integrity check for explicitly staged R4 observer candidates (never deployed)."""
import argparse, gzip, hashlib, json, re, stat, zipfile
from pathlib import Path

ROOT=Path(__file__).resolve().parents[1]
BASE=ROOT/"preview-assets"
FIXED={"observer-config.json","monitor-20261219.css","monitor-20261219.js","index.html","ThirdParty/ObserverFont-OFL.txt",
       "ThirdParty/ObserverFont-SOURCE.json","ThirdParty/KayKit-Valley-CC0.txt","ThirdParty/KayKit-Valley-SOURCE.json"}
KIND={"loaderUrl": "loader.js", "frameworkUrl": "framework.js.gz", "codeUrl":"wasm.gz", "dataUrl":"data.gz"}
def need(ok,what):
    if not ok:raise ValueError(what)
def regular(p):
    return p.is_file() and p.resolve()==p and not getattr(p.lstat(),"st_file_attributes",0)&stat.FILE_ATTRIBUTE_REPARSE_POINT
def inspect(name):
    need(bool(re.fullmatch(r"r4(?:-[a-z0-9]+){0,3}",name)),"invalid candidate name")
    folder=BASE/name; root=folder/"observer"; manifest=folder/"manifest.json"
    need(root.is_dir() and root.resolve()==root and regular(manifest) and manifest.stat().st_size<32768,"invalid candidate folder")
    meta=json.loads(manifest.read_text(encoding="utf-8-sig"))
    need(meta.get("schema")=="tsr-local-observer-candidate-v1" and meta.get("status")=="preview-only" and
         meta.get("unity")=="6000.6.8f1","unsupported preview manifest")
    declared={}
    for item in meta["resources"]:
        relative=item["path"]
        need(relative in FIXED or bool(re.fullmatch(r"Build/[0-9a-f]{12,64}\.(?:wasm\.gz|data\.gz|framework\.js\.gz|loader\.js)",relative)),
             "unexpected observer resource")
        need(relative not in declared,"duplicate resource")
        file=root/relative
        n=item["bytes"]
        need(type(n) is int and 0<n<=9000000 and regular(file) and file.stat().st_size==n,"observer resource replaced")
        data=file.read_bytes()
        need(hashlib.sha256(data).hexdigest()==item["sha256"],"observer digest mismatch")
        if relative.endswith(".gz"):
            need(len(gzip.decompress(data))>0,"gzip empty")
        declared[relative]=item
    need(len(declared)==12 and set(declared)=={p.relative_to(root).as_posix() for p in root.rglob("*") if p.is_file()},"observer file inventory drift")
    cfg=json.loads((root/"observer-config.json").read_text(encoding="utf-8-sig"))
    links=set()
    for field,suffix in KIND.items():
        link=cfg[field]
        need(link in declared and link.startswith("Build/") and link.endswith("."+suffix),"invalid observer manifest link")
        links.add(link)
    need(len(links)==4 and set(declared)==FIXED|links and cfg.get("ownReplaySupported") is True,"own replay support missing")
    digest=hashlib.sha256(manifest.read_bytes()).hexdigest()
    print(f"Verified preview {name}: {len(declared)} assets; manifest {digest}",flush=True)
    return root,declared,manifest

def main():
    p=argparse.ArgumentParser();p.add_argument("name")
    p.add_argument("--out",type=Path,help="optional new ZIP outside project (no publishing)")
    a=p.parse_args()
    root,files,meta=inspect(a.name)
    if a.out:
        out=a.out.absolute()
        need(out.suffix==".zip" and out.parent.resolve()==out.parent and not out.is_relative_to(ROOT) and
             not out.exists() and not out.is_symlink(),"use new private archive outside project")
        with zipfile.ZipFile(out,"x",compression=zipfile.ZIP_DEFLATED,compresslevel=6) as z:
            z.write(meta,f"preview-assets/{a.name}/manifest.json")
            for name in sorted(files):
                z.write(root/name,f"preview-assets/{a.name}/observer/{name}")
        with zipfile.ZipFile(out) as z:
            if z.testzip()!=None:raise ValueError("archive check failed")
            for name,obj in files.items():
                need(hashlib.sha256(z.read(f"preview-assets/{a.name}/observer/{name}")).hexdigest()==obj["sha256"],"archive content changed")
        print("Verified local preview ZIP:",out.name,out.stat().st_size,hashlib.sha256(out.read_bytes()).hexdigest())
if __name__=="__main__":main()
