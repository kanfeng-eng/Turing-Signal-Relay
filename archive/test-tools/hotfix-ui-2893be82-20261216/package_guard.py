VERIFY="#!/usr/bin/env python3\n\"\"\"Offline build gate: check Razor, local CSS, icons, vendored files and observer.\"\"\"\nimport argparse\nimport gzip\nfrom hashlib import sha256\nimport json\nfrom pathlib import Path\nimport re\nfrom urllib.parse import urlsplit\nimport xml.etree.ElementTree as ET\n\nBASE = Path(__file__).resolve().parents[1]\nWEB = BASE / \"server/Platform/wwwroot\"\nTABLER = \"vendor/tabler/1.8.0\"\nSOURCE_SHA = \"f74602ca2c7b5dc88d7c9345c9e9c185d7c01ff610be2ab439ece22c6ea2f38b\"\n\n\ndef require(ok, message):\n    if not ok:\n        raise ValueError(message)\n\n\ndef check(target, observer=False):\n    root = target.resolve(strict=True)\n\n    def asset(name):\n        file = (root / name)\n        require(not file.is_symlink() and root in file.resolve().parents,\n                f\"Unsafe asset: {name}\")\n        require(file.is_file() and file.stat().st_size > 0, f\"Missing or empty: {name}\")\n        return file\n\n    # Every source file in these directories must be present after publishing.\n    # Extra generated/compressed assets are permitted. Downloads live outside this tree.\n    files = set()\n    for folder in (\"css\", \"images\", \"js\", \"vendor\"):\n        for original in (WEB / folder).rglob(\"*\"):\n            if original.is_file():\n                name = original.relative_to(WEB).as_posix()\n                require(asset(name).read_bytes() == original.read_bytes(),\n                        f\"Published asset differs: {name}\")\n                files.add(name)\n    refs = set()\n    for page in (BASE / \"server/Platform/Pages\").rglob(\"*.cshtml\"):\n        text = page.read_text(encoding=\"utf-8-sig\")\n        refs.update(re.findall(r\"\"\"(?:href|src)=[\"']~?/((?:css|images|js|vendor)/[^\"']+)[\"']\"\"\", text))\n    require(refs, \"No page/icon references detected; verify source path\")\n    platform_js = asset(\"js/platform.js\").read_text(encoding=\"utf-8-sig\")\n    refs.update(\"images/relay-icons.svg#\" + icon for icon in re.findall(\n        r\"\"\"icon\\([\"']([a-z0-9-]+)[\"']\\)\"\"\", platform_js))\n    for name in sorted(refs):\n        ref = urlsplit(name)\n        file = asset(ref.path)\n        if ref.fragment:\n            ids = {el.get(\"id\") for el in ET.parse(file).iter()}\n            require(ref.fragment in ids, f\"Missing SVG symbol: {name}\")\n\n    source = asset(f\"{TABLER}/SOURCE.json\").read_bytes()\n    require(sha256(source).hexdigest() == SOURCE_SHA, \"Check pinned Tabler source and license\")\n    manifest = json.loads(source)\n    require((manifest[\"name\"], manifest[\"license\"], manifest[\"version\"]) ==\n            (\"@tabler/core\", \"MIT\", \"1.8.0\"), \"Unexpected Tabler distribution\")\n    for row in manifest[\"files\"]:\n        name = row[\"file\"]\n        data = asset(f\"{TABLER}/{name}\").read_bytes()\n        require(len(data) == row[\"bytes\"] and sha256(data).hexdigest() == row[\"sha256\"],\n                f\"Vendor hash mismatch: {name}\")\n\n    urls = 0\n    for name in sorted(files):\n        if not name.endswith(\".css\"):\n            continue\n        css = asset(name).read_text(encoding=\"utf-8-sig\")\n        require(\"@import\" not in css.lower(), f\"Unexpected stylesheet import: {name}\")\n        for value in re.findall(r\"url\\(([^)]+)\\)\", css, re.I):\n            url = urlsplit(value.strip(\" \\t\\n'\\\"\"))\n            require(not url.scheme and not url.netloc, f\"Nonlocal CSS reference: {name}\")\n            if url.path:\n                parent = Path(\".\") if url.path.startswith(\"/\") else Path(name).parent\n                asset(parent / url.path.lstrip(\"/\"))\n                urls += 1\n\n    if observer:\n        conf = json.loads(asset(\"observer/observer-config.json\").read_bytes())\n        require(conf.get(\"ownReplaySupported\") is True, \"3D replay entry would be hidden\")\n        html = asset(\"observer/index.html\").read_text(encoding=\"utf-8-sig\")\n        for name in (\"observer.js\", \"observer.css\"):\n            asset(f\"observer/{name}\")\n            require(name in html, f\"Observer page does not reference: {name}\")\n        for key, suffix in ((\"loaderUrl\", \".loader.js\"), (\"codeUrl\", \".wasm.gz\"),\n                            (\"dataUrl\", \".data.gz\"), (\"frameworkUrl\", \".framework.js.gz\")):\n            name = conf[key]\n            require(re.fullmatch(r\"Build/[\\w.-]+\" + re.escape(suffix), name),\n                    f\"Invalid observer URL: {key}\")\n            file = asset(f\"observer/{name}\")\n            if name.endswith(\".gz\"):\n                with gzip.open(file) as stream:\n                    head = stream.read(4)\n                    require(head and (key != \"codeUrl\" or head == b\"\\0asm\"),\n                            f\"Invalid observer payload: {key}\")\n                    while stream.read(1024 * 1024):\n                        pass  # Force gzip CRC and length verification.\n    print(f\"OK: {len(files)} packaged files, {len(refs)} Razor references, \"\n          f\"{urls} CSS URLs, observer={'checked' if observer else 'not requested'}\")\n\n\nif __name__ == \"__main__\":\n    parser = argparse.ArgumentParser(description=__doc__)\n    parser.add_argument(\"wwwroot\", type=Path, nargs=\"?\", default=WEB)\n    parser.add_argument(\"--observer\", action=\"store_true\", help=\"Required in the published tree\")\n    args = parser.parse_args()\n    try:\n        check(args.wwwroot, args.observer)\n    except (OSError, ValueError, TypeError, KeyError, EOFError, ET.ParseError) as exc:\n        parser.error(str(exc))\n"
from pathlib import Path
import json, hashlib, subprocess, sys, tempfile, zipfile, shutil, tarfile
here=Path(__file__).resolve().parent
immutable=Path.home()/'AppData/Local/Temp/tsr-full-src-dqv4flye/full-source-branch/platform-release'
pkg=here/'candidate/Turing-Signal-Relay/platform-release'
sha=lambda b:hashlib.sha256(b).hexdigest()
baseline=here.parent/'full-platform-source-20261216/Turing-Signal-Relay-full-platform-source-20261216.zip'
assert sha(baseline.read_bytes())=='633a747151a9b9e55e1bafc2680c4560ff52269d59d931261afec17a41441a74'
with zipfile.ZipFile(baseline) as z:
    before={i.filename.removeprefix('Turing-Signal-Relay/platform-release/'):z.read(i) for i in z.infolist() if not i.is_dir()}
