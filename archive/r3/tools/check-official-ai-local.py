"""Run the official-AI feature locally. Never point this script at production."""
import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import secrets
import shutil
import socket
import sqlite3
import subprocess
import time
import zipfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--dotnet', type=Path, required=True)
parser.add_argument('--msvc-env', type=Path, required=True)
parser.add_argument('--output', type=Path, required=True)
parser.add_argument('--sample-roster', action='store_true', help='Use the two existing in-repo sample AIs as local fixtures')
args = parser.parse_args()
root = Path(__file__).resolve().parent.parent
base_out = (root / 'artifacts').resolve()
out = args.output.resolve()
assert out.is_relative_to(base_out) and out != base_out
out.mkdir(parents=True, exist_ok=False)
data = out / 'db'
web = root / 'server/Platform'
dotnet = args.dotnet.resolve()
platform = web / 'bin/Release/net10.0/Platform.dll'
runner = root / 'tools/RelayRunner/bin/Release/net10.0/RelayRunner.dll'
assert all(p.is_file() for p in (dotnet, platform, runner))
spec = importlib.util.spec_from_file_location('http_fixture', Path(__file__).with_name('check-platform.py'))
helpers = importlib.util.module_from_spec(spec)
spec.loader.exec_module(helpers)
vcvars = args.msvc_env.resolve()
assert vcvars.is_file() and vcvars.name.lower() == 'vcvars64.bat'
flags = getattr(subprocess, 'CREATE_NO_WINDOW', 0)
with socket.socket() as sock:
    sock.bind(('127.0.0.1',0))
    port = sock.getsockname()[1]
url = f'http://127.0.0.1:{port}'
env = dict(os.environ, TSR_DATA=str(data), TSR_REPOSITORY=str(root), OfficialAi__Enabled='true',
    DOTNET_ROOT=str(dotnet.parent), ASPNETCORE_ENVIRONMENT='Development', ASPNETCORE_URLS=url)
pw = 'Aa7!' + secrets.token_urlsafe(20)
code = '#include <cstdio>\n#include "courier_policy.hpp"\nint main(){std::fputs("LOCAL_FIXTURE\\n",stderr);return courier_main(0,false);}\n'
sources = {}
packages = {}
labels = {'bot':'本地测试·前线组网', 'player':'本地测试·机动增援'}
for tag in ('bot', 'player'):
    src = out / (tag+'.cpp')
    if args.sample_roster:
        original = root/'output/ai-submissions-v1.2.0'/('engineering' if tag == 'bot' else 'central')
        old_code = (original/'ai.cpp').read_text(encoding='utf-8-sig')
        marker = 'LOCAL_QA_' + ('NETWORK' if tag == 'bot' else 'MOBILE')
        previous = 'int main() { return showcase::run(' + ('0' if tag=='bot' else '1') + '); }'
        assert old_code.count(previous) == 1 and 'relay-duel-v2' in old_code and 'relay-frontline-v3' in old_code
        code_text = old_code.replace(previous, previous.replace('return', 'std::cerr << "' + marker + '\\n"; return'))
        src.write_text('// Local QA adaptation; not an official production opponent.\n#include <iostream>\n' + code_text, encoding='utf-8')
        manifest = {'schema':'tsr-submission-v1','name':labels[tag],'version':'1.3.0-qa.1','entry':'ai.cpp',
                    'description':'由公开 v1.2 样例改成的本地验收夹具，不用于正式比赛。'}
        package = out/('tsr-local-'+tag+'-v1.3.0-qa.1.zip')
        with zipfile.ZipFile(package,'x',zipfile.ZIP_DEFLATED) as archive:
            archive.writestr('ai.cpp',src.read_bytes())
            archive.writestr('manifest.json',json.dumps(manifest,ensure_ascii=False).encode('utf-8'))
        packages[tag] = package
    else:
        src.write_text(code + '// ' + tag + '\n',encoding='utf-8')
    exe = out / (tag+'.exe')
    command = out / 'compile.cmd'
    command.write_text('@echo off\nchcp 65001 >nul\ncall "' + str(vcvars) + '" >nul\nif errorlevel 1 exit /b 1\n'
                       + 'cl /nologo /std:c++17 /O2 /MT /EHsc /utf-8 /DNOMINMAX /I"sdk\\cpp" /I"sdk\\cpp\\examples" '
                       + '/Fo"' + str((out/(tag+'.obj')).relative_to(root)) + '" /Fe"'
                       + str(exe.relative_to(root)) + '" "' + str(src.relative_to(root)) + '"\n',encoding='utf-8')
    subprocess.run(['cmd.exe','/d','/c',str(command.relative_to(root))],cwd=root,check=True,timeout=120,creationflags=flags)
    sources[tag] = (src,exe)
