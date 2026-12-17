#!/usr/bin/env python3
"""Compare R3 and EngineNext series judgments on the four fixed seed/swap controls."""
import argparse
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
sys.path.insert(0, str(ROOT / "tests/contracts"))
gate = SimpleNamespace(**runpy.run_path(str(ROOT / "tests/contracts/run_engine_diff.py")))
PROGRAM = """using System.Text.Json;
using TuringSignalRelay;
var json = new JsonSerializerOptions { IncludeFields = true };
RelayGameOutcome Read(string path)
{
    using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
    return new RelayGameOutcome { teamBySide = doc.RootElement.GetProperty("teamBySide").Deserialize<int[]>(json),
        result = doc.RootElement.GetProperty("result").Deserialize<RelayResult>(json) };
}
if (args.Length != 3) throw new ArgumentException("Expected two synthetic result records and an output path.");
var first = Read(args[0]); var second = Read(args[1]);
if (!first.teamBySide.SequenceEqual(new[] { 0, 1 }) || !second.teamBySide.SequenceEqual(new[] { 1, 0 }))
    throw new InvalidDataException("Expected the two legs with opposite team seats.");
var summary = RelaySeries.Aggregate(first, second);
using var output = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write);
JsonSerializer.Serialize(output, new { summary.type, summary.status, summary.decision, summary.seriesRulesVersion,
    summary.decisiveAttackerTeam, summary.winnerTeam, summary.totalScoreHalfPoints, summary.bestGameScoreHalfPoints,
    summary.urgentDeliveredCounts, summary.frontlineCaptures }, json);
"""


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--behavior-run", type=Path, required=True)
    p.add_argument("--dotnet", type=Path, required=True)
    p.add_argument("--runtime", type=Path, required=True)
    a = p.parse_args()
    source = a.behavior_run.resolve(strict=True)
    parent = (HERE/".runs").resolve(strict=True)
    gate.c.need(source.parent == parent and source.name.startswith("m4-behavior-"), "Only a locally produced behavior proof is admissible.")
    summary = json.loads((source/"summary.json").read_bytes())
    gate.c.need(summary["status"] == "PASS" and summary["matrix_executed"], "complete the recorded-input matrix first")
    for name, sig in summary["candidate_sources"].items():
        gate.c.need(gate.c.fingerprint(gate.c.path_inside(ROOT, name)) == sig, "candidate source changed since proof: " + name)
    gate.c.need(gate.c.fingerprint(ROOT/"src/engine-next/EngineNext.csproj") == summary["candidate_project"],
                "candidate project changed since proof")
    original = {
        "r3": source/"build-r3/bin/M4Behavior/release/M4Behavior.dll",
        "next": source/"build-next/bin/EngineNext/release/EngineNext.dll",
    }
    for f in original.values():
        gate.c.need(f.is_file(), "behavior assembly absent: " + f.name)
    work = Path(tempfile.mkdtemp(prefix="m4-series-", dir=parent))
    env = {k:v for k,v in os.environ.items() if not k.upper().startswith(
        ("TSR_", "ASPNETCORE_", "DOTNET_STARTUP_HOOKS", "DOTNET_ADDITIONAL_DEPS", "MSBUILDSDKSPATH", "MSBUILD_EXE_PATH"))}
    env.update(DOTNET_CLI_HOME=str(work/"home"), DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_UI_LANGUAGE="en-US",
               DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true", DOTNET_GENERATE_ASPNET_CERTIFICATE="false",
               DOTNET_NOLOGO="1", NUGET_PACKAGES=str(work/"nuget"))
    config = work/"NuGet.Config"
    config.write_text("<configuration><packageSources><clear /></packageSources></configuration>", encoding="utf-8")
    bins = {}
    for side, dll in original.items():
        stage = work/side
        stage.mkdir()
        (stage/"Program.cs").write_text(PROGRAM, encoding="utf-8")
        project = stage/"M4Pair.csproj"
        project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
            '<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>'
            f'<ItemGroup><Reference Include="{dll.stem}"><HintPath>{escape(str(dll))}</HintPath><Private>true</Private>'
            '</Reference></ItemGroup></Project>', encoding="utf-8")
        target = work/(side+"-bin")
        gate.execute([str(a.dotnet.resolve(strict=True)), "build", str(project), "-c", "Release",
                      "--disable-build-servers", "--nologo", "-o", str(target), "-p:RestoreConfigFile="+str(config)],
                     log=work/(side+"-build.log"), cwd=work, env=env)
        bins[side] = target/"M4Pair.dll"
    outputs = {}
    for seed in (5, 3, 17, 13):
        out = {}
        for side, dll in bins.items():
            source_side = "r3" if side == "r3" else "next"
            first = source/f"frontline-seed{seed}-red0-{source_side}-result.json"
            second = source/f"frontline-seed{seed}-red1-{source_side}-result.json"
            path = work/f"seed{seed}-{side}.json"
            gate.execute([str(a.runtime.resolve(strict=True)), str(dll), str(first), str(second), str(path)],
                         log=work/f"seed{seed}-{side}.log", cwd=work, env=env)
            out[side] = path
        gate.exact(out["r3"], out["next"], "paired series seed " + str(seed))
        outputs[str(seed)] = json.loads(out["r3"].read_bytes())
        print("M4_PAIRED_SERIES_PASS seed=" + str(seed), outputs[str(seed)], flush=True)
    (work/"summary.json").write_text(json.dumps({
        "status": "PASS", "behavior_run": source.name, "series": outputs,
        "limits": "Fixed synthetic v3 legs; only the unfitted aggregate. No worker or actual AI run."
    }, indent=2, ensure_ascii=True)+"\n", encoding="utf-8")
    print("Evidence:", (work/"summary.json").relative_to(ROOT).as_posix(), flush=True)


if __name__ == "__main__":
    try:
        main()
    except Exception as err:
        sys.exit("M4_PAIRED_SERIES_FAIL: " + str(err))
