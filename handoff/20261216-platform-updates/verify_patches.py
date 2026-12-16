#!/usr/bin/env python3
"""Verify normalized source hashes for one local patch stage without executing it."""
import argparse
import hashlib
import json
from pathlib import Path

p = argparse.ArgumentParser(description=__doc__)
p.add_argument("source", type=Path)
p.add_argument("stage")
p.add_argument("--after", action="store_true")
a = p.parse_args()
base = a.source.resolve(strict=True)
manifest = json.loads(Path(__file__).with_name("manifest.json").read_text(encoding="utf-8"))
stage = manifest["patches"].get(a.stage)
if not stage:
    p.error("unknown stage: " + ", ".join(manifest["patches"]))
ok = True
key = "result_lf_sha256" if a.after else "base_lf_sha256"
for path, record in stage.items():
    target = base / path
    if not target.resolve().is_relative_to(base) or target.is_symlink():
        p.error("invalid path: " + path)
    expected = record[key]
    actual = None
    if target.is_file():
        data = target.read_bytes().decode("utf-8").replace("\r\n", "\n")
        normalized = (data.rstrip("\n") + "\n") if data else ""
        actual = hashlib.sha256(normalized.encode()).hexdigest()
    elif target.exists():
        p.error("not a regular file: " + path)
    if expected != actual:
        print("MISMATCH", path)
        ok = False
if ok:
    print(f"PASS {a.stage}: {len(stage)} paths")
raise SystemExit(0 if ok else 1)
