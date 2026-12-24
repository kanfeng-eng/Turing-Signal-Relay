"""Run decisive-stage HTTP acceptance on a disposable Linux platform data store.

Creates test accounts and submissions. Never run against the live contest store.
"""
import argparse
import hashlib
import html as html_text
import importlib.util
import json
from pathlib import Path
import secrets

spec = importlib.util.spec_from_file_location('platform_check', Path(__file__).with_name('check-platform.py'))
platform_check = importlib.util.module_from_spec(spec)
spec.loader.exec_module(platform_check)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--url', required=True)
    parser.add_argument('--credentials', required=True, type=Path)
    parser.add_argument('--output', required=True, type=Path)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)
    credentials = json.loads(args.credentials.read_text(encoding='utf-8-sig'))
    judge = platform_check.Client(args.url)
    judge.login(credentials['username'], credentials['password'])
    passed = []

    def check(value, name):
        assert value, name
        passed.append(name)

    def get(client, path):
        code, body = client.request(path)
        assert code == 200, (code, path, body[:160])
        return json.loads(body)

    prefix = 'duel-' + secrets.token_hex(4)
    password = 'Duel!' + secrets.token_hex(16) + 'aA9'
    clients = {}
    for role in ['a', 'b', 'outsider']:
        code, _ = judge.form('/Judge?handler=Account', {'Username': prefix + role, 'Password': password, 'TeamName': prefix + role})
        check(code == 200, 'judge creates disposable team ' + role)
        client = platform_check.Client(args.url)
        client.login(prefix + role, password)
        clients[role] = client
    source = ('#include "turing_sdk.hpp"\nint main(){tsr::Client c;'
              'std::cerr<<"PARTICIPANT_MARKER "<<c.side()<<" "<<c.initialization().at("config").at("featureSet")<<std::endl;'
              'while(c.getframeinfo()){c.submit();}return 0;}\n')

    def upload(role, text):
        code, body = clients[role].upload(text.encode('utf-8'))
        assert code == 202, (code, body[:160])
        identifier = json.loads(body)['id']
        platform_check.wait_json(clients[role], '/api/submissions/' + identifier, ['ready', 'failed'], 120)
        check(get(clients[role], '/api/submissions/' + identifier)['status'] == 'ready', 'real sandbox compiled ' + role)
        return identifier

    a = upload('a', source.replace('PARTICIPANT_MARKER', 'PARTICIPANT_A'))
    b = upload('b', source.replace('PARTICIPANT_MARKER', 'PARTICIPANT_B'))

    def arrange(first, second):
        key = secrets.token_hex(16)
        code, body = judge.create_match(first, second, key)
        assert code == 202, (code, body[:160])
        announced = json.loads(body)
        code, retry = judge.create_match(first, second, key)
        check(code == 202 and json.loads(retry)['id'] == announced['id'], 'request retry preserves match')
        check(announced['seriesRulesVersion'] == 'signal-relay-series-3', 'new match announces frontline v3')
        html = html_text.unescape(clients['a'].request('/Results?id=' + announced['id'])[1].decode('utf-8'))
        check('同分时启用攻防决胜' in html and '攻方' in html and '守方' in html, 'roles visible before completion')
        result = platform_check.wait_json(judge, '/api/matches/' + announced['id'], ['completed', 'failed'], 300)
        check(result['match']['status'] == 'completed', 'real sandbox evaluation completed')
        return announced, result['result']

    records = []
    for first, second, attacker in [(a, b, 'a'), (b, a, 'b')]:
        announced, result = arrange(first, second)
        records.append(announced)
        check(announced['decisiveAttackerTeam'] == 0, 'physical attacker alternates despite swapped A/B')
        check(result['status'] == 'completed' and result['winnerTeam'] == 1 and result['decision'] == 'decisive-defense', 'complete normal tie has objective defender winner')
        normal_totals = [0, 0]
        for game in result['games']:
            for side, team in enumerate(game['teamBySide']):
                normal_totals[team] += game['result']['finalSnapshot']['scoreHalfPoints'][side]
        check(result['totalScoreHalfPoints'] == normal_totals and normal_totals[0] == normal_totals[1] and
              len(result['games']) == 2, 'normal scores retained without fabricated points')
        check(normal_totals == [0, 0] and result['frontlineCaptures'] == [0, 0] and
              all(game['result']['config']['featureSet'] == 'relay-frontline-v3' for game in result['games']),
              'idle frontline teams earn no points and proceed to the decisive game')
        decisive = result['decisiveGame']
        check(not decisive['forfeit'] and decisive['result']['finalSnapshot']['tick'] == 1800 and
              decisive['result']['finalSnapshot']['duel']['winnerSide'] == 1, 'fresh decisive state reaches exactly three minutes')
        match_id = announced['id']
        artifacts = get(judge, '/api/matches/' + match_id + '/artifacts')
        check({item['name'] for item in artifacts} == {'result', 'replay-1', 'replay-2', 'replay-3'}, 'third replay published only with actual decisive game')
        for item in artifacts:
            code, body = clients['a'].request('/api/matches/' + match_id + '/artifacts/' + item['name'])
            check(code == 200 and hashlib.sha256(body).hexdigest() == item['sha256'], 'download digest ' + item['name'])
        for role in ['a', 'b']:
            side = 0 if role == attacker else 1
            code, body = clients[role].request('/api/matches/' + match_id + '/logs/3/' + str(side))
            check(code == 200 and ('PARTICIPANT_' + role.upper()).encode() in body, 'decisive own log mapping ' + role)
            check(clients[role].request('/api/matches/' + match_id + '/logs/3/' + str(1-side))[0] == 403, 'decisive opponent log denied ' + role)
        check(clients['outsider'].request('/api/matches/' + match_id + '/artifacts/replay-3')[0] == 404, 'outsider cannot read decisive replay')
        snapshot = get(clients['a'], '/api/matches/' + match_id + '/snapshot?game=3')
        check(snapshot['tick'] == 1800 and snapshot['status'] == 'completed', 'third snapshot returns decisive final state')
        html = html_text.unescape(clients['a'].request('/Results?id=' + match_id)[1].decode('utf-8'))
        check('value="3">攻防决胜' in html and '守方守住时限' in html, 'completed details expose decisive replay and decision')

    policy = (Path(__file__).resolve().parent.parent / 'sdk/cpp/examples/showcase_policy.hpp').read_text(encoding='utf-8-sig')
    policy = policy.replace('#pragma once\n', '', 1).replace('#include "../turing_sdk.hpp"', '#include "turing_sdk.hpp"', 1)
    active = upload('a', policy + '\nint main(){return showcase::run(0);}\n')
    ordinary, ordinary_result = arrange(active, b)
    check(ordinary_result['winnerTeam'] in [0, 1] and ordinary_result['decision'] != 'draw' and
          ordinary_result['decisiveGame'] is None, 'unequal normal result skips decisive stage')
    check(judge.request('/api/matches/' + ordinary['id'] + '/artifacts/replay-3')[0] == 404, 'no phantom third replay for unequal result')
    # These binaries intentionally fail during startup; they test fault classification.
    fault = '#include "turing_sdk.hpp"\nint main(){return 2;}\n'
    fa, fb = upload('a', fault), upload('b', fault)
    _, one_fault = arrange(fa, b)
    check(one_fault['status'] == 'forfeit' and one_fault['winnerTeam'] == 1 and one_fault['decisiveGame'] is None, 'one participant fault loses without decisive game')
    _, both_fault = arrange(fa, fb)
    check(both_fault['status'] == 'both-forfeit' and both_fault['winnerTeam'] == -1, 'both participant faults remain judge exception')
    record = {'status': 'passed', 'count': len(passed), 'cases': passed, 'decisiveMatches': records,
              'unequalMatchId': ordinary['id'], 'realLinuxSandbox': True}
    (args.output / 'CHECKS.json').write_text(json.dumps(record, ensure_ascii=False, indent=2), encoding='utf-8')
    print(json.dumps({'status': 'passed', 'caseCount': len(passed), 'decisiveMatchIds': [m['id'] for m in records]}))


if __name__ == '__main__':
    main()
