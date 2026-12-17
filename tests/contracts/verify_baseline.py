#!/usr/bin/env python3
"""Pin and verify the local R3 contract without running a service or reading match data."""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

PROJECT = Path(__file__).resolve().parents[2]
MANIFEST = PROJECT / "contracts" / "r3-baseline.json"
SOURCE_COMMIT = "bf564ba80c2b48458276c49a596d9e4b3454efb1"
GUIDE_COMMIT = "4a770ac6abe21901c5868bc75d8984984060f6b2"
MAP = re.compile(r'^\s*(\w+)\.Map(Get|Post|Put|Delete|Patch|Head|Options)\(\s*"([^"\n]*)"', re.M)
GROUP = re.compile(r'\bvar\s+(\w+)\s*=\s*(\w+)\.MapGroup\(\s*"([^"\n]*)"\s*\)')
CS_STR = re.compile(r'"([^"]*)"')
BASE_API = ("ContestApi.cs", "PlatformUpgradeApi.cs", "SubmissionPackageApi.cs")
SNAPSHOT = "ContestDbModelSnapshot.cs"
SKIP = {"bin", "obj", ".git", "Properties", "wwwroot"}
ROUTE_TOTAL = 41
PAGE_TOTAL = 13
MIGRATION_TOTAL = 8
TABLE_TOTAL = 16
COLUMN_TOTAL = 117


class ContractError(ValueError):
    pass


def need(value, description: str) -> None:
    if not value:
        raise ContractError(description)


def path_inside(root: Path, relative: str | Path) -> Path:
    target = (root / relative).resolve()
    need(target.is_relative_to(root.resolve()), f"path escaped expected directory: {relative}")
    return target


def slurp(path: Path) -> str:
    return path.read_text(encoding="utf-8-sig")


def fingerprint(path: Path) -> dict:
    # Byte-for-byte: never normalize newlines or parse JSON before hashing.
    buf = path.read_bytes()
    return {"sha256": hashlib.sha256(buf).hexdigest(), "bytes": len(buf)}


def freeze(root: Path, files) -> dict:
    return {
        name: fingerprint(path_inside(root, name))
        for name in sorted({Path(f).as_posix() for f in files})
    }


def code_files(directory: Path) -> list[Path]:
    need(directory.is_dir(), f"source directory absent: {directory.name}")
    return sorted(
        f
        for f in directory.rglob("*.cs")
        if not set(f.relative_to(directory).parts) & SKIP
    )


def source_routes(directory: Path, filenames=None) -> list[dict]:
    files = [directory / f for f in filenames] if filenames else code_files(directory)
    rows = []
    for path in files:
        contents = slurp(path)
        groups = {alias: (parent, prefix) for alias, parent, prefix in GROUP.findall(contents)}

        def expand(alias: str, visited: tuple[str, ...] = ()) -> str:
            if alias not in groups:
                return ""
            need(alias not in visited, f"cyclic literal route prefix: {alias}")
            parent, prefix = groups[alias]
            return expand(parent, (*visited, alias)) + prefix.rstrip("/")

        for alias, method, suffix in MAP.findall(contents):
            url = expand(alias) + suffix
            need(url.startswith("/"), f"invalid route URL in {path.name}")
            rows.append({"method": method.upper(), "path": url, "source": path.relative_to(directory).as_posix()})
    return rows


def page_list(directory: Path) -> list[dict]:
    need(directory.is_dir(), "no legacy Pages directory")
    rows = []
    for page in sorted(directory.rglob("*.cshtml")):
        if not re.search(r"^\s*@page\b", slurp(page), re.M):
            continue
        base = page.relative_to(directory).as_posix()[:-len(".cshtml")]
        model = page.with_suffix(".cshtml.cs")
        handlers = (
            sorted(set(re.findall(r"^\s*public\s+(?:async\s+)?[\w<>.?]+\s+(On(?:Get|Post)\w*)\s*\(", slurp(model), re.M)))
            if model.is_file()
            else []
        )
        rows.append(
            {
                "path": "/" + base,
                "aliases": ["/"] if base == "Index" else [],
                "explicit_handlers": handlers,
            }
        )
    return rows


def compile_items(project: Path, root: Path) -> set[str]:
    """Resolve simple literal Compile Include items. Fail closed on options we don't evaluate."""
    data = ET.parse(project)
    resolved = set()
    for item in data.iter("Compile"):
        include = item.get("Include")
        if include is None or item.get("Remove") or item.get("Exclude") or item.get("Condition"):
            raise ContractError("unsupported conditional/remove/exclude Compile; use evaluated MSBuild validation")
        drive = project.parent
        # Path.glob cannot resolve leading ../ reliably on all Python versions.
        while include.startswith("../"):
            drive = drive.parent
            include = include[3:]
        need(all(c not in include for c in "$[];"), "nonliteral Compile Include")
        matches = [f.resolve() for f in drive.glob(include) if f.is_file()]
        need(matches, f"unmatched compile item {include}")
        for f in matches:
            need(f.is_relative_to(root.resolve()), "compiled file is outside the project")
            name = f.relative_to(root.resolve()).as_posix()
            need(name not in resolved, f"overlapping compile items: {name}")
            resolved.add(name)
    return resolved


