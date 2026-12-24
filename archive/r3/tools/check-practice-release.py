"""Normal-play release acceptance against an isolated loopback Web and Linux Worker."""
import argparse
import hashlib
import importlib.util
import io
import json
from pathlib import Path
import secrets
import time
import zipfile

p = argparse.ArgumentParser(description=__doc__)
p.add_argument('--output', type=Path, required=True)
p.add_argument('--privacy', action='store_true')
args = p.parse_args()
if args.output.exists():
    raise SystemExit('Use a new acceptance output file.')
spec = importlib.util.spec_from_file_location('http_checks', Path(__file__).with_name('check-platform.py'))
helpers = importlib.util.module_from_spec(spec)
spec.loader.exec_module(helpers)
url = 'http://127.0.0.1:5197'
run = secrets.token_hex(5)
pw = 'Aa7!' + secrets.token_urlsafe(20)
passed = []

def mark(name):
    passed.append(name)
    print('PASS', name, flush=True)

def api(c, path, data=None, expected=200):
    headers = {}
    if data is not None:
        headers = {'Content-Type': 'application/json', 'X-CSRF-TOKEN': c.csrf()}
        data = json.dumps(data).encode()
    code, body = c.request(path, data, headers)
    assert code == expected, (path, code, body[:240])
    return json.loads(body) if body else None

def register(label, team=''):
    c = helpers.Client(url)
    name = f'accept-{run}-{label}'
    status, _ = c.form('/Register', {'Username': name, 'Password': pw, 'ConfirmPassword': pw, 'TeamName': team})
    assert status == 200 and c.request('/api/csrf')[0] == 200, 'self-service registration did not sign in'
    return name, c

def upload(c, name):
    marker = {'Fixture A1':'TEST_SIDE_A1','Fixture A2':'TEST_SIDE_A2','Fixture B1':'TEST_SIDE_B1'}[name]
    content = ('#include <cstdio>\n#include "courier_policy.hpp"\nint main(){std::fputs("' + marker
               + '\\n",stderr);return courier_main(0,false);}\n').encode()
    data = io.BytesIO()
    with zipfile.ZipFile(data, 'w', zipfile.ZIP_DEFLATED) as z:
        z.writestr('manifest.json', json.dumps({'schema':'tsr-submission-v1','name':name,'version':'1.0.0','entry':'ai.cpp','description':'release acceptance'}))
        z.writestr('ai.cpp', content)
    boundary = 'acceptance-' + secrets.token_hex(8)
    parts = (f'--{boundary}\r\nContent-Disposition: form-data; name="package"; filename="ai.zip"\r\n'
             'Content-Type: application/zip\r\n\r\n').encode() + data.getvalue() + f'\r\n--{boundary}--\r\n'.encode()
    code, body = c.request('/api/submission-packages', parts,
        {'Content-Type':'multipart/form-data; boundary='+boundary, 'X-CSRF-TOKEN':c.csrf()})
    assert code == 202, (code, body[:240])
    return json.loads(body)['id']

def finish(c, match_id, kind):
    match_path = '/api/matches/' + match_id
    result = helpers.wait_json(c, match_path, {'completed','failed'}, 280)
    assert result['match']['kind'] == kind and result['match']['status'] == 'completed', result['match']
    games = result['result']['games']
    assert len(games) >= 2 and all(not game['forfeit'] for game in games), 'normal sample forfeited'
    if args.privacy and kind == 'practice':
        assert all('finalSnapshot' not in str(game) and 'batches' not in str(game) for game in games)
        assert c.request(match_path + '/artifacts')[0] == 403
        assert c.request(match_path + '/artifacts/replay-1')[0] == 403
        assert c.request(match_path + '/snapshot')[0] in (401,403)
        return match_path, len(games) + bool(result['result'].get('decisiveGame'))
    candidates = api(c, match_path + '/artifacts')
    replay = [item for item in candidates if item['name'].startswith('replay-')]
    assert len(replay) >= 2, 'missing replay'
    for item in replay:
        code, blob = c.request(match_path + '/artifacts/' + item['name'])
        assert code == 200 and hashlib.sha256(blob).hexdigest() == item['sha256']
        model = json.loads(blob)
        assert model.get('frames'), 'replay has no frames'
    return match_path, len(games)