manifest=json.loads(before['SOURCE-MANIFEST.json'])
assert len(before)==len(manifest['files'])+1
for k,v in manifest['files'].items():assert sha(before[k])==v,k
def write(key,text):
    (pkg/key).write_bytes(text.replace('\r\n','\n').encode('utf-8'))
verify='tests/verify_webroot.py'
write(verify,VERIFY)
write('.gitattributes','/server/Platform/wwwroot/** -text\n*.sh text eol=lf\n*.py text eol=lf\n')
script='deploy/build-release.sh'
body=before[script].decode('utf-8')
assert body.count('out=$1\n')==1 and body.count('cp -R sdk/cpp')==1
body=body.replace('out=$1\n','python3 "$root/tests/verify_webroot.py"\nout=$1\n').replace('cp -R sdk/cpp','python3 tests/verify_webroot.py "$out/platform/wwwroot" --observer\ncp -R sdk/cpp')
write(script,body)
guide=before['README.md'].decode('utf-8').replace('原站在最近交接记录中未重新开放。','线上状态需按交接时的实际记录、当前运行进程及健康检查核实。')
guide=guide.replace('## 功能开关和交接红线','''## 静态依赖与旧站升级检查

构建还需要 Python 3.9+（标准库）。先运行 python3 tests/verify_webroot.py；新的构建脚本在发布前和组装后自动运行该检查。它核对页面引用、SVG 符号、同源 CSS 背景、固定 Tabler 1.8.0 MIT 许可和 SHA256、WebGL 配置中引用的四个包及其 gzip 完整性。可单独运行 python3 tests/verify_webroot.py /path/to/output/platform/wwwroot --observer。失败时不要发布；不要拿缺失依赖的旧离线包直接覆盖。/downloads/ 由站点独立托管，必须另验。

升级现有站点时，先对比原来批准并实际生效的功能配置，不要把示例默认值当成现网策略。已开放传统官方 AI 挑战的站点须通过运维管理的配置保持 OfficialAi:Enabled=true，检查环境变量 OfficialAi__Enabled 是否覆盖文件；不要复制完整旧配置到仓库。确认仍有获准的可用官方对手，再用隔离账号在测试库验证真实表单和排队。新站不自动开启，试炼、复赛、结赛登记继续独立控制；不导入新 AI，不更改赛制或队列。

浏览器验收需覆盖桌面与手机侧栏、样式和图标、选手挑战入口、匿名拒绝。用合成回放从比赛详情明确打开 3D（非 2D 位置简图），对两局换边考察红蓝人物与四档倍速，确认下载仅含本队数据。检查 WebGL 响应的 MIME、gzip 和配置不缓存。上述脚本验证文件本身，不替代本节的访问、业务与权限验收。

## 功能开关和交接红线''')
write('README.md',guide)
added={}
for row in (here/'static-only.sha256').read_text('ascii').splitlines():
    digest,path=row.split('  ',1)
    added['server/Platform/wwwroot/'+path]=digest
