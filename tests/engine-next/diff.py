"""Compare trusted R3 fixtures and an explicitly unwired candidate, no real AI or Worker."""
import argparse
import json
import os
import runpy
import sys
import tempfile
from pathlib import Path
from types import SimpleNamespace

ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
sys.path.insert(0,str(ROOT/'tests/contracts'))
gate=SimpleNamespace(**runpy.run_path(str(ROOT/'tests/contracts/run_engine_diff.py')))

def read(p): return json.loads(p.read_bytes())
def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--baseline-root',required=True,type=Path,help='Pinned clean R3 checkout, or staged R3 with audited bytes.')
    ap.add_argument('--dotnet',required=True,type=Path)
    ap.add_argument('--runtime',required=True,type=Path)
    args=ap.parse_args()
    if not __debug__: ap.error('Do not suppress the diff assertions.')
    source=args.baseline_root.resolve(strict=True)
    sdk=args.dotnet.resolve(strict=True); runtime=args.runtime.resolve(strict=True)
    manifest=read(ROOT/'contracts/r3-baseline.json')
    assert manifest['r3_source_commit']==gate.c.SOURCE_COMMIT
    parent=HERE/'.runs';parent.mkdir(exist_ok=True)
    assert parent.resolve()==parent and not parent.is_symlink()
    work=Path(tempfile.mkdtemp(prefix='next-',dir=parent))
    stage=work/'r3'; stage.mkdir()
    frozen=manifest['frozen']
    for group in (frozen['engine'],frozen['fixtures'],manifest['oracle_only']['runner']):
        for file,digest in group.items():
            gate.copy_one(source,stage,file,allow=digest)
    for name,digest in frozen['fixtures'].items():
        assert gate.c.fingerprint(ROOT/name)==digest, name
    env={k:v for k,v in os.environ.items() if not k.upper().startswith(('TSR_','DOTNET_STARTUP_HOOKS','DOTNET_ADDITIONAL_DEPS','ASPNETCORE_','MSBUILDSDKSPATH','MSBUILD_EXE_PATH'))}
    env.update(DOTNET_CLI_HOME=str(work/'dotnet-home'), DOTNET_CLI_TELEMETRY_OPTOUT='1',
               DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='true', DOTNET_GENERATE_ASPNET_CERTIFICATE='false',DOTNET_NOLOGO='1',
               NUGET_PACKAGES=str(work/'nuget'))
    config=work/'NuGet.Config'
    config.write_text('<configuration><packageSources><clear /></packageSources></configuration>',encoding='utf-8')
    baseline=gate.build(str(sdk),stage,work/'r3-bin',env,config,work/'build-r3.txt')
    next_build=work/'next-build'
    candidate=next_build/'bin/RunnerNext/release/RunnerNext.dll'
    gate.execute([str(sdk),'build',str(HERE/'RunnerNext.csproj'),'-c','Release','--artifacts-path',str(next_build),
                  '-p:RestoreLockedMode=true','-p:RestoreConfigFile='+str(config),'--nologo'],log=work/'build-next.txt',cwd=work,env=env)
    assert candidate.is_file()
    runners={'r3':baseline,'candidate':candidate}
    results={}
    proofs={'r3_commit':manifest['r3_source_commit'],'status':'FAIL','files':{},'frames':0,'cross_replays':0}
    def cmd(side,mode,*argv,fail=False,label=None):
        assert mode in ('check','full-check','verify')
        return gate.execute([str(runtime),str(runners[side]),mode,*map(str,argv)],log=work/((label or mode+'-'+side)+'.txt'),
                            cwd=work,env=env,expect_failure=fail)
    try:
        for mode, check in gate.BANNERS.items():
            for side in runners:
                dst=work/(mode+'-'+side)
                message=cmd(side,mode,ROOT if side=='candidate' else stage,dst)
                assert all(s in message for s in check), (mode,side)
                assert {p.name for p in dst.iterdir() if p.is_file()}==gate.OUTPUT[mode]
                results[side]=dst
            for name in sorted(gate.OUTPUT[mode]):
                old=results['r3']/name; next=results['candidate']/name
                info=gate.exact(old,next,mode+'/'+name)
                proofs['files'][mode+'/'+name]=info
                if not name.endswith('.replay.json'):continue
                frames=read(old)['frames']
                assert all(f['tick']==i+1 and f['stateHash'] for i,f in enumerate(frames))
                proofs['frames']+=len(frames)
                info['frames']=len(frames)
                expected=frames[-1]['stateHash']
                verified=[]
                for side,replay in [('candidate',old),('r3',next)]:
                    tag=mode+'-'+name+'-'+side
                    dst=work/(tag+'.json')
                    msg=cmd(side,'verify',replay,dst,label=tag)
                    assert 'RELAY_REPLAY_VERIFIED '+expected in msg
                    verified.append(dst)
                    proofs['cross_replays']+=1
                gate.exact(*verified,mode+'/'+name+' cross')
        broken=read(work/'full-check-r3/frontline-idle.replay.json')
        corrupt=broken['frames'][4500]
        corrupt['stateHash']='0'*len(corrupt['stateHash'])
        path=work/'tampered.json';path.write_text(json.dumps(broken),encoding='utf-8')
        for side in runners:
            dst=work/('never-'+side+'.json')
            msg=cmd(side,'verify',path,dst,fail=True,label='tampered-'+side)
            assert 'digest mismatch at tick 4501' in msg and not dst.exists()
        proofs.update(status='PASS',tamper_rejected_tick=4501)
    finally:
        (work/'summary.json').write_text(json.dumps(proofs,indent=2)+'\n',encoding='utf-8')
        print(work.relative_to(ROOT).as_posix())
    print('R4_ENGINE_NEXT_DIFF_PASS',len(proofs['files']),proofs['frames'],proofs['cross_replays'],flush=True)
if __name__=='__main__': main()
