from concurrent.futures import ThreadPoolExecutor
import hashlib
import html
import importlib.util
import json
import os
from pathlib import Path
import secrets
import socket
import sqlite3
import subprocess
import statistics
import sys
import tempfile
import time
import urllib.request

root = Path.cwd()
area = Path((root / 'artifacts/platform-functional-qa-path.txt').read_text(encoding='utf-8').strip())
config = sys.argv[1]
platform = area / config
data = Path(tempfile.mkdtemp(prefix='data-', dir=area))
spec = importlib.util.spec_from_file_location('platform_checks', root/'tools/check-platform.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
Client = module.Client
env = dict(os.environ, TSR_DATA=str(data), TSR_REPOSITORY=str(root),
    ASPNETCORE_ENVIRONMENT='Production', NO_PROXY='localhost,127.0.0.1', Logging__LogLevel__Default='Warning')
dotnet = 'D:/ExampleUser/dotnet10/dotnet.exe'
password = secrets.token_urlsafe(22) + 'aA9!'
with socket.socket() as binding:
    binding.bind(('127.0.0.1', 0))
    base = 'http://127.0.0.1:' + str(binding.getsockname()[1])
with (area/(config+'-server.log')).open('wb') as log:
    result = subprocess.run([dotnet, 'Platform.dll', 'create-judge', 'local-judge'], cwd=platform, env=env,
                            input=(password+'\n').encode(), stdout=log, stderr=subprocess.STDOUT)
    assert result.returncode == 0
    process = subprocess.Popen([dotnet, 'Platform.dll', '--urls', base], cwd=platform, env=env,
                               stdout=log, stderr=subprocess.STDOUT)
    try:
        judge = Client(base)
        for _ in range(80):
            if process.poll() is not None:
                raise RuntimeError('Server did not start')
            try:
                if judge.request('/health')[0] == 200:
                    break
            except OSError:
                time.sleep(.15)
        else:
            raise RuntimeError('Server not ready')
        judge.login('local-judge', password)
        teams, submissions = [], []
        for username in ('local-player-a', 'local-player-b'):
            assert judge.form('/Judge?handler=Account', {'Username':username, 'Password':password,
                                                         'TeamName':username})[0] == 200
            team = Client(base)
            team.login(username, password)
            teams.append(team)
            code, raw = team.upload(b'int main(){return 0;}\n', note='normal test upload')
            assert code == 202
            submissions.append(json.loads(raw)['id'])
            assert b'normal test upload' in team.request('/History')[1]
        assert judge.request('/Judge')[0] == 200
        db = sqlite3.connect(data/'contest.db')
        db.execute("update Submissions set Status='ready'")
        db.commit()
        first, second = submissions
        key = secrets.token_hex(16)
        code, raw = judge.create_match(first, second, key)
        assert code == 202
        match = json.loads(raw)['id']
        assert json.loads(judge.create_match(first, second, key)[1])['id'] == match
        assert judge.request('/Results?id='+match)[0] == 200
        concurrent_clients = [Client(base) for _ in range(3)]
        concurrent_key = secrets.token_hex(16)
        for client in concurrent_clients:
            client.login('local-judge', password)
        with ThreadPoolExecutor(max_workers=3) as workers:
            responses = list(workers.map(lambda client: client.create_match(first, second, concurrent_key), concurrent_clients))
        assert all(code == 202 for code, _ in responses)
        assert len({json.loads(raw)['id'] for _, raw in responses}) == 1
        directory = data/'matches'/match/'attempt-1'
        directory.mkdir(parents=True)
        relative = directory.relative_to(data).as_posix()
        series = root/'artifacts/showcase-20261127/final-series/series.result.json'
        assert series.is_file()
        series_bytes = series.read_bytes()
        result_path = directory/'series.result.json'
        result_path.write_bytes(series_bytes)
        db.execute("update Matches set Status='completed', ResultDirectory=? where Id=?", (relative, match))
        db.execute("insert into Artifacts (MatchId, Name, RelativePath, Sha256, Bytes) values (?,?,?,?,?)",
                   (match, 'result', relative+'/series.result.json', hashlib.sha256(series_bytes).hexdigest(), len(series_bytes)))
        db.commit()
        assert judge.request('/Results?id='+match)[0] == 200
        assert teams[0].request('/api/matches/'+match+'/artifacts/result') == (200, series_bytes)
        assert teams[0].request('/api/matches/'+match)[0] == 200
        print('passed normal login, account creation, upload/history, judge, create/retry, concurrent retries, results/verified download', flush=True)
        source = data/'submissions'/first/'ai.cpp'
        source.rename(source.with_suffix('.bak'))
        source_states = (judge.request('/Judge')[0], judge.request('/api/submissions/'+first+'/source')[0])
        result_path.rename(result_path.with_suffix('.bak'))
        result_states = (judge.request('/Results?id='+match)[0], judge.request('/api/matches/'+match)[0], judge.request('/api/matches/'+match+'/artifacts/result')[0])
        print('missing source status judge/download', source_states, flush=True)
        print('missing result status details/api/download', result_states, flush=True)
        legacy_cache = data/'submissions'/second/'source-scan.json'
        legacy_cache.rename(legacy_cache.with_suffix('.bak'))
        assert judge.request('/History')[0] == 200
        if config == 'fixed':
            assert source_states == (200,404), source_states
            assert result_states == (200,503,404), result_states
            code, page = judge.request('/Judge')
            assert code == 200 and '未命中扫描规则' in html.unescape(page.decode())
            assert '源码文件暂时不可用' in html.unescape(page.decode())
            assert '比赛结果文件暂时不可用' in judge.request('/Results?id='+match)[1].decode()
            code, page = judge.form('/Judge?handler=Review', {'ReviewSubmissionId':first,'Decision':'approved','ReviewReason':'local review check'})
            assert code == 200 and '源码文件暂时不可用' in html.unescape(page.decode())
        if len(sys.argv) > 2 and sys.argv[2] == 'benchmark':
            source.with_suffix('.bak').rename(source)
            legacy_cache.with_suffix('.bak').rename(legacy_cache)
            large_source = b'// Normal C++ comment for application benchmarking.\n' * 3500 + b'int main() { return 0; }\n'
            for _ in range(20):
                assert teams[0].upload(large_source)[0] == 202
                db.execute("update Submissions set Status='ready' where Status='queued'")
                db.commit()
            durations = []
            for attempt in range(15):
                start = time.perf_counter_ns()
                assert judge.request('/Judge')[0] == 200
                if attempt >= 5:
                    durations.append((time.perf_counter_ns() - start) / 1000000)
            print('Judge median milliseconds', round(statistics.median(durations), 1),
                  'for 20 submissions, each', len(large_source), 'bytes', flush=True)
        if len(sys.argv) > 2 and sys.argv[2] == 'edge-cases':
            result_path.write_text('{', encoding='utf-8')
            assert judge.request('/Results?id='+match)[0] == 200
            assert judge.request('/api/matches/'+match)[0] == 503
            result_path.write_bytes(series_bytes)
            for game in (1, 2):
                replay_name = f'game-{game}/relay.replay.json'
                replay_bytes = (series.parent/replay_name).read_bytes()
                replay_path = directory/replay_name
                replay_path.parent.mkdir(exist_ok=True)
                replay_path.write_bytes(replay_bytes)
                db.execute("insert into Artifacts (MatchId, Name, RelativePath, Sha256, Bytes) values (?,?,?,?,?)",
                           (match, f'replay-{game}', relative+'/'+replay_name, hashlib.sha256(replay_bytes).hexdigest(), len(replay_bytes)))
                db.commit()
                assert teams[0].request(f'/api/matches/{match}/artifacts/replay-{game}') == (200, replay_bytes)
            source.with_suffix('.bak').rename(source)
            probes = [(c,secrets.token_hex(16)) for c in concurrent_clients]
            with ThreadPoolExecutor(max_workers=4) as workers:
                creates = [workers.submit(c.create_match, first, second, request_key) for c, request_key in probes]
                review = workers.submit(judge.form, '/Judge?handler=Review',
                    {'ReviewSubmissionId':first,'Decision':'disqualified','ReviewReason':'local eligibility consistency check'})
                assert all(f.result()[0] in (202,400) for f in creates)
                assert review.result()[0] == 200
            assert db.execute("select count(*) from Matches where Status != 'disqualified'").fetchone()[0] == 0
            assert judge.create_match(first, second, secrets.token_hex(16))[0] == 400
            print('passed malformed result degradation, full replay streaming, concurrent creation and judge disqualification', flush=True)
        print('PLATFORM_FUNCTIONAL_QA_PASSED '+config)
    finally:
        process.terminate()
        process.wait(timeout=15)

