import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import socket
import sqlite3
import subprocess
import time
import urllib.request
import uuid
import zipfile

from playwright.sync_api import expect, sync_playwright


repo = Path(__file__).resolve().parents[2]
out = Path(__file__).resolve().parent / time.strftime('%Y%m%d-%H%M%S')
out.mkdir()
dotnet = Path('D:/ExampleUser/dotnet10/dotnet.exe')
edge = Path('C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe')
platform = repo / 'server/Platform'
runner = repo / 'tools/RelayRunner/bin/Release/net10.0/RelayRunner.dll'
data = out / 'data'
cases = []
pw = 'Aa7!' + secrets.token_urlsafe(18)
with socket.socket() as s:
    s.bind(('127.0.0.1', 0))
    url = f'http://127.0.0.1:{s.getsockname()[1]}'
env = dict(os.environ, TSR_DATA=str(data), TSR_REPOSITORY=str(repo), ASPNETCORE_URLS=url,
           ASPNETCORE_ENVIRONMENT='Development', DOTNET_ROOT=str(dotnet.parent), DOTNET_CLI_TELEMETRY_OPTOUT='1')
flags = getattr(subprocess, 'CREATE_NO_WINDOW', 0)
app = [dotnet, platform / 'bin/Release/net10.0/Platform.dll']


def record(case):
    cases.append(case)
    print(f'PASS {case}', flush=True)


def api(page, path, payload=None, status=200, csrf=True):
    if payload is None:
        response = page.request.get(url + path)
    else:
        headers = {}
        if csrf:
            headers['X-CSRF-TOKEN'] = api(page, '/api/csrf')['token']
        response = page.request.post(url + path, data=payload, headers=headers)
    assert response.status == status, (path, response.status, response.text()[:300])
    return response.json() if status == 200 else response


def signup(browser, username, team=None, width=1280):
    page = browser.new_page(viewport={'width': width, 'height': 900})
    page.goto(url + '/Register')
    page.locator('#Username').fill(username)
    page.locator('#Password').fill(pw)
    page.locator('#ConfirmPassword').fill(pw)
    if team:
        page.locator('#TeamName').fill(team)
    page.get_by_role('button', name='创建账号并登录').click()
    expect(page.get_by_role('heading', name='工作台', exact=True)).to_be_visible()
    return page


def add_member(captain, member, username):
    invitation = api(captain, '/api/team/member-invitations', {'username': username})
    api(member, f'/api/team/member-invitations/{invitation["id"]}/respond', {'accept': True})
    info = api(member, '/api/team')
    assert info['team'] and not info['isCaptain']


def compile_fixtures():
    vcvars = Path('D:/Program Files/visualstudio/software/VC/Auxiliary/Build/vcvars64.bat')
    lines = ['@echo off', 'chcp 65001 >nul', f'call "{vcvars}" >nul', 'if errorlevel 1 exit /b 1']
    for name in ['alpha', 'beta']:
        (out / f'{name}.cpp').write_text(
            '#include "turing_sdk.hpp"\nint main() {\n    tsr::Client client;\n'
            f'    std::cerr << "self-test fixture {name}" << std::endl;\n'
            '    while (client.getframeinfo()) client.submit();\n}\n', encoding='ascii')
        rel = out.relative_to(repo) / name
        lines.extend([f'cl /nologo /std:c++17 /O2 /MT /EHsc /utf-8 /DNOMINMAX /I"sdk\\cpp" /Fo"{rel}.obj" /Fe"{rel}.exe" "{rel}.cpp"',
                      'if errorlevel 1 exit /b 1'])
    script = out / 'compile.cmd'
    script.write_text('\n'.join(lines) + '\n', encoding='ascii')
    with (out / 'compile.log').open('wb') as log:
        subprocess.run([os.environ['ComSpec'], '/d', '/c', str(script.relative_to(repo))], cwd=repo, stdout=log,
                       stderr=subprocess.STDOUT, creationflags=flags, check=True, timeout=90)


