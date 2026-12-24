#!/usr/bin/env python3
"""Loopback-only functional regressions. Fresh temporary data, synthetic teams, no Worker."""
import argparse, contextlib, json, os, re, secrets, shutil, socket, sqlite3, subprocess, tempfile, time
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
from urllib.request import build_opener, ProxyHandler, Request
from urllib.error import HTTPError
from playwright.sync_api import expect, sync_playwright

def check(ok, what):
    print("PASS" if ok else "FAIL", what, flush=True)
    if not ok: failures.append(what)

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("platform", type=Path, help="Path to published Platform.dll")
parser.add_argument("--webroot", type=Path, help="Optional wwwroot override")
parser.add_argument("--browser", type=Path, help="Optional approved Chromium executable")
parser.add_argument("--dotnet", default="dotnet")
parser.add_argument("--rematch", action="store_true", help="Also test the independent opt-in rematch feature")
args=parser.parse_args()
if not __debug__: raise SystemExit("Run without -O to retain assertions.")
dll=args.platform.resolve(strict=True)
web=(args.webroot or dll.parent/"wwwroot").resolve(strict=True)
failures=[]
def ident(): return secrets.token_hex(16)
@contextlib.contextmanager
def local_site(directory):
    with contextlib.closing(socket.socket()) as sock:
        sock.bind(("127.0.0.1",0))
        addr="http://127.0.0.1:"+str(sock.getsockname()[1])
    env={k:v for k,v in os.environ.items() if not k.lower().startswith((
        "tsr_", "kestrel__", "aspnetcore_", "officialai__", "registration__", "trialcatalog__",
        "rematch__", "dossier__", "matchqueue__"))}
    env.update(ASPNETCORE_ENVIRONMENT="Production", DOTNET_ENVIRONMENT="Production",
               TSR_DATA=str(directory/"db"), TSR_REPOSITORY=str(directory),
               ASPNETCORE_URLS=addr, OfficialAi__Enabled="true", Registration__AllowHttp="true",
               Dossier__Enabled="false",TrialCatalog__Enabled="false",Rematch__Enabled=str(args.rematch))
    shutil.copytree(web,directory/"wwwroot")
    with (directory/"platform.log").open("wb") as log:
        proc=subprocess.Popen([args.dotnet,str(dll)], cwd=directory, env=env, stdout=log, stderr=log)
        try:
            op=build_opener(ProxyHandler({}))
            for _ in range(150):
                try:
                    if op.open(addr+"/health",timeout=1).status==200: break
                except OSError: pass
                if proc.poll() is not None: raise RuntimeError("Loopback server startup failed")
                time.sleep(.2)
            else: raise RuntimeError("Loopback startup timeout")
            yield addr
        finally:
            proc.terminate()
            try: proc.wait(timeout=10)
            except subprocess.TimeoutExpired: proc.kill(); proc.wait()

def register(browser,url,team):
    context=browser.new_context(locale="zh-CN",service_workers="block",viewport={"width":1280,"height":860})
    context.route("**/*",lambda r:r.continue_() if r.request.url.startswith(url+"/") else r.abort())
    page=context.new_page()
    page.set_default_timeout(9000)
    page.on("pageerror",lambda exc:failures.append("JS: "+str(exc)[:130]))
    page.goto(url+"/Register")
    pw="Synth1!_"+ident()
    page.fill("#Username","fixture"+ident()[:10]); page.fill("#Password",pw)
    page.fill("#ConfirmPassword",pw);page.fill("#TeamName",team)
    page.click("form button[type=submit]")
    page.wait_for_selector(".relay-sidebar",state="attached")
    return context, page

