"""No production: current R4 static SDK downloads and original registration through Vite, in a fresh R3 synthetic copy."""
import argparse, hashlib, io, json, os, sys, tempfile
from pathlib import Path
from zipfile import ZipFile
from playwright.sync_api import sync_playwright, expect
ROOT=Path(__file__).resolve().parents[2]
sys.path.insert(0,str(ROOT/"tests/migration"))
sys.path.insert(0,str(ROOT/"ops"))
from roundtrip import clean_env,run
from demo import local,port
def require(ok,what):
    if not ok:raise ValueError(what)
def main():
    p=argparse.ArgumentParser()
    p.add_argument("--runtime",type=Path,required=True)
    p.add_argument("--browser",type=Path,required=True)
    p.add_argument("--api",type=Path,default=ROOT/"apps/api/bin/Release/net10.0/Platform.dll")
    args=p.parse_args()
    sdk=ROOT/"apps/api/wwwroot/downloads"; web=ROOT/"apps/web"
    fixtures=ROOT/"tests/acceptance/.artifacts/bin/LegacyFixture/release/LegacyFixture.dll"
    base=ROOT/"tests/acceptance/work"; base.mkdir(exist_ok=True)
    require(base.resolve()==base,"redirected tmp")
    with tempfile.TemporaryDirectory(dir=base,prefix="sdk-reg-") as tmp:
        path=Path(tmp).resolve();old=path/"legacy"
        require(path.parent==base and path.name.startswith("sdk-reg-"),"invalid tmp")
        env=clean_env();run([args.runtime,fixtures,old,ROOT/"fixtures"],env=env,cwd=path)
        require(json.loads((old/"fixture.json").read_text(encoding="utf-8"))["fakeFixture"],"synthetic marker missing")
        api=f"http://127.0.0.1:{port()}"; portweb=str(port()); home=f"http://127.0.0.1:{portweb}"
        e=dict(env,TSR_DATA=str(old/"data"),TSR_REPOSITORY=str(ROOT),ASPNETCORE_WEBROOT=str(ROOT/"apps/api/wwwroot"),
               ASPNETCORE_URLS=api,DOTNET_ENVIRONMENT="Production",ASPNETCORE_ENVIRONMENT="Production")
        node=["node",web/"node_modules/vite/bin/vite.js","preview","--strictPort","--port",portweb]
        with sync_playwright() as p:
            browser=p.chromium.launch(executable_path=str(args.browser),headless=True,
                args=["--disable-background-networking","--disable-default-apps","--disable-sync","--no-proxy-server"])
            try:
                with local([args.runtime,args.api.resolve(strict=True)],e,path,api+"/health"):
                    request=browser.new_context()
                    try:
                        res=request.request.get(api+"/Register",timeout=10000)
                        require("注册需要 HTTPS" in res.text(),"HTTP default not restricted")
                        print("OK: HTTP registration is closed without explicit test exception",flush=True)
                    finally: request.close()
                e["Registration__AllowHttp"]="true"
                with local([args.runtime,args.api.resolve(strict=True)],e,path,api+"/health"), \
                    local(node,dict(env,TSR_API_ORIGIN=api,TSR_VITE_PORT=portweb),web,home+"/login"):
                    context=browser.new_context(locale="zh-CN",service_workers="block")
                    context.route("**/*",lambda r:r.continue_() if r.request.url.startswith(home+"/") else r.abort())
                    page=context.new_page()
                    try:
                        for asset,kind in [("TuringSignalRelay-sdk.zip","application/zip"),("submission-template.zip","application/zip"),
                                           ("TuringSignalRelay-frontline-rules.md","text/markdown")]:
                            response=page.request.get(home+"/downloads/"+asset)
                            require(response.status==200 and kind in response.headers["content-type"],"unexpected download for %s: %s %s"%(asset,response.status,response.headers.get("content-type")))
                            content=response.body()
                            require(hashlib.sha256(content).digest()==hashlib.sha256((sdk/asset).read_bytes()).digest(),"download SHA mismatch")
                            if asset.endswith(".zip"):
                                with ZipFile(io.BytesIO(content)) as z:
                                    require(z.testzip() is None,"ZIP integrity")
                                    if asset=="submission-template.zip":
                                        require(z.namelist()==["manifest.json","ai.cpp"] and
                                                json.loads(z.read("manifest.json"))["schema"]=="tsr-submission-v1","invalid template")
                        print("OK: three authorized public downloads actual HTTP MIME, SHA and ZIP",flush=True)
                        page.goto(home+"/login")
                        page.get_by_role("link",name="前往赛事注册").click()
                        expect(page.get_by_role("heading",name="注册选手账号")).to_be_visible()
                        page.locator("#Username").fill("sdk-local-player")
                        page.locator("#Password").fill("OnlyFixture!2026")
                        page.locator("#ConfirmPassword").fill("OnlyFixture!2026")
                        with page.expect_response(lambda res:res.url.startswith(home+"/Register") and res.request.method=="POST") as posted:
                            page.get_by_role("button",name="创建账号并登录").click()
                        require(posted.value.status==302,"registration did not redirect after server accepted")
                        page.goto(home+"/team")
                        expect(page.get_by_role("heading",name="我的队伍")).to_be_visible()
                        require(page.request.get(home+"/api/session").json()["teamId"] is None,"register without team must preserve onboarding")
                        print("R4_SDK_REGISTER_PASS",flush=True)
                    finally:context.close()
            finally:browser.close()
if __name__=="__main__":main()
