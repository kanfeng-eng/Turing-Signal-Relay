import urllib.request,time
from pathlib import Path
url='https://codeload.github.com/KayKit-Game-Assets/KayKit-Character-Pack-Adventures-1.0/zip/672074b73ba276876a19e8816ecdc5241817ab47'
op=urllib.request.build_opener(urllib.request.ProxyHandler({'https':'http://127.0.0.1:7890'}));p=Path('artifacts/3d-upgrade/adventurers.zip')
with op.open(url,timeout=35) as r,p.open('wb') as f:
 print('ARCHIVE_STARTED',r.headers.get('Content-Length'),flush=True);n=0
 while b:=r.read(256*1024):
  f.write(b);n+=len(b)
  if n%(1024*1024)==0:print('ARCHIVE_MB',n//(1024*1024),flush=True)
print('ARCHIVE_DONE',n,flush=True)
