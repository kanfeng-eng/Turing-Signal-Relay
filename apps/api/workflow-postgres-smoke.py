import datetime as dt
import argparse, concurrent.futures, contextlib, importlib.util, json, os, pathlib, sqlite3, subprocess, tempfile, threading, time, uuid
import http.cookiejar, urllib.request, urllib.error
root=pathlib.Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location("roundtrip",root/"tests/migration/roundtrip.py")
mod=importlib.util.module_from_spec(spec);spec.loader.exec_module(mod)
p=argparse.ArgumentParser()
p.add_argument("--runtime",type=pathlib.Path,required=True)
p.add_argument("--pg-bin",type=pathlib.Path,required=True)
a=p.parse_args()
e=mod.clean_env()
pw="Synthetic_R4!NotARealPassword_2026"
fi=root/"tests/acceptance/.artifacts/bin/LegacyFixture/release/LegacyFixture.dll"
mig=root/"tools/migrate/bin/Release/net10.0/Migrate.dll"
api=root/"apps/api/bin/Release/net10.0/Platform.dll"
with tempfile.TemporaryDirectory(dir=root/"tests/acceptance/work",prefix="tsr-r4-pgworkflow-") as name:
 work=pathlib.Path(name)
 old=work/"legacy"; out=work/"post"
 build_fixture=subprocess.run([a.runtime,fi,old,root/"fixtures"],env=e,cwd=work,capture_output=True,text=True); assert build_fixture.returncode==0,build_fixture.stderr[-2000:]
 meta=json.loads((old/"fixture.json").read_text(encoding="utf-8")); assert meta.get("fakeFixture") is True
 mod.extend_fixture(old)
 with mod.local_pg(a.pg_bin.resolve(strict=True),work) as (local,pg):
  args=["--source",old/"data","--sandbox",old/"sandbox","--fixture"]
  h=json.loads(mod.run([a.runtime,mig,"inspect",*args],env=local,cwd=work))["snapshotSha256"]
  imported=mod.run([a.runtime,mig,"import",*args,"--dest",out,"--postgres","--expect-sha256",h],env=local,cwd=work)
  assert json.loads(imported)["ok"]
  origin="http://127.0.0.1:"+str(mod.free_port())
  env=dict(local,ASPNETCORE_URLS=origin,ASPNETCORE_ENVIRONMENT="Development",TSR_DATA=str(out/"data"),OfficialAi__Enabled="true", Logging__LogLevel__Default="Warning")
  def client(): return urllib.request.build_opener(urllib.request.ProxyHandler({}),urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
  def call(c,path,status,body=None,tok=None):
   headers={"Content-Type":"application/json"}
   if tok: headers["X-CSRF-TOKEN"]=tok
   req=urllib.request.Request(origin+path,headers=headers,data=json.dumps(body).encode() if body is not None else None)
   try:
    with c.open(req,timeout=20) as x: n,b=x.status,x.read()
   except urllib.error.HTTPError as x: n,b=x.code,x.read()
   if status is not None: assert n==status,(path,n,status,b[:200])
   v=json.loads(b) if b else None
   return (n,v) if status is None else v
  def login(role):
   c=client(); t=call(c,"/api/session/csrf",200)["token"]
   call(c,"/api/session/login",200,{"username":meta[role]["user"],"password":pw},t)
   return c,call(c,"/api/csrf",200)["token"]
  def parallel(fn,n):
   g=threading.Barrier(n)
   def r(k): g.wait(timeout=5); return fn(k)
   with concurrent.futures.ThreadPoolExecutor(n) as pool: return list(pool.map(r,range(n)))
  with (work/"api.log").open("w+",encoding="utf-8") as log:
   proc=subprocess.Popen([a.runtime,api],env=env,cwd=api.parent,stdout=log,stderr=log)
   try:
    anon=client()
    for _ in range(90):
     try: call(anon,"/health",200); break
     except OSError: time.sleep(.2)
    else: raise RuntimeError("start failed")
    ca,ta=login("a"); cb,tb=login("b"); cc,tc=login("c")
    call(anon,"/api/judge/reviews",401); call(ca,"/api/judge/reviews",403)
    sid=meta["selectable"]["id"]; b=meta["opponent"]["id"]
    path="/api/invitations"
    inv=call(ca,path,200,{"targetTeamId":meta["b"]["team"],"submissionId":sid},ta)["id"]
    response=path+"/"+inv+"/respond"; accept={"accept":True,"submissionId":b}
    call(cc,response,404,accept,tc)
    clients=[login("b"),login("b")]
    rs=parallel(lambda k:call(clients[k][0],response,200,accept,clients[k][1]),2)
    assert rs[0]["matchId"]==rs[1]["matchId"] and rs[0]["matchId"]
    call(cb,response,400,{"accept":True,"submissionId":sid},tb)
    quota="/api/lobby/eligibility"
    assert call(ca,quota,200)["practice"]==call(cb,quota,200)["practice"]==1
    assert call(cc,quota,200)["active"]==0
    pg("UPDATE \"Matches\" SET \"Status\"='completed' WHERE \"Kind\"='practice' AND \"Status\"='queued';")
    # Three isolated official AI requests compete for exactly two shared outstanding places.
    official=call(ca,"/api/official-ai",200)
    assert len(official)==22
    contenders=[login("a") for _ in range(3)]
    results=parallel(lambda k:call(contenders[k][0],"/api/official-ai/challenges",None,
       {"ownSubmissionId":sid,"opponentId":official[k]["id"],"requestKey":uuid.uuid4().hex},contenders[k][1]),3)
    assert sorted(x[0] for x in results)==[200,200,400],results
    assert call(ca,quota,200)["officialAi"]==2
    other=call(cb,path,200,{"targetTeamId":meta["a"]["team"],"submissionId":b},tb)["id"]
    pending=path+"/"+other+"/respond"
    call(ca,pending,400,{"accept":True,"submissionId":sid},ta)
    assert any(x["id"]==other and x["status"]=="pending" for x in call(ca,path,200)["incoming"])
    pg("UPDATE \"Matches\" SET \"Status\"='completed' WHERE \"Kind\"='official-ai' AND \"Status\"='queued';")
    call(ca,pending,200,{"accept":True,"submissionId":sid},ta)
    assert call(ca,quota,200)["practice"]==1
    mark=(dt.datetime.now(dt.timezone.utc)+dt.timedelta(hours=8)).date()-dt.timedelta(days=2)
    boundary=dt.datetime.combine(mark,dt.time(),tzinfo=dt.timezone.utc)-dt.timedelta(hours=8)
    def ticks(value):
     delta=value-dt.datetime(1,1,1,tzinfo=dt.timezone.utc)
     return (delta.days*86400+delta.seconds)*10000000+delta.microseconds*10
    assert all(len(k)==32 and all(c in "0123456789abcdef" for c in k) for k in (sid,meta["hidden"]["id"]))
    pg(f"""UPDATE "Submissions" SET "CreatedUtc"={ticks(boundary-dt.timedelta(seconds=1))} WHERE "Id"='{sid}';
      UPDATE "Submissions" SET "CreatedUtc"={ticks(boundary)} WHERE "Id"='{meta['hidden']['id']}';""")
    heat=call(ca,"/api/submissions/activity-heatmap",200)
    by_day={row["date"]:row["counts"] for row in heat["days"]}
    assert heat["offset"]=="+08:00" and by_day[str(mark-dt.timedelta(days=1))][23]>=1 and by_day[str(mark)][0]>=1
    selftest={"firstSubmissionId":sid,"secondSubmissionId":meta["hidden"]["id"],"requestKey":uuid.uuid4().hex}
    call(ca,"/api/self-tests",200,selftest,ta)
    active=call(ca,quota,200)
    assert active["practice"]==1 and active["selfTest"]==1 and active["available"]==0,active
    call(ca,"/api/official-ai/challenges",400,
        {"ownSubmissionId":sid,"opponentId":official[0]["id"],"requestKey":uuid.uuid4().hex},ta)
    print("PASS PostgreSQL shared two slots, three concurrent official requests, both-team accounting, retryable pending, same-account same-version idempotency, outsider/wrong version, judge ACL")
   except Exception:
    log.seek(0); print(log.read()[-3200:]); raise
   finally:
    proc.terminate()
    try: proc.wait(8)
    except subprocess.TimeoutExpired: proc.kill();proc.wait(8)

