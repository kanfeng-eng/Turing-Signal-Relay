"""Negative and WAL tests. Operates only on generated, explicitly fake fixtures."""
import argparse
import contextlib
import hashlib
import json
import shutil
import sqlite3
import subprocess
import tempfile
from pathlib import Path
from roundtrip import ROOT, NO_WIN, clean_env, require, run

def main():
    p=argparse.ArgumentParser()
    p.add_argument('--runtime', type=Path, required=True)
    p.add_argument('--migrate',type=Path,default=ROOT/'tools/migrate/bin/Release/net10.0/Migrate.dll')
    p.add_argument('--fixture',type=Path,default=ROOT/'tests/acceptance/.artifacts/bin/LegacyFixture/release/LegacyFixture.dll')
    p.add_argument('--contact-probe',type=Path,default=ROOT/'tests/migration/.build/bin/ContactProbe/release/ContactProbe.dll')
    a=p.parse_args(); runtime=a.runtime.resolve(strict=True); mig=a.migrate.resolve(strict=True)
    fi=a.fixture.resolve(strict=True); probe=a.contact_probe.resolve(strict=True)
    acc=ROOT/'tests/acceptance/work'; acc.mkdir(parents=True,exist_ok=True)
    require(acc.resolve()==acc and acc.is_relative_to(ROOT),'linked fixture directory')
    env=clean_env()
    with tempfile.TemporaryDirectory(dir=acc,prefix='negative-') as temp:
        work=Path(temp).resolve()
        require(work.parent==acc and work.name.startswith('negative-'),'invalid test root')
        old=work/'legacy'
        run([runtime,fi,old,ROOT/'fixtures'],env=env,cwd=work)
        require(json.loads((old/'fixture.json').read_text(encoding='utf-8'))['fakeFixture'] is True,'fixture required')
        source=old/'data/contest.db'
        old_hash=hashlib.sha256(source.read_bytes()).digest()
        count=0
        def cli(verb,src,dest=None,*flags,need=None,fixture=True):
            nonlocal count
            argv=[runtime,mig,verb,'--source',src/'data','--sandbox',src/'sandbox',*flags]
            if fixture: argv+=['--fixture']
            if dest: argv+=['--dest',dest]
            cmd=subprocess.run(argv,capture_output=True,env=env,cwd=work,timeout=90,
                               creationflags=NO_WIN,encoding='utf-8',errors='replace')
            if need:
                obj=json.loads(cmd.stderr)
                require(cmd.returncode==2 and not obj['ok'] and obj['code'].startswith(need),
                        f"wrong rejection: expected {need}, got {obj.get('code')}")
                count+=1
                print('Rejected:',need,flush=True)
                return
            require(cmd.returncode==0,verb+' failed '+cmd.stderr[-200:])
            return json.loads(cmd.stdout)
        def clone():
            name=work/('copy-'+str(count));shutil.copytree(old,name);return name
        def sql(root,statement):
            with contextlib.closing(sqlite3.connect(root/'data/contest.db')) as db,db:
                db.execute(statement)
        cases=[
            ("DELETE FROM __EFMigrationsHistory WHERE MigrationId=(SELECT MAX(MigrationId) FROM __EFMigrationsHistory)",'migration-id-drift'),
            ("DROP INDEX IX_Matches_RequestKey",'schema-drift:Matches'),
            ("CREATE TABLE OtherFacts(Id INT)",'unmapped-schema-object'),
            ("UPDATE Teams SET Name=' '||(SELECT Name FROM Teams ORDER BY Id LIMIT 1) WHERE Id=(SELECT MAX(Id) FROM Teams)",'duplicate-team-nocase-or-trim'),
            ("UPDATE Matches SET TeamASubmissionId=TeamBSubmissionId",'match-team-version-mismatch'),
            ("UPDATE Teams SET CaptainUserId=(SELECT MIN(Id) FROM AspNetUsers) WHERE Id=(SELECT MAX(Id) FROM Teams)",'captain-team-mismatch'),
            ("UPDATE Matches SET Status='running'",'not-drained'),
            ("UPDATE Submissions SET Status='compiling'",'not-drained'),
            ("UPDATE Artifacts SET RelativePath='../outside.json' WHERE Name='replay-1'",'unsafe-path'),
            ("UPDATE Artifacts SET Bytes=Bytes+1 WHERE Name='replay-1'",'artifact-length'),
            ("UPDATE Submissions SET CreatedUtc='not-a-date'",'value-type:Submissions.CreatedUtc'),
        ]
        for change,expected in cases:
            root=clone();sql(root,change)
            cli('inspect',root,need=expected)
        for area,glob,expected in [
            ('data','matches/*/*/game-1/relay.replay.json','file-digest-mismatch'),
            ('sandbox','submissions/*/ai','file-digest-mismatch'),
            ('data','submissions/*/ai.cpp','file-digest-mismatch'),
            ('data','matches/*/*/game-2/ai-1.stderr.txt','required-file-missing')]:
            root=clone(); path=next((root/area).glob(glob)); target=work/'never'
            if expected.startswith('required'): path.unlink()
            else: path.write_bytes(b'corrupt\n')
            cli('import',root,target,need=expected)
            require(not target.exists(),'published corrupt output')
        root=clone(); (root/'data/submissions/orphan').mkdir()
        cli('inspect',root,need='orphan:')
        cli('inspect',old,need='required-file-missing:compilation.json',fixture=False)
        cli('import',old,work/'never',need='source-fingerprint-required',fixture=False)
        cli('import',old,work/'never','--expect-sha256','0'*64,need='source-fingerprint-changed')
        cli('import',old,old/'data/nested',need='overlapping-destination')
        # The open connection keeps the committed record in WAL, not just the main DB.
        wal=clone()
        with contextlib.closing(sqlite3.connect(wal/'data/contest.db')) as db:
            require(db.execute('PRAGMA journal_mode=WAL').fetchone()==('wal',),'no WAL')
            db.execute('PRAGMA wal_autocheckpoint=0')
            db.execute("UPDATE Teams SET Name='committed-in-wal' WHERE Id=(SELECT MAX(Id) FROM Teams)")
            db.commit()
            require((wal/'data/contest.db-wal').stat().st_size>32,'no committed WAL pages')
            fingerprint=cli('inspect',wal)['snapshotSha256']
            target=work/'via-wal'
            cli('import',wal,target,'--expect-sha256',fingerprint)
            cli('verify',wal,target)
            with contextlib.closing(sqlite3.connect(target/'data/contest.db')) as copy:
                require(copy.execute("select count(*) from Teams where Name='committed-in-wal'").fetchone()==(1,), 'WAL content missing')
            sql(target,"UPDATE Teams SET Name='after-import' WHERE Name='committed-in-wal'")
            cli('import',wal,target,need='row-diff:Teams')
            (target/'manifest.private.jsonl').write_text('{}\n',encoding='utf-8')
            cli('verify',wal,target,need='manifest-mismatch')
        # No real user information or existing keys; ContactProbe creates a local synthetic ring.
        protected=clone()
        run([runtime,probe,protected],cwd=work,env=env)
        cli('inspect',protected,need='encrypted-data-needs-keyring')
        encrypted=work/'encrypted'
        cli('import',protected,encrypted,'--include-keyring')
        cli('verify',protected,encrypted,'--include-keyring')
        sql(protected,"UPDATE TeamDossierContacts SET ProtectedEmail='not-a-protected-value'")
        cli('inspect',protected,None,'--include-keyring',need='keyring-decryption-failed')
        require(old_hash==hashlib.sha256(source.read_bytes()).digest(),'source changed')
        require(not (work/'never').exists(),'published failed import')
        print(f'PASS: {count} rejections, committed WAL, synthetic Data Protection round trip and original digest.',flush=True)

if __name__=='__main__': main()
