"""Make a private hand-off, never a deployment. Existing files, links and unknown formats are refused."""
import argparse, collections, hashlib, os, re, stat, zipfile
from pathlib import Path
from restore_observer import verify

ROOT=Path(__file__).resolve().parents[1]
TOP={"apps","tools","contracts","docs","engine","fixtures","observer","ops","sdk","src","tests"}
ROOTFILES={"README.md",".gitattributes",".gitignore"}
BLOCK={"node_modules","dist","test-results","work","bin","obj",".artifacts","artifacts",".build",".runs",".git",".private","__pycache__","logs",
       "library","usersettings","memorycaptures","recordings","downloads","temp","runtime-data","build","builds","keys","matches","submissions","data",".dotcode",".ssh"}
EXT=set("cs csproj cshtml slnx md txt css html h hpp js js.map mjs ts tsx map json gz png ico jpg jpeg svg webp woff woff2 eot ttf xml mit meta asset bytes fbx mat asmdef unity prefab jslib cpp ps1 py sh policy example".split())
SAFE_NAMES={".gitignore",".gitattributes","LICENSE","NOTICE"}
STATIC=ROOT/"apps/api/wwwroot/observer"
def need(ok,reason):
    if not ok:raise SystemExit(reason)
def files(path):
    for p in sorted(path.iterdir()):
        if path==ROOT and p.name not in TOP|ROOTFILES:continue
        if p.name.lower() in BLOCK and p!=STATIC/"Build":continue
        if p.name.startswith(".") and p.name not in SAFE_NAMES:continue
        info=p.lstat()
        need(not (getattr(info,"st_file_attributes",0)&stat.FILE_ATTRIBUTE_REPARSE_POINT) and
             not p.is_symlink() and p.resolve()==p,"redirected path")
        if p.is_dir():
            yield from files(p); continue
        rel=p.relative_to(ROOT).as_posix()
        need(p.is_file() and (p.name in SAFE_NAMES or p.suffix[1:].lower() in EXT),"unknown file type: "+rel)
        need(not re.search(r"(?i)appsettings.*\.json$|manifest\.private|migration-ledger|\.env$|\.env\.|^secrets",p.name)
             or p.name=="contest.env.example","configuration: "+rel)
        yield p
def main():
    ap=argparse.ArgumentParser()
    ap.add_argument("--out",type=Path,help="New zip outside source root; no output means dry-run")
    a=ap.parse_args()
    if STATIC.exists():verify(STATIC)
    sources=list(files(ROOT))
    allnames={p.relative_to(ROOT).as_posix().casefold() for p in sources}
    need(len(allnames)==len(sources),"case-insensitive alias")
    for needed in ("README.md","apps/api/Program.cs","tools/migrate/Program.cs","engine/Frozen.csproj","apps/web/package-lock.json",
                   "tests/acceptance/LegacyFixture/Program.cs","tests/migration/rejections.py","contracts/r3-baseline.json"):
        need(needed.casefold() in allnames,"missing "+needed)
    manifest={}
    for p in sources:
        rel=p.relative_to(ROOT).as_posix()
        data=p.read_bytes()
        need(not re.search(rb"-----BEGIN[ ][^-]*PRIVATE KEY-----|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[\w]{40,}|AKIA[0-9A-Z]{16}|xox[baprs]-[A-Za-z0-9-]{20,}|<key[ ]id=.+version=",data),
             "possible secret in "+rel)
        need(b"SQLite format 3\x00" not in data[:16],"SQLite file")
        manifest[rel]=hashlib.sha256(data).hexdigest()
    print("Files / uncompressed bytes:",len(sources),sum(p.stat().st_size for p in sources))
    print("Grouped:",dict(collections.Counter(p.relative_to(ROOT).parts[0] for p in sources)))
    if a.out is None:return
    out=a.out.absolute()
    need(out.suffix.lower()==".zip" and not out.exists() and not out.is_symlink() and out.parent.is_dir() and
         out.parent.resolve()==out.parent and not out.is_relative_to(ROOT),"use fresh ZIP outside source root")
    with zipfile.ZipFile(out,"x",compression=zipfile.ZIP_DEFLATED,compresslevel=6) as z:
        for name in manifest:
            z.write(ROOT/name,"TSR-R4/"+name)
        z.writestr("TSR-R4/FILES.sha256","".join(h+"  "+n+"\n" for n,h in sorted(manifest.items())))
    with zipfile.ZipFile(out) as z:
        need(z.testzip() is None and len(z.infolist())==len(sources)+1,"archive failed")
        for name,expected in manifest.items():
            need(hashlib.sha256(z.read("TSR-R4/"+name)).hexdigest()==expected,"source changed: "+name)
    print("Verified ZIP:",out.name,out.stat().st_size,hashlib.sha256(out.read_bytes()).hexdigest())
if __name__=="__main__":main()
