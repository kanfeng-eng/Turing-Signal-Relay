"""Isolated SQLite -> PostgreSQL -> SQLite acceptance, using ONLY a freshly generated R3 fixture.
No pre-existing database or connection can be supplied. No Worker, real users or official AI files.
"""
import argparse, contextlib, hashlib, http.cookiejar, json, os, secrets, shutil, socket, sqlite3
import subprocess, sys, tempfile, time, urllib.request, urllib.error
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
NO_WIN = getattr(subprocess, 'CREATE_NO_WINDOW', 0)
def require(ok, msg):
    if not ok:
        raise ValueError(msg)
def run(argv, *, env, cwd, stdin=None, timeout=120):
    done = subprocess.run([str(x) for x in argv], env=env, cwd=cwd, input=stdin, capture_output=True, timeout=timeout,
                          creationflags=NO_WIN, encoding='utf-8', errors='replace')
    if done.returncode:
        # stdout/stderr are off by default; they may include operational details.
        raise RuntimeError(Path(argv[0]).name + ' failed ' + str(done.returncode) + ' ' +
                           (done.stderr[-480:] if any(str(x).endswith('Migrate.dll') for x in argv) else ''))
    return done.stdout
def free_port():
    with socket.socket() as s:
        s.bind(('127.0.0.1',0)); return s.getsockname()[1]
def clean_env():
    return {k:v for k,v in os.environ.items() if not k.upper().startswith(
        ('TSR_', 'PG', 'ASPNETCORE_', 'DOTNET_STARTUP_HOOKS', 'CONNECTIONSTRINGS__','REGISTRATION__',
         'OFFICIALAI__','TRIALCATALOG__','DOSSIER__','REMATCH__','MATCHQUEUE__','HTTP_PROXY','HTTPS_PROXY','ALL_PROXY'))}
@contextlib.contextmanager
def local_pg(bindir, work):
    port = free_port()
    env = clean_env()
    password = secrets.token_hex(32)
    data = work/'pg_tmp'
    pw = work/'init.secret'
    with pw.open('x', encoding='ascii') as f:
        os.chmod(pw,0o600); f.write(password+'\n')
    try:
        run([bindir/'initdb','-D',data,'-U','r4admin','--no-locale','--encoding=UTF8','--auth=scram-sha-256',
             '--pwfile='+str(pw)],env=env,cwd=work)
    finally:
        pw.unlink(missing_ok=True)
    with (data/'postgresql.conf').open('a',encoding='ascii') as cfg:
        cfg.write(f"\nlisten_addresses='127.0.0.1'\nport={port}\nshared_buffers='32MB'\nmax_connections=30\n")
    ctl = [bindir/'pg_ctl','-D',data,'-w','-t','30']
    try:
        subprocess.run([*ctl, 'start','-l',work/'cluster.log'],env=env,cwd=work,stdin=subprocess.DEVNULL,
                       stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,check=True,timeout=60,creationflags=NO_WIN)
        pgenv = dict(env,PGHOST='127.0.0.1',PGPORT=str(port),PGUSER='r4admin',PGPASSWORD=password,
                     PGDATABASE='r4_fixture',PGCLIENTENCODING='UTF8')
        run([bindir/'createdb','-w','r4_fixture'],env=pgenv,cwd=work)
        def pg(sql):
            return run([bindir/'psql','-X','-w','-Atq','-v','ON_ERROR_STOP=1'],env=pgenv,cwd=work,stdin=sql).strip()
        print('PostgreSQL',pg('SHOW server_version;'),'local SCRAM only',flush=True)
        yield dict(env, TSR_POSTGRES=f'Host=127.0.0.1;Port={port};Username=r4admin;Password={password};Database=r4_fixture;SSL Mode=Disable;Timeout=8;Include Error Detail=false;'),pg
    finally:
        if (data/'postmaster.pid').exists():
            run([*ctl,'stop','-m','fast'],env=env,cwd=work)
        require(not (data/'postmaster.pid').exists(),'cluster stop failed')
        print('Disposable PostgreSQL stopped.',flush=True)

