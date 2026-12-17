#!/usr/bin/env python3
"""Verify offline storage/result evidence of one synthetic two-pass R4 Worker lab run."""
import argparse
from hashlib import file_digest, sha256
import json
import os
from pathlib import Path, PurePosixPath
import re
import sqlite3
import subprocess
import tempfile
from contextlib import closing
from linux_lab_sources import SOURCES

ROUND_FILES=("relay.replay.json","relay.result.json","snapshot.json","ai-0.stderr.txt",
             "ai-1.stderr.txt","ai.report.json","sandbox.audit.json")
ID=re.compile(r"[0-9a-f]{32}\Z")
DIGEST=re.compile(r"[0-9a-f]{64}\Z")
SERIES="signal-relay-series-3"
SCHEMA="tsr-worker-lab-v1"

class EvidenceError(ValueError): pass

def require(ok, failure):
    if not ok: raise EvidenceError(failure)

def regular(root, relative):
    path_posix=PurePosixPath(relative)
    require(not path_posix.is_absolute() and "\\" not in relative and ".." not in path_posix.parts,
            "invalid relative evidence path")
    path=root.joinpath(*path_posix.parts)
    try:
        require(path.resolve(strict=True)==path and path.is_file(),"missing or redirected evidence")
    except OSError as err:
        raise EvidenceError("missing evidence") from err
    return path

def fingerprint(path):
    with path.open("rb") as f:
        return path.stat().st_size, file_digest(f,"sha256").hexdigest()

def read(path, limit=64*1024*1024):
    require(0<path.stat().st_size<=limit, "invalid evidence object length")
    def unique(items):
        result=dict(items)
        require(len(result)==len(items),"duplicate evidence property")
        return result
    return json.loads(path.read_text(encoding="utf-8-sig"),object_pairs_hook=unique)

def one(db, sql, args):
    rows=db.execute(sql,args).fetchall()
    require(len(rows)==1,"missing or duplicate synthetic row")
    return rows[0]

def validate_plan(plan):
    require(plan["schema"]==SCHEMA and plan["syntheticOnly"] is True,"explicit synthetic lab plan required")
    require(type(plan["attempt"]) is int and plan["attempt"] in (1,2),"invalid expected attempt")
    require(plan["mode"] in ("clean","interrupted-before-seal","resumed-sealed-attempt"),"unknown test mode")
    require((plan["attempt"]==2) == (plan["mode"]=="interrupted-before-seal"),"mode and attempts disagree")
    require(isinstance(plan["matchId"],str) and ID.fullmatch(plan["matchId"]),"invalid synthetic match ID")
    ids=plan["submissionIds"]
    require(isinstance(ids,list) and len(ids)==len(set(ids))==2 and all(ID.fullmatch(a) for a in ids),
            "two distinct fixed synthetic submissions required")
    hashes=plan["sourceSha256"]
    require(isinstance(hashes,list) and len(hashes)==len(set(hashes))==2 and all(DIGEST.fullmatch(x) for x in hashes),
            "two distinct pre-recorded synthetic source hashes required")
    require(hashes==[sha256(SOURCES[n]).hexdigest() for n in ("probe-a","probe-b")],
            "planned source digests do not belong to the fixed synthetic fixture")
    require(type(plan["seed"]) is int and 0<=plan["seed"]<=2147483647,"invalid synthetic match seed")
    failure=plan.get("expectedFailedSubmission")
    if failure is not None:
        require(ID.fullmatch(failure) and failure not in ids,"invalid bad-compile fixture ID")

