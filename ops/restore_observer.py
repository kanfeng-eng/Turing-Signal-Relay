"""Extract ONLY the known public R3 Unity WebGL resources from an offline, pinned release."""
import argparse, gzip, hashlib, json, os, tarfile, tempfile
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
ARCHIVE='ef85b91142194a18e518d4883b3e4269a4ad0e1b4753a0d63080c09486ac5da1'
EXPECTED={
 'Build/02b4601d2790578e31784d6fba428f42.wasm.gz': '30db4b926a84fd805cea86232c85d5ce795c4560e76d3868591e9c3ca249445c',
 'Build/4065f68043f28dd6b6427605a6135ded.data.gz': 'cbcaec42bec5888b0783aba5d3f4689ab58360dd3bc3afca588de18a22c18f7a',
 'Build/6e0a31e8cc154fee5b57360c55758b56.loader.js': '45ddf00e942ed97a3e0d85301c702bb24d8e8f9808c3af5db507fa121bb09f00',
 'Build/72407abd2d258d3766d46980a9037189.framework.js.gz': 'e65104e698e464592c42a9e06a69b37ef3eac98bda287ebdb5e578607bb8282a',
 'ThirdParty/ObserverFont-OFL.txt': '1c05c68c34f9708415aada51f17e1b0092d2cea709bf4a94cd38114f9e73d7d9',
 'ThirdParty/ObserverFont-SOURCE.json': 'd5f95ce08e561aafdb890206b204eb3e44e25a201a4153783aa72b7243c73806',
 'index.html': '85e4044733a8abbf9a605a634b1f10860c935f1693469e4cac096bd0eaf70121',
 'observer-config.json': '9917a8bc65b38808c5a314c4f6240c2df5133618a3c6372440ac9e7579849498',
 'observer.css': '5105f70b2a1639bc557209200e0c803918e8718474efa3a39f3f5ce2894f7fb7',
 'observer.js': '883bf4d2fb92c155cfcb675e27abd4cd3751fc0dff825a3168cd15ad828af1d5'}
def check(test,reason):
    if not test: raise SystemExit(reason)
def verify(folder):
    check(folder.is_dir() and folder.resolve()==folder,'expected a local observer folder')
    check(set(EXPECTED)=={p.relative_to(folder).as_posix() for p in folder.rglob('*') if p.is_file()},'file set mismatch')
    for name,digest in EXPECTED.items():
        path=folder/name
        check(path.resolve()==path and path.is_file(),'non-regular resource')
        data=path.read_bytes()
        check(hashlib.sha256(data).hexdigest()==digest,'resource digest mismatch: '+name)
        if name.endswith('.gz'):gzip.decompress(data)
    config=json.loads((folder/'observer-config.json').read_text(encoding='utf-8-sig'))
    check({config[k] for k in ('codeUrl','dataUrl','loaderUrl','frameworkUrl')}=={n for n in EXPECTED if n.startswith('Build/')},'configuration mismatch')
    print('R3 observer: 10/10 resources, 4 linked build parts, licensing and gzip verified.')
def main():
    p=argparse.ArgumentParser();p.add_argument('--archive',type=Path)
    a=p.parse_args();dst=ROOT/'apps/api/wwwroot/observer'
    if dst.exists() or a.archive is None:verify(dst);return
    check(dst.parent.resolve(strict=True)==dst.parent and not dst.is_symlink(),'invalid destination')
    with a.archive.open('rb') as f:check(hashlib.file_digest(f,'sha256').hexdigest()==ARCHIVE,'unexpected R3 release')
    stage=Path(tempfile.mkdtemp(prefix='.observer-',dir=dst.parent))
    with tarfile.open(a.archive,'r:gz') as t:
        for name in EXPECTED:
            item=t.getmember('platform/wwwroot/observer/'+name)
            check(item.isfile() and item.size<=6000000,'expected regular bounded resource')
            target=stage/name
            target.parent.mkdir(exist_ok=True)
            with target.open('xb') as out:out.write(t.extractfile(item).read())
    verify(stage)
    if dst.exists():raise SystemExit('target appeared during verification')
    os.rename(stage,dst)
if __name__=='__main__':main()