assert len(added)==29
changed={script,'README.md'}
extra={verify,'.gitattributes'}
allfiles={p.relative_to(pkg).as_posix():p for p in pkg.rglob('*') if p.is_file()}
assert set(allfiles)==set(before)|set(added)|extra,(set(allfiles)^ (set(before)|set(added)|extra))
assert all(not p.is_symlink() for p in allfiles.values())
for key,data in before.items():
    if key not in changed|{'SOURCE-MANIFEST.json'}:assert allfiles[key].read_bytes()==data,key
for k,v in added.items():assert sha(allfiles[k].read_bytes())==v,k
manifest['files']={k:sha(v.read_bytes()) for k,v in sorted(allfiles.items()) if k!='SOURCE-MANIFEST.json'}
write("SOURCE-MANIFEST.json",json.dumps(manifest,indent=2,ensure_ascii=False)+'\n')
def run(*args,expected=None):
    p=subprocess.run([sys.executable,'-X','utf8',str(pkg/verify),*args],capture_output=True,text=True,encoding='utf-8')
    print((p.stdout or p.stderr).strip()[-250:],flush=True)
    assert p.returncode==0 if not expected else p.returncode!=0 and expected in p.stderr
run()
run(str(immutable/'server/Platform/wwwroot'),expected='Missing or empty')
subprocess.run([r'C:\Program Files\Git\bin\bash.exe','-n',script],check=True,cwd=pkg)
print('BASH_SYNTAX_OK',flush=True)
archive=here.parent/'full-platform-source-20261216/Turing-Signal-Relay-2893be82-linux-complete-offline.tar.gz'
assert sha(archive.read_bytes())=='4fbdf669315fe2c6a8018cd50f82fba7b0659185673e2bd6033d842863fe3573'
stage=Path(tempfile.mkdtemp(prefix='tsr-publish-guard-'))/'wwwroot'
with tarfile.open(archive) as tf:
    for m in tf.getmembers():
        if m.isfile() and m.name.startswith('platform/wwwroot/') and '..' not in m.name:
            target=stage/m.name.removeprefix('platform/wwwroot/')
            target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(tf.extractfile(m).read())
run(str(stage),'--observer',expected='Missing or empty')
for k in added:
    dst=stage/k.removeprefix('server/Platform/wwwroot/');assert not dst.exists()
    dst.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(pkg/k,dst)
run(str(stage),'--observer')
conf=stage/'observer/observer-config.json';data=json.loads(conf.read_bytes())
data['ownReplaySupported']=False;conf.write_text(json.dumps(data),encoding='utf-8')
run(str(stage),'--observer',expected='3D replay entry would be hidden')
data['ownReplaySupported']=True;conf.write_text(json.dumps(data),encoding='utf-8')
test=stage/'vendor/tabler/1.8.0/tabler.min.css'; test.write_bytes(b'changed')
run(str(stage),'--observer',expected='Published asset differs')
out=here/'Turing-Signal-Relay-2893be82-ui-hotfix-source.zip'
def make_zip(dest):
    with zipfile.ZipFile(dest,'w',compression=zipfile.ZIP_DEFLATED) as z:
        for k,v in sorted(allfiles.items()):
            info=zipfile.ZipInfo('Turing-Signal-Relay/platform-release/'+k,date_time=(2026,12,16,0,0,0))
            info.create_system=3;info.external_attr=(0o100755 if k.endswith('.sh') else 0o100644)<<16
            z.writestr(info,v.read_bytes(),compress_type=zipfile.ZIP_DEFLATED)
make_zip(out)
with zipfile.ZipFile(out) as z:
    assert z.testzip() is None and len(z.namelist())==len(allfiles)
    for name,digest in manifest['files'].items():
        assert sha(z.read('Turing-Signal-Relay/platform-release/'+name))==digest
(out.with_suffix('.zip.sha256')).write_bytes((sha(out.read_bytes())+'  '+out.name+'\n').encode('ascii'))
print('PACKAGE',len(allfiles),out.stat().st_size,sha(out.read_bytes()),flush=True)