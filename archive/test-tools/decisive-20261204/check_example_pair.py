"""Check the exact public upload ZIPs on the disposable Linux platform."""
import argparse
import importlib.util
import json
from pathlib import Path
import secrets

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--repository', type=Path, required=True)
parser.add_argument('--credentials', type=Path, required=True)
parser.add_argument('--output', type=Path, required=True)
args = parser.parse_args()
args.output.mkdir(parents=True, exist_ok=False)
spec = importlib.util.spec_from_file_location('platform_check', args.repository / 'tools/check-platform.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
credentials = json.loads(args.credentials.read_text())
judge = module.Client('http://127.0.0.1:5199')
judge.login(credentials['username'], credentials['password'])
versions = []
prefix = 'examples-' + secrets.token_hex(4)
password = 'Example!' + secrets.token_hex(16) + 'Aa9'
for name in ['engineering', 'central']:
    assert judge.form('/Judge?handler=Account', {'Username': prefix + name, 'Password': password, 'TeamName': prefix + name})[0] == 200
    client = module.Client('http://127.0.0.1:5199')
    client.login(prefix + name, password)
    data = (args.repository / 'downloads' / ('TuringSignalRelay-' + name + '-AI-v1.1.0.zip')).read_bytes()
    boundary = 'example-' + secrets.token_hex(12)
    body = (f'--{boundary}\r\nContent-Disposition: form-data; name="package"; filename="ai.zip"\r\n'
            'Content-Type: application/zip\r\n\r\n').encode() + data + f'\r\n--{boundary}--\r\n'.encode()
    code, response = client.request('/api/submission-packages', body,
        {'Content-Type': 'multipart/form-data; boundary=' + boundary, 'X-CSRF-TOKEN': client.csrf()})
    assert code == 202, (code, response[:160])
    submission = json.loads(response)
    assert submission['version'] == '1.1.0'
    ready = module.wait_json(client, '/api/submissions/' + submission['id'], ['ready', 'failed'], 120)
    assert ready['status'] == 'ready', ready
    versions.append(submission['id'])
code, response = judge.create_match(versions[0], versions[1], secrets.token_hex(16))
assert code == 202
match_id = json.loads(response)['id']
evaluation = module.wait_json(judge, '/api/matches/' + match_id, ['completed', 'failed'], 300)
assert evaluation['match']['status'] == 'completed', evaluation['match']
result = evaluation['result']
assert result['status'] == 'completed' and result['winnerTeam'] in [0, 1]
assert result['totalScoreHalfPoints'][0] == result['totalScoreHalfPoints'][1]
assert result['decisiveGame'] is not None
assert not any(game['forfeit'] for game in result['games']) and not result['decisiveGame']['forfeit']
record = {'status': 'passed', 'matchId': match_id, 'source': 'exact public ZIPs v1.1.0', 'realLinuxSandbox': True,
          'normalScores': [score / 2 for score in result['totalScoreHalfPoints']],
          'decision': result['decision'], 'winnerTeam': result['winnerTeam'],
          'decisiveTicks': result['decisiveGame']['result']['finalSnapshot']['tick']}
(args.output / 'CHECKS.json').write_text(json.dumps(record, indent=2), encoding='utf-8')
print(json.dumps(record), flush=True)