_, a = register('a', 'Acceptance Red ' + run)
am, a_member = register('am')
_, b = register('b', 'Acceptance Blue ' + run)
bm, b_member = register('bm')
for captain, member, username in [(a, a_member, am), (b, b_member, bm)]:
    invitation = api(captain, '/api/team/member-invitations', {'username':username})
    api(member, '/api/team/member-invitations/' + invitation['id'] + '/respond', {'accept':True})
    assert not api(member, '/api/team')['isCaptain']
mark('four self-registered users join two teams')
a1, a2, b1 = upload(a,'Fixture A1'), upload(a_member,'Fixture A2'), upload(b_member,'Fixture B1')
for actor, uid in [(a,a1),(a_member,a2),(b_member,b1)]:
    submission = helpers.wait_json(actor, '/api/submissions/' + uid, {'ready','failed'}, 155)
    assert submission['status'] == 'ready', submission.get('diagnostic')
mark('three valid ZIPs compiled on Linux Worker')
if args.privacy:
    teams = api(a_member,'/api/teams')
    own_team_id = api(a_member,'/api/team')['team']['id']
    for team in teams:
        notes = [version['note'] for version in team['readySubmissions']]
        if team['id'] == own_team_id:
            assert notes and all(note == 'release acceptance' for note in notes)
        else:
            assert all(not note for note in notes)
    assert a_member.request('/api/official-ai')[0] == 404, 'Official AI feature must not be in this release.'
    mark('cross-team notes omitted and local official AI route absent')
request = {'firstSubmissionId':a1, 'secondSubmissionId':a2, 'requestKey':secrets.token_hex(16)}
status, payload = a_member.request('/api/self-tests', json.dumps(request).encode(),
    {'Content-Type':'application/json','X-CSRF-TOKEN':a_member.csrf()})
assert status in (200,202), (status,payload[:240])
self_id = json.loads(payload)['id']
self_path, _ = finish(a_member, self_id, 'self-test')
assert all(a_member.request(self_path + '/logs/1/' + str(side))[0] == 200 for side in (0,1))
assert a_member.request('/Results?id=' + self_id)[0] == 200
mark('ordinary member completes self-test; both logs and replays are readable')
inv = api(a_member, '/api/invitations', {'targetTeamId':api(b,'/api/team')['team']['id'], 'submissionId':a1})
path = '/api/invitations/' + inv['id'] + '/respond'
accepted = api(b_member, path, {'accept':True,'submissionId':b1})
repeated = api(b_member, path, {'accept':True,'submissionId':b1})
assert accepted['matchId'] == repeated['matchId']
practice_path, games_count = finish(a_member, accepted['matchId'], 'practice')
if args.privacy:
    for game in range(1, games_count + 1):
        for player, own, opponent in [(a_member, b'TEST_SIDE_A1', b'TEST_SIDE_B1'),
                                       (b_member, b'TEST_SIDE_B1', b'TEST_SIDE_A1')]:
            code, text = player.request(f'{practice_path}/logs/{game}/own')
            assert code == 200 and own in text and opponent not in text, (game, code)
            direct = [player.request(f'{practice_path}/logs/{game}/{seat}')[0] for seat in (0,1)]
            assert sorted(direct) == [200,403], (game,direct)
    status, page = a_member.request('/Results?id=' + accepted['matchId'])
    assert status == 200 and b'id="log-side"' not in page and b'id="view-replay-canvas"' in page
    for game in range(1, games_count + 1):
        code, payload = a_member.request(f'{practice_path}/view-replay/{game}')
        assert code == 200, (game,code)
        view = json.loads(payload)
        assert set(view) == {'type','width','height','terrain','frames'}
        assert view['type'] == 'tsr-view-replay-v1'
        assert len(view['frames']) > 1 and view['frames'][0]['tick'] == 0
        assert all(set(frame) == {'tick','scores','units'} for frame in view['frames'])
        code2, cached = b_member.request(f'{practice_path}/view-replay/{game}')
        assert code2 == 200 and cached == payload
    mark(f'visual-only player replay: both sides receive the same view, verified across {games_count} games')
    mark(f'participant privacy: both teams verified across {games_count} games; own logs only, no raw replay')
else:
    assert a_member.request(practice_path + '/logs/1/0')[0] == 200
mark('ordinary members complete cross-team practice; repeat acceptance returns the same result')
args.output.write_text(json.dumps({'status':'passed','checks':passed},ensure_ascii=False,indent=2)+'\n',encoding='utf-8')