
import datetime,hashlib,html,io,json,os,pathlib as P,re,requests,socket,sqlite3,subprocess as S,tempfile,time,uuid,zipfile
from playwright.sync_api import sync_playwright
root=P.Path.cwd()
temp=P.Path(os.environ['TEMP'])
fixture=P.Path(tempfile.mkdtemp(prefix='tsr-seq37-safer-fixture-'))
sdk=next(temp.glob('tsr-ai-management-*/.sdk/dotnet.exe'))
cwd=root/'server/Platform'
exe=[str(sdk),str(cwd/'bin/Debug/net10.0/Platform.dll')]
env=dict(os.environ,TSR_DATA=str(fixture),TSR_REPOSITORY=str(root),ASPNETCORE_ENVIRONMENT='Development')
with socket.socket() as sock:
 sock.bind(('127.0.0.1',0));port=sock.getsockname()[1]
url='http://127.0.0.1:'+str(port)
pw='Test-Synthetic-1Only!'
def cli(*args,password=''):
 r=S.run(exe+list(args),input=password+'\n',text=True,capture_output=True,cwd=cwd,env=env)
 assert r.returncode==0,r.stdout[-500:]+r.stderr[-600:]
def form(s,p,body,expected=302):
 got=s.get(url+p)
 tok=re.search(r'name="__RequestVerificationToken"[^>]+value="([^"]+)"',got.text)
 assert tok,(p,got.status_code)
 r=s.post(url+p,data={**body,'__RequestVerificationToken':html.unescape(tok.group(1))},allow_redirects=False)
 assert r.status_code==expected,(p,r.status_code)
def register(n,t=''):
 s=requests.Session()
 form(s,'/Register',dict(Username=n,Password=pw,ConfirmPassword=pw,TeamName=t))
 return s
def csrf(s):return {'X-CSRF-TOKEN':s.get(url+'/api/csrf').json()['token']}
def api(s,p,params=None,method='get',status=200):
 r=s.get(url+p,params=params,allow_redirects=False) if method=='get' else s.post(url+p,json=params,headers=csrf(s))
 assert r.status_code==status,(p,r.status_code,r.text[:140])
 return r.json() if status in (200,201,202) else None
def x(n):return '-'*(n-2) if n>=2 else ''
def source(n):return ('//'+x(n)).encode()
manifest=dict(schema='tsr-submission-v1',name='BoundaryFixture',version='512.0',entry='ai.cpp',description='Synthetic upload fixture')
def archive(n,size=None,unsafe=None):
 b=io.BytesIO()
 with zipfile.ZipFile(b,'w',compression=zipfile.ZIP_STORED if size else zipfile.ZIP_DEFLATED) as z:
  z.writestr('manifest.json',json.dumps(manifest))
  if unsafe=='symlink':
   member=zipfile.ZipInfo('ai.cpp')
   member.create_system=3
   member.external_attr=0xa1ff0000
  else:member='../ai.cpp' if unsafe=='traversal-name' else 'ai.cpp'
  z.writestr(member,source(n))
  if size:
   gap=size-(b.tell()+len('ai.cpp')+len('manifest.json')+2*46+22)
   assert 0<=gap<=65535
   z.comment=b'Z'*gap
 if size:assert len(b.getvalue())==size
 return b.getvalue()
def raw(s,n,expected):
 r=s.post(url+'/api/submissions',headers=csrf(s),files={'source':('ai.cpp',source(n),'application/octet-stream')})
 assert r.status_code==expected,(n,r.status_code,r.text[:160])
 if expected==202:assert hashlib.sha256(source(n)).hexdigest()==r.json()['sourceHash']
def pkg(s,b,expected):
 r=s.post(url+'/api/submission-packages',headers=csrf(s),files={'package':('fixture.zip',b,'application/zip')})
 assert r.status_code==expected,(len(b),r.status_code,r.text[:160])
def ensure_payload_size(session,total,expect):
 file=archive(511*1024)
 req=requests.Request('POST',url+'/api/submission-packages',headers=csrf(session),files={'package':('fixture.zip',file,'application/zip')},data={'padding':'X'})
 body=session.prepare_request(req); b=body.body; offset=b.index(b'\r\n\r\nX\r\n')+4
 pad=total-len(b);assert pad>=0
 body.body=b[:offset]+b'X'*pad+b[offset:];body.headers['Content-Length']=str(len(body.body))
 res=session.send(body)
 assert res.status_code==expect,(total,res.status_code,res.text[:110])
def bid():return uuid.uuid4().hex
def add(d,table,vals):
 d.execute('insert into '+table+' ('+','.join(vals)+') values ('+','.join('?' for _ in vals)+')',list(vals.values()))
