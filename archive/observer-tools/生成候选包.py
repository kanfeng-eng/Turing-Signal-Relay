"""Deterministic, strict static-only package. No network access."""
import gzip,hashlib,io,json,pathlib,stat,subprocess,tarfile
P=pathlib.Path
base=P.cwd(); repo=base/'源码'; prev=base.parent/'发布-5b022cf-长征山岭-20261219'/'WebGL'/'observer'
out=base/'产物'
head=subprocess.check_output(['git','-C',str(repo),'rev-parse','HEAD'],text=True).strip()
assert head=='6268f6e4d6576534049ed97d9df9ed566973a122'
assert not subprocess.check_output(['git','-C',str(repo),'status','--porcelain'],text=True).strip()
assert (base/'验收-全套.json').is_file()
test=json.loads((base/'验收-全套.json').read_text('utf-8'))
assert test['edge'] and len(test['results'])==4 and "'unsafe-inline'" not in test['csp']['observer']
def digest(b):return hashlib.sha256(b).hexdigest()
files={}
newobs=out/'observer'
for root,d in [('web',repo/'apps/web/dist'),('observer',newobs)]:
 for f in sorted(d.rglob('*')):
    assert not f.is_symlink() and not (f.lstat().st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT)
    if f.is_file():files[root+'/'+f.relative_to(d).as_posix()]=f.read_bytes()
assert len([k for k in files if k.startswith('web/')])==5
assert len([k for k in files if k.startswith('observer/')])==12
assert {'observer/index.html','observer/monitor-20261219.js','observer/monitor-20261219.css','observer/observer.js','observer/observer.css'}<=files.keys()
for f in prev.rglob('*'):
 if f.is_file():
    key=f.relative_to(prev).as_posix()
    if key!='index.html':assert f.read_bytes()==files['observer/'+key]
cfg=json.loads(files['observer/observer-config.json'])
for key in ('loaderUrl','frameworkUrl','codeUrl','dataUrl'):assert 'observer/'+cfg[key] in files
for n in ('index.html','monitor-20261219.js','monitor-20261219.css'):
    for path in ('apps/api/wwwroot/observer','observer/Assets/WebGLTemplates/RelayObserver'):
        assert (repo/path/n).read_bytes()==files['observer/'+n]
manifest={p:digest(v) for p,v in files.items()}
mp=out/'回放监控静态候选.sha256.json'; ap=out/'回放监控静态候选.tar.gz'
with mp.open('x',encoding='utf-8',newline='\n') as f:
    json.dump(manifest,f,ensure_ascii=False,indent=2,sort_keys=True); f.write('\n')
with ap.open('xb') as raw,gzip.GzipFile(filename='',mode='wb',fileobj=raw,mtime=0) as g,tarfile.open(fileobj=g,mode='w|',format=tarfile.USTAR_FORMAT) as t:
    for name in sorted(files):
        b=files[name]; m=tarfile.TarInfo(name);m.size=len(b);m.mode=0o644;m.mtime=0
        t.addfile(m,io.BytesIO(b))
with tarfile.open(ap,'r:gz') as t:
    members=t.getmembers()
    assert len(members)==len(files)
    for m in members:assert m.isfile() and m.mode==0o644 and digest(t.extractfile(m).read())==manifest[m.name]
assert json.loads(mp.read_text('utf-8'))==manifest
print(json.dumps({'source':head,'archive':str(ap),'archive_sha256':digest(ap.read_bytes()),'manifest':str(mp),'manifest_sha256':digest(mp.read_bytes()),'files':len(files),'bytes':ap.stat().st_size,'web_index':manifest['web/index.html'],'observer_index':manifest['observer/index.html'],'observer_config':manifest['observer/observer-config.json']},ensure_ascii=False,indent=2))
