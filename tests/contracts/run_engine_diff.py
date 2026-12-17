#!/usr/bin/env python3
"""Build independent R3 and R4 RelayRunners; compare trusted synthetic samples and cross-replay each."""
from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from datetime import datetime, timezone

import verify_baseline as c

BASE_RUNNER = "tools/RelayRunner/RelayRunner.csproj"
FROZEN_PROJECT = "engine/Frozen.csproj"
BANNERS = {
    "check": ("RELAY_PROTOCOL_FIXTURES_PASSED", "RELAY_SCENARIO_PASSED"),
    "full-check": ("FULL_RULE_CHECKS_PASSED", "PARAMETER_REPLAY_CHECKS_PASSED", "DUEL_CHECKS_PASSED",
                   "FRONTLINE_CHECKS_PASSED", "RELAY_SCENARIO_PASSED"),
}
COMMON = {"initial.frame.red.json", "initial.snapshot.json", "relay.replay.json", "relay.result.json"}
OUTPUT = {
    "check": COMMON,
    "full-check": COMMON | {"duel-attack.replay.json", "duel-defense.replay.json", "frontline-idle.replay.json"},
}


def execute(args, *, log, cwd, env, expect_failure=False):
    out = subprocess.run(args, cwd=cwd, env=env, capture_output=True, timeout=240)
    result = (out.stdout + b"\n" + out.stderr).decode("utf-8", errors="replace")
    log.write_text(result, encoding="utf-8", newline="\n")
    if expect_failure:
        c.need(out.returncode != 0, f"unexpected success: {log.name}")
        return result
    c.need(out.returncode == 0, f"exit {out.returncode}: {log.name}\n{result[-3500:]}")
    return result


def copy_one(original: Path, stage: Path, name: str, *, allow=None):
    source = c.path_inside(original, name)
    dest = c.path_inside(stage, name)
    c.need(source.is_file(), f"missing input {name}")
    if allow is not None:
        c.need(c.fingerprint(source) == allow, f"untrusted input {name}")
    dest.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, dest)
    c.need(c.fingerprint(source) == c.fingerprint(dest), f"file changed during snapshot: {name}")


def sdk_binary(command: str) -> str:
    found = shutil.which(command)
    c.need(found is not None, f".NET binary not found: {Path(command).name}")
    return str(Path(found).resolve())


def build(sdk: str, stage: Path, artifacts: Path, env, config: Path, log: Path) -> Path:
    # No packages are needed by the engine/runner. Config clears all NuGet feeds, so there
    # can be no remote dependency lookup or restore from the user's configured feeds.
    execute([sdk, "build", str(stage / BASE_RUNNER), "-c", "Release", "--disable-build-servers",
             "--output", str(artifacts), "-p:RestoreConfigFile=" + str(config)],
            log=log, cwd=stage, env=env)
    assembly = artifacts / "RelayRunner.dll"
    c.need(assembly.is_file(), f"{log.name}: runner assembly not built")
    return assembly


def first_difference(old, new, position="$"):
    # JSON should be byte-for-byte equal. If not, tell the reviewer the first changed path.
    if type(old) != type(new):
        return position + " (type changed)"
    if isinstance(old, dict):
        if set(old) != set(new):
            return position + " (keys changed)"
        for k in old:
            d = first_difference(old[k], new[k], position + "." + k)
            if d:
                return d
    elif isinstance(old, list):
        if len(old) != len(new):
            return position + " (length changed)"
        for i, (a, b) in enumerate(zip(old, new)):
            d = first_difference(a, b, f"{position}[{i}]")
            if d:
                return d
    elif old != new:
        return position + " (value changed)"
    return None


def exact(old: Path, new: Path, context: str):
    a, b = c.fingerprint(old), c.fingerprint(new)
    if a != b:
        d = first_difference(json.loads(old.read_bytes()), json.loads(new.read_bytes()))
        raise c.ContractError(f"byte mismatch {context}: {d or '$ (encoding or object property order changed)'}")
    return a