def sqlite_model(path: Path) -> dict:
    """Read the EF generated C# snapshot format (not an arbitrary C# parser or DB inspection)."""
    src = slurp(path)
    blocks = re.findall(r'modelBuilder\.Entity\("([^"]+)", b =>\s*\{(.*?)^\s*\}\);', src, re.S | re.M)
    tables = {}
    types = {}
    for entity_type, body in blocks:
        table = re.search(r'\bb\.ToTable\("([^"]+)"', body)
        if table is None:
            continue
        name = table.group(1)
        types[entity_type] = name
        key = re.search(r'\bb\.HasKey\((.*?)\);', body)
        need(key, f"missing key for {name}")
        primary_key = CS_STR.findall(key.group(1))
        columns = {}
        for clr, prop, options in re.findall(r'\bb\.Property<([^>]+)>\("([^"]+)"\)(.*?);', body, re.S):
            fluent = [line.strip() for line in options.strip().splitlines() if line.strip()]
            sqltype = re.search(r'\.HasColumnType\("([^"]+)"\)', options)
            need(sqltype, f"missing SQLite type for {name}.{prop}")
            columns[prop] = {
                "clr": clr,
                "sqlite": sqltype.group(1),
                "nullable": (
                    prop not in primary_key
                    and (clr == "string" or clr.endswith("?"))
                    and ".IsRequired()" not in options
                ),
                "fluent": fluent,
            }
        indexes = []
        for fields, options in re.findall(r'\bb\.HasIndex\((.*?)\)(.*?);', body, re.S):
            indexes.append({
                "columns": CS_STR.findall(fields),
                "unique": ".IsUnique()" in options,
                "fluent": [line.strip() for line in options.strip().splitlines() if line.strip()],
            })
        tables[name] = {"entity": entity_type, "primary_key": primary_key, "columns": columns,
                        "indexes": indexes, "foreign_keys": []}

    for entity_type, body in blocks:
        for target, details in re.findall(r'\bb\.HasOne\("([^"]+)",[^\n]*\)(.*?);', body, re.S):
            key = re.search(r'\.HasForeignKey\((.*?)\)', details, re.S)
            need(key and target in types and entity_type in types, "unsupported EF relationship")
            fields = CS_STR.findall(key.group(1))
            # One-to-one uses HasForeignKey("<dependent CLR type>", "<column>").
            if fields and fields[0] in types:
                fields = fields[1:]
            deletion = re.search(r'\.OnDelete\(DeleteBehavior\.(\w+)\)', details)
            tables[types[entity_type]]["foreign_keys"].append({
                "columns": fields,
                "references_table": types[target],
                "delete": deletion.group(1) if deletion else "client-default",
                "required": ".IsRequired()" in details,
            })
    return tables


