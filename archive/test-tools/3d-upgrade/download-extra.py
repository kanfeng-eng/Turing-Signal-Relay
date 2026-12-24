import urllib.request,urllib.parse,json,hashlib,concurrent.futures,time
from pathlib import Path
base=Path('game/Assets/Game/Art/Relay3D');base.mkdir(parents=True,exist_ok=True)
char='672074b73ba276876a19e8816ecdc5241817ab47';env='84fa4e91af6a88989be7c99e0891cede11f2ca38'
files=[('KayKit-Character-Pack-Adventures-1.0',char,'addons/kaykit_character_pack_adventures/Characters/fbx/Rogue.fbx','Characters/Rogue.fbx'),('KayKit-Character-Pack-Adventures-1.0',char,'addons/kaykit_character_pack_adventures/Characters/fbx/rogue_texture.png','Characters/rogue_texture.png'),('KayKit-Character-Pack-Adventures-1.0',char,'LICENSE.txt','Characters/LICENSE.txt'),('KayKit-Medieval-Hexagon-Pack-1.0',env,'LICENSE.txt','Environment/LICENSE.txt')]
d=json.loads(Path('artifacts/3d-upgrade/KayKit-Medieval-Hexagon-Pack-1.0.json').read_text())
selected=['tree_single_A','rock_single_A','crate_A','mountain_A_grass']
for name in selected:
 candidates=[x['path'] for x in d['tree'] if '/fbx(unity)/' in x['path'] and x['path'].split('/')[-1]==name+'.fbx']
 if candidates:files.append(('KayKit-Medieval-Hexagon-Pack-1.0',env,candidates[0],'Environment/'+name+'.fbx'))
files.append(('KayKit-Medieval-Hexagon-Pack-1.0',env,'addons/kaykit_medieval_hexagon_pack/Textures/hexagons_medieval.png','Environment/hexagons_medieval.png'))
files = [f for f in files if f[3].startswith('Environment/') and not (base/f[3]).exists()]
def download(f):
 repo,commit,source,target=f;url='https://raw.githubusercontent.com/KayKit-Game-Assets/'+repo+'/'+commit+'/'+urllib.parse.quote(source)
 for attempt in range(3):
  try:
   op=urllib.request.build_opener(urllib.request.ProxyHandler({'https':'http://127.0.0.1:7890'}))
   with op.open(url,timeout=45) as r:data=r.read()
   p=base/target;p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes(data);print('ASSET',target,len(data),flush=True)
   return {'repository':'https://github.com/KayKit-Game-Assets/'+repo,'commit':commit,'path':source,'destination':target,'sha256':hashlib.sha256(data).hexdigest(),'bytes':len(data),'license':'CC0-1.0'}
  except Exception:
   if attempt==2:raise
with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:records=list(pool.map(download,files))
(base/'EXTRA-SOURCE.json').write_text(json.dumps(records,indent=2)+'\n')
print('ASSETS_DOWNLOADED',len(records),flush=True)
