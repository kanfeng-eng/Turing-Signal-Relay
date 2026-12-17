#!/usr/bin/env python3
"""Exercise real R4 claims and restart recovery in disposable processes, without Worker serve or a sandbox."""
import argparse
import contextlib
from hashlib import sha256
import http.cookiejar
import json
from pathlib import Path
import shutil
import sqlite3
import subprocess
import sys
import tempfile
import time
from urllib.error import HTTPError, URLError
from urllib.request import build_opener, Request, HTTPCookieProcessor, ProxyHandler

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tests/migration"))
from roundtrip import clean_env, free_port, local_pg, NO_WIN, run

UNSEALED = "crash-unsealed-fixture"
PUBLISHED = "crash-published-fixture"
FUTURE = "crash-future-fixture"
FIXTURE_Dll = ROOT / "tests/acceptance/.artifacts/bin/LegacyFixture/release/LegacyFixture.dll"
QUEUE_DLL = ROOT / "tests/worker/.build/bin/QueueProof/release/QueueProof.dll"
API_DLL = ROOT / "apps/api/bin/Release/net10.0/Platform.dll"
WORKER_DLL = ROOT / "apps/worker/bin/Release/net10.0/Worker.dll"
MIGRATE_DLL = ROOT / "tools/migrate/bin/Release/net10.0/Migrate.dll"
FIXTURE_PASS = "Synthetic_R4!NotARealPassword_2026"


def need(condition, message):
    if not condition:
        raise AssertionError(message)


def pass_check(condition, message):
    need(condition, message)
    print("PASS:", message, flush=True)


def stop_own_process(process, *, abrupt=False):
    if process.poll() is None:
        (process.kill if abrupt else process.terminate)()
        try:
            process.wait(timeout=12)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait(timeout=12)


@contextlib.contextmanager
def hold_after_claim(argv, env, cwd, phase, tag):
    logfile = cwd / f"{phase}.log"
    with logfile.open("wb") as handle:
        process = subprocess.Popen([str(arg) for arg in argv], env=env, cwd=cwd, stdout=handle,
                                   stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL, creationflags=NO_WIN)
        try:
            deadline = time.monotonic() + 25
            while not tag in logfile.read_text(encoding="utf-8", errors="replace"):
                need(process.poll() is None, "Fixture owner exited: " + logfile.read_text(encoding="utf-8", errors="replace")[-1200:])
                need(time.monotonic() < deadline, "Timed out waiting for exact fixture phase.")
                time.sleep(.1)
            yield process
            need(process.poll() is None, "Fixture owner expired before the test killed it.")
            process.kill()
            pass_check(process.wait(timeout=12) != 0, f"{phase}: real test child forcibly terminated, no normal cleanup")
        finally:
            stop_own_process(process, abrupt=True)


def client(base):
    agent = build_opener(ProxyHandler({}), HTTPCookieProcessor(http.cookiejar.CookieJar()))

    def call(path, expect=None, **kwargs):
        headers = {}
        body = kwargs.get("body")
        if body is not None:
            headers["Content-Type"] = "application/json"
        if kwargs.get("csrf"):
            headers["X-CSRF-TOKEN"] = kwargs["csrf"]
        req = Request(base + path, headers=headers, data=None if body is None else json.dumps(body).encode())
        try:
            response = agent.open(req, timeout=12)
        except HTTPError as e:
            response = e
        with response:
            if expect is not None:
                need(response.status == expect, f"{path}: expected {expect}, got {response.status}")
            return response.status, response.read()
    return call


@contextlib.contextmanager
def platform(rt, env, work, data):
    base = f"http://127.0.0.1:{free_port()}"
    scoped = dict(env, TSR_DATA=str(data), TSR_REPOSITORY=str(ROOT),
                  ASPNETCORE_URLS=base, Logging__LogLevel__Default="Warning")
    # The platform uses an empty scratch-only key ring. No forwarded headers,
    # network proxy, live cookie, existing DB config or real submission is used.
    with (work / "loopback.log").open("wb") as log:
        process = subprocess.Popen([str(rt), str(API_DLL)], env=scoped, cwd=ROOT / "apps/api",
                                   stdout=log, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL, creationflags=NO_WIN)
        try:
            anon = client(base)
            deadline = time.monotonic() + 30
            while True:
                need(process.poll() is None, "R4 loopback Platform stopped.")
                need(time.monotonic() < deadline, "R4 loopback Platform did not start.")
                try:
                    if anon("/health", 200)[0] == 200:
                        break
                except URLError:
                    time.sleep(.2)
            yield base, anon
        finally:
            stop_own_process(process)