def validate_build(root, db, submission, expected_hash):
    rec=one(db,"SELECT Id,Attempts,Status,SourceHash,BinaryHash,Compiler,TeamId FROM Submissions WHERE Id=?",
            (submission,))
    source=regular(root,f"submissions/{submission}/ai.cpp")
    compiled=read(regular(root,f"submissions/{submission}/compilation.json"),limit=1<<20)
    require(rec["Status"]=="ready" and rec["Attempts"]==1
            and expected_hash==rec["SourceHash"]==fingerprint(source)[1]==compiled["SourceHash"]
            and DIGEST.fullmatch(rec["BinaryHash"]) and rec["BinaryHash"]==compiled["BinaryHash"]
            and rec["Compiler"] and rec["Compiler"]==compiled["Compiler"]
            and compiled["Success"] is True and compiled["TimedOut"] is False and compiled["ExitCode"]==0
            and DIGEST.fullmatch(compiled["SdkHash"]),"compilation is not bound to the planned synthetic submission")
    return rec,compiled["SdkHash"]

def get_match(db, plan):
    match=one(db,"""SELECT Id,TeamAId,TeamBId,TeamASubmissionId,TeamBSubmissionId,Seed,SeriesRulesVersion,
            DecisiveAttackerTeam,Attempts,Kind,Status,ResultDirectory FROM Matches WHERE Id=?""",(plan["matchId"],))
    require(match["Status"]=="completed" and match["Kind"]=="self-test"
            and match["Attempts"]==plan["attempt"] and match["Seed"]==plan["seed"] and match["SeriesRulesVersion"]==SERIES
            and match["TeamAId"]==match["TeamBId"]
            and [match["TeamASubmissionId"],match["TeamBSubmissionId"]]==plan["submissionIds"]
            and match["DecisiveAttackerTeam"] in (0,1),"completed match does not match planned immutable claim")
    relative=f"matches/{match['Id']}/attempt-{match['Attempts']}"
    require(match["ResultDirectory"].replace("\\","/")==relative,"wrong canonical result directory")
    return match,relative

def claim_binding(match):
    # These names and ordering deliberately follow AttemptPublication.Bind exactly.
    keys=("Id","TeamAId","TeamBId","TeamASubmissionId","TeamBSubmissionId",
          "Seed","SeriesRulesVersion","DecisiveAttackerTeam","Attempts")
    raw={k:match[k] for k in keys}
    require(all(ID.fullmatch(raw[k]) for k in keys[:5]),"bad synthetic claim identifier")
    return sha256(json.dumps(raw,separators=(",",":"),ensure_ascii=True).encode("ascii")).hexdigest()

def sealed_files(root,relative,match):
    seal=read(regular(root,relative+"/attempt.r4.json"),limit=65536)
    names=["series.result.json",*(f"game-{i}/{p}" for i in (1,2,3) for p in ROUND_FILES)]
    entries=seal["Files"]
    require(seal["Schema"]=="tsr-attempt-r4-v1" and seal["Binding"]==claim_binding(match)
            and [f["Relative"] for f in entries]==names,"file seal mismatch")
    found={}
    for f in entries:
        size,digest=fingerprint(regular(root,relative+"/"+f["Relative"]))
        require(size==f["Bytes"] and digest==f["Sha256"],"sealed artifact digest or size mismatch")
        found[f["Relative"]]=size,digest
    return found