db=fixture/'contest.db'
cli('migrate');cli('create-judge','fixture-judge',password=pw)
log=(fixture/'server.log').open('wb')
server=S.Popen(exe+['--urls',url],env=env,cwd=cwd,stdout=log,stderr=S.STDOUT)
try:
 for i in range(70):
  try:
   if requests.get(url+'/health',timeout=.35).status_code==200:break
  except requests.RequestException:pass
  time.sleep(.2)
 else:raise RuntimeError('Local fixture host never healthy')
 a=register('fixture-alice','Fixture Alpha')
 b=register('fixture-bob','Fixture Beta')
 teammate=register('fixture-teammate')
 other=register('fixture-outsider','Fixture Outside')
 plain=register('fixture-teamless')
 j=requests.Session();form(j,'/Login',{'Username':'fixture-judge','Password':pw})
 inv=api(a,'/api/team/member-invitations',{'username':'fixture-teammate'},'post')
 api(teammate,'/api/team/member-invitations/'+inv['id']+'/respond',{'accept':True},'post')
 # Exercise both authenticated upload endpoints and true Kestrel body bound.
 raw(a,512*1024,202);raw(a,512*1024+1,400)
 pkg(a,archive(512*1024,544*1024),202)
 pkg(a,archive(512*1024,544*1024+1),400)
 pkg(a,archive(512*1024+1),400)
 pkg(a,archive(30,unsafe='symlink'),400)
 pkg(a,archive(30,unsafe='traversal-name'),400)
 ensure_payload_size(a,576*1024,202)
 ensure_payload_size(a,576*1024+1,413)
 print('Raw and ZIP 512 KiB; ZIP 544 KiB; multipart 576 KiB; all exact boundaries and one-byte oversize verified',flush=True)
 with sqlite3.connect(db) as d:
  d.execute('pragma foreign_keys=on')
  ai,at=d.execute("select Id,TeamId from AspNetUsers where UserName='fixture-alice'").fetchone()
  bi,bt=d.execute("select Id,TeamId from AspNetUsers where UserName='fixture-bob'").fetchone()
  aold,anew,bold,bnew,legacy,off=[bid() for _ in range(6)]
  official='0000000000000000000000000000a1ff'
  add(d,'Teams',dict(Id=official,CaptainUserId=None,Disqualified=0,Name='Official Fixture'))
  now=datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None)
  ts=lambda sec:(now+datetime.timedelta(seconds=sec)).isoformat(sep=' ')
  for k,team,user,name,version,archived in [
    (aold,at,ai,'Alpha Old','1.2.7',ts(0)),(anew,at,ai,'Alpha Current','9.0',None),
    (bold,bt,bi,'Beta Display','2.0.3',None),(bnew,bt,bi,'Beta Current','9.0',None),
    (legacy,at,None,'','',None),(off,official,None,'Practice Bot','3.0',None)]:
   add(d,'Submissions',dict(Id=k,TeamId=team,DisplayName=name,Version=version,Note='PRIVATE_NOTE_DO_NOT_EXPOSE',SourceHash='private-source-marker',BinaryHash='',Compiler='',Status='ready',Diagnostic='',CreatedUtc=ts(5 if k==anew else 0),Attempts=0,UploaderUserId=user,ArchivedUtc=archived))
  def match(kind,aa,bb,ta,tb,when,status='failed'):
   k=bid(); result='matches/'+k+'/attempt-1'
   add(d,'Matches',dict(Id=k,TeamASubmissionId=aa,TeamBSubmissionId=bb,TeamAId=ta,TeamBId=tb,Seed=7,RequestKey=bid(),Status=status,Diagnostic='',ResultDirectory=result,CreatedUtc=ts(when),Attempts=1,EventName='',Kind=kind,RoundName='',ScheduledUtc=None,DecisiveAttackerTeam=0,SeriesRulesVersion='signal-relay-series-3',InitiatorUserId=ai))
   if status=='completed':
    # Synthetic local gameplay output from yesterday's verified reproducibility run; no production records.
    sample=P.Path(r'C:/Users/Example\Desktop\图灵杯\artifacts\dot-arena-art-20261215\windows-demo-match\series\series.result.json')
    put=fixture/result/'series.result.json';put.parent.mkdir(parents=True);put.write_bytes(sample.read_bytes())
   return k
  ids=[match('practice',aold,bold,at,bt,n,'completed' if n==11 else 'failed') for n in range(12)]
  formal=match('official',aold,bold,at,bt,20)
  selftest=match('self-test',aold,legacy,at,at,21)
  officialgame=match('official-ai',aold,off,at,official,22)
  invitations=[]
  for n in range(12):
   k=bid();invitations.append(k)
   add(d,'MatchInvitations',dict(Id=k,FromTeamId=bt,ToTeamId=at,FromSubmissionId=bold,ToSubmissionId=None,MatchId=None,Status='pending',CreatedUtc=ts(n),ExpiresUtc=ts(3000),SenderUserId=bi,RecipientUserId=ai,ResponderUserId=None))
  oldinv=bid()
  add(d,'MatchInvitations',dict(Id=oldinv,FromTeamId=bt,ToTeamId=at,FromSubmissionId=bold,ToSubmissionId=None,MatchId=None,Status='pending',CreatedUtc=ts(-1),ExpiresUtc=ts(3000),SenderUserId=None,RecipientUserId=None,ResponderUserId=None))
  assert d.execute('pragma foreign_key_check').fetchall()==[]
 for account in [a,b,j]:
  result=api(account,'/api/matches/'+ids[-1])['match']
  assert result['teamAVersionLabel']=='Alpha Old · 1.2.7' and result['teamBVersionLabel']=='Beta Display · 2.0.3'
  assert 'PRIVATE_NOTE_DO_NOT_EXPOSE' not in str(result) and 'private-source-marker' not in str(result)
  result_page=account.get(url+'/Results',params={'id':ids[-1]})
  assert result_page.status_code==200 and 'Alpha Old' in result_page.text and 'Beta Display' in result_page.text
  assert '/api/submissions/' not in result_page.text
 for account in [other,plain]:
  api(account,'/api/matches/'+ids[-1],status=404)
  assert account.get(url+'/Results',params={'id':ids[-1]}).status_code==404
 assert requests.get(url+'/api/matches/'+ids[-1]).status_code==401
 assert b.get(url+'/api/submissions/'+aold+'/source').status_code==404
 assert a.get(url+'/api/matches/'+ids[-1]+'/logs/1/1').status_code in (403,404)
 actual={m['id']:m for m in api(a,'/api/matches')}
 for k in (formal,officialgame,selftest):assert actual[k]['teamAVersionLabel']=='Alpha Old · 1.2.7'
 assert actual[selftest]['teamBVersionLabel']=='历史版本未记录'
 assert actual[officialgame]['teamBVersionLabel']=='Practice Bot · 3.0'
 assert '恢复版本' in html.unescape(a.get(url+'/AiVersions?archived=true').text)
 x=api(a,'/api/invitations',{'incomingPage':2,'playedPage':1})
 assert x['incomingTotal']==12 and x['incomingPendingCount']==12 and x['incomingPages']==2
 assert [z['id'] for z in x['incoming']]==[invitations[1],invitations[0]] and len(x['played'])==10
 assert oldinv in [z['id'] for z in x['legacyIncoming']]
 y=api(a,'/api/invitations',{'incomingPage':-1,'playedPage':2})
 assert y['incomingPage']==1 and len(y['incoming'])==10 and y['playedPage']==2 and 0<len(y['played'])<10
 assert not api(teammate,'/api/invitations')['incoming'] and api(teammate,'/api/invitations')['legacyIncoming']
 assert not api(other,'/api/invitations')['incoming'] and not api(other,'/api/invitations')['played']
 with sync_playwright() as pwtest:
  edge=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
  browser=pwtest.chromium.launch(executable_path=edge,headless=True)
  ctx=browser.new_context()
  for c in a.cookies:
   ctx.add_cookies([{'name':c.name,'value':c.value,'url':url}])
  page=ctx.new_page()
  page.goto(url+'/Lobby')
  page.wait_for_function("()=>document.querySelector('#battle-incoming').querySelectorAll('.invitation-item').length===10")
  assert not page.locator('#lobby-inbox').evaluate('(e)=>e.open')
  page.locator('#team-search').fill('Alpha')
  page.locator('#lobby-inbox>summary').click()
  page.locator('#inbox-incoming-pages').get_by_text('下一页').click()
  page.wait_for_function("()=>document.querySelector('#battle-incoming').querySelectorAll('.invitation-item').length===2")
  assert page.locator('#team-search').input_value()=='Alpha'
  page.locator('#inbox-played-tab').click()
  page.locator('#inbox-played-pages').get_by_text('下一页').click()
  page.wait_for_function("()=>new URL(location.href).searchParams.get('playedPage')==='2'")
  page.reload()
  page.wait_for_function("()=>document.querySelector('#inbox-played-list').querySelectorAll('.invitation-item').length>0")
  assert page.locator('#lobby-inbox').evaluate('(e)=>e.open')
  assert page.locator('#inbox-played-tab').get_attribute('aria-pressed')=='true'
  page.locator('#inbox-invitations-tab').click()
  assert page.locator('#battle-incoming .invitation-item').count()==2
  page.goto(url+'/Results')
  page.wait_for_function("()=>document.querySelector('#matches-list').innerText.includes('Alpha Old')")
  assert 'Beta Display' in page.locator('#matches-list').inner_text()
  browser.close()
 print('Historical exact versions, participants/outsiders, no added source/log access, archived, personal inbox 10/page, legacy, and Edge reopen/list persistence passed',flush=True)
finally:
 server.terminate();server.wait(timeout=10);log.close()