def snapshots(out: Path, baseline: Path, r4: Path, frozen: dict, oracle: dict):
    paths = {side: out / side for side in ("r3", "r4")}
    for version, stage in paths.items():
        stage.mkdir(exist_ok=False)
        origin = baseline if version == "r3" else r4
        for name, digest in frozen["engine"].items():
            name = name if version == "r3" else c.r4_engine_name(name)
            copy_one(origin, stage, name, allow=digest)
        for name, digest in frozen["fixtures"].items():
            copy_one(origin, stage, name, allow=digest)
        if version == "r3":
            for name, digest in oracle["runner"].items():
                copy_one(origin, stage, name, allow=digest)
        else:
            src = c.path_inside(origin, "tools/RelayRunner")
            for artifact in c.code_files(src):
                copy_one(origin, stage, artifact.relative_to(origin).as_posix())
            for name in (BASE_RUNNER, FROZEN_PROJECT):
                copy_one(origin, stage, name)
            expected = set(map(c.r4_engine_name, frozen["engine"]))
            actual = c.compile_items(stage / FROZEN_PROJECT, stage)
            c.need(actual == expected, "R4 staged project compiles a different source closure")
            proj = c.ET.parse(stage / BASE_RUNNER)
            refs = [e.get("Include") for e in proj.iter("ProjectReference")]
            c.need(len(refs) == 1 and refs[0] and (stage / BASE_RUNNER).parent.joinpath(refs[0]).resolve()
                   == (stage / FROZEN_PROJECT).resolve(),
                   "R4 Runner must reference the frozen engine project")
    return paths