def game_evidence(root,relative,number,outcome,builds,sdk,seed,attacker):
    def load(name): return read(regular(root,f"{relative}/game-{number}/{name}"))
    expected_side=[0,1] if number==1 else [1,0] if number==2 else [attacker,1-attacker]
    tick=1800 if number==3 else 9000
    result, replay=load("relay.result.json"),load("relay.replay.json")
    snapshot=load("snapshot.json")
    require(outcome["teamBySide"]==expected_side and outcome["forfeit"] is False
            and outcome["result"]==result and result["finalSnapshot"]["tick"]==tick
            and result["finalSnapshot"]["completed"] is True and DIGEST.fullmatch(result["stateHash"])
            and snapshot["tick"]==tick and snapshot["status"]=="completed","round, result or score snapshot disagrees")
    if number<=2:
        require(result["config"]["seed"]==seed and result["finalSnapshot"]["scoreHalfPoints"]==[0,0],
                "no-op fixture changed regular score or seed")
    else:
        require(result["finalSnapshot"]["duel"]["winnerSide"]==1,"the no-op decider must time out in favor of defense")
    require(replay["type"]=="relay-replay" and replay["forfeit"] is False
            and replay["config"]==result["config"] and len(replay["frames"])==tick
            and replay["frames"][-1]["tick"]==tick and replay["frames"][-1]["stateHash"]==result["stateHash"]
            and replay["aiSourceHashes"]==[builds[i]["SourceHash"] for i in expected_side]
            and replay["aiBinaryHashes"]==[builds[i]["BinaryHash"] for i in expected_side]
            and replay["sdkSourceHash"]==sdk,"replay/tick/compile binding mismatch")
    audits,report=load("sandbox.audit.json"),load("ai.report.json")
    require(len(audits)==2 and all(a["infrastructureFailure"] is False and isinstance(a["supervisorLog"],str)
            and "[E]" not in a["supervisorLog"] and "[F]" not in a["supervisorLog"] for a in audits),"sandbox supervisor evidence missing or faulted")
    require(report["cpuBudgetEnforced"] is True and report["failures"]==[None,None]
            and len(report["timeouts"])==2 and all(type(v) is int and 0<=v<3 for v in report["timeouts"])
            and len(report["observedPeakBytes"])==2 and all(0<v<=256*1024*1024 for v in report["observedPeakBytes"])
            and len(report["resources"])==2 and all("usage_usec" in x["cpu"] and "oom" in x["memory"]
                    and "max" in x["pids"] for x in report["resources"]),"missing CPU/memory/PID audit or exercise did not finish")
    return result["stateHash"]

def validate(root):
    root=root.absolute()
    require(root.resolve(strict=True)==root and root.is_dir(),"use an unlinked disposable evidence directory")
    plan=read(regular(root,"m3-lab-plan.json"),limit=65536)
    validate_plan(plan)
    data=root/"data"
    require(data.is_dir() and data.resolve(strict=True)==data,"synthetic data directory missing")
    dbfile=regular(data,"contest.db")
    require(not any((data/("contest.db"+suffix)).exists() for suffix in ("-wal","-shm","-journal")),
            "use an offline SQLite snapshot, not a live WAL database")
    with closing(sqlite3.connect(dbfile.as_uri()+"?mode=ro&immutable=1",uri=True)) as db:
        db.row_factory=sqlite3.Row
        require(db.execute("PRAGMA quick_check").fetchone()[0]=="ok" and not db.execute("PRAGMA foreign_key_check").fetchone(),
                "SQLite snapshot failed integrity or foreign keys")
        builds=[]
        sdk=None
        for which,digest in zip(plan["submissionIds"],plan["sourceSha256"]):
            row,seen=validate_build(data,db,which,digest)
            require(sdk is None or seen==sdk,"compilation SDK mismatch")
            sdk=seen;builds.append(row)
        if (failed:=plan.get("expectedFailedSubmission")) is not None:
            on_failure=one(db,"SELECT Attempts,Status,SourceHash,BinaryHash FROM Submissions WHERE Id=?",(failed,))
            invalid_source=regular(data,f"submissions/{failed}/ai.cpp")
            invalid_hash=sha256(SOURCES["probe-compile-error"]).hexdigest()
            failure=read(regular(data,f"submissions/{failed}/compilation.json"),limit=1<<20)
            require(on_failure["Attempts"]==1 and on_failure["Status"]=="failed" and not on_failure["BinaryHash"]
                    and on_failure["SourceHash"]==invalid_hash==fingerprint(invalid_source)[1]==failure["SourceHash"]
                    and failure["Success"] is False and failure["TimedOut"] is False and failure["ExitCode"]!=0
                    and "TSR_R4_SYNTHETIC_COMPILER_DIAGNOSTIC" in failure["Diagnostic"],
                    "compiler feedback was not terminal or instead reflected an infrastructure retry")
        match,relative=get_match(db,plan)
        require(all(x["TeamId"]==match["TeamAId"] for x in builds),"synthetic versions are not from this fixture team")
        stage=data/f"evaluation-staging/{match['Id']}/attempt-{match['Attempts']}"
        require(not stage.exists(),"a finalized attempt also has a live staging tree")
        if plan["mode"]=="interrupted-before-seal":
            previous=stage.parent/"attempt-1"
            require(previous.is_dir() and not (previous/"attempt.r4.json").exists(),"missing unsealed prior attempt evidence")
        artifact=sealed_files(data,relative,match)
        rows=db.execute("SELECT Name,RelativePath,Bytes,Sha256 FROM Artifacts WHERE MatchId=?",
                        (match["Id"],)).fetchall()
        expected={"result":"series.result.json",**{f"replay-{i}":f"game-{i}/relay.replay.json" for i in (1,2,3)}}
        require(len(rows)==len(expected) and {r["Name"] for r in rows}==set(expected),"duplicate or missing registered artifact")
        for row in rows:
            file=expected[row["Name"]]
            require(row["RelativePath"].replace("\\","/")==relative+"/"+file and
                    (row["Bytes"],row["Sha256"])==artifact[file],"registered artifact points outside the sealed attempt")
        summary=read(regular(data,relative+"/series.result.json"))
        attacker=match["DecisiveAttackerTeam"]
        require(summary["type"]=="relay-series-result" and summary["status"]=="completed"
                and summary["seriesRulesVersion"]==SERIES and summary["decision"]=="decisive-defense"
                and summary["totalScoreHalfPoints"]==[0,0] and summary["decisiveAttackerTeam"]==attacker
                and summary["winnerTeam"]==1-attacker and len(summary["games"])==2
                and isinstance(summary["decisiveGame"],dict),"series does not match the fixed synthetic zero-score contract")
        hashes=[]
        for number,outcome in enumerate([*summary["games"],summary["decisiveGame"]],1):
            hashes.append(game_evidence(data,relative,number,outcome,builds,sdk,match["Seed"],attacker))
        return data,relative,hashes,plan["mode"]

