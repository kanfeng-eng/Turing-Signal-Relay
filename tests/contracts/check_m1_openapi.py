#!/usr/bin/env python3
"""Check the vendored M1 OpenAPI endpoint scope and local JSON references without network I/O."""
import argparse
import importlib.util
import json
from pathlib import Path
import re
import sys

import verify_baseline as c

HTTP = {"get", "post", "put", "delete", "patch", "head", "options", "trace"}
OPS = {
    ("GET", "/api/session/csrf"): "getSessionCsrf",
    ("GET", "/api/session"): "getSession",
    ("POST", "/api/session/login"): "loginSession",
    ("POST", "/api/session/logout"): "logoutSession",
    ("GET", "/api/lobby"): "getLobbyVersions",
    ("GET", "/api/matches/{id}"): "getMatchDetail",
}


def references(document, value=None):
    if value is None:
        value = document
    count = 0
    items = value.items() if isinstance(value, dict) else enumerate(value) if isinstance(value, list) else []
    for key, item in items:
        if key == "$ref":
            c.need(isinstance(item, str) and item.startswith("#/"), "OpenAPI references must be relative to the local document")
            target = document
            for part in item[2:].split("/"):
                target = target[part.replace("~1", "/").replace("~0", "~")]
            c.need(isinstance(target, dict), f"invalid reference target: {item}")
            count += 1
        elif isinstance(item, (dict, list)):
            count += references(document, item)
    return count


def strict_pairs(api, paths):
    return {(r["method"], r["path"]) for r in c.source_routes(api, paths)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--r4", type=Path, default=c.PROJECT)
    args = parser.parse_args()
    api = c.path_inside(args.r4.resolve(), "apps/api")
    spec = json.loads(c.slurp(c.PROJECT / "contracts/m1.openapi.json"))
    c.need(spec.get("openapi") == "3.0.3", "unexpected OpenAPI version")
    c.need(spec.get("servers") and all(s["url"] == "/" for s in spec["servers"]), "spec must not address real servers")
    operations = {
        (verb.upper(), path): operation["operationId"]
        for path, path_item in spec["paths"].items()
        for verb, operation in path_item.items()
        if verb in HTTP
    }
    legacy_extension = ("GET", "/api/matches/{id}")
    c.need(operations == OPS, "M1 operation ids/paths changed")
    c.need(strict_pairs(api, ("SessionApi.cs",)) == set(OPS) - {legacy_extension}, "SessionApi M1 routes differ")
    c.need(legacy_extension in strict_pairs(api, ("ContestApi.cs",)), "legacy match metadata extension is not mapped")
    match_source = c.slurp(api / "ContestApi.cs")
    c.need(re.search(r"return\s+Results\.Ok\(new\s*\{[^\n]*result,\s*rounds\s*\}", match_source), "missing additive rounds in source")
    base = json.loads(c.slurp(c.MANIFEST))
    c.need({(r["method"], r["path"]) for r in base["api"]}.intersection(operations) == {legacy_extension},
           "new route set overlaps additional R3 entries")
    local = references(spec)
    for method, url in OPS:
        op = spec["paths"][url][method.lower()]
        c.need(op.get("responses") and any(code.startswith("2") for code in op["responses"]), f"missing success response: {url}")
        if method == "POST":
            c.need({"$ref": "#/components/parameters/CsrfHeader"} in op.get("parameters", []),
                   f"state-changing operation missing CSRF header documentation: {url}")
        if url not in {"/api/session/login", "/api/session/csrf"}:
            c.need({"sessionCookie": []} in op.get("security", []), f"protected operation missing session security: {url}")

    print(f"M1_OPENAPI_SOURCE_PASS operations={len(OPS)} (new=5, legacy extension=1) refs={local}")
    if importlib.util.find_spec("openapi_spec_validator"):
        from openapi_spec_validator import validate
        validate(spec)
        print("M1_OPENAPI_FORMAL_SCHEMA_PASS (local validator)")
    else:
        print("M1_OPENAPI_FORMAL_SCHEMA_NOT_RUN (optional openapi_spec_validator not installed)")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as error:
        print("M1_OPENAPI_FAIL: " + str(error), file=sys.stderr)
        raise SystemExit(1)
