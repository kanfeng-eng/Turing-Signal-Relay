#!/usr/bin/env python3
"""No AI processes: generate a fixture, verify it, and compare verified tick streams."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("runner", type=Path)
    parser.add_argument("--dotnet", type=Path, required=True)
    parser.add_argument("--r3-synthetic-replay", type=Path,
                        help="Optional replay produced by the R3 full-check synthetic-only command")
    opts = parser.parse_args()
    runner=opts.runner.resolve(strict=True)
    dotnet=opts.dotnet.resolve(strict=True)
    env={k:v for k,v in os.environ.items() if not k.lower().startswith(("tsr_","aspnetcore_"))}
    with tempfile.TemporaryDirectory(prefix="relay-runner-check-",dir=HERE) as tmp:
        target=Path(tmp)
        def invoke(command, status, needle):
            task=subprocess.run([dotnet,runner,*command],cwd=target,env=env,capture_output=True,
                                encoding="utf-8",timeout=180)
            assert task.returncode==status and needle in (task.stdout+task.stderr),(task.returncode,task.stdout,task.stderr)
            print(needle,flush=True)
        output=target/"fixture"
        invoke(["full-check",ROOT,output],0,"RELAY_SCENARIO_PASSED ticks=9000")
        replay=output/"relay.replay.json"
        initial=sha256(replay.read_bytes()).digest()
        result=target/"verified.json"
        invoke(["verify",replay,result],0,"RELAY_REPLAY_VERIFIED")
        assert result.read_bytes()==(output/"relay.result.json").read_bytes()
        if opts.r3_synthetic_replay:
            source=opts.r3_synthetic_replay.resolve(strict=True)
            invoke(["compare",source,replay],0,"RELAY_REPLAY_COMPATIBLE ticks=9000")
        else:
            source=target/"copy.json";shutil.copyfile(replay,source)
            invoke(["compare",source,replay],0,"RELAY_REPLAY_COMPATIBLE ticks=9000")
        data=json.loads(replay.read_bytes())
        data["frames"][26]["stateHash"]="0"*64
        mismatch=target/"invalid.json"
        mismatch.write_text(json.dumps(data),encoding="utf-8")
        invoke(["compare",replay,mismatch],1,"Replay state digest mismatch at tick 27")
        assert sha256(replay.read_bytes()).digest()==initial
        print("RELAY_RUNNER_SYNTHETIC_TESTS_PASS")

if __name__=="__main__":
    main()