def run(args):
    baseline = args.baseline_root.resolve()
    r4 = args.r4.resolve()
    manifest = json.loads(c.slurp(c.MANIFEST))
    c.need(manifest["r3_source_commit"] == c.SOURCE_COMMIT, "manifest not pinned to the known R3 source")
    c.source_origin(baseline, manifest)
    sdk, runtime = sdk_binary(args.dotnet), sdk_binary(args.runtime_dotnet or args.dotnet)

    workparent = c.path_inside(c.PROJECT, "tests/contracts/.runs")
    workparent.mkdir(exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="engine-diff-", dir=workparent)).resolve()
    c.need(work.is_relative_to(workparent), "unexpected diff result directory")
    signs = work / "logs"
    signs.mkdir()
    env = os.environ.copy()
    for key in ("DOTNET_STARTUP_HOOKS", "DOTNET_ADDITIONAL_DEPS", "MSBuildSDKsPath", "MSBUILD_EXE_PATH"):
        env.pop(key, None)
    env.update({"DOTNET_CLI_HOME": str(work / "dotnet-home"), "DOTNET_CLI_TELEMETRY_OPTOUT": "1",
                "DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE": "true", "DOTNET_GENERATE_ASPNET_CERTIFICATE": "false",
                "DOTNET_NOLOGO": "1", "DOTNET_SKIP_FIRST_TIME_EXPERIENCE": "1",
                "NUGET_PACKAGES": str(work / "nuget-cache")})
    config = work / "NuGet.Config"
    config.write_text("<configuration><packageSources><clear /></packageSources></configuration>\n", encoding="utf-8")
    summaries = {}
    counts = CounterValues()
    report = {"started_utc": datetime.now(timezone.utc).isoformat(), "r3": c.SOURCE_COMMIT,
              "status": "FAIL", "evidence": summaries}
    try:
        paths = snapshots(work, baseline, r4, manifest["frozen"], manifest["oracle_only"])
        report["build_sdk"] = execute([sdk, "--version"], log=signs / "sdk.txt", cwd=work, env=env).strip()
        report["runtime"] = execute([runtime, "--list-runtimes"], log=signs / "runtime.txt",
                                    cwd=work, env=env).strip().splitlines()
        # Avoid machine install paths in the portable summary.
        report["runtime"] = [line.split(" [", 1)[0] for line in report["runtime"] if " [" in line]
        built = {
            side: build(sdk, stage, work / f"{side}-bin", env, config, signs / f"build-{side}.txt")
            for side, stage in paths.items()
        }
        for mode in BANNERS:
            results = {}
            for side, stage in paths.items():
                target = work / f"{mode}-{side}"
                msg = execute([runtime, str(built[side]), mode, str(stage), str(target)],
                              log=signs / f"{mode}-{side}.txt", cwd=work, env=env)
                for item in BANNERS[mode]:
                    c.need(item in msg, f"{mode} {side} omitted required check {item}")
                actual_files = {f.name for f in target.iterdir() if f.is_file()}
                c.need(actual_files == OUTPUT[mode], f"{mode} {side} artifact set changed")
                results[side] = target

            items = {}
            for name in sorted(OUTPUT[mode]):
                first, second = results["r3"] / name, results["r4"] / name
                item = exact(first, second, f"{mode}/{name}")
                counts.artifacts += 1
                if name.endswith(".replay.json"):
                    replay = json.loads(first.read_bytes())
                    frames = replay.get("frames")
                    c.need(isinstance(frames, list) and frames and all(
                        f["tick"] == i + 1 and f["stateHash"] for i, f in enumerate(frames)
                    ), f"missing or out-of-order frame hashes in {mode}/{name}")
                    item.update({"frames": len(frames), "initial_state_hash": replay["initialStateHash"],
                                 "final_state_hash": frames[-1]["stateHash"]})
                    counts.frames += len(frames)
                    # Validate each untrusted-looking input in the opposite runner using the same
                    # public CLI a local judge uses. No AI binaries are executed in this gate.
                    cross = {}
                    for side, source in (("r3", second), ("r4", first)):
                        prefix = f"verify-{mode}-{name[:-5]}-{side}"
                        output = work / f"{prefix}.json"
                        value = execute([runtime, str(built[side]), "verify", str(source), str(output)],
                                        log=signs / f"{prefix}.txt", cwd=work, env=env)
                        c.need("RELAY_REPLAY_VERIFIED " + item["final_state_hash"] in value, f"{prefix} final hash changed")
                        cross[side] = output
                    item["cross_verified_result"] = exact(cross["r3"], cross["r4"], mode + "/cross/" + name)
                    counts.cross_checks += 2
                items[name] = item
            summaries[mode] = items

        broken = json.loads((work / "full-check-r3" / "frontline-idle.replay.json").read_bytes())
        altered = broken["frames"][len(broken["frames"]) // 2]
        altered["stateHash"] = "0" * len(altered["stateHash"])
        bad_replay = work / "tampered-synthetic.json"
        bad_replay.write_text(json.dumps(broken, ensure_ascii=True), encoding="utf-8")
        for side in built:
            deliver = work / f"tamper-{side}-result.json"
            result = execute([runtime, str(built[side]), "verify", str(bad_replay), str(deliver)],
                             log=signs / f"tamper-{side}.txt", cwd=work, env=env, expect_failure=True)
            c.need("digest mismatch at tick " + str(altered["tick"]) in result and not deliver.exists(),
                   f"{side} did not reject the altered synthetic tick for the expected reason")

        report.update({"status": "PASS", "identical_artifacts": counts.artifacts,
                       "per_tick_hashes_compared": counts.frames, "opposite_runner_checks": counts.cross_checks,
                       "tamper_rejected_by_both_at_tick": altered["tick"]})
        print(f"R3_R4_ENGINE_DIFF_PASS files={counts.artifacts} frame_hashes={counts.frames} "
              f"cross_replays={counts.cross_checks} tamper_tick={altered['tick']}")
        print("Not part of this gate: real contestant AIs, process-limit/sandbox parity, HTTP, Unity rendering or live cutover.")
    except Exception as error:
        report["error"] = str(error)[-4000:]
        raise
    finally:
        summary = work / "summary.json"
        summary.write_text(json.dumps(report, indent=2, ensure_ascii=True) + "\n", encoding="utf-8", newline="\n")
        print("Report:", summary.relative_to(c.PROJECT).as_posix())


class CounterValues:
    def __init__(self) -> None:
        self.artifacts, self.frames, self.cross_checks = 0, 0, 0


def main() -> int:
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--baseline-root", type=Path, required=True)
    p.add_argument("--r4", type=Path, default=c.PROJECT)
    p.add_argument("--dotnet", default="dotnet", help="local .NET 10 SDK executable")
    p.add_argument("--runtime-dotnet", help="optional selected .NET 10 runtime executable for verification")
    args = p.parse_args()
    try:
        run(args)
        return 0
    except (c.ContractError, ValueError, OSError, subprocess.SubprocessError) as error:
        print("R3_R4_ENGINE_DIFF_FAIL: " + str(error), file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
