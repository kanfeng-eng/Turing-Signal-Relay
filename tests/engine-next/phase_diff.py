#!/usr/bin/env python3
"""Audit the independent M4 candidate using only recorded synthetic commands and pinned R3 source."""
from __future__ import annotations

import argparse
import itertools
import json
import os
from pathlib import Path
import runpy
import sys
import tempfile
from types import SimpleNamespace
from xml.sax.saxutils import escape

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(ROOT / "tests" / "contracts"))
gate = SimpleNamespace(**runpy.run_path(str(ROOT / "tests/contracts/run_engine_diff.py")))
CASES = [
    ("plain", 17, 0),
    ("full", 17, 1),
    *(( "frontline", seed, side) for seed in (5, 3, 17, 13) for side in (0, 1)),
    ("duel", 5, 0),
]


def read(p):
    return json.loads(Path(p).read_bytes())


def compare_lines(reference, candidate):
    n = 0
    with reference.open("rb") as old, candidate.open("rb") as new:
        for n, (a, b) in enumerate(itertools.zip_longest(old, new), 1):
            if a != b:
                x, y = json.loads(a) if a is not None else None, json.loads(b) if b is not None else None
                tick = (x or y).get("tick")
                path = gate.first_difference(x, y) or "$ (bytes/property order)"
                return n, tick, path
    return n, None, None


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--baseline-root", type=Path, required=True)
    p.add_argument("--dotnet", type=Path, required=True)
    p.add_argument("--runtime", type=Path, required=True)
    p.add_argument("--boundary-only", action="store_true", help="run only module boundaries, not the full fixed-seed matrix")
    args = p.parse_args()
    source = args.baseline_root.resolve(strict=True)
    sdk, runtime = args.dotnet.resolve(strict=True), args.runtime.resolve(strict=True)
    contract = read(ROOT / "contracts/r3-baseline.json")
    gate.c.need(contract["r3_source_commit"] == gate.c.SOURCE_COMMIT, "not the pinned R3 oracle")
    parent = HERE / ".runs"
    parent.mkdir(exist_ok=True)
    gate.c.need(parent.resolve() == parent and not parent.is_symlink(), "unsafe proof path")
    work = Path(tempfile.mkdtemp(prefix="m4-behavior-", dir=parent))
    report = {"r3": contract["r3_source_commit"], "status": "FAIL", "matrix": [],
              "limits": "No contestant processes, production data, network, Worker, or Unity rendering."}
    print("Evidence:", work.relative_to(ROOT).as_posix(), flush=True)
    try:
        env = {k:v for k,v in os.environ.items() if not k.upper().startswith(
            ("TSR_", "ASPNETCORE_", "DOTNET_STARTUP_HOOKS", "DOTNET_ADDITIONAL_DEPS", "MSBUILDSDKSPATH", "MSBUILD_EXE_PATH"))}
        env.update(DOTNET_CLI_HOME=str(work/"home"), DOTNET_CLI_TELEMETRY_OPTOUT="1",
                   DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true", DOTNET_GENERATE_ASPNET_CERTIFICATE="false",
                   DOTNET_NOLOGO="1", NUGET_PACKAGES=str(work/"nuget"))
        nuget = work / "NuGet.Config"
        nuget.write_text("<configuration><packageSources><clear /></packageSources></configuration>", encoding="utf-8")
        report["templates"] = {name: gate.c.fingerprint(HERE / name) for name in ("M4Trace.cs.txt", "M4Boundary.cs.txt")}
        report["candidate_project"] = gate.c.fingerprint(ROOT / "src/engine-next/EngineNext.csproj")
        report["candidate_sources"] = {
            name: gate.c.fingerprint(ROOT / name)
            for folder in ("src/engine-next", "src/engine-candidate", "src/adjudication")
            for name in (f.relative_to(ROOT).as_posix() for f in sorted((ROOT/folder).glob("*.cs")))
        }

        stages = {side: work / side for side in ("r3", "next")}
        for stage in stages.values():
            stage.mkdir()
        for file, digest in contract["frozen"]["engine"].items():
            gate.copy_one(source, stages["r3"], file, allow=digest)
        for file, digest in contract["frozen"]["fixtures"].items():
            gate.copy_one(source, stages["r3"], file, allow=digest)
            gate.c.need(gate.c.fingerprint(ROOT/file) == digest, "candidate changed input fixture: " + file)
        bins = {}
        for side, stage in stages.items():
            for name in ("M4Trace.cs", "M4Boundary.cs"):
                (stage/name).write_bytes((HERE/(name+".txt")).read_bytes())
            inputs = '<Compile Include="game/Assets/Game/**/*.cs" />' if side == "r3" else (
                '<ProjectReference Include="' + escape(str(ROOT/"src/engine-next/EngineNext.csproj"), {'"': '&quot;'}) + '" />')
            project = stage / "M4Behavior.csproj"
            project.write_text(
                '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
                '<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>'
                '<EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup>'
                '<ItemGroup><Compile Include="M4Trace.cs;M4Boundary.cs" />' + inputs +
                '</ItemGroup></Project>', encoding="utf-8")
            artifacts = work / ("build-" + side)
            gate.execute([str(sdk), "build", str(project), "-c", "Release", "--nologo", "--disable-build-servers",
                          "-p:RestoreConfigFile=" + str(nuget), "--artifacts-path", str(artifacts)],
                         log=work / ("build-" + side + ".txt"), cwd=work, env=env)
            bins[side] = artifacts / "bin/M4Behavior/release/M4Behavior.dll"
            gate.c.need(bins[side].is_file(), "missing built proof: " + side)

        def run(side, mode, args, name):
            gate.execute([str(runtime), str(bins[side]), mode, str(stages["r3"]), *map(str, args)],
                         log=work / (name + "-" + side + ".log"), cwd=work, env=env)

        for side in stages:
            run(side, "boundary", [work / (f"boundary-{side}.jsonl")], "boundary")
        n, _, detail = compare_lines(work/"boundary-r3.jsonl", work/"boundary-next.jsonl")
        gate.c.need(detail is None and n >= 100, f"module boundary mismatch on row {n}: {detail}")
        report["module_boundary_cases"] = n
        print("M4_MODULE_BOUNDARY_PASS rows=" + str(n), flush=True)

        if not args.boundary_only:
            for variant, seed, red_seat in CASES:
                key = f"{variant}-seed{seed}-red{red_seat}"
                orders = work / (key + "-commands.jsonl")
                traces = {side: work/(key+"-"+side+".jsonl") for side in stages}
                results = {side: work/(key+"-"+side+"-result.json") for side in stages}
                run("r3", "trace", (variant, seed, red_seat, "record", orders, traces["r3"], results["r3"], "synthetic"), key)
                run("next", "trace", (variant, seed, red_seat, "replay", orders, traces["next"], results["next"], "synthetic"), key)
                rows, tick, field = compare_lines(traces["r3"], traces["next"])
                if field is not None:
                    if tick is not None:
                        detailed = {side: work / (key + "-" + side + "-detail.jsonl") for side in stages}
                        for side in stages:
                            run(side, "trace", (variant, seed, red_seat, "replay", orders, detailed[side],
                                work / (key + "-" + side + "-detail-result.json"), "synthetic", tick), "first-difference-" + key)
                        _, _, nested = compare_lines(detailed["r3"], detailed["next"])
                        field = nested or field
                    raise ValueError(f"{key}: first difference tick={tick} row={rows} field={field}")
                gate.exact(results["r3"], results["next"], key+" final result")
                summary = read(results["r3"])
                result = summary["result"]
                gate.c.need(rows == result["finalSnapshot"]["tick"] + 1, "output omitted at least one frame")
                gate.c.need(summary["accepted"] > 0 and (variant == "duel" or summary["rejected"] >= 6),
                            "representative commands did not exercise both paths")
                report["matrix"].append({
                    "case": key, "observation_and_state_frames": rows, "accepted": summary["accepted"],
                    "rejected": summary["rejected"], "scores_half_points": result["finalSnapshot"]["scoreHalfPoints"],
                    "state_hash": result["stateHash"], "commands": gate.c.fingerprint(orders),
                    "trace": gate.c.fingerprint(traces["r3"]),
                })
                print(f"M4_RECORDED_INPUT_PASS {key} frames={rows} scores={result['finalSnapshot']['scoreHalfPoints']}", flush=True)
        report["status"] = "PASS"
        report["frames"] = sum(r["observation_and_state_frames"] for r in report["matrix"])
        report["matrix_executed"] = not args.boundary_only
        print(f"M4_BEHAVIOR_PASS boundaries={n} cases={len(report['matrix'])} frames={report['frames']}", flush=True)
    except Exception as exc:
        report["error"] = str(exc)[-5000:]
        raise
    finally:
        (work / "summary.json").write_text(json.dumps(report, indent=2, ensure_ascii=True) + "\n", encoding="utf-8")


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        sys.exit("M4_BEHAVIOR_FAIL: " + str(exc))
