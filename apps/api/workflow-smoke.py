"""Test-only M2 checks against an existing disposable R3 synthetic fixture."""
from contextlib import closing
import argparse, concurrent.futures, http.cookiejar, json, os, pathlib, shutil, socket, sqlite3, subprocess, tempfile, threading, time
import urllib.request, urllib.error
p=argparse.ArgumentParser()
p.add_argument("--fixture",type=pathlib.Path,required=True)
p.add_argument("--runtime",required=True)
p.add_argument("--dll",type=pathlib.Path,required=True)
a=p.parse_args()
m=json.loads((a.fixture/"fixture.json").read_text(encoding="utf-8"))
assert {"a","b","hidden","archived","opponent","selectable"}<=m.keys()
password="Synthetic_R4!NotARealPassword_2026"
with tempfile.TemporaryDirectory(prefix="tsr-m2-synthetic-") as raw:
 root=pathlib.Path(raw)
 source=a.fixture/"data"/"contest.db"
 assert source.is_file()
 with closing(sqlite3.connect(source.resolve().as_uri()+"?mode=ro",uri=True)) as src, closing(sqlite3.connect(root/"contest.db")) as clone:
  src.backup(clone)
  owner=clone.execute("SELECT Id FROM AspNetUsers WHERE UserName=?",(m["a"]["user"],)).fetchone()[0]
  clone.executemany("UPDATE Submissions SET UploaderUserId=? WHERE Id=?",[(owner,m[k]["id"]) for k in ("archived","selectable")])
  clone.execute("UPDATE Submissions SET Status=? WHERE Id=?",("failed",m["hidden"]["id"]))
  clone.commit()
 env={k:v for k,v in os.environ.items() if not k.upper().startswith(("TSR_","ASPNETCORE_","DOTNET_","KESTREL__","REGISTRATION__","OFFICIALAI__"))}
 env.update(TSR_DATA=raw,ASPNETCORE_ENVIRONMENT="Development")
 with socket.socket() as sock:
  sock.bind(("127.0.0.1",0)); origin="http://127.0.0.1:"+str(sock.getsockname()[1])
 def client(): return urllib.request.build_opener(urllib.request.ProxyHandler({}),urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
 def call(c,path,status,method="GET",body=None,token=None):
  h={"Content-Type":"application/json"}
  if token: h["X-CSRF-TOKEN"]=token
  req=urllib.request.Request(origin+path,method=method,headers=h,data=json.dumps(body).encode() if body is not None else None)
  try:
   with c.open(req,timeout=10) as r: n,b=r.status,r.read()
  except urllib.error.HTTPError as e: n,b=e.code,e.read()
  assert n==status,(path,n,status,b[:160])
  return json.loads(b) if b else None
 def signed(account):
  c=client()
  token=call(c,"/api/session/csrf",200)["token"]
  call(c,"/api/session/login",200,"POST",{"username":account["user"],"password":password},token)
  return c,call(c,"/api/csrf",200)["token"]
 with (root/"test.log").open("w+",encoding="utf-8") as log:
  proc=subprocess.Popen([a.runtime,str(a.dll.resolve()),"--urls",origin],cwd=a.dll.resolve().parent,env=env,stdout=log,stderr=log)
  try:
   anon=client()
   for _ in range(80):
    try: call(anon,"/health",200); break
    except OSError: time.sleep(.2)
   else: log.seek(0); raise RuntimeError(log.read()[-3000:])
   call(anon,"/api/me/ai-versions",401)
   ca,ta=signed(m["a"]); cb,tb=signed(m["b"])
   vers="/api/me/ai-versions"
   assert m["archived"]["id"] in [v["id"] for v in call(ca,vers+"?archived=true",200)["versions"]]
   hidden=vers+"/"+m["hidden"]["id"]
   call(ca,hidden+"/show",400,"POST")
   call(cb,hidden+"/show",404,"POST",token=tb)
   call(ca,hidden+"/show",204,"POST",token=ta)
   call(ca,hidden+"/hide",204,"POST",token=ta)
   call(ca,vers+"/"+m["selectable"]["id"]+"/archive",409,"POST",token=ta)
   call(ca,"/api/team/create",409,"POST",{"name":"Should not replace"},ta)
   q=call(ca,"/api/lobby/eligibility",200)
   assert q["active"]==q["selfTest"]+q["practice"]+q["officialAi"] and q["eligible"]
   def quota(c): return call(c,"/api/invitations",200)["pendingInvitationCount"]
   assert quota(ca)==quota(cb)==0
   route="/api/invitations"
   proposal={"targetTeamId":m["b"]["team"],"submissionId":m["selectable"]["id"]}
   for _ in range(5):
    inv=call(ca,route,200,"POST",proposal,ta)["id"]
    assert quota(ca)==quota(cb)==1
    call(cb,route+"/"+inv+"/cancel",404,"POST",{},tb)
    call(ca,route+"/"+inv+"/cancel",200,"POST",{},ta)
    assert quota(ca)==quota(cb)==0
   inv=call(ca,route,200,"POST",proposal,ta)["id"]
   call(cb,route+"/"+inv+"/respond",200,"POST",{"accept":False},tb)
   assert quota(ca)==quota(cb)==0
   # Introduce an isolated quota fixture with different pairs; the real limit remains five.
   t1=m["a"]["team"]
   t2=m["c"]["team"]
   with closing(sqlite3.connect(root/"contest.db")) as c, c:
    for n in range(5):
     f,t=(t1,t2) if n%2 else (t2,t1)
     c.execute("INSERT INTO MatchInvitations(Id,FromTeamId,ToTeamId,FromSubmissionId,Status,CreatedUtc,ExpiresUtc) VALUES(?,?,?,?,?,?,?)",
               (f"{5000+n:032x}",f,t,m["selectable"]["id"],"pending","2026-01-01 00:00:00","2099-01-01 00:00:00"))
   assert quota(ca)==5 and quota(cb)==0
   own_error=call(ca,route,400,"POST",proposal,ta)["error"]
   assert own_error.startswith("本队待应答约战邀请已满")
   target_error=call(cb,route,400,"POST",{"targetTeamId":t1,"submissionId":m["opponent"]["id"]},tb)["error"]
   assert target_error=="对方队伍待应答约战邀请已满，请稍后重试或选择其他队伍。"
   with closing(sqlite3.connect(root/"contest.db")) as c, c:
    c.execute("UPDATE MatchInvitations SET ExpiresUtc=? WHERE Id=?",("2026-01-02 00:00:00",f"{5000:032x}"))
   assert quota(ca)==4
   new=call(ca,"/api/invitations",200,"POST",{"targetTeamId":m["b"]["team"],"submissionId":m["selectable"]["id"]},ta)
   path="/api/invitations/"+new["id"]+"/respond"
   payload={"accept":True,"submissionId":m["opponent"]["id"]}
   clients=[signed(m["b"]),signed(m["b"])]
   barrier=threading.Barrier(2)
   def respond(pair): barrier.wait(); return call(pair[0],path,200,"POST",payload,pair[1])["matchId"]
   with concurrent.futures.ThreadPoolExecutor(2) as pool: ids=list(pool.map(respond,clients))
   assert ids[0] and ids[0]==ids[1],ids
   assert quota(ca)==4 and quota(cb)==0
   call(cb,path,400,"POST",{"accept":True,"submissionId":m["selectable"]["id"]},tb)
   call(ca,path,404,"POST",payload,ta)
   print("PASS: version privacy/CSRF/hide+show/protected archive; joined team conflict; shared quota; concurrent same-actor acceptance returns one match")
  finally:
   proc.terminate()
   try: proc.wait(timeout=8)
   except subprocess.TimeoutExpired: proc.kill(); proc.wait(timeout=8)