def upload(page, name, version, label):
    package = out / f'{label}.zip'
    manifest = dict(schema='tsr-submission-v1', name=label, version=version, entry='ai.cpp', description='isolated local QA')
    with zipfile.ZipFile(package, 'w', zipfile.ZIP_DEFLATED) as archive:
        archive.writestr('manifest.json', json.dumps(manifest))
        archive.write(out / f'{name}.cpp', 'ai.cpp')
    page.goto(url + '/History')
    page.locator('#package-file').set_input_files(package)
    with page.expect_response(lambda r: r.url.endswith('/api/submission-packages') and r.request.method == 'POST') as queued:
        page.get_by_role('button', name='提交并编译').click()
    assert queued.value.status == 202, queued.value.text()
    submission = queued.value.json()
    assert submission['sourceHash'] == hashlib.sha256((out / f'{name}.cpp').read_bytes()).hexdigest()
    return submission['id']


def mark_compiled(submissions):
    # Windows compiles only these trusted fixtures. Production handles this step in nsjail.
    with sqlite3.connect(data / 'contest.db') as db:
        for submission_id, name in submissions:
            digest = hashlib.sha256((out / f'{name}.exe').read_bytes()).hexdigest()
            db.execute("UPDATE Submissions SET Status='ready', BinaryHash=?, Compiler='MSVC QA' WHERE Id=?", (digest, submission_id))


def run_local_series(match):
    isolated_repo = out / 'rules-input'
    shutil.copytree(repo / 'sdk/cpp', isolated_repo / 'sdk/cpp')
    for name in ['alpha', 'beta']:
        shutil.copyfile(out / f'{name}.cpp', isolated_repo / 'sdk/cpp/examples' / f'{name}.cpp')
    fixtures = isolated_repo / 'fixtures'
    (fixtures / 'protocol').mkdir(parents=True)
    (fixtures / 'world').mkdir()
    config = json.loads((repo / 'fixtures/protocol/relay-full-config.json').read_text(encoding='utf-8-sig'))
    config['seed'] = match['seed']
    (fixtures / 'protocol/relay-full-config.json').write_text(json.dumps(config), encoding='utf-8')
    shutil.copyfile(repo / 'fixtures/world/map-v1.json', fixtures / 'world/map-v1.json')
    rel = Path('matches') / match['id'] / 'attempt-1'
    series_dir = data / rel
    with (out / 'series.log').open('wb') as log:
        subprocess.run([dotnet, runner, 'series', isolated_repo, out / 'alpha.exe', out / 'beta.exe', series_dir, '--frontline'],
                       cwd=repo, env=env, stdout=log, stderr=subprocess.STDOUT, creationflags=flags, timeout=220, check=True)
    summary = json.loads((series_dir / 'series.result.json').read_text(encoding='utf-8-sig'))
    assert summary['status'] == 'completed' and summary['winnerTeam'] == 1 and summary['decisiveGame'], summary['status']
    assert all(not game['forfeit'] for game in summary['games'])
    artifacts = {'result': 'series.result.json', **{f'replay-{i}': f'game-{i}/relay.replay.json' for i in (1, 2, 3)}}
    with sqlite3.connect(data / 'contest.db') as db:
        for name, path in artifacts.items():
            file = (series_dir / path).read_bytes()
            db.execute('INSERT INTO Artifacts (MatchId, Name, RelativePath, Sha256, Bytes) VALUES (?, ?, ?, ?, ?)',
                       (match['id'], name, str(rel / path), hashlib.sha256(file).hexdigest(), len(file)))
        db.execute("UPDATE Matches SET Status='completed', ResultDirectory=?, Attempts=1 WHERE Id=?", (str(rel), match['id']))
    return summary


print(f'QA_DIR={out}', flush=True)
compile_fixtures()
subprocess.run([*app, 'create-judge', 'qa_local_judge'], cwd=platform, input=pw + '\n', text=True, env=env,
               stdout=subprocess.DEVNULL, creationflags=flags, check=True, timeout=40)
