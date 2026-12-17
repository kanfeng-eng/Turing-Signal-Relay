"""Audit effective MSBuild inputs of the *non-authoritative* judge candidate only."""
from pathlib import Path
import argparse
import hashlib
import json
import os
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[2]
DIRECTORIES = ("src/engine-next", "src/engine-candidate", "src/adjudication")

def require(condition, message):
    if not condition:
        raise SystemExit(message)

def audit(sdk):
    host = shutil.which(str(sdk))
    require(host, "A .NET 10 SDK host is required")
    project = ROOT / "src/engine-next/EngineNext.csproj"
    env = {k:v for k,v in os.environ.items() if not k.upper().startswith(
        ("TSR_", "ASPNETCORE_", "DOTNET_STARTUP_HOOKS", "DOTNET_ADDITIONAL_DEPS", "MSBUILDSDKSPATH", "MSBUILD_EXE_PATH"))}
    env.update(DOTNET_NOLOGO="1", DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1", DOTNET_CLI_TELEMETRY_OPTOUT="1",
               DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true")
    result = subprocess.run([host, "msbuild", str(project), "-nologo", "-p:Configuration=Release",
                             "-getItem:Compile,ProjectReference,PackageReference,Reference"],
                            env=env, cwd=ROOT, capture_output=True, check=True, timeout=60)
    items = json.loads(result.stdout.decode("utf-8-sig"))["Items"]
    require(not any(items[k] for k in ("ProjectReference","PackageReference","Reference")),
            "The independent judge cannot reference the platform, frozen engine, or other binaries.")
    inputs = [Path(x["FullPath"]) for x in items["Compile"]]
    expected = {f for name in DIRECTORIES for f in (ROOT/name).glob("*.cs")}
    require(len(inputs) == len(expected) and set(inputs) == expected,
            "Compiler inputs differ from the three approved candidate directories.")
    require(all(any(f.parent == ROOT/name for f in inputs) for name in DIRECTORIES),
            "A candidate source group is missing.")
    by_name = {}
    for file in inputs:
        require(file.resolve(strict=True) == file and not file.is_symlink(), "Refuse aliased candidate inputs.")
        body = file.read_bytes()
        require(b"System.Diagnostics.Process" not in body and b"Process.Start(" not in body,
                "Do not add a direct executable launcher to the candidate.")
        by_name[file.relative_to(ROOT).as_posix()] = hashlib.sha256(body).hexdigest()
    digest = hashlib.sha256(json.dumps(by_name, sort_keys=True, separators=(",",":")).encode()).hexdigest()
    print(f"M4_COMPILE_SCOPE_PASS files={len(inputs)} frozen_source_links=0 project_package_binary_references=0 sha256={digest}")
    return by_name

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet",default="dotnet")
    audit(parser.parse_args().dotnet)
