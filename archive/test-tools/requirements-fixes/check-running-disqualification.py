import importlib.util,json,secrets,time
from pathlib import Path
root=Path.cwd()
spec=importlib.util.spec_from_file_location('checks',root/'tools/check-platform.py'); mod=importlib.util.module_from_spec(spec);spec.loader.exec_module(mod)
creds=json.loads((root/'artifacts/stage5/initial-judge.json').read_text(encoding='utf-8-sig'))
judge=mod.Client('http://192.0.2.11');judge.login(creds['username'],creds['password'])
previous=json.loads((root/'artifacts/requirements-fixes/platform-final-requirements/CHECKS.json').read_text())
suffix=secrets.token_hex(4);username='dq-running-'+suffix;password=secrets.token_urlsafe(24)+'aA9!'
assert judge.form('/Judge?handler=Account',{'Username':username,'Password':password,'TeamName':username})[0]==200
owner=mod.Client('http://192.0.2.11');owner.login(username,password)
code,body=owner.upload((root/'sdk/cpp/examples/courier.cpp').read_bytes());assert code==202
submission=json.loads(body)['id'];assert mod.wait_json(owner,'/api/submissions/'+submission,{'ready','failed'},180)['status']=='ready'
code,body=judge.create_match(submission,previous['submissionIds'][1],secrets.token_hex(16));assert code==202
match=json.loads(body)['id'];value=mod.wait_json(judge,'/api/matches/'+match,{'running','completed','failed'},60)
assert value['match']['status']=='running'
for _ in range(100):
    code,body=judge.request('/api/matches/'+match+'/snapshot')
    if code==200 and json.loads(body)['status']=='running':break
    time.sleep(.1)
else:raise AssertionError('Missing running snapshot')
assert judge.form('/Judge?handler=Review',{'ReviewSubmissionId':submission,'Decision':'disqualified','ReviewReason':'running-transaction-regression-'+suffix})[0]==200
# Wait for the worker's persisted artifact rows to prove its final transaction ran.
for _ in range(600):
    value=json.loads(judge.request('/api/matches/'+match)[1]);assert value['match']['status']=='disqualified' and value['result'] is None
    code,body=judge.request('/api/matches/'+match+'/artifacts')
    if code==200 and len(json.loads(body))==3:break
    time.sleep(.5)
else:raise AssertionError('Worker did not finalize artifact audit')
assert judge.request('/api/matches/'+match+'/snapshot')[0]==410
output=root/'artifacts/requirements-fixes/running-disqualification.json';output.write_text(json.dumps({'status':'passed','match':match,'statusAfterWorkerFinalization':'disqualified','auditArtifacts':3,'snapshots':410},indent=2)+'\n')
print('RUNNING_DISQUALIFICATION_PASSED',flush=True)