def test(browser,url,directory):
    a,page=register(browser,url,"River")
    b,other=register(browser,url,"Hill")
    page.goto(url+"/Team")
    def rename(name):
        page.fill("#team-name",name)
        with page.expect_response(lambda r:r.url==url+"/api/team" and r.request.method=="POST") as r:
            page.click("#team-rename-form button")
        page.wait_for_load_state("networkidle")
        return r.value.status
    check(rename(" hILL  ")==400,"existing team name rejected ignoring ASCII case and whitespace")
    check(rename("RIVER")==200,"own team's case-only correction allowed")
    db=directory/"db/contest.db"
    def sender(ctx):
        csrf=ctx.request.get(url+"/api/csrf").json()["token"]
        cookies="; ".join(c["name"]+"="+c["value"] for c in ctx.cookies())
        def post(name):
            req=Request(url+"/api/team",data=json.dumps({"name":name}).encode(),headers={
                "X-CSRF-TOKEN":csrf,"Cookie":cookies,"Content-Type":"application/json"})
            try: return build_opener(ProxyHandler({})).open(req,timeout=15).status
            except HTTPError as e: return e.code
        return post
    first,second=sender(a),sender(b)
    with ThreadPoolExecutor(max_workers=2) as pool:
        statuses=[pool.submit(first,"Ocean"),pool.submit(second,"ocean")]
        check(sorted(f.result() for f in statuses)==[200,400],"two concurrent case variants have one winner")
    assert first("River")==200 and second("Hill")==200
    uid,a1,a2,b1,npc=ident(),ident(),ident(),ident(),ident()
    official="0000000000000000000000000000a1ff"
    with contextlib.closing(sqlite3.connect(db)) as conn,conn:
        aid,au=conn.execute("SELECT Id,CaptainUserId FROM Teams WHERE Name='River'").fetchone()
        bid,bu=conn.execute("SELECT Id,CaptainUserId FROM Teams WHERE Name='Hill'").fetchone()
        conn.execute("INSERT INTO Teams(Id,Disqualified,Name) VALUES(?,0,?)",(official,"官方 AI 练习对手"))
        for sid,tid,name,user in [(a1,aid,"Fixture A",au),(a2,aid,"Fixture B",None),
                                   (b1,bid,"Fixture C",bu),(npc,official,"NPC",None)]:
            conn.execute("""INSERT INTO Submissions (Id,TeamId,Note,SourceHash,BinaryHash,Compiler,Status,
            Diagnostic,CreatedUtc,Attempts,DisplayName,Version,UploaderUserId)
            VALUES(?,?,?,?,?,?,'ready','','2026-12-12 07:45:00',1,?,'1.2.0',?)""",
            (sid,tid,"","1"*64,"2"*64,"fixture",name,user))
    page.goto(url+"/Lobby")
    page.select_option("#official-ai-own",a1); page.select_option("#official-ai-opponent",npc)
    with page.expect_response(lambda r:r.url==url+"/api/official-ai/challenges") as response:
        page.click("#official-ai-form button[type=submit]")
    assert response.value.status==200
    page.wait_for_url(url+"/Results?id=*")
    expect(page.locator("#match-conditions")).to_have_count(0)
    mid=page.url.rsplit("=",1)[-1]
    path="/api/matches/"+mid
    page.wait_for_load_state("networkidle")
    check(a.request.get(url+"/TrialCatalog").status==404 and a.request.get(url+"/Dossier").status==404,
          "inactive features remain off")
    page.evaluate("""() => {
        const active=new Set(), start=window.setTimeout, end=window.clearTimeout;
        window.pollTimers=active;
        window.setTimeout=(fn,delay,...rest)=>{
            const id=start(()=>{active.delete(id);fn(...rest);},delay);
            if(delay===10000) active.add(id);
            return id;
        };
        window.clearTimeout=id=>{active.delete(id);end(id)};
        window.setHidden=value=>{
            Object.defineProperty(document,'hidden',{configurable:true,value});
            document.dispatchEvent(new Event('visibilitychange'));
        };
        setHidden(true);
    }""")
    page.click('[data-action="refresh-match"]')
    page.wait_for_selector('[data-action="refresh-match"]:not([disabled])')
    with contextlib.closing(sqlite3.connect(db)) as conn,conn:
        conn.execute("UPDATE Matches SET Status='running' WHERE Id=?",(mid,))
    page.evaluate("()=>{setHidden(false);setHidden(true);setHidden(false)}")
    page.wait_for_timeout(650)
    check("正在比赛" in page.inner_text("#match-status"),"resuming from a hidden tab refreshes queued/running state")
    check(page.evaluate("pollTimers.size") == 1,"exactly one match refresh timer after quick tab switches")
    folder=directory/"db/matches"/mid
    game=lambda s,v:dict(teamBySide=s,result=dict(finalSnapshot=dict(tick=9000,scoreHalfPoints=v)))
    folder.mkdir(parents=True)
    (folder/"series.result.json").write_text(json.dumps(dict(status="completed",decision="total-score",
         totalScoreHalfPoints=[8,6],winnerTeam=0,frontlineCaptures=[1,1],
         games=[game([0,1],[4,2]),game([1,0],[4,4])])),encoding="utf-8")
    for idx in (1,2):
        gp=folder/("game-"+str(idx)); gp.mkdir()
        for side in (0,1):
            (gp/f"ai-{side}.stderr.txt").write_text(f"ROUND-{idx}-SIDE-{side}",encoding="utf-8")
    with contextlib.closing(sqlite3.connect(db)) as conn,conn:
        conn.execute("UPDATE Matches SET Status='completed',ResultDirectory=? WHERE Id=?",("matches/"+mid,mid))
    page.click('[data-action="refresh-match"]')
    page.wait_for_selector(".match-scoreboard")
    with contextlib.closing(sqlite3.connect(db)) as conn:
        seed = conn.execute("SELECT Seed FROM Matches WHERE Id=?", (mid,)).fetchone()[0]
    expect(page.locator("#match-seed")).to_have_text(str(seed))
    expect(page.locator("#match-conditions")).to_contain_text("第一局 A 红、B 蓝，第二局换边")
    expect(page.locator("#match-conditions")).to_contain_text("按双局总分决胜")
    expect(page.locator("#match-conditions")).to_contain_text("相同 AI 版本不等于相同赛况")
    denied = other.evaluate("""async path => {
        const r = await fetch(path, {credentials: "same-origin"});
        return [r.status, (await r.text()).includes('id="match-conditions"')];
    }""", "/Results?id=" + mid)
    check(denied == [404, False], "unrelated team cannot access the seed/conditions card")
    check(True, "completed results show the recorded seed, seat order and decision")
    check(bool(page.locator('[data-action="rematch-original"]').count())==args.rematch,"rematch form respects its feature flag")
    check(a.request.get(url+path+"/logs/1/1").status==403 and a.request.get(url+path+"/logs/2/0").status==403
          and b.request.get(url+path+"/logs/1/own").status==404 and browser.new_context().request.get(url+path+"/logs/1/own").status==401,
          "opposing log, unrelated team and anonymous access denied")
    page.click('[data-action="load-logs"]')
    expect(page.locator("#match-logs")).to_have_text("ROUND-1-SIDE-0")
    page.select_option("#log-game","2")
    check("ROUND-1" not in page.inner_text("#match-logs"),"stale log cleared on round change")
    check(page.get_attribute("#own-log-download","href")==path+"/logs/2/download","own download follows selected game")
    page.select_option("#log-game","1")
    paused=[]
    page.route("**/logs/1/own",lambda r:paused.append(r))
    with page.expect_request("**/logs/1/own"):
        page.click('[data-action="load-logs"]')
    page.select_option("#log-game","2")
    assert len(paused)==1
    try: paused[0].fulfill(status=200,body="LATE-ROUND-1")
    except Exception as e:
        if "route" not in str(e).lower(): raise
    page.wait_for_selector('[data-action="load-logs"]:not([disabled])')
    check("LATE" not in page.inner_text("#match-logs"),"late prior response cannot overwrite a new round")
    page.click('[data-action="load-logs"]')
    expect(page.locator("#match-logs")).to_have_text("ROUND-2-SIDE-1")
    check(True,"round 2 renders swapped-side team log")
    page.route("**/observer/observer-config.json",lambda r:r.fulfill(json={"ownReplaySupported":True}))
    page.reload(wait_until="networkidle")
    check(page.inner_text("#view-replay-load")=="加载 2D 简图" and "btn-primary" in
          page.get_attribute("#own-replay-3d","class").split(),"3D primary with explicit 2D label")
    page.select_option("#view-replay-game","2")
    check(page.get_attribute("#own-replay-3d","href").endswith("&game=2") and
          page.get_attribute("#own-replay-download","href")==path+"/own-replay/2/download",
          "3D link and own export both follow selected game")
    frames=[dict(tick=i*10,units=[[1,0,i,i],[101,1,2,2]],scores=[2,0]) for i in range(3)]
    page.route("**/view-replay/2",lambda r:r.fulfill(json={"type":"tsr-view-replay-v1","terrain":["0"*96]*96,"frames":frames}),times=1)
    page.click("#view-replay-load")
    page.wait_for_selector("#view-replay-canvas:not([hidden])",state="attached")
    page.route("**/view-replay/2",lambda r:r.fulfill(status=503,body=""),times=1)
    page.click("#view-replay-load")
    expect(page.locator("#view-replay-status")).to_contain_text(re.compile("不可用|稍后"))
    check(not page.locator("#view-replay-canvas").is_visible() and page.inner_text("#view-replay-clock")=="" and
          page.is_disabled("#view-replay-play"),"failed 2D reload leaves no stale frame or score")
    page.unroute("**/observer/observer-config.json")
    page.route("**/observer/observer-config.json",lambda r:r.fulfill(status=404,body=""))
    page.reload(wait_until="networkidle")
    check(not page.is_visible("#own-replay-3d") and "btn-primary" in page.get_attribute("#view-replay-load","class").split(),
          "missing observer config keeps 2D primary")
    with contextlib.closing(sqlite3.connect(db)) as conn:
        check(conn.execute("PRAGMA quick_check").fetchone()==("ok",) and not conn.execute("PRAGMA foreign_key_check").fetchall(),
              "test database integrity and foreign keys")
    a.close();b.close()

with tempfile.TemporaryDirectory(prefix="tsr-ui-") as temp, local_site(Path(temp)) as url, sync_playwright() as pw:
    browser=pw.chromium.launch(executable_path=str(args.browser) if args.browser else None,headless=True,
        args=["--disable-background-networking","--disable-default-apps","--disable-sync","--no-first-run"])
    try: test(browser,url,Path(temp))
    finally: browser.close()
if failures: raise SystemExit(f"{len(failures)} regression(s): "+"; ".join(failures))
print("LOCAL_UI_REGRESSION_PASS")
