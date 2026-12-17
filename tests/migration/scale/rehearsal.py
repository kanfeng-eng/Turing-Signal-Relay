"""Disposable synthetic 650-match migration; never uses existing DB credentials."""
import argparse, contextlib, hashlib, json, shutil, sqlite3, subprocess, sys, tempfile
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from roundtrip import ROOT, clean_env, run, local_pg, extend_fixture, append_new_state, require

def expand(root):
    def key(n):return f'{n:032x}'
    with contextlib.closing(sqlite3.connect(root/'data/contest.db')) as c,c:
        c.execute('pragma foreign_keys=on')
        def row(table,ident):
            cols=[r[1] for r in c.execute(f'pragma table_info("{table}")')]
            return dict(zip(cols,c.execute(f'SELECT * FROM "{table}" WHERE Id=?',(ident,)).fetchone()))
        def insert(table,values):
            c.execute(f'INSERT INTO "{table}"('+','.join('"'+x+'"' for x in values)+') VALUES ('+','.join('?' for _ in values)+')',tuple(values.values()))
        source=row('Submissions',key(101))
        for n in range(24):
            tid=key(6000+n)
            insert('Teams',dict(Id=tid,Name=f'Synthetic scale team {n:02}',Disqualified=0))
            for v in range(11):
                vid=key(7000+11*n+v)
                insert('Submissions',source|dict(Id=vid,TeamId=tid,UploaderUserId=None,ArchivedUtc=None,DisplayName=f'Scale {n}/{v}'))
                for area in ('data','sandbox'):
                    d=root/area/'submissions';shutil.copytree(d/key(101),d/vid)
        # Keep the original match and its accepted invitation. Copies use distinct primary/request keys and file owners.
        original=key(300)
        match=row('Matches',original)
        cols=[r[1] for r in c.execute('pragma table_info(Artifacts)')]
        artifacts=[dict(zip(cols,r)) for r in c.execute('select * from Artifacts where MatchId=?',(original,))]
        for i in range(649):
            mid=key(8000+i)
            a=i%24;b=(a+1+(i//24)%23)%24
            attempt=2 if i%20==0 else 1
            dt=f'2026-12-{1+i//48:02d} {i%24:02d}:01:02.1234567'
            status='failed' if i%50==0 else 'queued' if i%47==0 else 'completed'
            rel=f'matches/{mid}/attempt-{attempt}' if status=='completed' else ''
            insert('Matches',match|dict(Id=mid,TeamAId=key(6000+a),TeamBId=key(6000+b),TeamASubmissionId=key(7000+11*a),TeamBSubmissionId=key(7000+11*b),CreatedUtc=dt,RequestKey=key(10000+i),Status=status,Attempts=(0 if status=='queued' else attempt),ResultDirectory=rel))
            if status=='completed':
                dst=root/'data'/rel
                shutil.copytree(root/'data'/match['ResultDirectory'],dst)
                if attempt==2:shutil.copytree(dst,dst.parent/'attempt-1')
                for ar in artifacts:
                    suffix=ar['RelativePath'][len(match['ResultDirectory']):]
                    insert('Artifacts',ar|dict(MatchId=mid,RelativePath=rel+suffix))
        require(not c.execute('pragma foreign_key_check').fetchall(),'foreign keys')
def main():
    p=argparse.ArgumentParser()
    p.add_argument('--runtime',type=Path,required=True)
    p.add_argument('--pg-bin',type=Path,required=True)
    a=p.parse_args()
    rt=a.runtime.resolve(strict=True)
    migrate=ROOT/'tools/migrate/bin/Release/net10.0/Migrate.dll'
    fixture=ROOT/'tests/acceptance/.artifacts/bin/LegacyFixture/release/LegacyFixture.dll'
    parent=ROOT/'tests/acceptance/work'
    require(parent.resolve(strict=True)==parent,'linked work root')
    require(shutil.disk_usage(parent).free>3*1024**3,'require 3 GiB free temporary space')
    with tempfile.TemporaryDirectory(prefix='scale-',dir=parent) as tmp:
        work=Path(tmp).resolve()
        require(work.parent==parent and work.name.startswith('scale-'),'unexpected scratch path')
        old=work/'legacy'; target=work/'target'; back=work/'recovered'; never=work/'never'
        run([rt,fixture,old,ROOT/'fixtures'],env=clean_env(),cwd=work)
        require(json.loads((old/'fixture.json').read_text('utf-8'))['fakeFixture'],'fixture only')
        extend_fixture(old)
        expand(old)
        db=old/'data/contest.db'; old_sha=hashlib.sha256(db.read_bytes()).digest()
        with local_pg(a.pg_bin.resolve(strict=True),work) as (env,pg):
            def cli(verb,source,*args):
                cmd=[rt,migrate,verb,'--fixture','--source',source/'data','--sandbox',source/'sandbox',*args]
                return json.loads(run(cmd,env=env,cwd=work,timeout=600))
            def checked(result):
                print(result['operation'],result['result'],result['files'],result['bytes'],result['elapsedMs'],flush=True)
                return result
            snap=checked(cli('inspect',old))
            tables=snap['sourceSummary']['tables']
            require(tables['Matches']==650 and tables['Submissions']==291 and tables['Teams']==28 and all(tables.values()),'scale counts')
            # Admit no target if the data-files stage completes but transactional PG creation refuses existing content.
            pg('CREATE TABLE public.scale_test_occupied (id integer);')
            args=['--expect-sha256',snap['snapshotSha256'],'--postgres']
            failed=subprocess.run([rt,migrate,'import','--fixture','--source',old/'data','--sandbox',old/'sandbox','--dest',never,*args],
                                  cwd=work,env=env,capture_output=True,timeout=600)
            require(failed.returncode==2 and b'postgres-target-must-be-empty' in failed.stderr and not never.exists(),'failed target published')
            require(any((x/'data/matches').is_dir() for x in work.glob('.r4-import-*')),'negative case failed before copy')
            require(pg("SELECT count(*) FROM information_schema.tables WHERE table_schema='public';")=='1','extra database writes at failure')
            pg('DROP TABLE public.scale_test_occupied;')
            print('PASS copied stage did not publish; independent target retry',flush=True)
            for verb in ('import','import','verify'):
                checked(cli(verb,old,'--dest',target,*args))
            append_new_state(pg,target)
            newer=checked(cli('inspect',target,'--postgres'))
            require(newer['snapshotSha256']!=snap['snapshotSha256'],'new writes not visible')
            reverse=['--dest',back,'--postgres','--expect-sha256',newer['snapshotSha256']]
            for verb,extra in [('reverse',[]),('verify',['--reverse'])]:
                checked(cli(verb,target,*reverse,*extra))
            with contextlib.closing(sqlite3.connect((back/'data/contest.db').as_uri()+'?mode=ro',uri=True)) as c:
                for table,num in tables.items():
                    extra={'AspNetUsers':1,'Submissions':1,'Matches':1,'Artifacts':3,'SubmissionReviews':1}.get(table,0)
                    require(c.execute(f'select count(*) from "{table}"').fetchone()==(num+extra,),table)
                require(not c.execute('pragma foreign_key_check').fetchall(),'recovered foreign keys')
            require((back/'data/matches'/f'{5002:032x}'/'attempt-1/game-2/ai-1.stderr.txt').read_text('utf8').strip()=='ADDED AFTER IMPORT','post-import log missing')
            require(hashlib.sha256(db.read_bytes()).digest()==old_sha,'original DB modified')
            print('SCALE_ROUNDTRIP_PASS',tables,flush=True)
if __name__=='__main__':main()
