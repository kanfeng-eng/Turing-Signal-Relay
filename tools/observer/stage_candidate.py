"""Stage only candidate public Unity/notice files under preview-assets; never replace a directory."""
import argparse, hashlib, json, re, shutil, tempfile
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
def require(done,reason):
    if not done:raise SystemExit(reason)
def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--candidate',type=Path,required=True)
    p.add_argument('--slot',choices=('r4-island','r4-wide'),required=True)
    a=p.parse_args()
    src=a.candidate.resolve(strict=True)
    require(src.name=='observer' and src.parent.name.startswith('tsr-r4-valley-final-'),'not an isolated candidate')
    log=src.parent/'build.log'
    require(log.is_file() and b'OBSERVER_WEBGL_BUILD_COMPLETED' in log.read_bytes(),'missing build marker')
    assets=ROOT/'preview-assets'
    require(assets.resolve()==assets,'redirected preview root')
    assets.mkdir(exist_ok=True)
    dst=assets/a.slot
    require(not dst.exists() and not dst.is_symlink(),'fresh slot required')
    cfg=json.loads((src/'observer-config.json').read_text(encoding='utf-8-sig'))
    fixed=('index.html','observer-config.json','observer.css','observer.js','ThirdParty/ObserverFont-OFL.txt','ThirdParty/ObserverFont-SOURCE.json')
    linked=[cfg[k] for k in ('codeUrl','dataUrl','loaderUrl','frameworkUrl')]
    require(len(set(linked))==4 and all(re.fullmatch(r'Build/[a-f0-9]{32}\.(wasm\.gz|data\.gz|framework\.js\.gz|loader\.js)', f) for f in linked),'invalid public build config')
    require(cfg.get('ownReplaySupported') is True,'candidate lost the authenticated replay transport')
    cc0=ROOT/'observer/Assets/Resources/RelayValley'
    items={k:src/k for k in (*fixed,*linked)}
    items['ThirdParty/KayKit-Valley-CC0.txt']=cc0/'LICENSE.txt'
    items['ThirdParty/KayKit-Valley-SOURCE.json']=cc0/'SOURCE.json'
    staging=Path(tempfile.mkdtemp(prefix='.observer-stage-',dir=assets))
    entries=[]
    for path,file in sorted(items.items()):
        require(file.resolve()==file and file.is_file() and file.stat().st_size<6000000,'unexpected source')
        out=staging/'observer'/path;out.parent.mkdir(parents=True,exist_ok=True)
        with out.open('xb') as f:f.write(file.read_bytes())
        entries.append({'path':path,'bytes':out.stat().st_size,'sha256':hashlib.sha256(out.read_bytes()).hexdigest()})
    manifest={'schema':'tsr-local-observer-candidate-v1','status':'preview-only','name':a.slot,
              'unity':'6000.6.8f1','source':'TSR-R4 observer/ with pinned CC0 and R3 viewer template',
              'resources':entries,'baseline':'R3 remains at apps/api/wwwroot/observer'}
    (staging/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n',encoding='utf-8')
    require(not dst.exists(),'preview slot appeared; not replacing')
    staging.rename(dst)
    ignore=assets/'.gitignore'
    if not ignore.exists():ignore.write_text('r4/\nr4-island/\nr4-wide/\n.observer-stage-*/\n',encoding='utf-8')
    else:
        current=ignore.read_text(encoding='utf-8-sig').splitlines()
        missing=[n for n in ('r4/','r4-island/','r4-wide/','.observer-stage-*/') if n not in current]
        if missing:
            with ignore.open('a',encoding='utf-8') as f: f.write('\n'+'\n'.join(missing)+'\n')
    print(f'{a.slot}: {len(entries)} public resources; manifest {hashlib.sha256((dst/"manifest.json").read_bytes()).hexdigest()}')
if __name__=='__main__': main()
