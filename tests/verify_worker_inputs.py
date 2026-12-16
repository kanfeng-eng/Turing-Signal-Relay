#!/usr/bin/env python3
"""Check exact immutable runtime inputs used before each worker match."""
from hashlib import sha256
import argparse
import json
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[1]
FIXTURES = {
    "fixtures/protocol/relay-full-config.json": "9be41709c81d75dca5727e15e110faa624dd827aa8a5ff678edb7aca5deb2821",
    "fixtures/world/map-v1.json": "b7c5a97e3d61cfbac89719b554b005b95b3363ed46da41108468ebcf16459784",
}


def check(repository):
    root = repository.resolve(strict=True)
    source = ROOT / "server/Evaluation/EvaluationProcessor.cs"
    refs = set(re.findall(r'Path\.Combine\(paths\.Repository,\s*"([^"]+)"\)',
                          source.read_text(encoding="utf-8-sig")))
    if refs != set(FIXTURES):
        raise ValueError(f"Worker input list changed: {sorted(refs)}")
    for name, digest in FIXTURES.items():
        file = root / name
        if file.is_symlink() or root not in file.resolve().parents or not file.is_file():
            raise ValueError(f"Missing or unsafe input: {name}")
        data = file.read_bytes()
        if sha256(data).hexdigest() != digest:
            raise ValueError(f"Worker input digest mismatch: {name}")
        json.loads(data)
    print("OK: pinned relay-full-config.json and map-v1.json available at repository root")


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("repository", nargs="?", type=Path, default=ROOT)
    try:
        check(p.parse_args().repository)
    except (ValueError, OSError) as error:
        p.error(str(error))
