from pathlib import Path
import hashlib, difflib
here=Path(__file__).resolve().parent
source=here/'candidate/Turing-Signal-Relay/platform-release/server/Platform/wwwroot/js/view-replay.js'
original=Path.home()/'AppData/Local/Temp/tsr-full-src-dqv4flye/full-source-branch/platform-release/server/Platform/wwwroot/js/view-replay.js'
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
assert sha(original).startswith('c9c295df')
base=original.read_text(encoding='utf-8')
js=base
def sub(old,new):
    global js
    assert js.count(old)==1, old
    js=js.replace(old,new)
sub("    const speed = id('view-replay-speed');","""    const speed = id('view-replay-speed');
    const load2d = id('view-replay-load'), open3d = id('own-replay-3d');
    const hint = () => open3d && !open3d.hidden
        ? '查看双方人物请打开 3D 回放（新标签页）；2D 简图只显示位置。'
        : '选择局次后加载 2D 简图，查看双方位置。';
    load2d.textContent = '加载 2D 简图';
    play.textContent = '播放 2D';
    speed?.setAttribute('aria-label', '2D 播放倍速');
    seek.setAttribute('aria-label', '2D 回放进度');
    status.textContent = hint();""")
sub("play.textContent = '暂停'","play.textContent = '暂停 2D'")
sub("play.textContent = '播放'","play.textContent = '播放 2D'")
sub("正在生成观战画面…","正在加载 2D 简图…")
sub("观战画面已载入。","2D 简图已载入。")
sub("回放暂时不可用，请稍后再点“加载回放”。","2D 简图暂时不可用，请稍后重试。")
sub("    const open3d = id('own-replay-3d');\n","")
sub("        .then(conf => { if (conf?.ownReplaySupported === true) { set3dLink(); open3d.hidden = false; } })","""        .then(conf => {
            if (conf?.ownReplaySupported !== true) return;
            set3dLink();
            open3d.classList.replace('btn-outline-primary', 'btn-primary');
            open3d.setAttribute('aria-label', '打开 3D 回放，查看双方人物（新标签页）');
            open3d.hidden = false;
            load2d.classList.replace('btn-primary', 'btn-outline-primary');
            if (canvas.hidden && !data && generation === 0) status.textContent = hint();
        })""")
sub("status.textContent = '请选择“加载回放”。';","status.textContent = hint();")
sub("id('view-replay-load').addEventListener","load2d.addEventListener")
out=here/'replay-ux-local';out.mkdir(exist_ok=True)
target=out/'view-replay.js';target.write_bytes(js.encode())
(out/'view-replay.diff').write_bytes(''.join(difflib.unified_diff(base.splitlines(True),js.splitlines(True),fromfile='a/server/Platform/wwwroot/js/view-replay.js',tofile='b/server/Platform/wwwroot/js/view-replay.js')).encode())
print('before',sha(original),original.stat().st_size)
print('after',sha(target),target.stat().st_size)
print((out/'view-replay.diff').read_text(encoding='utf-8'))