def login(base, name):
    call = client(base)
    csrf = json.loads(call("/api/session/csrf", 200)[1])["token"]
    result = json.loads(call("/api/session/login", 200,
                            body={"username": name, "password": FIXTURE_PASS}, csrf=csrf)[1])
    need(result["username"] == name, "Unexpected fixture identity.")
    return call


def sqlite_rows(database):
    with contextlib.closing(sqlite3.connect(database.as_uri() + "?mode=ro", uri=True)) as c:
        return {
            table: c.execute(f"SELECT * FROM {table} ORDER BY Id" if table != "Artifacts"
                             else "SELECT * FROM Artifacts ORDER BY MatchId, Name").fetchall()
            for table in ("Matches", "Artifacts", "Submissions")
        }


def verify_cli(rt, env, work):
    # Positive CLI checks on a separately generated EMPTY database using the
    # normal strict inspect/import/verify. No fixtures are relabeled verified.
    src = work / "strict-empty"
    source_data, source_sandbox = src / "data", src / "sandbox"
    (source_sandbox / "submissions").mkdir(parents=True)
    scoped = dict(env, TSR_DATA=str(source_data), TSR_REPOSITORY=str(ROOT))
    need("CONTEST_DATABASE_MIGRATED" in run([rt, API_DLL, "migrate"], env=scoped, cwd=work), "Empty schema generation failed.")
    empty = source_data / "contest.db"
    before_src = sha256(empty.read_bytes()).digest()

    opts = ["--source", source_data, "--sandbox", source_sandbox]
    inspect = json.loads(run([rt, MIGRATE_DLL, "inspect", *opts], env=env, cwd=work))
    digest = inspect["snapshotSha256"]
    need(inspect["ok"] and not inspect["fixture"] and all(n == 0 for n in inspect["sourceSummary"]["tables"].values()),
         "Read-only CLI proof requires a genuinely empty schema and a strict snapshot.")
    target = work / "strict-verified"
    target_args = [*opts, "--dest", target, "--expect-sha256", digest]
    need(json.loads(run([rt, MIGRATE_DLL, "import", *target_args], env=env, cwd=work))["ok"], "Strict import failed.")
    need(json.loads(run([rt, MIGRATE_DLL, "verify", *target_args], env=env, cwd=work))["result"] == "identical",
         "Strict verify did not prove identity.")
    data = target / "data"
    repo = work / "strict-runtime-inputs"
    for name in ("fixtures/protocol/relay-full-config.json", "fixtures/world/map-v1.json"):
        dst = repo / name
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / name, dst)
    for name in ("submissions", "matches"):
        (data / name).mkdir(exist_ok=True)
    admission = work / "read-only-operator.json"
    admission.write_text(json.dumps({"schema": "tsr-worker-admission-v1", "provider": "sqlite", "verdict": "verified",
        "snapshotSha256": digest, "dataRoot": str(data), "repositoryRoot": str(repo),
        "sandboxHelper": "/usr/local/libexec/tsr-sandbox", "sandboxRunsRoot": "/var/lib/tsr-sandbox/runs"}), encoding="utf-8")
    admission.chmod(0o600)
    (target / "migration-ledger.json").chmod(0o600)
    readonly = dict(env, TSR_DATA=str(data), TSR_REPOSITORY=str(repo), TSR_WORKER_ADMISSION=str(admission))
    files = lambda: {p.relative_to(target).as_posix(): sha256(p.read_bytes()).hexdigest()
                     for p in target.rglob("*") if p.is_file()}
    before_dst = files()
    pass_check("WORKER_ADMISSION_VALIDATED provider=sqlite database=not-checked worker=not-started" in
               run([rt, WORKER_DLL, "verify-config"], env=readonly, cwd=work), "exact verify-config on strict empty snapshot")
    pass_check("WORKER_DATABASE_VERIFIED worker=not-started" in
               run([rt, WORKER_DLL, "verify-database"], env=readonly, cwd=work), "exact verify-database on strict empty snapshot")
    pass_check(before_src == sha256(empty.read_bytes()).digest() and before_dst == files() and not (data / "worker.lock").exists(),
               "CLI left source, target files, lock and tables byte-identical")


