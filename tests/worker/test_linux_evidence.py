#!/usr/bin/env python3
"""Unit tests of the M3 evidence verifier, plus independent real pure-rule replays.

Audit/statistics fields here are explicitly test doubles. This never exercises
the real helper, Worker, permission policy, or a participant program.
"""
import argparse
from contextlib import closing
from hashlib import sha256
import json
from pathlib import Path
import sqlite3
import subprocess
import tempfile
from zipfile import ZipFile
import linux_lab_gate as gate
import linux_lab_sources as lab
import linux_result_evidence as ev

HERE=Path(__file__).resolve().parent
ROOT=HERE.parents[1]
IDS=["1"*32,"2"*32]
TEAM="3"*32
MATCH="4"*32
FAIL="5"*32
SDK="6"*64
BINS=["7"*64,"8"*64]

def write(path,value):
    path.parent.mkdir(parents=True,exist_ok=True)
    path.write_text(json.dumps(value,separators=(",",":")),encoding="utf-8")

def generate(root,runtime,runner):
    synthetic=lab.create(root/"sources")
    for name,raw in lab.SOURCES.items():
        with ZipFile(root/"sources"/(name+".zip")) as arc:
            assert arc.namelist()==["manifest.json","ai.cpp"] and arc.read("ai.cpp")==raw
    pure=root/"pure"
    build=subprocess.run([runtime,runner,"full-check",ROOT,pure],cwd=root,check=False,
                         capture_output=True,text=True,timeout=80)
    if build.returncode: raise AssertionError(build.stderr[:300])
    prior=ev.read(pure/"frontline-idle.replay.json")
    duel=ev.read(pure/"duel-defense.replay.json")
    assert len(prior["frames"])==9000 and len(duel["frames"])==1800
    seed=prior["config"]["seed"]
    data=root/"data"
    data.mkdir()
    result_relative="matches/"+MATCH+"/attempt-1"
    result=data/result_relative
    source_hashes=[synthetic["sources"][n] for n in ("probe-a","probe-b")]
    att=1
    outcomes=[]
    for n, input_file in enumerate((pure/"frontline-idle.replay.json",pure/"frontline-idle.replay.json",pure/"duel-defense.replay.json"),1):
        order=[0,1] if n==1 else [1,0]
        dest=result/f"game-{n}"
        dest.mkdir(parents=True)
        reference=dest/"relay.result.json"
        proc=subprocess.run([runtime,runner,"verify",input_file,reference],cwd=root,capture_output=True,text=True,timeout=90)
        if proc.returncode: raise AssertionError(proc.stderr[:300])
        replay=ev.read(input_file)
        replay.update(aiSourceHashes=[source_hashes[i] for i in order],aiBinaryHashes=[BINS[i] for i in order],sdkSourceHash=SDK)
        write(dest/"relay.replay.json",replay)
        outcome=ev.read(reference)
        outcomes.append({"teamBySide":order,"forfeit":False,"result":outcome})
        write(dest/"snapshot.json",{"tick":outcome["finalSnapshot"]["tick"],"status":"completed"})
        write(dest/"sandbox.audit.json", [{"infrastructureFailure":False,"supervisorLog":""}]*2)
        write(dest/"ai.report.json",{"cpuBudgetEnforced":True,"timeouts":[0,0],"failures":[None,None],
            "observedPeakBytes":[100,100],"resources":[{"cpu":"usage_usec 1","memory":"oom 0","pids":"max 0"}]*2})
        for side in (0,1): (dest/f"ai-{side}.stderr.txt").write_text("synthetic verifier fixture; never an isolated run")
    summary={"type":"relay-series-result","status":"completed","seriesRulesVersion":ev.SERIES,
        "decision":"decisive-defense","winnerTeam":0,"totalScoreHalfPoints":[0,0],
        "decisiveAttackerTeam":att,"games":outcomes[:2],"decisiveGame":outcomes[2]}
    write(result/"series.result.json",summary)
    plan={"schema":ev.SCHEMA,"syntheticOnly":True,"attempt":1,"mode":"clean","matchId":MATCH,
          "submissionIds":IDS,"sourceSha256":source_hashes,"seed":seed,"expectedFailedSubmission":FAIL}
    write(root/"m3-lab-plan.json",plan)
    with closing(sqlite3.connect(data/"contest.db")) as db:
        db.row_factory=sqlite3.Row
        db.executescript("""
          CREATE TABLE Submissions(Id TEXT PRIMARY KEY, Attempts INTEGER, Status TEXT, SourceHash TEXT,
              BinaryHash TEXT, Compiler TEXT, TeamId TEXT);
          CREATE TABLE Matches(Id TEXT PRIMARY KEY, TeamAId TEXT, TeamBId TEXT, TeamASubmissionId TEXT,
              TeamBSubmissionId TEXT, Seed INTEGER, SeriesRulesVersion TEXT, DecisiveAttackerTeam INTEGER,
              Attempts INTEGER, Kind TEXT, Status TEXT, ResultDirectory TEXT);
          CREATE TABLE Artifacts(MatchId TEXT, Name TEXT, RelativePath TEXT, Bytes INTEGER, Sha256 TEXT);
        """)
        for j,(id,hsh,code) in enumerate(zip(IDS,source_hashes,(lab.SOURCES["probe-a"],lab.SOURCES["probe-b"]))):
            record=data/"submissions"/id
            write(record/"compilation.json",{"Success":True,"TimedOut":False,"ExitCode":0,"SourceHash":hsh,
                "BinaryHash":BINS[j],"Compiler":"fixture-double","SdkHash":SDK})
            (record/"ai.cpp").write_bytes(code)
            db.execute("INSERT INTO Submissions VALUES(?,1,'ready',?,?,?,?)",(id,hsh,BINS[j],"fixture-double",TEAM))
        bad_path=data/"submissions"/FAIL
        bad_bytes=lab.SOURCES["probe-compile-error"]
        bad_hash=sha256(bad_bytes).hexdigest()
        write(bad_path/"compilation.json",{"Success":False,"TimedOut":False,"ExitCode":1,
              "SourceHash":bad_hash,"Diagnostic":"error: TSR_R4_SYNTHETIC_COMPILER_DIAGNOSTIC"})
        (bad_path/"ai.cpp").write_bytes(bad_bytes)
        db.execute("INSERT INTO Submissions VALUES(?,1,'failed',?,'','fixture-double',?)",(FAIL,bad_hash,TEAM))
        db.execute("INSERT INTO Matches VALUES(?,?,?,?,?,?,?,?,1,'self-test','completed',?)",
                   (MATCH,TEAM,TEAM,*IDS,seed,ev.SERIES,att,result_relative))
        match=db.execute("SELECT * FROM Matches").fetchone()
        files=[]
        for name in ["series.result.json",*(f"game-{i}/{f}" for i in (1,2,3) for f in ev.ROUND_FILES)]:
            size,digest=ev.fingerprint(result/name)
            files.append({"Relative":name,"Bytes":size,"Sha256":digest})
            if name=="series.result.json" or name.endswith("/relay.replay.json"):
                label="result" if name=="series.result.json" else "replay-"+name.split('/')[0][-1]
                db.execute("INSERT INTO Artifacts VALUES(?,?,?,?,?)",(MATCH,label,result_relative+"/"+name,size,digest))
        write(result/"attempt.r4.json",{"Schema":"tsr-attempt-r4-v1","Binding":ev.claim_binding(match),"Files":files})
        db.commit()
    return result