def extend_fixture(legacy):
    # Add a row to every formerly empty table. Test text/NULL, a real offset and two timestamps 100 ns apart.
    db=legacy/'data'/'contest.db'
    u=f'{11:032x}'; t=f'{1:032x}'; admin=f'{14:032x}'; sub=f'{101:032x}'
    first='2026-12-14 23:59:59.1234567'
    second='2026-12-14 23:59:59.1234568'
    with contextlib.closing(sqlite3.connect(db)) as c, c:
        c.execute('PRAGMA foreign_keys=ON')
        c.execute('insert into AspNetRoleClaims values(19,?,?,?)',(f'{21:032x}','probe','role'))
        c.execute('insert into AspNetUserClaims values(29,?,?,?)',(u,'probe','user'))
        c.execute('insert into AspNetUserLogins values(?,?,?,?)',('Synthetic','account-id',None,u))
        c.execute('insert into AspNetUserTokens values(?,?,?,?)',(u,'Synthetic','Test','fixture-only'))
        c.execute('update AspNetUsers set LockoutEnd=? where Id=?',('2025-03-02 09:00:00.0000007+05:30',u))
        c.execute('insert into TeamMemberInvitations values(?,?,?,?,?,?,?)',('synthetic-invite',t,f'{13:032x}',u,'declined',first,second))
        c.execute('insert into SubmissionReviews select ?,Id,SourceHash,?,?,?,?,? from Submissions where Id=?',
                  ('synthetic-review',admin,'fixture','保留原始文本','[]',first,sub))
        c.execute('insert into TeamDossierContacts values(?,?,?,?,?,?,?,?)',(t,None,1,1,0,first,second,'R3-test'))
        c.execute('insert into Teams(Id,Name,Disqualified) values(?,?,0)',('0000000000000000000000000000a1ff','官方 AI 练习对手'))
        # 22 inert stand-ins; no real source or official AI packages.
        for i in range(22):
            target=f'{1001+i:032x}'
            c.execute("""insert into Submissions(Id,TeamId,Note,SourceHash,BinaryHash,Compiler,Status,Diagnostic,CreatedUtc,Attempts,DisplayName,Version)
                select ?,'0000000000000000000000000000a1ff','',SourceHash,BinaryHash,Compiler,Status,Diagnostic,?,Attempts,?,Version
                from Submissions where Id=?""",(target,first,f'fixture-{i:02d}',sub))
            for folder in ('data','sandbox'):
                root=legacy/folder/'submissions'
                shutil.copytree(root/sub,root/target)
        require(not c.execute('pragma foreign_key_check').fetchall(),'bad extended fixture')
    print('Extended R3 fixture: every business table populated, 22 inert opponents.',flush=True)

def main():
    p=argparse.ArgumentParser()
    p.add_argument('--runtime',type=Path,required=True)
    p.add_argument('--pg-bin',type=Path,required=True)
    p.add_argument('--migrate',type=Path,default=ROOT/'tools/migrate/bin/Release/net10.0/Migrate.dll')
    p.add_argument('--fixture',type=Path,default=ROOT/'tests/acceptance/.artifacts/bin/LegacyFixture/release/LegacyFixture.dll')
    p.add_argument('--api',type=Path,default=ROOT/'apps/api/bin/Release/net10.0/Platform.dll')
    a=p.parse_args()
    env=clean_env()
    runtime=a.runtime.resolve(strict=True)
    fi=a.fixture.resolve(strict=True); mig=a.migrate.resolve(strict=True)
    acc=ROOT/'tests/acceptance/work'; acc.mkdir(parents=True,exist_ok=True)
    require(acc.resolve()==acc and acc.is_relative_to(ROOT),'fixture directory cannot be linked')
    with tempfile.TemporaryDirectory(dir=acc,prefix="pg-roundtrip-") as temp:
        work=Path(temp).resolve()
        require(work.parent==acc and work.name.startswith('pg-roundtrip-'),'untrusted test path')
        old=work/'legacy'; out=work/'post'; rev=work/'recovered'
        run([runtime,fi,old,ROOT/'fixtures'],env=env,cwd=work)
        meta=json.loads((old/'fixture.json').read_text(encoding='utf-8'))
        require(meta.get('fakeFixture') is True,'not a synthetic fixture')
        extend_fixture(old)
        old_hash=hashlib.sha256((old/'data/contest.db').read_bytes()).hexdigest()
        with local_pg(a.pg_bin.resolve(strict=True),work) as (local,pg):
            def snapshot(source,postgres=False):
                result=json.loads(run([runtime,mig,'inspect','--source',source/'data','--sandbox',source/'sandbox',
                                       '--fixture',*(['--postgres'] if postgres else [])],env=local,cwd=work))
                require(result['sourceProvider']==('postgresql' if postgres else 'sqlite'),'wrong source')
                return result['snapshotSha256']
            fingerprint=snapshot(old)
            def command(verb,source,dest,*flags):
                result=json.loads(run([runtime,mig,verb,'--source',source/'data','--sandbox',source/'sandbox',
                                     '--dest',dest,'--postgres','--fixture','--expect-sha256',fingerprint,*flags],env=local,cwd=work))
                require(result['ok'] and result['fixture'] and result['sourceModified'] is False,verb)
                print(verb,result['result'],result['files'],'files',result['elapsedMs'],'ms',flush=True)
                return result
            imported=command('import',old,out)
            require(imported['sourceSummary']['officialAi']==22,'bad official count')
            require(all(imported['sourceSummary']['tables'].values()),'empty business table')
            require(command('import',old,out)['result']=='already-identical','not idempotent')
            command('verify',old,out)
            require(pg("""SELECT count(*) FROM "Teams" WHERE "NameKey" IS DISTINCT FROM translate("Name",'ABCDEFGHIJKLMNOPQRSTUVWXYZ','abcdefghijklmnopqrstuvwxyz');""")=='0','name key')
            require(pg('SELECT "ExpiresUtc"-"UpdatedUtc" FROM "TeamDossierContacts";')=='1','100ns lost')
            require(pg('SELECT "LockoutEnd" FROM "AspNetUsers" WHERE "LockoutEnd" IS NOT NULL;').endswith('0000007+05:30'),'identity offset')
            require(pg("""INSERT INTO "AspNetUserClaims"("UserId","ClaimType","ClaimValue") SELECT "Id",'probe','post-import' FROM "AspNetUsers" ORDER BY "Id" LIMIT 1 RETURNING "Id";""")=='30','claims sequence')
            require(pg("""INSERT INTO "AspNetRoleClaims"("RoleId","ClaimType","ClaimValue") SELECT "Id",'probe','post-import' FROM "AspNetRoles" LIMIT 1 RETURNING "Id";""")=='20','role claims sequence')
            check_api(runtime,a.api.resolve(strict=True),local,out/'data',work,meta,'postgresql')
            append_new_state(pg,out)
            fingerprint=snapshot(out,postgres=True)
            require(fingerprint!=imported['snapshotSha256'],'new writes missing')
            reverse=command('reverse',out,rev)
            command('verify',out,rev,'--reverse')
            verify_recovered(rev,reverse)
            check_api(runtime,a.api.resolve(strict=True),env,rev/'data',work,meta,'sqlite')
            require(old_hash==hashlib.sha256((old/'data/contest.db').read_bytes()).hexdigest(),'fixture source changed')
            print('PASS: all tables, 22 synthetic opponents, 100ns, lockout offset, next IDs, old login, archived replay, reverse after new writes.',flush=True)

