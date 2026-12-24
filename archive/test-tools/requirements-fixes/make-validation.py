import json,hashlib
from pathlib import Path
from datetime import datetime,timezone,timedelta
root=Path.cwd();art=root/'artifacts/requirements-fixes';delivery=art/'delivery-verified'
def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))
d=read(delivery/'DELIVERY.json');ubuntu=read(delivery/'UBUNTU.json');ops=read(art/'operations-final/CHECKS.json');sandbox=read(art/'sandbox-checks.json');observer=read(delivery/'observer-acceptance.json')
assert d['status']==ubuntu['status']==ops['status']==sandbox['status']=='passed'
report={
 'verifiedOn':datetime.now(timezone(timedelta(hours=8))).isoformat(timespec='seconds'),
 'status':'verified-current-environment','version':'1.0.0-rc.2','releaseChannel':'prerelease',
 'githubReleaseUrl':'https://github.com/kanfeng-eng/Turing-Signal-Relay/releases/tag/v1.0.0-rc.2',
 'packageSourceCommit':d['sourceCommit'],'packageSourceModified':d['sourceModified'],
 'teamEditor':d['teamEditor'],'buildEditor':d['buildEditor'],
 'urls':{'login':'http://192.0.2.11/Login','windowsClient':'http://192.0.2.11/downloads/TuringSignalRelay-windows.zip','sdk':'http://192.0.2.11/downloads/TuringSignalRelay-sdk.zip','validation':'http://192.0.2.11/downloads/REQUIREMENTS_VALIDATION.json','sha256':'http://192.0.2.11/downloads/SHA256SUMS.txt'},
 'requirements':{'parallelGames':'passed','matchBudgetSeconds':1024,'sandboxSupervisorSeconds':1054,'sourceScanAndJudgeReview':'passed','disqualificationAuditAndRace':'passed','eventCountdown':'passed','parameterFreezeAndReplayDigest':'passed','legacyUnityConfiguration':'passed','retiredUnity63Gate':True},
 'local':{'fullGame':read(delivery/'full-game/CHECKS.json'),'requirements':read(delivery/'worker-checks/requirements.json'),'workerCaseCount':len(read(delivery/'worker-checks/CHECKS.json')['cases']),'unitySmoke':{'status':read(art/'unity-verified.json')['status'],'sourceCommit':d['sourceCommit']},'unityDelivery':read(delivery/'unity-result.json')['status'],'windowsHeadlessCases':len(read(delivery/'windows-headless/CHECKS.json')),'windowsFullGame':read(delivery/'windows-full-game/CHECKS.json'),'observerNetwork':read(delivery/'observer-network.json')['status']},
 'observerMemory':{'firstAttempt':'failed','firstRetainedBytes':664993792,'isolatedRetry':observer,'sampledPeakWorkingSetBytes':read(delivery/'observer-acceptance.log.process.json')['sampledPeakWorkingSetBytes'],'failureLog':'artifacts/requirements-fixes/observer-acceptance-first-failure.log','limitation':'One retained-memory measurement exceeded the gate. The isolated retry passed all three loads. Cause remains unconfirmed.'},
 'ubuntuPackage':ubuntu,
 'production':{'releaseDirectory':'/opt/tsr/releases/20261117T094533Z','evaluationAssemblySha256':'3a12aa06af40c3f3a4ea148fd69b1d8c08a3dcb7c707ea6865db7782f27788f1','backupVerifiedFiles':1363,'platform':read(art/'platform-final-requirements/CHECKS.json'),'normalPlatform':read(art/'platform-final-normal/CHECKS.json'),'runningDisqualification':read(art/'running-disqualification.json'),'operations':ops,'operationsCaseCount':len(ops['cases'])},
 'slowLegalAi':{'deploymentDirectory':'/opt/tsr/releases/20261117T090351Z','provenance':'Earlier deployment with the same timing and sandbox changes, before final parameter compatibility and transaction fixes. Final package has separate platform and operation results.','frameSleepMilliseconds':50,'result':read(art/'platform-slow-final/CHECKS.json')},
 'sandbox':{'status':sandbox['status'],'caseCount':len(sandbox['cases']),'helperSha256':'6fe12ab6dc7f1cf0c122f83463c1f348c9d8a78ee8dd42cf911b4218eebe70d50','allRuntimeGroupsRemoved':sandbox['allRuntimeGroupsRemoved']},
 'packages':d['packages'],
 'remainingValidation':['Fresh Ubuntu host installation from zero','Intermittent observer retained-memory measurement requires further investigation'],
 'historicalPublicRelease':'docs/PUBLIC_RELEASE.json'
}
report['production']['health'] = read(art/'final-health.json')
(root/'docs/REQUIREMENTS_VALIDATION.json').write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print('REQUIREMENTS_VALIDATION_CREATED',len(ops['cases']),len(sandbox['cases']))