def capture(r3: Path) -> dict:
    api_dir = r3 / "server" / "Platform"
    routes = source_routes(api_dir, BASE_API)
    pages = page_list(api_dir / "Pages")
    need(len(routes) == ROUTE_TOTAL and len({(r["method"], r["path"]) for r in routes}) == ROUTE_TOTAL, "wrong number of R3 routes")
    for n, route in enumerate(routes, 1):
        route["id"] = f"H{n:02}"
        route["source"] = "server/Platform/" + route["source"]
    need(len(pages) == PAGE_TOTAL, "wrong number of R3 Razor pages")
    mroot = r3 / "server/Evaluation/Migrations"
    all_migrations = sorted(mroot.glob("*.cs"))
    ids = [f.stem for f in all_migrations if re.fullmatch(r"\d{14}_.+", f.stem) and not f.name.endswith(".Designer.cs")]
    need(len(ids) == MIGRATION_TOTAL and len(all_migrations) == 2 * MIGRATION_TOTAL + 1, "wrong number of R3 migrations")
    model = sqlite_model(mroot / SNAPSHOT)
    need(len(model) == TABLE_TOTAL and sum(len(t["columns"]) for t in model.values()) == COLUMN_TOTAL,
         "wrong number of R3 mapped tables/columns")
    engine_sources = compile_items(r3 / "server/Evaluation/Evaluation.csproj", r3)
    need(engine_sources and all(f.startswith("game/Assets/Game/") for f in engine_sources), "R3 engine paths changed")
    tooling = sorted((r3 / "tools/RelayRunner").glob("*.cs")) + [r3 / "tools/RelayRunner/RelayRunner.csproj"]
    worker = [
        "server/Worker/EvaluationWorker.cs",
        "server/Worker/Program.cs",
        "server/Worker/BootstrapMatchRunner.cs",
        "server/Evaluation/EvaluationProcessor.cs",
        "server/Evaluation/SandboxClient.cs",
    ] + [f.relative_to(r3).as_posix() for f in sorted((r3 / "deploy/sandbox").iterdir()) if f.is_file()]
    return {
        "schema_version": 1,
        "r3_source_commit": SOURCE_COMMIT,
        "guide_commit_same_source": GUIDE_COMMIT,
        "api": routes,
        "razor_pages": pages,
        "sqlite": {"migrations": ids, "tables": model},
        "frozen": {
            "engine": freeze(r3, engine_sources),
            "fixtures": freeze(r3, [f.relative_to(r3) for f in (r3 / "fixtures").rglob("*.json")]),
            "sdk": freeze(r3, [f.relative_to(r3) for f in (r3 / "sdk/cpp").rglob("*") if f.is_file()]),
            "sqlite": freeze(r3, [f.relative_to(r3) for f in all_migrations]),
        },
        "oracle_only": {
            "runner": freeze(r3, [f.relative_to(r3) for f in tooling]),
            "worker_reference": freeze(r3, worker),
        },
    }


def check_fingerprints(root: Path, entries: dict, map_name=lambda n: n) -> list[str]:
    issues = []
    for original, expected in entries.items():
        name = map_name(original)
        target = path_inside(root, name)
        if not target.is_file():
            issues.append(f"missing {name}")
        elif fingerprint(target) != expected:
            issues.append(f"SHA-256/length changed {name}")
    return issues


def source_origin(baseline: Path, manifest: dict) -> None:
    rebuilt = capture(baseline)
    for key, desired in manifest.items():
        need(key in rebuilt and rebuilt[key] == desired, f"R3 reference no longer agrees with pinned inventory: {key}")
    print("R3_REFERENCE_PASS (read-only source and exact file bytes)")


def r4_engine_name(name: str) -> str:
    need(name.startswith("game/"), "not an original Unity path")
    return "observer/" + name[len("game/"):]


def linked_project(project: Path, target: Path) -> bool:
    if not project.is_file() or not target.is_file():
        return False
    refs = [ref for ref in ET.parse(project).iter("ProjectReference") if ref.get("Include")
            and (project.parent / ref.attrib["Include"]).resolve() == target.resolve()]
    return len(refs) == 1 and not refs[0].get("Condition")