proc = None
def start(enabled):
    log = (out / ('web-enabled.log' if enabled else 'web-disabled.log')).open('wb')
    p = subprocess.Popen([dotnet,platform],cwd=web,env=dict(env,OfficialAi__Enabled='true' if enabled else 'false'),
                         stdout=log,stderr=subprocess.STDOUT,creationflags=flags)
    log.close()
    for _ in range(80):
        if p.poll() is not None: raise RuntimeError('local platform stopped')
        try:
            if helpers.Client(url).request('/health')[0] == 200: return p
        except OSError: pass
        time.sleep(.25)
    p.terminate()
    raise RuntimeError('local platform did not start')
def stop(p):
    p.terminate()
    p.wait(timeout=12)
def api(c,path,payload=None,expected=200):
    status,body = c.request(path,None if payload is None else json.dumps(payload).encode(),None if payload is None else
        {'Content-Type':'application/json','X-CSRF-TOKEN':c.csrf()})
    assert status == expected, (path,status,body[:220])
    return json.loads(body) if body and body.startswith((b'{',b'[')) else None
def register(name):
    c = helpers.Client(url)
    status,_ = c.form('/Register', {'Username':name,'Password':pw,'ConfirmPassword':pw,'TeamName':name})
    assert status == 200 and c.request('/api/csrf')[0] == 200
    return c
def ready(submission, binary):
    with sqlite3.connect(data/'contest.db',timeout=15) as db:
        changed=db.execute("update Submissions set Status='ready', Compiler='Local test MSVC', BinaryHash=? where Id=? and Status='queued'",
            (hashlib.sha256(binary.read_bytes()).hexdigest(),submission)).rowcount
        assert changed == 1
def upload(c):
    status,body = c.upload(sources['player'][0].read_bytes())
    assert status == 202,(status,body[:200])
    uid=json.loads(body)['id']
    ready(uid,sources['player'][1])
    return uid
