import urllib.request,concurrent.futures,hashlib,time
from pathlib import Path
url='https://raw.githubusercontent.com/KayKit-Game-Assets/KayKit-Character-Pack-Adventures-1.0/main/addons/kaykit_character_pack_adventures/Characters/fbx/Rogue.fbx'
size=19529164;step=512*1024;out=Path('artifacts/3d-upgrade/rogue-parts');out.mkdir(exist_ok=True)
def part(i):
 start=i*step;end=min(size-1,start+step-1);path=out/str(i)
 if path.exists() and path.stat().st_size==end-start+1:return
 for attempt in range(4):
  try:
   op=urllib.request.build_opener(urllib.request.ProxyHandler({'https':'http://127.0.0.1:7890'}))
   with op.open(urllib.request.Request(url,headers={'Range':f'bytes={start}-{end}'}),timeout=25) as r:
    assert r.status==206;data=r.read()
   assert len(data)==end-start+1;path.write_bytes(data);print('FBX_PART',i,len(data),flush=True);return
  except Exception as e:
   if attempt==3:raise
with concurrent.futures.ThreadPoolExecutor(max_workers=6) as pool:list(pool.map(part,range((size+step-1)//step)))
data=b''.join((out/str(i)).read_bytes() for i in range((size+step-1)//step));assert len(data)==size
path=Path('game/Assets/Game/Art/Relay3D/Characters/Rogue.fbx');path.write_bytes(data)
print('CHARACTER_FBX_READY',len(data),hashlib.sha256(data).hexdigest(),flush=True)
