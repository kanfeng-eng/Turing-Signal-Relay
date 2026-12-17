"""R3 boundary cases, fully synthetic and isolated."""
import contextlib,hashlib,json,sqlite3,sys,tempfile
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from roundtrip import ROOT,clean_env,run,require

def sha(path):
    with path.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def tree(path):
    return {p.relative_to(path).as_posix():sha(p) for p in path.rglob('*') if p.is_file()}
def main():
    rt=Path(sys.argv[1]).resolve(strict=True);env=clean_env()
    root=ROOT/'tests/acceptance/work'
    require(root.resolve(strict=True)==root,'unsafe parent')
    with tempfile.TemporaryDirectory(prefix='variants-',dir=root) as tmp:
        work=Path(tmp).resolve();require(work.parent==root and work.name.startswith('variants-'),'unsafe scratch')
        old=work/'legacy';new=work/'target';back=work/'back'
        f=ROOT/'tests/acceptance/.artifacts/bin/LegacyFixture/release/LegacyFixture.dll'
        runner=ROOT/'tools/RelayRunner/bin/Release/net10.0/RelayRunner.dll'
        variant=Path(__file__).parent/'bin/Release/net10.0/Variants.dll'
        m=ROOT/'tools/migrate/bin/Release/net10.0/Migrate.dll'
        def exec(*args):return run([rt,*args],env=env,cwd=work,timeout=180)
        exec(f,old,ROOT/'fixtures')
        exec(runner,'full-check',ROOT,work/'full-check')
        print(exec(variant,old,work/'full-check').strip(),flush=True)
        before={k:tree(old/k) for k in ['data','sandbox']}
        def migrate(verb,src,dst=None,*flags):
            args=['--source',src/'data','--sandbox',src/'sandbox','--fixture',*flags]
            if dst:args+=['--dest',dst]
            r=json.loads(exec(m,verb,*args));require(r['ok'],verb)
            print(verb,r['result'],r['files'],r['bytes'],flush=True)
            return r
        one=migrate('inspect',old)
        migrate('import',old,new,'--expect-sha256',one['snapshotSha256'])
        migrate('verify',old,new)
        migrate('reverse',new,back)
        migrate('verify',new,back,'--reverse')
        for sample in [old,new,back]:
            for area in ('data','sandbox'):
                actual=tree(sample/area)
                require({k:v for k,v in actual.items() if not k.startswith('contest.db')}==
                        {k:v for k,v in before[area].items() if not k.startswith('contest.db')},'file digests')
            with contextlib.closing(sqlite3.connect((sample/'data/contest.db').as_uri()+'?mode=ro',uri=True)) as db:
                require(db.execute('select TeamId, length(PasswordHash) from AspNetUsers where Id=?',(f'{19:032x}',)).fetchone()[0] is None,'teamless')
                require(db.execute('select Status,SenderUserId,RecipientUserId,ResponderUserId from MatchInvitations where Id=?',(f'{401:032x}',)).fetchone()==('pending',None,None,None),'legacy inbox')
                require(db.execute('select Status,Attempts from Matches where Id=?',(f'{402:032x}',)).fetchone()==('failed',2),'failed attempt')
                require(db.execute('select count(*) from Artifacts where MatchId=?',(f'{402:032x}',)).fetchone()==(0,),'failed artifacts')
                require(db.execute('select count(*) from Artifacts where MatchId=?',(f'{403:032x}',)).fetchone()==(4,),'decisive artifacts')
                require(not db.execute('pragma foreign_key_check').fetchall(),'foreign keys')
            base=sample/'data/matches'
            files=base/f'{403:032x}'/'attempt-1'
            series=json.loads((files/'series.result.json').read_text(encoding='utf-8'))
            require(series['games'][1]['teamBySide']==[1,0] and series['decisiveGame']['teamBySide']==[1,0] and
                    series['winnerTeam']==0 and series['decision']=='decisive-defense','decisive outcome')
            require((files/'game-3/ai-1.stderr.txt').read_text().strip()=='variant game=3 team=A','decisive log')
        require({k:tree(old/k) for k in before}==before,'original bytes changed')
        print('VARIANT_ROUNDTRIP_PASS',flush=True)
if __name__=='__main__':main()
