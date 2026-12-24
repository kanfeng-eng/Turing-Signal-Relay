#!/usr/bin/env python3
"""Regression smoke using only loopback, framework-dependent candidate and a blank DB."""
import argparse
import contextlib
import os
from pathlib import Path
import socket
import sqlite3
import subprocess
import tempfile
import time
import urllib.error
import urllib.request

a = argparse.ArgumentParser(description=__doc__)
a.add_argument("platform_dll", type=Path)
a.add_argument("--dotnet", default="dotnet", help="approved patched runtime executable")
o = a.parse_args()
dll = o.platform_dll.resolve(strict=True)
d = Path(tempfile.mkdtemp(prefix="tsr-generated-smoke-"))
env = {**os.environ, "ASPNETCORE_ENVIRONMENT": "Production", "TSR_DATA": str(d / "db"),
       "TSR_REPOSITORY": str(d), "Rematch__Enabled": "false", "Dossier__Enabled": "false",
       "TrialCatalog__Enabled": "false", "OfficialAi__Enabled": "false"}
# This is a local smoke; don't use any forwarded/proxy service or load production config.
with contextlib.closing(socket.socket()) as s:
    s.bind(("127.0.0.1", 0))
    env["ASPNETCORE_URLS"] = f"http://127.0.0.1:{s.getsockname()[1]}"
for _ in range(2):
    r = subprocess.run([o.dotnet, str(dll), "migrate"], env=env, cwd=d, check=True,
                       capture_output=True, text=True, timeout=30)
    if "CONTEST_DATABASE_MIGRATED" not in r.stdout:
        raise RuntimeError("expected migration marker not returned")
opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))

def status(route):
    try:
        with opener.open(env["ASPNETCORE_URLS"] + route, timeout=2) as r:
            return r.status
    except urllib.error.HTTPError as e:
        return e.code

with (d / "smoke-local.log").open("wb") as log:
    child = subprocess.Popen([o.dotnet, str(dll)], env=env, cwd=d, stdout=log, stderr=log)
    try:
        for _ in range(40):
            try:
                if status("/health") == 200:
                    break
            except OSError:
                pass
            if child.poll() is not None:
                raise RuntimeError("the temporary platform exited unexpectedly")
            time.sleep(0.25)
        else:
            raise RuntimeError("loopback health check failed")
        if status("/api/submissions/activity-heatmap") != 401:
            raise RuntimeError("anonymous activity heatmap was not rejected with 401")
        dbs = list((d / "db").glob("*.db"))
        if len(dbs) != 1:
            raise RuntimeError("expected one synthetic SQLite database")
        with contextlib.closing(sqlite3.connect(dbs[0])) as db:
            if db.execute("PRAGMA quick_check").fetchone() != ("ok",):
                raise RuntimeError("SQLite quick check failed")
            if db.execute("PRAGMA foreign_key_check").fetchall():
                raise RuntimeError("SQLite foreign key check failed")
            count = db.execute(
                "SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId=?",
                ("20261216111000_PilotTeamDossierConsent",),
            ).fetchone()
            if count != (1,):
                raise RuntimeError("dossier migration not applied exactly once")
        print("LOCAL_SYNTHETIC_SMOKE_PASS health=200 private_heatmap=401 migrate_twice=ok SQLite=ok")
    finally:
        child.terminate()
        try:
            child.wait(timeout=10)
        except subprocess.TimeoutExpired:
            child.kill()
            child.wait(timeout=10)
