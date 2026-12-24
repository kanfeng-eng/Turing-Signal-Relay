"""Subset an OFL Noto Sans SC source font for the Unity browser observer.

Requires fonttools. Keep the source font and its OFL.txt in --source.
The recorded upstream commit must be present in --source/commit.txt.
"""
import argparse
import hashlib
import json
from pathlib import Path

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", required=True, type=Path)
    args = parser.parse_args()
    root = Path(__file__).resolve().parent.parent
    upstream = args.source / "NotoSansSC.ttf"
    target = root / "game/Assets/Game/Resources/ObserverFonts/RelayObserverSC.ttf"
    notices = root / "game/Assets/Game/Art/ObserverFonts"
    characters = set(chr(code) for code in range(32, 127))
    for start, end in ((0x2000, 0x2070), (0x2190, 0x2200), (0x3000, 0x3040), (0xFF00, 0xFFF0)):
        characters.update(chr(code) for code in range(start, end))
    for path in (root / "game/Assets/Game").rglob("*.cs"):
        characters.update(path.read_text(encoding="utf-8-sig"))
    font = TTFont(upstream)
    instantiateVariableFont(font, {"wght": 400}, inplace=True)
    # Keep the browser font inside the existing HUD's fixed text rectangles.
    font["hhea"].ascent = 1000
    font["hhea"].descent = -200
    font["hhea"].lineGap = 0
    font["OS/2"].sTypoAscender = 1000
    font["OS/2"].sTypoDescender = -200
    font["OS/2"].sTypoLineGap = 0
    font["OS/2"].usWinAscent = 1000
    font["OS/2"].usWinDescent = 200
    for record in font["name"].names:
        replacements = {1: "Relay Observer SC", 2: "Regular", 3: "RelayObserverSC-Regular",
                        4: "Relay Observer SC Regular", 6: "RelayObserverSC-Regular",
                        16: "Relay Observer SC", 17: "Regular"}
        if record.nameID in replacements:
            record.string = replacements[record.nameID].encode(record.getEncoding())
    options = subset.Options()
    options.name_IDs = [0, 1, 2, 3, 4, 5, 6, 13, 14, 16, 17]
    options.name_legacy = True
    subsetter = subset.Subsetter(options=options)
    subsetter.populate(text="".join(sorted(characters)))
    subsetter.subset(font)
    target.parent.mkdir(parents=True, exist_ok=True)
    notices.mkdir(parents=True, exist_ok=True)
    font.save(target)
    (notices / "OFL.txt").write_bytes((args.source / "OFL.txt").read_bytes())
    metadata = {
        "repository": "https://github.com/google/fonts",
        "commit": (args.source / "commit.txt").read_text().strip(),
        "path": "ofl/notosanssc/NotoSansSC[wght].ttf",
        "license": "SIL-OFL-1.1",
        "sourceSha256": hashlib.sha256(upstream.read_bytes()).hexdigest(),
        "destination": str(target.relative_to(root)).replace("\\", "/"),
        "sha256": hashlib.sha256(target.read_bytes()).hexdigest(),
        "bytes": target.stat().st_size,
        "modifications": "Static regular weight, renamed Relay Observer SC, adjusted HUD line metrics, subset to observer source characters and punctuation.",
        "generator": "tools/prepare-observer-font.py (fonttools)",
    }
    (notices / "SOURCE.json").write_text(json.dumps(metadata, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"status": "prepared", "bytes": metadata["bytes"], "sha256": metadata["sha256"]}))


if __name__ == "__main__":
    main()
