"""Create self-contained, uploadable showcase AI packages from the shared policy."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', required=True, type=Path)
    parser.add_argument('--frontline', action='store_true', help='Package the series-v3 example versions')
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)
    root = Path(__file__).resolve().parent.parent
    policy = (root / 'sdk/cpp/examples/showcase_policy.hpp').read_text(encoding='utf-8-sig')
    policy = policy.replace('#pragma once\n', '', 1).replace('#include "../turing_sdk.hpp"', '#include "turing_sdk.hpp"', 1)
    records = []
    version = '1.2.0' if args.frontline else '1.1.0'
    names = ['前线组网', '机动增援'] if args.frontline else ['工程协同', '中央争夺']
    for style, (folder, name) in enumerate(zip(['engineering', 'central'], names)):
        source = ('// Official showcase policy, inlined for a two-file upload.\n' + policy +
                  '\nint main() { return showcase::run(%d); }\n' % style)
        manifest = {'schema': 'tsr-submission-v1', 'name': name, 'version': version, 'entry': 'ai.cpp',
                    'description': '主动收发报文、组网和前线争夺示例，兼容旧版及攻防决胜。' if args.frontline else
                    '常规完整玩法与 series-v2 攻防决胜示例；用于策略学习和对战联调。'}
        directory = args.output / folder
        directory.mkdir()
        (directory / 'ai.cpp').write_text(source, encoding='utf-8')
        (directory / 'manifest.json').write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
        path = args.output / (name + '_AI参赛包.zip')
        with zipfile.ZipFile(path, 'w', zipfile.ZIP_DEFLATED) as archive:
            for filename in ['manifest.json', 'ai.cpp']:
                archive.write(directory / filename, filename)
        records.append({'file': path.name, 'version': version, 'sha256': hashlib.sha256(path.read_bytes()).hexdigest()})
    (args.output / 'PACKAGES.json').write_text(json.dumps(records, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print('SHOWCASE_PACKAGES_CREATED ' + str(args.output))


if __name__ == '__main__':
    main()
