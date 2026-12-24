
import os,pathlib,subprocess,tempfile,requests,re,html,time,sqlite3,uuid,zipfile,io,json,socket
from playwright.sync_api import sync_playwright
root=pathlib.Path.cwd()
fixture=pathlib.Path(tempfile.mkdtemp(prefix='fixture-',dir=root))
env=dict(os.environ,TSR_DATA=str(fixture),TSR_REPOSITORY=str(root),ASPNETCORE_ENVIRONMENT='Development',OfficialAi__Enabled='true')
edge=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
exe=[str(root/'.sdk/dotnet.exe'),str(root/'server/Platform/bin/Debug/net10.0/Platform.dll')]
port=0
with socket.socket() as sock:
 sock.bind(('127.0.0.1',0));port=sock.getsockname()[1]
url='http://127.0.0.1:'+str(port)
cwd=root/'server/Platform'
pw='Test-Fake-Only-1Ab!'
def cli(*a,password=''):
 r=subprocess.run(exe+list(a),input=password+'\n',text=True,capture_output=True,env=env,cwd=cwd)
 assert r.returncode==0,r.stdout[-800:]+r.stderr[-2400:]
def form(s,p,body,expected=302,skip=False):
 got=s.get(url+p)
 token=re.search(r'name="__RequestVerificationToken"[^>]+value="([^"]+)"',got.text)
 if not skip:
  assert token,(p,got.status_code,got.text[:80])
  body={**body,'__RequestVerificationToken':html.unescape(token.group(1))}
 result=s.post(url+p,data=body,allow_redirects=False)
 assert result.status_code==expected,(p,result.status_code,result.text[:200])
 return result
def csrf(s):
 return {'X-CSRF-TOKEN':s.get(url+'/api/csrf').json()['token']}
def api(s,p,data,expected=200):
 r=s.post(url+p,headers=csrf(s),json=data)
 assert r.status_code==expected,(p,r.status_code,r.text[:300])
 return r.json()
def acct(n,team=''):
 s=requests.Session(); form(s,'/Register',dict(Username=n,Password=pw,ConfirmPassword=pw,TeamName=team));return s
def upload(s,name,package=False):
 if not package:
  r=s.post(url+'/api/submissions',headers=csrf(s),data={'note':name},files={'source':('ai.cpp',b'int main(){return 0;}','text/plain')})
 else:
  b=io.BytesIO()
  with zipfile.ZipFile(b,'w') as z:
   z.writestr('manifest.json',json.dumps(dict(schema='tsr-submission-v1',name=name,version='1.0',entry='ai.cpp',description='fixture')))
   z.writestr('ai.cpp','int main(){return 0;}')
  r=s.post(url+'/api/submission-packages',headers=csrf(s),files={'package':('fixture.zip',b.getvalue(),'application/zip')})
 assert r.status_code==202,(r.status_code,r.text[:300])
 assert 'uploaderUserId' not in r.json()
 return r.json()['id']
def ids(s):
 return {v['id'] for t in s.get(url+'/api/teams').json() for v in t['readySubmissions']}
def archive(s,id,expected=302,restore=False):
 form(s,'/AiVersions?handler='+('Restore' if restore else 'Archive'),{'id':id},expected)
def status(s,id):
 return s.get(url+'/api/submissions/'+id).json()
def login(s,n):
 form(s,'/Login',{'Username':n,'Password':pw})
def key():return uuid.uuid4().hex
cli('migrate')
db=fixture/'contest.db'
with sqlite3.connect(db) as d:
 assert d.execute("select count(*) from __EFMigrationsHistory where MigrationId='20261215153000_SubmissionArchive'").fetchone()[0]==1
 d.execute('alter table Submissions drop column UploaderUserId')
 d.execute('alter table Submissions drop column ArchivedUtc')
 d.execute("delete from __EFMigrationsHistory where MigrationId='20261215153000_SubmissionArchive'")
 d.execute("insert into Teams values ('legacy-team',NULL,0,'Synthetic Legacy Team')")
 d.execute("insert into Submissions values ('legacy-version','legacy-team','fixture','','','','ready','','2026-12-14 09:00:00',0,'Legacy fixture','1')")
cli('migrate');cli('migrate')
with sqlite3.connect(db) as d:
 assert d.execute("select UploaderUserId,ArchivedUtc from Submissions where Id='legacy-version'").fetchone()==(None,None)
 assert d.execute("pragma foreign_key_check").fetchall()==[]
