#!/usr/bin/env python3
"""Read-only M3 Worker lab preflight. Never launches sudo, nsjail, Worker, or AI."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import stat
import subprocess

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
RUNTIME = re.compile(r"^Microsoft\.(?:NETCore|AspNetCore)\.App 10\.0\.(\d+)(?: |$)")
HELPER = Path("/usr/local/libexec/tsr-sandbox")
TOOLS = Path("/opt/tsr/sandbox")
CGROUP = Path("/sys/fs/cgroup/tsr")
RUNS = Path("/var/lib/tsr-sandbox/runs")
LOCK = RUNS.parent / "worker-r4.lock"

def file_hash(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()

def shared_code_matches(installed, source):
    try:
        st = installed.lstat()
        # Maintained sandbox code and policy must not be modifiable by the worker.
        return (stat.S_ISREG(st.st_mode) and st.st_uid == 0 and not st.st_mode & (stat.S_IWGRP | stat.S_IWOTH)
                and installed.resolve() == installed and file_hash(installed) == file_hash(source))
    except OSError:
        return False

def sdk_matches(installed, source):
    try:
        def hashes(root):
            if not root.is_dir() or root.resolve() != root:
                raise ValueError("missing or redirected SDK directory")
            files = {}
            for p in root.rglob("*"):
                if p.is_symlink():
                    raise ValueError("redirected SDK file")
                if p.is_file():
                    files[p.relative_to(root).as_posix()] = file_hash(p)
            return files
        expected = hashes(source)
        return bool(expected) and hashes(installed) == expected
    except (OSError, ValueError):
        return False

def private_directory(path, *, root_owned, group_write=False):
    """Conservative lab gate. Named ACLs require a separate audited deployment plan."""
    try:
        meta=path.lstat()
        allowed=not meta.st_mode & (stat.S_IROTH | stat.S_IWOTH | stat.S_IXOTH)
        allowed=allowed and (group_write or not meta.st_mode & stat.S_IWGRP)
        acl={"system.posix_acl_access","system.posix_acl_default"} & set(os.listxattr(path))
        return (stat.S_ISDIR(meta.st_mode) and path.resolve()==path and allowed and not acl
                and (not root_owned or meta.st_uid==0))
    except OSError:
        return False

def check(runtime, nsjail_digest, data):
    checks = {}
    checks["linux_x86_64"] = platform.system() == "Linux" and platform.machine() == "x86_64"
    if not checks["linux_x86_64"]:
        return checks
    checks["non_root_service_identity"] = os.geteuid() != 0
    checks["root_owned_helper_matches_reference"] = shared_code_matches(
        HELPER, ROOT/"ops/r3-reference/sandbox/tsr-sandbox.py")
    checks["seccomp_policies_match_reference"] = all(shared_code_matches(TOOLS/name,
        ROOT/"ops/r3-reference/sandbox"/name) for name in ("compile.policy", "run.policy"))
    checks["sandbox_binary_and_run_files_private"] = all(
        private_directory(RUNS.parent/name,root_owned=True) for name in ("submissions","runs","work","compiling","compile-locks"))
    checks["lab_data_not_open_to_ordinary_accounts"] = all(
        private_directory(path,root_owned=False,group_write=True) for path in (data,data/"matches",data/"submissions"))
    checks["installed_frozen_sdk_matches"] = sdk_matches(TOOLS/"sdk", ROOT/"sdk/cpp")
    try:
        p=TOOLS/"nsjail"
        checks["approved_nsjail_digest"] = (p.is_file() and not p.is_symlink() and p.stat().st_uid == 0
            and not p.stat().st_mode & (stat.S_IWGRP | stat.S_IWOTH)
            and os.access(p, os.X_OK) and file_hash(p) == nsjail_digest)
    except OSError:
        checks["approved_nsjail_digest"] = False
    checks["compiler_gxx13_and_noninteractive_sudo_present"] = all(
        os.access(path, os.X_OK) for path in ("/usr/bin/g++-13", "/usr/bin/sudo"))
    try:
        mountinfo = Path("/proc/self/mountinfo").read_text(encoding="utf-8")
        modes = (CGROUP/"cgroup.subtree_control").read_text(encoding="ascii").split()
        controllers = (CGROUP/"cgroup.controllers").read_text(encoding="ascii").split()
        checks["cgroup_v2_cpu_memory_pids"] = (" - cgroup2 " in mountinfo and
            {"cpu","memory","pids"} <= set(modes) & set(controllers))
    except OSError:
        checks["cgroup_v2_cpu_memory_pids"] = False
    try:
        checks["dedicated_runs_and_preprovisioned_lock"] = (RUNS.is_dir() and RUNS.resolve() == RUNS
            and LOCK.is_file() and LOCK.resolve() == LOCK and not LOCK.stat().st_mode & stat.S_IWOTH
            and os.access(LOCK, os.R_OK | os.W_OK))
    except OSError:
        checks["dedicated_runs_and_preprovisioned_lock"] = False
    # The caller supplies the already-installed, approved dotnet executable.
    if runtime.is_file() and runtime.is_absolute() and os.access(runtime, os.X_OK):
        try:
            child=subprocess.run([runtime,"--list-runtimes"],capture_output=True,text=True,timeout=8,check=False)
            names={line.split()[0] for line in child.stdout.splitlines()
                   if (match:=RUNTIME.match(line)) and int(match[1]) >= 16}
            checks["patched_runtime10"] = child.returncode==0 and \
                {"Microsoft.NETCore.App","Microsoft.AspNetCore.App"} <= names
        except (OSError, subprocess.TimeoutExpired):
            checks["patched_runtime10"] = False
    else: checks["patched_runtime10"] = False
    return checks

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--runtime",required=True,type=Path,help="Already audited absolute .NET executable")
    parser.add_argument("--nsjail-sha256",required=True,help="SHA256 of the lab operator's audited nsjail binary")
    parser.add_argument("--data",required=True,type=Path,help="Disposable lab data root; never production")
    args=parser.parse_args()
    if not args.data.is_absolute():
        parser.error("use an explicit disposable lab data directory")
    if not re.fullmatch("[0-9a-f]{64}",args.nsjail_sha256):
        parser.error("an exact audited nsjail SHA256 is required")
    checks=check(args.runtime,args.nsjail_sha256,args.data)
    ready=all(checks.values())
    print(json.dumps({"stage":"prerequisites-only","ready":ready,"checks":checks,"workerStarted":False},
                     ensure_ascii=False,indent=2))
    # Passing here neither proves delegated writes/sudo nor authorizes starting Worker.
    return 0 if ready else 3

if __name__=="__main__": raise SystemExit(main())