def compare_r4(candidate: Path, manifest: dict, api_root: str | None, storage_root: str,
               engine_project: str, worker_project: str) -> None:
    freeze_data = manifest["frozen"]
    all_issues = []

    def status(section: str, issues: list[str], detail: str):
        print(f"{section}_{'FAIL' if issues else 'PASS'} {detail}")
        all_issues.extend(f"{section}: {entry}" for entry in issues)

    e = check_fingerprints(candidate, freeze_data["engine"], r4_engine_name)
    engine_file = path_inside(candidate, engine_project)
    if not engine_file.is_file():
        e.append(f"engine project absent: {engine_project}")
    else:
        expected_compile = set(map(r4_engine_name, freeze_data["engine"]))
        actual_compile = compile_items(engine_file, candidate)
        defaults = engine_file.parent.rglob("*.cs")
        properties = ET.parse(engine_file)
        if properties.findtext(".//EnableDefaultCompileItems") != "false":
            inappropriate = [
                f.relative_to(candidate).as_posix()
                for f in defaults
                if not set(f.relative_to(engine_file.parent).parts) & SKIP
            ]
            e.extend(f"unexpected default-compiled engine file: {n}" for n in sorted(inappropriate))
        e.extend(f"engine project omitted {p}" for p in sorted(expected_compile - actual_compile))
        e.extend(f"engine project additionally compiles {p}" for p in sorted(actual_compile - expected_compile))
    status("R4_ENGINE_BYTES", e, f'{len(freeze_data["engine"])} source files, compile-link scope')
    for scope in ("fixtures", "sdk"):
        status("R4_" + scope.upper(), check_fingerprints(candidate, freeze_data[scope]),
               f'{len(freeze_data[scope])} byte-for-byte input files')

    if storage_root:
        def map_storage(old):
            return storage_root.rstrip("/") + "/" + old.removeprefix("server/Evaluation/")
        s = check_fingerprints(candidate, freeze_data["sqlite"], map_storage)
        snapshot = path_inside(candidate, storage_root + "/Migrations/" + SNAPSHOT)
        if snapshot.is_file() and sqlite_model(snapshot) != manifest["sqlite"]["tables"]:
            s.append("EF SQLite snapshot schema no longer matches R3")
        status("R4_SQLITE_SOURCE", s, f"{MIGRATION_TOTAL} preserved migrations, {TABLE_TOTAL} mapped tables / {COLUMN_TOTAL} columns (not live DB)")
        evaluation_sources = {name: sig for name, sig in manifest["oracle_only"]["worker_reference"].items()
                              if name.startswith("server/Evaluation/")}
        need(len(evaluation_sources) == 2, "expected R3 processor and sandbox invocation compatibility contract")
        wires = check_fingerprints(candidate, evaluation_sources, map_storage)
        api_eval = path_inside(candidate, storage_root + "/Evaluation.csproj")
        if not linked_project(api_eval, engine_file):
            wires.append("Evaluation project is not linked to the exact Frozen engine project")
        if worker_project:
            worker = path_inside(candidate, worker_project)
            if not linked_project(worker, api_eval):
                wires.append("Worker project is not linked to the preserved Evaluation project")
        status("R4_EVALUATOR_SOURCE", wires, "2 byte-identical sources (processor/sandbox client), "
               + ("Worker -> Evaluation -> Frozen project links; Linux sandbox not run"
                  if worker_project else "Evaluation -> Frozen project link; Worker link not tested"))
    else:
        print("R4_SQLITE_SOURCE_NOT_RUN / R4_EVALUATOR_SOURCE_NOT_RUN (no preserved SQLite layer requested)")

    if api_root is not None:
        api = path_inside(candidate, api_root)
        seen = Counter((r["method"], r["path"]) for r in source_routes(api))
        req = {(r["method"], r["path"]): r["id"] for r in manifest["api"]}
        issues = [f'{req[k]} {k[0]} {k[1]} occurrences={seen[k]}, need exactly 1' for k in req if seen[k] != 1]
        status("R4_HTTP_SOURCE", issues, f"{sum(seen[k] == 1 for k in req)}/{ROUTE_TOTAL} legacy method/path pairs; "
               f"{len(set(seen)-set(req))} new pairs; runtime authorization not tested")
        candidate_pages = {p["path"]: p for p in page_list(api / "Pages")}
        bad = [f'missing/changed path or handler {p["path"]}' for p in manifest["razor_pages"] if candidate_pages.get(p["path"]) != p]
        status("R4_RAZOR_SOURCE", bad, f"{PAGE_TOTAL-len(bad)}/{PAGE_TOTAL} legacy pages with matching explicit handlers")
    else:
        print("R4_HTTP_SOURCE_NOT_RUN / R4_RAZOR_SOURCE_NOT_RUN (no legacy route root requested)")

    for issue in all_issues:
        print(issue, file=sys.stderr)
    need(not all_issues, f"{len(all_issues)} baseline differences")


def main() -> int:
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--baseline-root", type=Path, help="read-only checkout of the exact R3 source, or the docs-only guide descendant")
    p.add_argument("--r4", type=Path, default=PROJECT)
    p.add_argument("--capture", action="store_true", help="emit inventory to stdout from reviewed baseline; never derive expected values from R4")
    p.add_argument("--baseline-only", action="store_true", help="verify R3 without requiring an R4 project")
    p.add_argument("--api-root", default=None, help="check literal route registrations plus old Razor pages, e.g. apps/api")
    p.add_argument("--storage-root", default="src/storage", help="relative path to preserved SQLite source; pass empty to omit")
    p.add_argument("--engine-project", default="engine/Frozen.csproj")
    p.add_argument("--worker-project", default="apps/worker/Worker.csproj", help="preserved evaluator reference from Worker; pass empty to omit")
    args = p.parse_args()
    try:
        if args.capture:
            need(args.baseline_root, "--capture needs --baseline-root")
            print(json.dumps(capture(args.baseline_root.resolve()), indent=2, ensure_ascii=True))
            return 0
        manifest = json.loads(slurp(MANIFEST))
        need(manifest["r3_source_commit"] == SOURCE_COMMIT and manifest["schema_version"] == 1, "wrong pinned baseline manifest")
        if args.baseline_root:
            source_origin(args.baseline_root.resolve(), manifest)
        if args.baseline_only:
            need(args.baseline_root, "--baseline-only needs --baseline-root")
        else:
            compare_r4(args.r4.resolve(), manifest, args.api_root, args.storage_root, args.engine_project, args.worker_project)
        return 0
    except (ContractError, OSError, ET.ParseError, ValueError, KeyError) as error:
        print("R3_CONTRACT_CHECK_FAILED: " + str(error), file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
