"""Build R4 source with checked-in dependency locks. No service, migration or deployment."""
import argparse, os, shutil, subprocess, sys
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
def run(*args):
    print("Building:",args[1:4],flush=True)
    subprocess.run(args,cwd=ROOT,check=True)
def main():
    p=argparse.ArgumentParser()
    p.add_argument("--sdk",default="dotnet",help="path to .NET SDK host")
    p.add_argument("--nuget-source",help="internal or offline feed, if configured")
    p.add_argument("--dotnet-only",action="store_true",help="skip Node dependency installation and build")
    p.add_argument("--installed-web",action="store_true",help="use already installed, matching node_modules")
    a=p.parse_args()
    sdk=shutil.which(a.sdk)
    if not sdk:raise SystemExit("dotnet SDK not found")
    for project,artifacts in [
        ("tools/migrate/Migrate.csproj",None),("apps/api/Platform.csproj",None),
        ("apps/worker/Worker.csproj",None),("tools/RelayRunner/RelayRunner.csproj",None),
        ("tests/acceptance/LegacyFixture/LegacyFixture.csproj","tests/acceptance/.artifacts"),
        ("tests/migration/ContactProbe/ContactProbe.csproj","tests/migration/.build"),
        ("tests/worker/QueueProof/QueueProof.csproj","tests/worker/.build"),
        ("tests/adjudication/SeriesProof/SeriesProof.csproj","tests/adjudication/.build"),
        ("tests/engine-next/RunnerNext.csproj",None),
        ("tests/seq82/Seq82.csproj",None),
        ("tests/migration/variants/Variants.csproj",None)]:
        args=["build",project,"-c","Release","-p:RestoreLockedMode=true","-v","minimal"]
        if artifacts:args+=["--artifacts-path",artifacts]
        if a.nuget_source:args+=["--source",a.nuget_source]
        run(sdk,*args)
    run(sys.executable,"-B","tests/contracts/verify_baseline.py","--api-root","apps/api")
    run(sys.executable,"-B","tests/engine-next/verify_independence.py","--dotnet",sdk)
    run(sys.executable,"-B","tests/contracts/check_m1_openapi.py")
    run(sys.executable,"-B","tools/package-downloads.py")
    if not a.dotnet_only:
        npm=shutil.which("npm.cmd" if os.name=="nt" else "npm")
        if not npm: raise SystemExit("npm not found")
        if not a.installed_web:
            run(npm,"--prefix","apps/web","ci","--ignore-scripts","--no-fund")
        run(npm,"--prefix","apps/web","run","build")
if __name__=="__main__":main()
