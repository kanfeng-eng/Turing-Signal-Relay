#!/usr/bin/env python3
"""Produce public SDK and a single harmless example template in a new directory."""
import argparse
from hashlib import sha256
import io
import json
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

ROOT = Path(__file__).resolve().parents[1]
PATHS = (
    "sdk/cpp/README.md",
    "sdk/cpp/turing_sdk.hpp",
    "sdk/cpp/third_party/nlohmann/LICENSE.MIT",
    "sdk/cpp/third_party/nlohmann/SOURCE.json",
    "sdk/cpp/third_party/nlohmann/json.hpp",
    "sdk/cpp/examples/courier.cpp",
    "sdk/cpp/examples/courier_policy.hpp",
    "sdk/cpp/examples/transporter.cpp",
    "sdk/cpp/examples/showcase_engineering.cpp",
    "sdk/cpp/examples/showcase_transport.cpp",
    "sdk/cpp/examples/showcase_policy.hpp",
    "docs/SHOWCASE.md",
    "docs/FRONTLINE_RULES.md",
    "docs/SERIES_RULES_V2.md",
)

def source(path):
    file = ROOT / path
    if file.is_symlink() or not file.resolve().is_relative_to(ROOT):
        raise ValueError(f"Unsafe source path: {path}")
    return file.read_bytes()

def archive(entries):
    data = io.BytesIO()
    with ZipFile(data, "w", compression=ZIP_DEFLATED) as z:
        for name, raw in entries:
            member = ZipInfo(name, (1980, 1, 1, 0, 0, 0))
            member.create_system = 3
            member.external_attr = 0o100644 << 16
            z.writestr(member, raw, compress_type=ZIP_DEFLATED)
    return data.getvalue()

def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("new_output", type=Path, nargs="?", default=ROOT/"apps/api/wwwroot/downloads")
    destination = p.parse_args().new_output
    sdk = archive([(name, source(name)) for name in PATHS])
    manifest = {"schema": "tsr-submission-v1", "name": "最小参赛模板", "version": "1.0.0",
                "entry": "ai.cpp", "description": "合成示例，仅演示协议收发。不包含对局策略或真实记录。"}
    minimal = b'#include "turing_sdk.hpp"\nint main() {\n    tsr::Client c;\n    while (c.getframeinfo()) c.submit();\n    return 0;\n}\n'
    template = archive([("manifest.json", json.dumps(manifest, ensure_ascii=False).encode("utf-8")+b'\n'),
                        ("ai.cpp", minimal)])
    contents = {
        "TuringSignalRelay-sdk.zip": sdk,
        "submission-template.zip": template,
        "TuringSignalRelay-frontline-rules.md": source("docs/FRONTLINE_RULES.md"),
    }
    destination = destination.absolute()
    if destination.parent.resolve() != destination.parent or destination.is_symlink():
        raise ValueError("Download directory must be a local unredirected path.")
    if destination.exists():
        if not destination.is_dir():
            raise FileExistsError("Expected download directory.")
        for name, raw in contents.items():
            target = destination/name
            if target.resolve()!=target or not target.is_file() or target.read_bytes() != raw:
                raise FileExistsError(f"Existing {name} is not this build; do not replace it automatically.")
        print(f"VERIFIED {len(contents)} public downloads; nothing deployed")
        return
    destination.mkdir(exist_ok=False)
    for name, raw in contents.items():
        with (destination/name).open("xb") as output:
            output.write(raw)
    with (destination/"SHA256SUMS").open("x", encoding="utf-8", newline="\n") as output:
        for name, raw in sorted(contents.items()):
            output.write(f"{sha256(raw).hexdigest()}  {name}\n")
    print(f"PACKAGED {len(contents)} public downloads into {destination}; nothing deployed")

if __name__ == "__main__":
    main()
