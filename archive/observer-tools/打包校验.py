"""Package verified build outputs only. No server operations."""
import io,hashlib,json,os,tarfile,gzip,stat,sys
from pathlib import Path
base=Path(__file__).resolve().parent
sha='5b022cf7a230ffc385862235e1a7acbb0f4981d3'
site=base/'WebGL'/'observer'
def collect(root):
    files={}
    for p in root.rglob('*'):
        if p.is_symlink() or (p.lstat().st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT): raise RuntimeError(p)
        if p.is_file():files[p.relative_to(root).as_posix()]=p
    return files
def digest(b):return hashlib.sha256(b).hexdigest()
out=base/'候选包';out.mkdir(exist_ok=True)
selected=sys.argv[1:]
summs={}
for part in selected:
    if part=='api': files=collect(base/'Linux-x64'/'api')
    elif part=='worker':files=collect(base/'Linux-x64'/'worker')
    elif part=='web':files=collect(base/'源码'/'apps/web/dist')
    elif part=='observer':files=collect(site)
    else:raise ValueError(part)
    if part=='api':
        # Populate deliberately incomplete build-time placeholder with the audited, exact-source player.
        files={k:v for k,v in files.items() if not k.startswith('wwwroot/observer/')}
        obs=collect(site)
        assert len(obs)>=10 and 'index.html' in obs and 'observer-config.json' in obs
        files.update({'wwwroot/observer/'+k:v for k,v in obs.items()})
    if part in ('worker','api'):
        assert files['Evaluation.dll'].read_bytes()==(base/'Linux-x64/worker/Evaluation.dll').read_bytes()
        assert files['Platform' if part=='api' else 'Worker'].read_bytes()[:4]==b'\x7fELF'
    blocked=('.db','.sqlite','.db-wal','.db-shm','.key','.pem','.env','.pfx','.bak','.sln','.csproj','.cs')
    assert not any(k.lower().endswith(blocked) or '/.git/' in '/'+k+'/' or 'node_modules/' in k for k in files)
    if part in ('api','worker'):
        files={k:v for k,v in files.items() if not k.lower().endswith('.pdb')}
    target=out/f'{part}-5b022cf-linux-release.tar.gz'; manifest=out/f'{part}-manifest.json'
    if target.exists() or manifest.exists(): raise FileExistsError(str(target))
    records=[]
    with target.open('xb') as raw,gzip.GzipFile(filename='',mode='wb',fileobj=raw,mtime=0) as zipped,tarfile.open(fileobj=zipped,mode='w|',format=tarfile.PAX_FORMAT) as t:
        for name,p in sorted(files.items()):
            data=p.read_bytes()
            perm=0o755 if name in ('Platform','Worker') else 0o644
            info=tarfile.TarInfo(name);info.mode=perm;info.size=len(data);info.mtime=0
            t.addfile(info,io.BytesIO(data));records.append(dict(path=name,bytes=len(data),sha256=digest(data),mode=oct(perm)))
    with tarfile.open(target,'r:gz') as t:
        members=t.getmembers()
        assert len(members)==len(records)
        for m,rec in zip(members,records):
            assert m.isfile() and m.name==rec['path'] and m.mode==int(rec['mode'],8) and digest(t.extractfile(m).read())==rec['sha256']
    summary={'component':part,'gitCommit':sha,'gitTree':'984dac25c9e10d365d256dfaa46c2a0f9b71f6cd','archive':target.name,'archiveSha256':digest(target.read_bytes()),'files':len(records),'bytes':target.stat().st_size}
    manifest.write_text(json.dumps({**summary,'inventory':records},ensure_ascii=False,indent=2),encoding='utf-8')
    summs[part]=summary
print(json.dumps(summs,ensure_ascii=False,indent=2))