with (out / 'platform.log').open('wb') as log:
    proc = subprocess.Popen(app, cwd=platform, env=env, stdout=log, stderr=subprocess.STDOUT, creationflags=flags)
    try:
        for _ in range(80):
            try:
                with urllib.request.urlopen(url + '/health', timeout=1):
                    break
            except OSError:
                assert proc.poll() is None, 'platform did not start'
                time.sleep(.2)
        else:
            raise TimeoutError('platform did not start')
        with sync_playwright() as playwright:
            browser = playwright.chromium.launch(executable_path=edge, args=['--disable-dev-shm-usage'])
            a_cap = signup(browser, 'qa_a_cap', '自测甲队')
            a = signup(browser, 'qa_a_member', width=390)
            b_cap = signup(browser, 'qa_b_cap', '约战乙队')
            b = signup(browser, 'qa_b_member')
            outsider = signup(browser, 'qa_outsider', '旁观丙队')
            judge = browser.new_page()
            judge.goto(url + '/Login')
            judge.locator('#Username').fill('qa_local_judge')
            judge.locator('#Password').fill(pw)
            judge.get_by_role('button', name='登录工作台').click()
            expect(judge.get_by_role('heading', name='工作台', exact=True)).to_be_visible()
            add_member(a_cap, a, 'qa_a_member')
            add_member(b_cap, b, 'qa_b_member')
            alpha = upload(a, 'alpha', '1.0.0', 'Alpha Fixture')
            beta = upload(a, 'beta', '2.0.0', 'Beta Fixture')
            foreign = upload(b, 'beta', '1.0.0', 'Rival Fixture')
            test_request = dict(firstSubmissionId=alpha, secondSubmissionId=beta, requestKey=uuid.uuid4().hex)
            api(a, '/api/self-tests', test_request, status=400)
            mark_compiled([(alpha, 'alpha'), (beta, 'beta'), (foreign, 'beta')])
            api(a, '/api/self-tests', test_request, status=400, csrf=False)
            api(a, '/api/self-tests', {**test_request, 'secondSubmissionId': foreign}, status=400)
            record('ZIP uploads, two ready own-team versions required, CSRF and ownership enforced')

            b.goto(url + '/Lobby')
            b.locator('article.team-card').filter(has_text='自测甲队').get_by_role('button', name='发起约战').click()
            b.locator('#battle-submission').select_option(foreign)
            b.get_by_role('button', name='发送约战邀请').click()
            expect(b.locator('#battle-outgoing')).to_contain_text('等待回应')
            invitation = api(b, '/api/invitations')['outgoing'][0]
            a.goto(url + '/Lobby')
            expect(a.get_by_role('button', name='选择版本并接受')).to_be_visible()
            a.locator('#self-test-first').select_option(alpha)
            a.locator('#self-test-second').select_option(alpha)
            a.get_by_role('button', name='开始队内自测').click()
            expect(a.locator('#self-test-error')).to_contain_text('两个不同')
            a.locator('#self-test-second').select_option(beta)
            assert a.evaluate('document.documentElement.scrollWidth === innerWidth')
            a.screenshot(path=out / 'self-test-lobby-390.png', full_page=True)
            a.get_by_role('button', name='开始队内自测').click()
            expect(a).to_have_url(re.compile(r'/Results\?id=[0-9a-f]{32}$'))
            match_id = a.url.split('id=')[1]
            path = '/api/matches/' + match_id
            match = api(a, path)['match']
            assert match['kind'] == 'self-test' and match['teamAId'] == match['teamBId']
            assert [match['teamASubmissionId'], match['teamBSubmissionId']] == [alpha, beta]
            expect(a.locator('#match-kind')).to_have_text('队内自测')
            expect(a.locator('h1')).to_contain_text('Alpha Fixture')
            expect(a.locator('h1')).to_contain_text('Beta Fixture')
            response_path = f'/api/invitations/{invitation["id"]}/respond'
            api(a, response_path, {'accept': True, 'submissionId': alpha}, status=400)
            assert api(a, '/api/invitations')['incoming'][0]['status'] == 'pending'
            api(outsider, path, status=404)
            api(judge, path)
            assert all(x['id'] != match_id for x in api(a, '/api/schedule'))
            record('ordinary members can invite and self-test through the lobby; cross-team acceptance shares the busy slot')

            summary = run_local_series(match)
            a.reload()
            expect(a.locator('.score-center')).to_contain_text('获胜 · 版本 B · Beta Fixture')
            expect(a.locator('.duel-result')).to_be_visible()
            for game in (1, 2, 3):
                a.locator('#log-game').select_option(str(game))
                for version, name in [('0', 'alpha'), ('1', 'beta')]:
                    a.locator('#log-side').select_option(version)
                    a.get_by_role('button', name='读取日志').click()
                    expect(a.locator('#match-logs')).to_contain_text(f'fixture {name}')
                assert a.request.get(url + path + f'/artifacts/replay-{game}').status == 200
            assert outsider.request.get(url + path + '/logs/1/0').status == 404
            assert outsider.request.get(url + path + '/artifacts/replay-1').status == 404
            assert judge.request.get(url + path + '/logs/2/1').status == 200
            a_cap.goto(url + f'/Results?id={match_id}')
            expect(a_cap.locator('.score-center')).to_contain_text('Beta Fixture')
            a_cap.screenshot(path=out / 'self-test-result.png', full_page=True)
            record('trusted AIs completed two swapped games and a decisive game; both version logs map correctly across all games')

            a.goto(url + '/Results')
            a.locator('#match-filter').select_option('self-test')
            expect(a.locator('#matches-list')).to_contain_text('Beta Fixture')
            a.locator('#match-filter').select_option('official')
            expect(a.locator('#matches-list')).not_to_contain_text('Beta Fixture')
            a.goto(url + '/Lobby')
            a.get_by_role('button', name='选择版本并接受').click()
            a.locator('#battle-submission').select_option(alpha)
            a.get_by_role('button', name='确认版本并接受').click()
            expect(a).to_have_url(re.compile(r'/Results\?id=[0-9a-f]{32}$'))
            practice_id = a.url.split('id=')[1]
            practice = api(b, f'/api/matches/{practice_id}')['match']
            assert practice['kind'] == 'practice' and practice['teamASubmissionId'] == foreign and practice['teamBSubmissionId'] == alpha
            assert api(a, response_path, {'accept': True, 'submissionId': alpha})['matchId'] == practice_id
            api(a, f'/api/matches/{practice_id}/logs/1/0', status=403)
            api(a, '/api/self-tests', test_request, status=400)
            record('same invite has one match; completed self-test releases quota; cross-team opponent logs remain private')

            a_cap.locator('#observer-game').select_option('3')
            a_cap.get_by_role('button', name='加载浏览器回放').click()
            expect(a_cap.locator('#observer-state')).to_contain_text('第 3 局回放已载入', timeout=120000)
            expect(a_cap.locator('#observer-timeline')).to_be_enabled()
            a_cap.get_by_role('button', name='暂停', exact=True).click()
            a_cap.locator('#observer-timeline').evaluate("el => { el.value = '600'; el.dispatchEvent(new Event('change')); }")
            expect(a_cap.locator('#observer-time')).to_contain_text('01:00', timeout=20000)
            a_cap.screenshot(path=out / 'self-test-replay.png', full_page=True)
            record('browser WebGL decisive replay loaded and allowed seeking')

            (out / 'CHECKS.json').write_text(json.dumps({'status': 'passed', 'cases': cases, 'winner': summary['winnerTeam'],
                                                       'scope': 'isolated Windows web platform, local trusted AI compilation and rule replay'}, indent=2), encoding='utf-8')
            browser.close()
    finally:
        proc.terminate()
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait()