def check_api(runtime,api,env,data,work,meta,provider):
    url='http://127.0.0.1:'+str(free_port())
    env=dict(env,ASPNETCORE_URLS=url,TSR_DATA=str(data),TSR_REPOSITORY=str(ROOT),
             OfficialAi__Enabled='true',Logging__LogLevel__Default='Warning')
    def client():
        return urllib.request.build_opener(urllib.request.ProxyHandler({}),urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
    conn=client()
    def get(path,code=200,body=None,token=None):
        headers={'Content-Type':'application/json'}
        if token:headers['X-CSRF-TOKEN']=token
        req=urllib.request.Request(url+path,data=None if body is None else json.dumps(body).encode(),headers=headers)
        try: result=conn.open(req,timeout=20)
        except urllib.error.HTTPError as err: result=err
        with result:
            require(result.status==code,f'{provider}:{path} {result.status} not {code}')
            return result.read()
    log=work/(provider+'.log')
    with log.open('wb') as output:
        process=subprocess.Popen([runtime,api],cwd=ROOT/'apps/api',env=env,stdout=output,
                                  stderr=subprocess.STDOUT,creationflags=NO_WIN)
        try:
            for _ in range(50):
                require(process.poll() is None,'api failed to start')
                try: get('/health');break
                except urllib.error.URLError: time.sleep(.2)
            else:raise TimeoutError('api listen')
            path='/api/matches/'+meta['matchId']
            get(path,401)
            for label,side in [('a',1),('b',0),('c',-1)]:
                conn=client()
                csrf=json.loads(get('/api/session/csrf'))['token']
                login=json.loads(get('/api/session/login',body={'username':meta[label]['user'],
                       'password':'Synthetic_R4!NotARealPassword_2026'},token=csrf))
                require(login['teamId']==meta[label]['team'],'wrong team membership')
                if side<0:
                    get(path,404);get(path+'/logs/2/download',404);continue
                if label=='a':
                    require(len(json.loads(get('/api/official-ai')))==22,'official list')
                    choices=json.loads(get('/api/lobby'))['versions']
                    require([v['id'] for v in choices]==[meta['selectable']['id']],'archived/hidden leak')
                details=json.loads(get(path))
                g=details['rounds'][1]
                require(g['ownSide']==side and g['blueSeat']=='A','round side')
                require(meta['archived']['version'] in g['blueVersionLabel'],'wrong historic version')
                require(f"team={label.upper()}".encode() in get(g['ownLogUrl']),'wrong own log')
                require(json.loads(get(g['ownReplayUrl']))['ownSide']==side,'wrong own JSON')
                get(path+'/logs/2/'+str(1-side),403)
                get(path+'/artifacts/replay-2',403)
            print('HTTP OK:',provider,'3 old accounts, old match, blue/red log, own JSON, official AI, archive and deny gates',flush=True)
        finally:
            if process.poll() is None:
                process.terminate()
                try: process.wait(15)
                except subprocess.TimeoutExpired:process.kill();process.wait()
def append_new_state(pg,out):
    # Deliberate additions AFTER import: a synthetic account, version, archive, review, completed match and logs.
    original=f'{101:032x}'; vid=f'{5001:032x}'; mid=f'{5002:032x}'; uid=f'{5003:032x}'
    for area in ('data','sandbox'):
        s=out/area/'submissions'; shutil.copytree(s/original,s/vid)
    take=out/'data'/'matches'
    shutil.copytree(take/f'{300:032x}',take/mid)
    log=take/mid/'attempt-1/game-2/ai-1.stderr.txt'
    log.write_text('ADDED AFTER IMPORT\n',encoding='utf-8')
    pg(f"""
    BEGIN;
    INSERT INTO "AspNetUsers" ("Id","UserName","NormalizedUserName","EmailConfirmed","PhoneNumberConfirmed","TwoFactorEnabled","LockoutEnabled","AccessFailedCount")
    VALUES ('{uid}', 'new-fixture', 'NEW-FIXTURE',false,false,false,true,0);
    INSERT INTO "Submissions" ("Id","TeamId","Note","SourceHash","BinaryHash","Compiler","Status","Diagnostic","CreatedUtc","Attempts","DisplayName","Version","ArchivedUtc")
    SELECT '{vid}',"TeamId",'Post-import',"SourceHash","BinaryHash","Compiler","Status","Diagnostic","CreatedUtc"+100,1,'Recovered','7.0.1',"CreatedUtc"+110
    FROM "Submissions" WHERE "Id"='{original}';
    INSERT INTO "Matches" ("Id","TeamASubmissionId","TeamBSubmissionId","TeamAId","TeamBId","Seed","RequestKey","Status","Diagnostic","ResultDirectory","CreatedUtc","Attempts","EventName","Kind","RoundName","DecisiveAttackerTeam","SeriesRulesVersion")
    SELECT '{mid}','{vid}',"TeamBSubmissionId","TeamAId","TeamBId","Seed",'{5004:032x}',"Status","Diagnostic",'matches/{mid}/attempt-1',"CreatedUtc"+110,1,"EventName","Kind","RoundName","DecisiveAttackerTeam","SeriesRulesVersion"
    FROM "Matches" WHERE "Id"='{300:032x}';
    INSERT INTO "Artifacts" ("MatchId","Name","RelativePath","Sha256","Bytes")
    SELECT '{mid}',"Name",replace("RelativePath",'{300:032x}','{mid}'),"Sha256","Bytes" FROM "Artifacts" WHERE "MatchId"='{300:032x}';
    INSERT INTO "SubmissionReviews" ("Id","SubmissionId","SourceHash","JudgeId","Decision","Reason","FindingsJson","CreatedUtc")
    SELECT 'after-import','{vid}',"SourceHash","JudgeId","Decision","Reason","FindingsJson","CreatedUtc"+120 FROM "SubmissionReviews" LIMIT 1;
    COMMIT;
    """)
def verify_recovered(rev,reverse):
    db=rev/'data/contest.db'
    with contextlib.closing(sqlite3.connect(db.as_uri()+'?mode=ro',uri=True)) as c:
        require(not c.execute('PRAGMA foreign_key_check').fetchall(),'recovered foreign key errors')
        require(c.execute('PRAGMA integrity_check').fetchone()==('ok',),'recovered integrity errors')
        require(c.execute('select count(*) from __EFMigrationsHistory').fetchone()==(8,),'migration count')
        for table,total in {'Matches':2,'AspNetUsers':5,'AspNetRoleClaims':2,'AspNetUserClaims':2,'SubmissionReviews':2,'Artifacts':6,'Submissions':28}.items():
            require(c.execute('select count(*) from '+table).fetchone()==(total,),table)
        require(c.execute('select count(*) from Submissions where ArchivedUtc is not null').fetchone()==(2,),'archive')
        require(c.execute('select ExpiresUtc from TeamDossierContacts').fetchone()[0].endswith('.1234568'),'time ticks')
    require((rev/'data'/'matches'/f'{5002:032x}'/'attempt-1/game-2/ai-1.stderr.txt').read_text(encoding='utf-8').strip()=='ADDED AFTER IMPORT','post-import log lost')
if __name__=='__main__': main()
