#!/usr/bin/env python3
"""Offline build gate: check Razor, local CSS, icons, vendored files and observer."""
import argparse
import gzip
from hashlib import sha256
import json
from pathlib import Path
import re
from urllib.parse import urlsplit
import xml.etree.ElementTree as ET

BASE = Path(__file__).resolve().parents[1]
WEB = BASE / "server/Platform/wwwroot"
TABLER = "vendor/tabler/1.8.0"
SOURCE_SHA = "f74602ca2c7b5dc88d7c9345c9e9c185d7c01ff610be2ab439ece22c6ea2f38b"


def require(ok, message):
    if not ok:
        raise ValueError(message)


def check(target, observer=False):
    root = target.resolve(strict=True)

    def asset(name):
        file = (root / name)
        require(not file.is_symlink() and root in file.resolve().parents,
                f"Unsafe asset: {name}")
        require(file.is_file() and file.stat().st_size > 0, f"Missing or empty: {name}")
        return file

    # Every source file in these directories must be present after publishing.
    # Extra generated/compressed assets are permitted. Downloads live outside this tree.
    files = set()
    for folder in ("css", "images", "js", "vendor"):
        for original in (WEB / folder).rglob("*"):
            if original.is_file():
                name = original.relative_to(WEB).as_posix()
                require(asset(name).read_bytes() == original.read_bytes(),
                        f"Published asset differs: {name}")
                files.add(name)
    refs = set()
    for page in (BASE / "server/Platform/Pages").rglob("*.cshtml"):
        text = page.read_text(encoding="utf-8-sig")
        refs.update(re.findall(r"""(?:href|src)=["']~?/((?:css|images|js|vendor)/[^"']+)["']""", text))
    require(refs, "No page/icon references detected; verify source path")
    platform_js = asset("js/platform.js").read_text(encoding="utf-8-sig")
    refs.update("images/relay-icons.svg#" + icon for icon in re.findall(
        r"""icon\(["']([a-z0-9-]+)["']\)""", platform_js))
    for name in sorted(refs):
        ref = urlsplit(name)
        file = asset(ref.path)
        if ref.fragment:
            ids = {el.get("id") for el in ET.parse(file).iter()}
            require(ref.fragment in ids, f"Missing SVG symbol: {name}")

    source = asset(f"{TABLER}/SOURCE.json").read_bytes()
    require(sha256(source).hexdigest() == SOURCE_SHA, "Check pinned Tabler source and license")
    manifest = json.loads(source)
    require((manifest["name"], manifest["license"], manifest["version"]) ==
            ("@tabler/core", "MIT", "1.8.0"), "Unexpected Tabler distribution")
    for row in manifest["files"]:
        name = row["file"]
        data = asset(f"{TABLER}/{name}").read_bytes()
        require(len(data) == row["bytes"] and sha256(data).hexdigest() == row["sha256"],
                f"Vendor hash mismatch: {name}")

    urls = 0
    for name in sorted(files):
        if not name.endswith(".css"):
            continue
        css = asset(name).read_text(encoding="utf-8-sig")
        require("@import" not in css.lower(), f"Unexpected stylesheet import: {name}")
        for value in re.findall(r"url\(([^)]+)\)", css, re.I):
            url = urlsplit(value.strip(" \t\n'\""))
            require(not url.scheme and not url.netloc, f"Nonlocal CSS reference: {name}")
            if url.path:
                parent = Path(".") if url.path.startswith("/") else Path(name).parent
                asset(parent / url.path.lstrip("/"))
                urls += 1

    if observer:
        conf = json.loads(asset("observer/observer-config.json").read_bytes())
        require(conf.get("ownReplaySupported") is True, "3D replay entry would be hidden")
        html = asset("observer/index.html").read_text(encoding="utf-8-sig")
        for name in ("observer.js", "observer.css"):
            asset(f"observer/{name}")
            require(name in html, f"Observer page does not reference: {name}")
        for key, suffix in (("loaderUrl", ".loader.js"), ("codeUrl", ".wasm.gz"),
                            ("dataUrl", ".data.gz"), ("frameworkUrl", ".framework.js.gz")):
            name = conf[key]
            require(re.fullmatch(r"Build/[\w.-]+" + re.escape(suffix), name),
                    f"Invalid observer URL: {key}")
            file = asset(f"observer/{name}")
            if name.endswith(".gz"):
                with gzip.open(file) as stream:
                    head = stream.read(4)
                    require(head and (key != "codeUrl" or head == b"\0asm"),
                            f"Invalid observer payload: {key}")
                    while stream.read(1024 * 1024):
                        pass  # Force gzip CRC and length verification.
    print(f"OK: {len(files)} packaged files, {len(refs)} Razor references, "
          f"{urls} CSS URLs, observer={'checked' if observer else 'not requested'}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("wwwroot", type=Path, nargs="?", default=WEB)
    parser.add_argument("--observer", action="store_true", help="Required in the published tree")
    args = parser.parse_args()
    try:
        check(args.wwwroot, args.observer)
    except (OSError, ValueError, TypeError, KeyError, EOFError, ET.ParseError) as exc:
        parser.error(str(exc))