print('Prior-schema migration twice; legacy submission kept unattributed',flush=True)
cli('create-judge','judge-one',password=pw)
log=(fixture/'test-host.log').open('wb')
server=subprocess.Popen(exe+['--urls',url],cwd=cwd,env=env,stdout=log,stderr=subprocess.STDOUT)
try:
 for i in range(70):
  try:
   if requests.get(url+'/health',timeout=.25).status_code==200:break
  except requests.RequestException:time.sleep(.2)
 else:raise RuntimeError('fixture host failed')
 a=acct('alice-one','Team Alpha')
 m=acct('morgan-one')
 b=acct('bobby-one','Team Beta')
 no=acct('no-team')
 j=requests.Session();login(j,'judge-one')
 inv=api(a,'/api/team/member-invitations',{'username':'morgan-one'})
 api(m,'/api/team/member-invitations/'+inv['id']+'/respond',{'accept':True})
 alt=upload(a,'owner pack',True); other=upload(a,'owner base'); queue=upload(a,'owner compiling')
 mate=upload(m,'teammate base'); opp=upload(b,'opponent base'); only=upload(b,'opponent spare')
 with sqlite3.connect(db) as d:
  d.execute("update Submissions set Status='ready' where Id not in (?,?)",(queue,only))
  d.execute("update Submissions set Status='compiling' where Id=?",(queue,))
  d.execute("update Submissions set TeamId=(select TeamId from AspNetUsers where UserName='alice-one') where Id='legacy-version'")
  actual=d.execute("select UploaderUserId from Submissions where Id=?",(alt,)).fetchone()[0]
  assert actual==d.execute("select Id from AspNetUsers where UserName='alice-one'").fetchone()[0]
  d.execute("insert into Teams values ('0000000000000000000000000000a1ff',NULL,0,'Synthetic Official AI')")
  d.execute("insert into Submissions values ('official-fixture','0000000000000000000000000000a1ff','fixture','','','','ready','','2026-12-14 09:00:00',0,'Fixture official','1',NULL,NULL)")
 assert no.get(url+'/AiVersions').status_code==403
 assert j.get(url+'/AiVersions').status_code==403
 assert requests.get(url+'/AiVersions',allow_redirects=False).status_code==302
 assert '管理我上传的 AI 版本' in a.get(url+'/History').text
 own_page=a.get(url+'/AiVersions').text
 assert alt in own_page and mate not in own_page and opp not in own_page and 'legacy-version' not in own_page
 archive(m,alt,404); archive(b,alt,404); archive(a,mate,404); archive(a,'legacy-version',404)
 form(a,'/AiVersions?handler=Archive',{'id':alt},400,skip=True)
 archive(a,queue); assert status(a,queue)['archivedUtc']==None
 archive(b,opp); assert status(b,opp)['archivedUtc']==None
 opponent_team=status(b,opp)['teamId']
 invite=api(a,'/api/invitations',{'targetTeamId':opponent_team,'submissionId':alt})
 archive(a,alt); assert alt in ids(a)
 api(a,'/api/invitations/'+invite['id']+'/cancel',{})
 match=api(a,'/api/self-tests',{'firstSubmissionId':alt,'secondSubmissionId':other,'requestKey':key()})
 archive(a,alt); assert alt in ids(a)
 with sqlite3.connect(db) as d:d.execute("update Matches set Status='completed' where Id=?",(match['id'],))
 assert a.get(url+'/api/submissions/'+alt+'/source').content==b'int main(){return 0;}'
 import datetime
 future=(datetime.datetime.now(datetime.timezone.utc)+datetime.timedelta(hours=2)).isoformat()
 scheduled=api(j,'/api/schedule',{'firstSubmissionId':alt,'secondSubmissionId':opp,'scheduledUtc':future,'eventName':'Fixture','roundName':'R1','seed':5,'requestKey':key()})
 archive(a,alt); assert alt in ids(a)
 api(j,'/api/schedule/'+scheduled['id']+'/cancel',{})
 with sync_playwright() as p:
  browser=p.chromium.launch(executable_path=edge,headless=True)
  page=browser.new_page()
  page.goto(url+'/Login')
  page.locator('#Username').fill('alice-one')
  page.locator('#Password').fill(pw)
  page.locator('button[type=submit]').click()
  page.goto(url+'/History')
  page.get_by_role('link',name='管理我上传的 AI 版本').click()
  page.get_by_role('row',name=re.compile('owner pack')).get_by_role('button',name='从版本列表移除').click()
  assert '已从对战版本选择中移除' in page.locator('body').inner_text()
  assert alt not in ids(a) and alt not in ids(b) and alt not in ids(j)
  assert status(a,alt)['archivedUtc'] is not None
  assert a.get(url+'/api/submissions/'+alt+'/source').content==b'int main(){return 0;}'
  historical=a.get(url+'/Results',params={'id':match['id']})
  assert historical.status_code==200 and 'owner pack' in historical.text
  assert b.get(url+'/Results',params={'id':match['id']}).status_code==404
  api(a,'/api/invitations',{'targetTeamId':opponent_team,'submissionId':alt},400)
  api(a,'/api/self-tests',{'firstSubmissionId':alt,'secondSubmissionId':other,'requestKey':key()},400)
  api(a,'/api/official-ai/challenges',{'ownSubmissionId':alt,'opponentId':'official-fixture','requestKey':key()},400)
  api(j,'/api/matches',{'teamASubmissionId':alt,'teamBSubmissionId':opp,'seed':5,'requestKey':key()},400)
  api(j,'/api/schedule',{'firstSubmissionId':alt,'secondSubmissionId':opp,'scheduledUtc':future,'eventName':'Fixture','roundName':'R1','seed':5,'requestKey':key()},400)
  page.get_by_role('link',name='已移除',exact=True).click()
  page.get_by_role('row',name=re.compile('owner pack')).get_by_role('button',name='恢复版本').click()
  assert '已恢复' in page.locator('body').inner_text()
  assert alt in ids(a) and alt in ids(j) and status(a,alt)['archivedUtc'] is None
  browser.close()
 print('Edge path, owner/teammate/opponent/legacy/teamless/judge, CSRF, last-ready, compiling, invitation and scheduled/active references, all new-match selectors, restored version, retained source and historical match verified',flush=True)
finally:
 server.terminate()
 server.wait(timeout=8)
 log.close()
