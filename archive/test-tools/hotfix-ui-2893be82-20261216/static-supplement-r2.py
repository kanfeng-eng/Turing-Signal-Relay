#!/usr/bin/env python3
"""Install ONLY an audited static supplement; no service/app commands."""
import fcntl, hashlib, http.client, json, os, pathlib, re, stat, subprocess, sys, tempfile, tarfile, datetime
P=pathlib.Path
ROOT=P('/opt/tsr/releases/dot-platform-2893be82-20261216/platform/wwwroot')
LIVE=P('/opt/tsr/current')
HOST='192.0.2.12'
def check(cond,label):
 if not cond:raise RuntimeError(label)
def sha(b):return hashlib.sha256(b).hexdigest()
def active(name):return subprocess.run(['systemctl','is-active','--quiet',name]).returncode==0
def get(url,local_host=HOST):
 c=http.client.HTTPConnection('127.0.0.1',80,timeout=4)
 try:
  c.request('GET',url,headers={'Host':local_host,'Accept-Encoding':'identity','Cache-Control':'no-cache'})
  r=c.getresponse();return r.status,r.getheader('Content-Type',''),r.read(8_000_000)
 finally:c.close()
def atomic(dst,data):
 fd,tmp=tempfile.mkstemp(prefix='.dot-static-',dir=dst.parent)
 try:
  with os.fdopen(fd,'wb') as f:
   f.write(data);f.flush();os.fsync(f.fileno());os.fchmod(f.fileno(),0o644)
  os.link(tmp,dst)  # Atomic and does not overwrite existing file.
 finally:
  os.unlink(tmp)
def validpath(n):
 check(isinstance(n,str) and re.fullmatch(r'[A-Za-z0-9_.@/-]{1,190}',n),'bad filenames')
 a=pathlib.PurePosixPath(n)
 check(not a.is_absolute() and a.as_posix()==n and all(x not in {'.','..'} and not x.startswith('.') for x in a.parts),'path traversal')
 check(n not in ('js/platform.js','site.js','site.css','css/site.css','js/view-replay.js') and a.parts[0] not in ('observer','downloads','api') and (n.rsplit('.',1)[-1] in ('css','js','svg','ico','woff','woff2','png','map','txt','json') or n=='vendor/tabler/1.8.0/LICENSE'),'out of scope extension or protected file')
 return a
def safe_parent(p):
 check(p.resolve().is_relative_to(ROOT.resolve()),'target escapes release')
 for q in (p,*p.parents):
  if q==ROOT:break
  check(not q.is_symlink(),'symlink');
def smoke(records):
 for n,meta in records.items():
  if n.endswith('/LICENSE'):continue
  st,typ,b=get('/'+n)
  check(st==200 and sha(b)==meta['sha256'],'HTTP bytes or status mismatch '+n)
  if 'content_type' in meta:check(typ.lower().startswith(tuple(x.lower() for x in meta['content_type']) if isinstance(meta['content_type'],tuple) else meta['content_type'].lower()),'HTTP content type mismatch '+n)
 for p,want in (('/health',200),('/Login',200),('/api/submissions/activity-heatmap',401)):
  check(get(p)[0]==want,'base HTTP changed '+p)
 check(all(active(n) for n in ('tsr-platform','tsr-worker','nginx')),'service state changed')
archive=P(sys.argv[1]); expected_archive=sys.argv[2]; manifest=P(sys.argv[3]); expected_manifest=sys.argv[4]
check(os.geteuid()==0 and sha(archive.read_bytes())==expected_archive and sha(manifest.read_bytes())==expected_manifest,'input identity')
m={}
ct={'css':'text/css','js':('application/javascript','text/javascript'),'svg':'image/svg+xml','json':'application/json'}
for row in manifest.read_text(encoding='utf-8-sig').splitlines():
 if not row.strip():continue
 mat=re.fullmatch(r'([0-9a-fA-F]{64})[ \t]+\*?(.+)',row)
 check(mat is not None,'bad manifest row')
 dig,n=mat.groups();validpath(n);check(n not in m,'duplicate manifest')
 m[n]={'sha256':dig.lower()}
 typ=ct.get(n.rsplit('.',1)[-1])
 if typ:m[n]['content_type']=typ
check(1<=len(m)<=250,'manifest count')
records={}
with tarfile.open(archive,'r:gz') as z:
 files=[x for x in z if not x.isdir()]
 check({x.name for x in files}==set(m) and len(files)==len(m),'archive entries must exactly match manifest')
 for x in files:
  n=x.name;validpath(n)
  check(x.isfile() and x.size<8_000_000,'archive member unsafe')
  data=z.extractfile(x).read();check(sha(data)==m[n]['sha256'],'file hash mismatch '+n);records[n]=data
with open('/run/lock/tsr-deploy.lock','rb') as lock:
 fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
 check(LIVE.is_symlink() and LIVE.resolve()==ROOT.parent.parent and not ROOT.is_symlink(),'release changed')
 check(all(active(n) for n in ('tsr-platform','tsr-worker','nginx')),'service not active')
 expected='f881c2cab3fffa43ff0577674827691ec82310d1dbc3c5d6a3da2588afd44a73'
 check(sha((ROOT.parent/'Platform.dll').read_bytes())==expected,'platform binary changed')
 todo=[]
 for n,data in records.items():
  dst=ROOT/n;safe_parent(dst)
  if dst.exists():
   check(dst.is_file() and sha(dst.read_bytes())==m[n]['sha256'],'existing different file '+n)
  else:todo.append(n)
 mark=P('/var/lib/tsr/backups')/('dot-static-preflight-'+datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%d-%H%M%S'))
 mark.mkdir(mode=0o700)
 (mark/'prior-and-new.json').write_text(json.dumps({'release':str(ROOT),'missing_before':todo,'manifest':m},indent=2))
 installed=[];dirs=[]
 try:
  for n in todo:
   dst=ROOT/n
   for x in reversed(dst.parents):
    if x.is_relative_to(ROOT) and not x.exists():
     x.mkdir(mode=0o755);dirs.append(x);x.chmod(0o755)
   safe_parent(dst)
   atomic(dst,records[n]);installed.append(n)
  for n in records:
   check(subprocess.run(['runuser','-u','tsr-platform','--','/usr/bin/test','-r',str(ROOT/n)]).returncode==0,'service user cannot read '+n)
  smoke(m)
 except BaseException:
  for n in reversed(installed):
   dst=ROOT/n
   if dst.exists() and not dst.is_symlink() and sha(dst.read_bytes())==m[n]['sha256']:dst.unlink()
  for x in reversed(dirs):
   try:x.rmdir()
   except OSError:pass
  print('EXACT_NEW_STATIC_FILES_ROLLED_BACK',flush=True)
  raise
 print('STATIC_SUPPLEMENT_OK',len(installed),len(records),'health=200 login=200 anonymous_acl=401 no_restart',flush=True)
