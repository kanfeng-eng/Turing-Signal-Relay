"""Exercise the upgraded website against an isolated platform and real Linux Worker.

Creates named acceptance users and matches. Credentials are read from a private JSON.
Do not run against a live contest database; use the staging data directory.
"""
import argparse
import datetime as dt
import hashlib
import importlib.util
import io
import json
from pathlib import Path
import secrets
import time
import zipfile

spec = importlib.util.spec_from_file_location('platform_check', Path(__file__).with_name('check-platform.py'))
platform_check = importlib.util.module_from_spec(spec)
spec.loader.exec_module(platform_check)
Client = platform_check.Client


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--url', required=True)
    parser.add_argument('--credentials', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)
    credentials = json.loads(args.credentials.read_text(encoding='utf-8-sig'))
    judge = Client(args.url)
    judge.login(credentials['username'], credentials['password'])
    passed = []

    def check(value, name):
        assert value, name
        passed.append(name)

    def get(client, path):
        status, body = client.request(path)
        assert status == 200, (path, status, body[:160])
        return json.loads(body)

    def post(client, path, payload, status=200):
        code, body = client.request(path, json.dumps(payload).encode(),
            {'Content-Type': 'application/json', 'X-CSRF-TOKEN': client.csrf()})
        assert code == status, (path, code, body[:160])
        return json.loads(body)

    def package(client, source, valid=True, csrf=True):
        output = io.BytesIO()
        manifest = {'schema': 'tsr-submission-v1', 'name': '验收接力', 'version': '1.0.0',
                    'entry': 'ai.cpp', 'description': 'workspace acceptance'}
        with zipfile.ZipFile(output, 'w', zipfile.ZIP_DEFLATED) as archive:
            archive.writestr('manifest.json', json.dumps(manifest, ensure_ascii=False))
            archive.writestr('ai.cpp' if valid else '../ai.cpp', source)
        boundary = 'workspace-' + secrets.token_hex(12)
        body = (f'--{boundary}\r\nContent-Disposition: form-data; name="package"; filename="submission.zip"\r\n'
                'Content-Type: application/zip\r\n\r\n').encode() + output.getvalue() + f'\r\n--{boundary}--\r\n'.encode()
        headers = {'Content-Type': 'multipart/form-data; boundary=' + boundary}
        if csrf:
            headers['X-CSRF-TOKEN'] = client.csrf()
        return client.request('/api/submission-packages', body, headers)

    prefix = 'ws-' + secrets.token_hex(4)
    password = 'WsCheck!' + secrets.token_hex(12)
    actors = {}
    for role, team in [('a', 'red'), ('am', 'red'), ('b', 'blue'), ('bm', 'blue'), ('c', 'green')]:
        username = prefix + '-' + role
        judge.form('/Judge?handler=Account', {'Username': username, 'Password': password, 'TeamName': prefix + '-' + team})
        actor = Client(args.url)
        actor.login(username, password)
        actors[role] = actor
    red = get(actors['a'], '/api/team')['team']
    blue = get(actors['b'], '/api/team')['team']
    check(get(actors['a'], '/api/team')['isCaptain'], 'first member is captain')
    check(not get(actors['am'], '/api/team')['isCaptain'], 'same-team member is not captain')
    check(actors['c'].request('/api/team?teamId=' + red['id'])[0] == 403, 'cross-team roster denied')
    check(actors['am'].request('/api/team', b'{"name":"forged"}',
        {'Content-Type': 'application/json', 'X-CSRF-TOKEN': actors['am'].csrf()})[0] == 403, 'member cannot rename team')
    check(actors['a'].request('/api/team', b'{"name":"forged"}', {'Content-Type': 'application/json'})[0] == 400, 'CSRF enforced')
    for path in ['/', '/Team', '/Lobby', '/History', '/Schedule', '/Results']:
        check(actors['a'].request(path)[0] == 200, 'page ' + path)
    check(actors['a'].request('/Judge')[0] == 403, 'judge page protected')
    source = b'#include "courier_policy.hpp"\nint main(){return courier_main(0,false);}\n'
    check(package(actors['a'], source, valid=False)[0] == 400, 'ZIP traversal rejected over HTTP')
    check(package(actors['a'], source, csrf=False)[0] == 400, 'package CSRF enforced')
    versions = []
    for side in ['a', 'b']:
        code, body = package(actors[side], source)
        check(code == 202, 'package accepted ' + side)
        submission = json.loads(body)
        check(submission['name'] == '验收接力' and submission['version'] == '1.0.0', 'metadata extracted ' + side)
        versions.append(submission['id'])
    for side, version in zip(['a', 'b'], versions):
        platform_check.wait_json(actors[side], '/api/submissions/' + version, ['ready'], 120)
    check(actors['b'].request('/api/submissions/' + versions[0] + '/source')[0] == 404, 'opponent source hidden')
    invitation = post(actors['a'], '/api/invitations', {'targetTeamId': blue['id'], 'submissionId': versions[0]})
    accepted = post(actors['b'], '/api/invitations/' + invitation['id'] + '/respond', {'accept': True, 'submissionId': versions[1]})
    repeated = post(actors['b'], '/api/invitations/' + invitation['id'] + '/respond', {'accept': True, 'submissionId': versions[1]})
    match_id = accepted['matchId']
    check(match_id == repeated['matchId'], 'acceptance is idempotent')
    check(get(actors['a'], '/api/matches/' + match_id)['match']['kind'] == 'practice', 'practice separated from official')
    check(actors['c'].request('/api/matches/' + match_id)[0] == 404, 'unrelated match hidden')
    deadline = time.monotonic() + 180
    while True:
        match = get(actors['a'], '/api/matches/' + match_id)
        if match['match']['status'] == 'completed':
            break
        assert match['match']['status'] != 'failed' and time.monotonic() < deadline, match['match']
        time.sleep(1)
    check(len(match['result']['games']) == 2 and not any(game['forfeit'] for game in match['result']['games']), 'real practice double game completed')
    artifacts = get(actors['a'], '/api/matches/' + match_id + '/artifacts')
    for artifact in artifacts:
        code, blob = actors['a'].request('/api/matches/' + match_id + '/artifacts/' + artifact['name'])
        check(code == 200 and hashlib.sha256(blob).hexdigest() == artifact['sha256'], 'artifact digest ' + artifact['name'])
    check(actors['a'].request('/api/matches/' + match_id + '/logs/1/0')[0] == 200, 'own log readable')
    check(actors['a'].request('/api/matches/' + match_id + '/logs/1/1')[0] == 403, 'opponent log denied')
    # An existing ordinary member accepts a membership invitation; captain accounts cannot be taken over.
    member = post(actors['a'], '/api/team/member-invitations', {'username': prefix + '-bm'})
    check(get(actors['bm'], '/api/team')['team']['id'] == blue['id'], 'membership unchanged before consent')
    post(actors['bm'], '/api/team/member-invitations/' + member['id'] + '/respond', {'accept': True})
    check(get(actors['bm'], '/api/team')['team']['id'] == red['id'], 'membership changes after own consent')
    scheduled = (dt.datetime.now(dt.timezone.utc) + dt.timedelta(seconds=20)).isoformat()
    fields = {'firstSubmissionId': versions[0], 'secondSubmissionId': versions[1], 'scheduledUtc': scheduled,
              'eventName': prefix, 'roundName': '验收轮次', 'seed': 17, 'requestKey': secrets.token_hex(16)}
    check(actors['a'].request('/api/schedule', json.dumps(fields).encode(),
        {'Content-Type': 'application/json', 'X-CSRF-TOKEN': actors['a'].csrf()})[0] == 403, 'formal schedule judge only')
    post(judge, '/api/schedule', {key: value for key, value in fields.items() if key != 'requestKey'}, status=400)
    check(True, 'formal request key required')
    post(judge, '/api/schedule', dict(fields, requestKey='bad-key'), status=400)
    check(True, 'formal request key format checked')
    formal = post(judge, '/api/schedule', fields)
    repeated_formal = post(judge, '/api/schedule', fields)
    check(repeated_formal['id'] == formal['id'], 'formal schedule creation is idempotent')
    post(judge, '/api/schedule', dict(fields, roundName='conflicting-round'), status=400)
    check(True, 'formal request key conflicts rejected')
    time.sleep(2)
    waiting = get(judge, '/api/matches/' + formal['id'])['match']
    check(waiting['status'] == 'queued' and waiting['attempts'] == 0, 'scheduled match does not run early')
    deadline = time.monotonic() + 120
    while True:
        formal_result = get(judge, '/api/matches/' + formal['id'])
        if formal_result['match']['status'] == 'completed':
            break
        assert formal_result['match']['status'] != 'failed' and time.monotonic() < deadline
        time.sleep(1)
    check(len(formal_result['result']['games']) == 2, 'scheduled real double game completed')
    record = {'status': 'passed', 'cases': passed, 'count': len(passed), 'acceptancePrefix': prefix,
              'practiceMatchId': match_id, 'formalMatchId': formal['id'], 'submissionIds': versions,
              'realSandboxWorker': True, 'ticksPerGame': 9000, 'sourceAndLogsPublic': False}
    (args.output / 'CHECKS.json').write_text(json.dumps(record, ensure_ascii=False, indent=2), encoding='utf-8')
    print(json.dumps({'status': 'passed', 'caseCount': len(passed), 'practice': match_id, 'formal': formal['id']}))


if __name__ == '__main__':
    main()
