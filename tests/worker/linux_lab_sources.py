#!/usr/bin/env python3
"""Build fixed synthetic source ZIPs without compiling or running AI."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED

SOURCES={
    "probe-a": b'// R4 worker test fixture, not a contestant submission: A\n#include "turing_sdk.hpp"\nint main() { tsr::Client c; while (c.getframeinfo()) c.submit(); }\n',
    "probe-b": b'// R4 worker test fixture, not a contestant submission: B\n#include "turing_sdk.hpp"\nint main() { tsr::Client c; while (c.getframeinfo()) c.submit(); }\n',
    "probe-compile-error": b"// R4 worker test fixture: intentional compiler rejection only\n#error TSR_R4_SYNTHETIC_COMPILER_DIAGNOSTIC\n",
}

def write_zip(to,name,content):
    manifest=json.dumps({"schema":"tsr-submission-v1","name":"M3 Synthetic "+name,"version":"1.0.0",
                         "entry":"ai.cpp","description":"M3 isolated test fixture only"},separators=(",",":")).encode()
    with ZipFile(to,"x",compression=ZIP_DEFLATED) as z:
        for path,data in (("manifest.json",manifest),("ai.cpp",content)):
            entry=ZipInfo(path,(1980,1,1,0,0,0));entry.create_system=3;entry.external_attr=0o100644<<16
            z.writestr(entry,data,compress_type=ZIP_DEFLATED)

def create(out):
    out.mkdir(parents=True,exist_ok=False)
    for name,source in SOURCES.items():
        write_zip(out/(name+".zip"),name,source)
    definition={"schema":"tsr-worker-synthetic-sources-v1","syntheticOnly":True,
                "sources":{name:sha256(raw).hexdigest() for name,raw in SOURCES.items()}}
    (out/"sources.json").write_text(json.dumps(definition,indent=2)+"\n",encoding="utf-8")
    return definition

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("new_output",type=Path)
    a=p.parse_args()
    print(json.dumps(create(a.new_output)))
