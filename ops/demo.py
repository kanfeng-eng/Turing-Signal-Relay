"""Single-user, synthetic, loopback-only R4 preview. No inherited contest configuration, services or Worker."""
from __future__ import annotations
import argparse, contextlib, json, os, re, shutil, socket, subprocess, sys, tempfile, time
import urllib.request, urllib.error, webbrowser
from pathlib import Path
from restore_observer import verify
from observer_preview import inspect as observer_candidate

ROOT=Path(__file__).resolve().parents[1]
NO_WIN=getattr(subprocess,"CREATE_NO_WINDOW",0)
web=ROOT/"apps/web"
def need(test,what):
    if not test: raise SystemExit(what)
def port():
    with socket.socket() as s:
        s.bind(("127.0.0.1",0)); return s.getsockname()[1]
def command(argv,env,cwd):
    check=subprocess.run(argv,env=env,cwd=cwd,capture_output=True,encoding="utf-8",errors="replace",creationflags=NO_WIN,timeout=120)
    need(check.returncode==0,"Demo build or fixture validation failed: "+str(Path(argv[1]).name))
    return check.stdout

@contextlib.contextmanager
def local(argv,env,cwd,ready):
    with subprocess.Popen(argv,cwd=cwd,env=env,creationflags=NO_WIN,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,stdin=subprocess.DEVNULL) as p:
        try:
            opener=urllib.request.build_opener(urllib.request.ProxyHandler({}))
            for i in range(100):
                need(p.poll() is None,"Local demo process stopped")
                try:
                    with opener.open(ready,timeout=2) as res:
                        if res.status==200: break
                except (urllib.error.URLError,TimeoutError):pass
                time.sleep(.2)
            else: raise TimeoutError("Local preview did not start")
            yield p
        finally:
            if p.poll() is None:
                p.terminate()
                try: p.wait(8)
                except subprocess.TimeoutExpired: p.kill();p.wait(8)

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("--runtime",default="dotnet")
    parser.add_argument("--open",action="store_true")
    parser.add_argument("--check",action="store_true")
    parser.add_argument("--observer",help="verified local R4 observer candidate under preview-assets")
    a=parser.parse_args()
    rt=shutil.which(a.runtime); node=shutil.which("node")
    need(rt and node,"Use --runtime <path-to-patched-dotnet> and install Node 22.12+.")
    acc=ROOT/"tests/acceptance"
    fixture=acc/".artifacts/bin/LegacyFixture/release/LegacyFixture.dll"
    mig=ROOT/"tools/migrate/bin/Release/net10.0/Migrate.dll"
    api=ROOT/"apps/api/bin/Release/net10.0/Platform.dll"
    vite=web/"node_modules/vite/bin/vite.js"
    need(all(x.is_file() for x in [fixture,mig,api,vite,web/"dist/index.html"]),"Run the README build steps first.")
    env={k:v for k,v in os.environ.items() if k.upper() in {
        "TEMP","TMP","TMPDIR","SYSTEMROOT","WINDIR","PATH","PATHEXT","USERPROFILE","HOME","APPDATA","LOCALAPPDATA",
        "COMSPEC","LANG","LC_ALL","LD_LIBRARY_PATH","PROCESSOR_ARCHITECTURE"}}
    env.update(DOTNET_NOLOGO="1",DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_ENVIRONMENT="Production",ASPNETCORE_ENVIRONMENT="Production")
    versions=command([rt,"--list-runtimes"],env,ROOT)
    for name in ("Microsoft.AspNetCore.App","Microsoft.NETCore.App"):
        need(any(int(x)>=16 for x in re.findall(r"^"+re.escape(name)+r" 10\.0\.(\d+) ",versions,re.M)),
             "Patched .NET and ASP.NET Core 10.0.16+ are required.")
    original_web=ROOT/"apps/api/wwwroot"
    static=original_web/"observer"
    if a.observer:
        static,_,_=observer_candidate(a.observer)
    elif static.exists():verify(static)
    workroot=acc/"work";workroot.mkdir(exist_ok=True)
    need(workroot.resolve()==workroot,"Refusing redirected work root")
    print("Preparing an isolated R3 fixture and verifying the R4 import...",flush=True)
    with tempfile.TemporaryDirectory(dir=workroot,prefix="preview-") as temp:
        work=Path(temp).resolve()
        need(work.parent==workroot and work.name.startswith("preview-"),"invalid scratch path")
        source=work/"legacy";dest=work/"r4"
        command([rt,fixture,source,ROOT/"fixtures"],env,work)
        meta=json.loads((source/"fixture.json").read_text(encoding="utf-8"))
        need(meta["fakeFixture"] is True,"not a fixture")
        args=["--source",source/"data","--sandbox",source/"sandbox","--fixture"]
        fingerprint=json.loads(command([rt,mig,"inspect",*args],env,work))["snapshotSha256"]
        for operation in ("import","verify"):
            proof=json.loads(command([rt,mig,operation,*args,"--expect-sha256",fingerprint,"--dest",dest],env,work))
            need(proof["fixture"] is True and proof["result"]=="identical","migration failed")
        static_root=original_web
        if a.observer:
            # Assemble a private per-run web root: never mix WebGL builds, and
            # preserve the registration/static/download paths in the candidate view.
            static_root=work/"wwwroot"
            static_root.mkdir()
            for name in ("css","images","js","vendor","downloads"):
                source=original_web/name
                if not source.exists():continue
                need(source.resolve()==source and not any(x.resolve()!=x for x in source.rglob("*")),
                     "Redirected preview static source.")
                shutil.copytree(source,static_root/name)
            shutil.copytree(static,static_root/"observer")
        url="http://127.0.0.1:"+str(port())
        api_env=dict(env,ASPNETCORE_URLS=url,TSR_DATA=str(dest/"data"),TSR_REPOSITORY=str(ROOT),
                     ASPNETCORE_WEBROOT=str(static_root),TrialCatalog__Enabled="false",Dossier__Enabled="false",Registration__AllowHttp="true")
        with local([rt,api],api_env,work,url+"/health") as backend:
            frontend=str(port());home="http://127.0.0.1:"+frontend+"/login"
            client=dict(env,TSR_API_ORIGIN=url,TSR_VITE_PORT=frontend)
            with local([node,vite,"preview","--host","127.0.0.1","--strictPort","--port",frontend],client,web,home) as app:
                print("R4 ready. Temporary local sample only:",home,flush=True)
                print("Sample user:",meta["a"]["user"],"  Sample password: Synthetic_R4!NotARealPassword_2026",flush=True)
                print("Ctrl+C to close. Automatic shutdown after 30 minutes.",flush=True)
                if a.open and not a.check:webbrowser.open(home)
                if not a.check:
                    until=time.monotonic()+1800
                    while time.monotonic()<until and app.poll() is None and backend.poll() is None:time.sleep(.5)
    print("Local demo stopped. No Worker or real account was used.")
if __name__=="__main__":
    try:main()
    except KeyboardInterrupt:print("Demo stopped.")