def must_reject(root, contains):
    try: ev.validate(root)
    except ev.EvidenceError as err:
        assert contains in str(err),(str(err),contains)
    else: raise AssertionError("unaccepted evidence was accepted: "+contains)
    print("PASS negative",contains,flush=True)

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--runtime",required=True,type=Path)
    parser.add_argument("--runner",required=True,type=Path)
    opts=parser.parse_args()
    runtime,runner=opts.runtime.resolve(strict=True),opts.runner.resolve(strict=True)
    local=HERE/".build"
    local.mkdir(exist_ok=True)
    assert local.resolve()==local
    with tempfile.TemporaryDirectory(prefix="portable-m3-",dir=local) as name:
        root=Path(name)
        result=generate(root,runtime,runner)
        h_before=ev.fingerprint(root/"data/contest.db")
        data,relative,digests,mode=ev.validate(root)
        ev.rerun(runtime,runner,data,relative,digests)
        assert mode=="clean" and len(digests)==3 and ev.fingerprint(data/"contest.db")==h_before
        print("PASS synthetic three-round artifacts + real frozen-rules 19800-tick verify (NO SANDBOX)",flush=True)
        plan_path=root/"m3-lab-plan.json"
        plan=ev.read(plan_path)
        write(plan_path,{**plan,"mode":"resumed-sealed-attempt"})
        assert ev.validate(root)[-1]=="resumed-sealed-attempt"
        print("PASS same-attempt resumed result shape, no real restart",flush=True)
        write(plan_path,{**plan,"mode":"interrupted-before-seal"})
        must_reject(root,"mode and attempts disagree")
        write(plan_path,{**plan,"sourceSha256":["a"*64,"b"*64]})
        must_reject(root,"do not belong to the fixed synthetic fixture")
        write(plan_path,plan)
        target=result/"game-2"/"ai-0.stderr.txt"
        original=target.read_bytes();target.write_bytes(original+b"changed")
        must_reject(root,"sealed artifact digest")
        target.write_bytes(original)
        stage=data/f"evaluation-staging/{MATCH}/attempt-1"
        stage.mkdir(parents=True)
        must_reject(root,"also has a live staging tree")
        stage.rmdir()
        with closing(sqlite3.connect(data/"contest.db")) as db:
            db.execute("DELETE FROM Artifacts WHERE Name='replay-3'");db.commit()
        must_reject(root,"duplicate or missing registered artifact")
        # No real auth/data used: the supported Windows dev path must detect no Linux prerequisites.
        status=gate.check(runtime,"1"*64,data)
        if gate.platform.system()!="Linux":
            assert status=={"linux_x86_64":False}
            print("PASS Windows refuses Linux prerequisite check",flush=True)
    print("R4_WORKER_PORTABLE_EVIDENCE_SELFTEST_PASS synthetic_test_doubles_only")

if __name__=="__main__": main()