try:
    proc = start(False)
    a = register('fixture-alpha')
    assert a.request('/api/official-ai')[0] == 404
    assert b'id="official-ai-card"' not in a.request('/Lobby')[1]
    stop(proc); proc = None
    print('PASS: default-disabled endpoint and UI',flush=True)

    def import_one(tag):
        params = [packages[tag]] if args.sample_roster else [sources[tag][0], 'Local Fixture', '1.0']
        run = subprocess.run([dotnet,platform,'import-official-ai',*params],cwd=web,env=env,
            text=True,encoding='utf-8',errors='replace',capture_output=True,timeout=30,creationflags=flags,check=True)
        return next(line.split()[-1] for line in run.stdout.splitlines() if line.startswith('OFFICIAL_AI_QUEUED '))
    bot = import_one('bot')
    extra = import_one('player') if args.sample_roster else None
    proc = start(True)
    a = helpers.Client(url); a.login('fixture-alpha',pw)
    b = register('fixture-beta')
    assert api(a,'/api/official-ai') == []
    ready(bot,sources['bot'][1])
    if extra: ready(extra,sources['player'][1])
    roster = api(a,'/api/official-ai')
    assert {entry['id'] for entry in roster} == ({bot,extra} if extra else {bot})
    assert all(set(entry) == {'id','displayName','version','description'} for entry in roster)
    assert b'id="official-ai-card"' in a.request('/Lobby')[1]
    assert len(api(a,'/api/teams')) == 2, 'Official bot must not appear as a human team'
    own_a=upload(a); own_b=upload(b)
    team_views = api(a,'/api/teams')
    foreign_team = next(team for team in team_views if team['name'] == 'fixture-beta')
    own_team = next(team for team in team_views if team['name'] == 'fixture-alpha')
    assert foreign_team['readySubmissions'][0]['note'] == ''
    assert own_team['readySubmissions'][0]['note'] == 'platform-check'
    print('PASS: cross-team list omits private submission notes',flush=True)
    path='/api/official-ai/challenges'
    form={'ownSubmissionId':own_a,'opponentId':bot,'requestKey':secrets.token_hex(16)}
    one=api(a,path,form); repeat=api(a,path,form)
    assert one['id']==repeat['id'] and one['kind']=='official-ai' and one['teamBSubmissionId']==bot
    api(a,path,dict(form,requestKey=secrets.token_hex(16)),expected=400)
    two=api(b,path,{'ownSubmissionId':own_b,'opponentId':bot,'requestKey':secrets.token_hex(16)})
    assert two['id']!=one['id'], 'Different teams can queue against the same bot'
    assert len(api(a,'/api/schedule'))==0
    assert a.request('/api/submissions/'+bot+'/source')[0]==404
    assert b.request('/api/matches/'+one['id'])[0]==404
    assert a.request('/Results?id='+one['id'])[0]==200
    print('PASS: same request idempotent, team quota, two teams share bot, source private, no formal schedule',flush=True)

    # Run only our locally authored test binaries, never uploaded third-party code.
    fixture_input = out / 'rules'
    shutil.copytree(root/'fixtures',fixture_input/'fixtures')
    shutil.copytree(root/'sdk/cpp',fixture_input/'sdk/cpp')
    for source, _ in sources.values():
        shutil.copyfile(source,fixture_input/'sdk/cpp/examples'/source.name)
    config_path=fixture_input/'fixtures/protocol/relay-full-config.json'
    config=json.loads(config_path.read_text(encoding='utf-8-sig')); config['seed']=one['seed']
    config_path.write_text(json.dumps(config),encoding='utf-8')
    rel=Path('matches')/one['id']/'local-attempt'
    results=data/rel
    results.parent.mkdir(parents=True,exist_ok=True)
    with (out/'fixture-series.log').open('wb') as log:
        subprocess.run([dotnet,runner,'series',fixture_input,sources['player'][1],sources['bot'][1],results,'--frontline'],
                       cwd=root, env=env, stdout=log,stderr=subprocess.STDOUT,check=True,timeout=420,creationflags=flags)
    summary=json.loads((results/'series.result.json').read_text(encoding='utf-8-sig'))
    assert summary['status']=='completed' and all(not g['forfeit'] for g in summary['games'])
    # Simulate the Worker saving its output pointer; we do not run production Linux nsjail on Windows.
    with sqlite3.connect(data/'contest.db',timeout=15) as db:
        db.execute("update Matches set Status='completed',ResultDirectory=? where Id=?",(rel.as_posix(),one['id']))
    view=api(a,f"/api/matches/{one['id']}/view-replay/1")
    assert view['type']=='tsr-view-replay-v1' and len(view['frames'])>1
    assert all(set(x)=={'tick','units','scores'} for x in view['frames'])
    expected_name = labels['bot'] if args.sample_roster else 'Local Fixture'
    assert expected_name in html.unescape(a.request('/Results?id='+one['id'])[1].decode('utf-8'))
    if args.sample_roster:
        for game in (1,2):
            code, text = a.request(f"/api/matches/{one['id']}/logs/{game}/own")
            assert code == 200 and b'LOCAL_QA_MOBILE' in text and b'LOCAL_QA_NETWORK' not in text
        print('PASS: both packaged samples compile, play and keep markers on the correct side after swapping',flush=True)
    assert a.request(f"/api/matches/{one['id']}/artifacts/replay-1")[0]==403
    print('PASS: locally compiled fixture match completes and authenticated replay contains only display frames',flush=True)
    (out/'CHECKS.json').write_text(json.dumps({'status':'passed','scope':'local HTTP API, MSVC fixture, RelayRunner and replay; not Linux Worker'},indent=2),encoding='utf-8')
finally:
    if proc is not None: stop(proc)