def exercise(rt, work, env, pg_bin):
    legacy, out = work / "legacy", work / "r4"
    source = run([rt, FIXTURE_Dll, legacy, ROOT / "fixtures"], env=env, cwd=work)
    meta = json.loads((legacy / "fixture.json").read_text(encoding="utf-8"))
    need("R3_FIXTURE_CREATED" in source and meta.get("fakeFixture") is True, "A fresh synthetic fixture is required.")
    issues = []
    manager = local_pg(pg_bin, work) if pg_bin else contextlib.nullcontext((env, None))
    with manager as (isolated, _):
        flags = ["--postgres"] if pg_bin else []
        migration = json.loads(run([rt, MIGRATE_DLL, "import", "--source", legacy / "data", "--sandbox", legacy / "sandbox",
                                    "--dest", out, "--fixture", *flags], env=isolated, cwd=work))
        need(migration["ok"] and migration["fixture"], "Synthetic migration failed.")
        scoped = dict(isolated)
        if pg_bin:
            scoped["TSR_QUEUE_PROOF_PG"] = scoped["TSR_POSTGRES"]
        data = out / "data"
        prefix = [rt, QUEUE_DLL, legacy, data, *flags, "--crash"]

        def phase(name, expect=None):
            child = subprocess.run([str(x) for x in [*prefix, name]], env=scoped, cwd=work,
                                   capture_output=True, text=True, encoding="utf-8", errors="replace",
                                   timeout=30, creationflags=NO_WIN)
            need(child.returncode == 0, f"Fixture phase {name} failed: {child.stderr[-1200:]}")
            need((expect or f"CRASH_PROOF_PHASE_PASS {name}") in child.stdout, f"Missing fixture phase evidence: {name}")
            print("PASS:", name, flush=True)

        phase("seed")
        with platform(rt, scoped, work, data) as (base, anonymous):
            owner = login(base, meta["a"]["user"])
            peer = login(base, meta["b"]["user"])
            outsider = login(base, meta["c"]["user"])
            judge = login(base, meta["judge"])
            api = "/api/matches/"
            a, b, future = [api + x for x in (UNSEALED, PUBLISHED, FUTURE)]

            def assert_state(who, path, status, attempt):
                details = json.loads(who(path, 200)[1])
                match = details["match"]
                need((match["status"], match["attempts"]) == (status, attempt),
                     f"{status} attempt {attempt}: got {match['status']} / {match['attempts']}")
                if status != "completed":
                    need(details["result"] is None and all(not any(round_[key] for key in
                         ("ownLogUrl", "ownReplayUrl", "viewReplayUrl")) for round_ in details["rounds"]),
                         "Nonterminal detail exposed a result or download link.")
                return details

            assert_state(owner, a, "queued", 0)
            assert_state(judge, future, "queued", 0)
            with hold_after_claim([*prefix, "hold-unsealed"], scoped, work, "unsealed", "CRASH_PROOF_HOLD_UNSEALED") as child:
                assert_state(owner, a, "running", 1)
                if not pg_bin:
                    db = data / "contest.db"
                    initial = sqlite_rows(db)
                    phase("verify-only", "CRASH_PROOF_SQLITE_READ_ONLY_PASS")
                    pass_check(initial == sqlite_rows(db), "active SQLite verification did not alter rows or recover the match")
                phase("contend", "CRASH_PROOF_LIVE_OWNER_BLOCKED")
                if pg_bin:
                    phase("contend-pg", "CRASH_PROOF_LIVE_PG_SESSION_BLOCKED")
                pass_check(child.poll() is None, "active owner and its claim survive contenders/verification")
                assert_state(owner, a, "running", 1)
                outsider(a, 404)
                anonymous(a, 401)
                anonymous(a + "/snapshot?game=2", 401)
                owner(a + "/snapshot?game=2", 401)
                snap = json.loads(judge(a + "/snapshot?game=2", 200)[1])
                pass_check(snap["tick"] == 37 and snap["status"] == "running", "only judge sees the current private staged snapshot")
                owner(a + "/logs/2/download", 404)
                owner(a + "/own-replay/2/download", 404)
            phase("recover-unsealed")
            assert_state(owner, a, "queued", 1)
            judge(a + "/snapshot?game=2", 202)
            phase("retry-unsealed")
            assert_state(owner, a, "running", 2)
            judge(a + "/snapshot?game=2", 202)
            pass_check(True, "old staged snapshot is invisible after recovery and during the new attempt")
            phase("settle-unsealed")
            failed = assert_state(owner, a, "failed", 2)["match"]
            pass_check(bool(failed["diagnostic"]), "bounded failure still has an authorized diagnosis")
            owner(a + "/logs/2/download", 404)

            with hold_after_claim([*prefix, "hold-published"], scoped, work, "published", "CRASH_PROOF_HOLD_PUBLISHED"):
                assert_state(owner, b, "running", 1)
                pass_check(json.loads(judge(b + "/artifacts", 200)[1]) == [], "rename alone does not publish registered artifacts or scores")
                pass_check(json.loads(judge(b + "/snapshot?game=2", 200)[1])["tick"] > 0,
                           "judge live view survives the atomic file move")
                owner(b + "/view-replay/2", 404)
                owner(b + "/own-replay/2/download", 404)
                checks = [(owner, "/logs/2/own"), (owner, "/logs/2/download"), (owner, "/logs/2/1"),
                          (peer, "/logs/2/download"), (judge, "/logs/2/1")]
                for who, suffix in checks:
                    status, _ = who(b + suffix)
                    if status != 404:
                        issues.append(f"running result before registration allowed authorized log route: {suffix} -> {status}")
                if not issues:
                    pass_check(True, "all own/side/download log routes remain closed after rename but before registration")
            phase("recover-published")
            detail = assert_state(owner, b, "completed", 1)
            pass_check(detail["result"]["winnerTeam"] == 0 and detail["rounds"][1]["ownSide"] == 1,
                       "same attempt becomes visible with the exact score and second-round side swap")
            pass_check(b"team=A" in owner(b + "/logs/2/download", 200)[1] and
                       b"team=B" in peer(b + "/logs/2/download", 200)[1],
                       "both designated own logs become visible only for the completed result")
            owner(b + "/logs/2/0", 403)
            outsider(b + "/logs/2/download", 404)
            anonymous(b + "/logs/2/download", 401)
            pass_check(len(json.loads(judge(b + "/artifacts", 200)[1])) == 3, "there is exactly one registered result/replay set")
            assert_state(judge, future, "queued", 0)
            assert_state(owner, api + meta["matchId"], "completed", 1)
            pass_check(True, "unrelated future match and old completed match retain their states")
        if not pg_bin:
            with contextlib.closing(sqlite3.connect((data / "contest.db").as_uri() + "?mode=ro", uri=True)) as c:
                pass_check(c.execute("PRAGMA quick_check").fetchone() == ("ok",) and
                           not c.execute("PRAGMA foreign_key_check").fetchall(), "final SQLite integrity and foreign keys")
    if not pg_bin:
        verify_cli(rt, env, work)
    for issue in issues:
        print("FAIL:", issue, flush=True)
    need(not issues, "Premature log visibility in the real loopback R4 API.")


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--runtime", type=Path, required=True)
    ap.add_argument("--pg-bin", type=Path, help="Optional already-available PG bin for a new disposable loopback cluster")
    args = ap.parse_args()
    rt = args.runtime.resolve(strict=True)
    pg = args.pg_bin.resolve(strict=True) if args.pg_bin else None
    for dll in (FIXTURE_Dll, QUEUE_DLL, API_DLL, WORKER_DLL, MIGRATE_DLL):
        need(dll.resolve(strict=True).is_relative_to(ROOT), "Built test artifact is outside R4.")
    workbase = ROOT / "tests/acceptance/work"
    workbase.mkdir(exist_ok=True)
    need(workbase.resolve(strict=True) == workbase, "Linked work root is not allowed.")
    env = clean_env()
    with tempfile.TemporaryDirectory(prefix="worker-proof-crash-", dir=workbase) as scratch:
        path = Path(scratch).resolve(strict=True)
        need(path.parent == workbase and path.name.startswith("worker-proof-crash-"), "Invalid synthetic root.")
        exercise(rt, path, env, pg)
    print("R4_WORKER_PROCESS_RECOVERY_PASS", "postgresql" if pg else "sqlite",
          "test child kill only; no host power-loss, Worker serve, or sandbox execution", flush=True)


if __name__ == "__main__":
    main()

