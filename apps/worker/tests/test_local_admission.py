#!/usr/bin/env python3
"""CLI-only, local synthetic readiness tests. Never issues Worker 'serve'."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import shutil
import sqlite3
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
FIXTURES = ("fixtures/protocol/relay-full-config.json", "fixtures/world/map-v1.json")

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("worker", type=Path)
    parser.add_argument("--dotnet", type=Path, required=True)
    parser.add_argument("--baseline-platform", type=Path,
        help="Optional approved R3 Platform.dll to migrate a disposable SQLite database")
    args = parser.parse_args()
    win = str(args.dotnet.resolve(strict=True))
    worker = str(args.worker.resolve(strict=True))
    with tempfile.TemporaryDirectory(prefix="worker-admission-", dir=HERE) as tmp:
        root=Path(tmp)
        repo=root/"repository"
        data=root/"instance"/"data"
        admission=root/"operator.json"
        ledger=data.parent/"migration-ledger.json"
        for rel in FIXTURES:
            dest=repo/rel
            dest.parent.mkdir(parents=True,exist_ok=True)
            shutil.copyfile(REPO/rel,dest)
        (data/"submissions").mkdir(parents=True)
        (data/"matches").mkdir()
        env={k:v for k,v in os.environ.items() if not k.lower().startswith(("tsr_", "connectionstrings__", "aspnetcore_", "kestrel__"))}
        env.update(TSR_DATA=str(data),TSR_REPOSITORY=str(repo),TSR_WORKER_ADMISSION=str(admission))
        if args.baseline_platform:
            br=subprocess.run([win,str(args.baseline_platform.resolve(strict=True)),"migrate"],env=env,
                cwd=root,capture_output=True,timeout=25)
            assert br.returncode==0 and b"CONTEST_DATABASE_MIGRATED" in br.stdout, br.stderr[:300]
        else:
            with sqlite3.connect(data/"contest.db") as connection:
                connection.execute("CREATE TABLE synthetic_marker (id INTEGER PRIMARY KEY)")
        snap="a"*64
        approval={"schema":"tsr-worker-admission-v1","provider":"sqlite","verdict":"verified",
            "dataRoot":str(data),"repositoryRoot":str(repo),"snapshotSha256":snap,
            "sandboxHelper":"/usr/local/libexec/tsr-sandbox","sandboxRunsRoot":"/var/lib/tsr-sandbox/runs"}
        proof={"schema":"tsr-migration-v1","provider":"sqlite","verdict":"verified","snapshotSha256":snap}
        def write(file, value):
            file.write_text(json.dumps(value),encoding="utf-8")
            if os.name=="posix":file.chmod(0o600)
        write(admission,approval); write(ledger,proof)
        def call(label, ok, env_delta=None, command="verify-config"):
            opts=env.copy(); opts.update(env_delta or {})
            dbfile=data/"contest.db"
            digest=sha256(dbfile.read_bytes()).digest()
            child=subprocess.run([win,worker,command],env=opts,cwd=root,capture_output=True,text=True,encoding="utf-8",timeout=20)
            assert (child.returncode==0)==ok,(label,child.returncode,child.stdout,child.stderr)
            if ok:
                assert "worker=not-started" in child.stdout,(label,child.stdout)
            assert sha256(dbfile.read_bytes()).digest()==digest and not (data/"worker.lock").exists(),label
            assert not any((data/"matches").iterdir()) and not any((data/"submissions").iterdir()),label
            print("PASS",label)
        call("valid SQLite gate, no DB or Worker started", True)
        call("SQLite schema read-only check", bool(args.baseline_platform), command="verify-database")
        call("missing owner admission", False, {"TSR_WORKER_ADMISSION":str(root/"absent.json")})
        call("absolute path required", False, {"TSR_DATA":"instance/data"})
        call("different sandbox helper denied", False, {"TSR_SANDBOX_HELPER":"/example/unapproved"})
        write(ledger,{**proof,"verdict":"fixture"});call("fixture ledger cannot authorize Worker", False)
        write(ledger,{**proof,"snapshotSha256":"b"*64});call("snapshot binding mismatch denied",False)
        write(ledger,proof);write(admission,{**approval,"repositoryRoot":str(root/"other")})
        call("repository binding mismatch denied",False)
        write(admission,{**approval,"sandboxRunsRoot":"/example/shared"});call("sandbox root binding mismatch denied",False)
        write(admission,approval)
        changed=repo/FIXTURES[1]
        original=changed.read_bytes()
        changed.write_bytes(original+b" ")
        call("changed rules/map rejected",False)
        changed.write_bytes(original)
        pg={"TSR_POSTGRES":"Host=127.0.0.1;Port=65432;Database=tsr_r4_fixture_not_opened"}
        call("provider mismatch denied without connection",False,pg)
        write(admission,{**approval,"provider":"postgresql"})
        call("PG config approved for verification only; marker not checked",True,pg)
        print("WORKER_SYNTHETIC_ADMISSION_TESTS_PASS")

if __name__=="__main__":
    main()