def rerun(runtime, runner, data, relative, digests):
    env={k:v for k,v in os.environ.items() if not k.lower().startswith(("tsr_","connectionstrings__", "kestrel__","aspnetcore_"))}
    with tempfile.TemporaryDirectory(prefix="tsr-r4-verified-replay-") as name:
        tmp=Path(name)
        for number,digest in enumerate(digests,1):
            incoming=regular(data,f"{relative}/game-{number}/relay.replay.json")
            new=tmp/f"{number}.json"
            child=subprocess.run([runtime,runner,"verify",incoming,new],cwd=tmp,env=env,
                                 check=False,capture_output=True,text=True,timeout=95)
            require(child.returncode==0 and "RELAY_REPLAY_VERIFIED" in child.stdout and new.is_file()
                    and read(new)["stateHash"]==digest,"independent rules replay failed")

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("evidence_root",type=Path)
    p.add_argument("--runtime",type=Path,required=True,help="Approved patched dotnet executable")
    p.add_argument("--runner",type=Path,required=True,help="Independent RelayRunner.dll from frozen rules")
    a=p.parse_args()
    try:
        data,path,digests,mode=validate(a.evidence_root)
        rerun(a.runtime.resolve(strict=True),a.runner.resolve(strict=True),data,path,digests)
    except (OSError,sqlite3.Error,ValueError,TypeError,KeyError,subprocess.SubprocessError) as err:
        message=str(err) if isinstance(err,EvidenceError) else type(err).__name__
        print("M3_SYNTHETIC_EVIDENCE_REJECTED "+message)
        return 1
    print(json.dumps({"stage":"offline-evidence-only","roundTicks":[9000,9000,1800],"mode":mode,
                      "resultShapeAndReplayVerified":True,"provesActualSandboxExecution":False},ensure_ascii=False))
    return 0

if __name__=="__main__": raise SystemExit(main())
