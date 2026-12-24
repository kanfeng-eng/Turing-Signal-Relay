# 浏览器 3D 比赛回放

浏览器版复用 Unity 的 `ObserverWorld3D`、地图、人物骨骼动作和回放控制，不使用视频。完整对局仍按共享 C# 规则和逐 tick 哈希校验重演。界面保留播放、暂停、倍速、拖动时间轴、人物选择和跟随。

2026-12-03 已完成本地 Edge 浏览器验收：短回放 301 帧、完整双局各 9001 帧 / 9000 tick，暂停、跳至中点与终点、1 倍与 4 倍速度均通过。完整局本机加载样例为 12.922 秒和 13.656 秒，不代表公网带宽下的下载时间。严格 CSP 下三份有效回放均没有产品控制台错误；401 显示重新登录的中文提示。构建目录共 7,930,000 字节，结果与逐文件摘要见 [浏览器验收记录](WEBGL_VALIDATION.json)。正式平台的登录、归属、线上网络和日志权限需要另行集成验收。

## 网页接入

将构建输出目录完整放在网站 `/observer/`，比赛结果页嵌入：

```html
<iframe src="/observer/index.html?match=MATCH_ID&amp;game=1"
        title="3D 比赛回放" allow="fullscreen"></iframe>
```

`game` 可以是 `1`、`2`，或实际发生攻防决胜后的 `3`。外部脚本使用同源登录 Cookie 请求 `/api/matches/{id}/artifacts/replay-1`、`replay-2` 或 `replay-3`，再将 JSON 文本交给 `ObserverRoot.LoadReplayText`。不在链接中放访问令牌，不读玩家电脑的回放路径。401、403、404 和文件格式错误会在播放器壳中显示。第三局可能在1800 tick之前完成，父页面应使用播放器报告的实际 `durationTicks`，不能固定9000。

Unity 向同源父页面发送消息：

```json
{"type":"tsr-observer","state":"loaded","game":1,"tick":0,"durationTicks":9000,"frames":9001,"playing":false,"message":""}
```

状态包括 `ready`、`loading`、`loaded`、`playback`、`error`。父页面必须同时检查 `event.origin === location.origin` 和 `event.source === iframe.contentWindow`。

成功载入后，WebGL 最多每秒四次报告实际 tick 和播放状态，便于网页同步显示进度。加载期间不会把旧演示帧当作新比赛的进度。

父页面可向 iframe 发送以下消息；Unity 内部时间轴始终可用：

```javascript
iframe.contentWindow.postMessage({type: 'tsr-observer-command', command: 'pause'}, location.origin);
iframe.contentWindow.postMessage({type: 'tsr-observer-command', command: 'play'}, location.origin);
iframe.contentWindow.postMessage({type: 'tsr-observer-command', command: 'seek', tick: 4500}, location.origin);
```

`/snapshot` 只有最新快照，不用于历史拖动。比赛回放和 AI 运行日志继续沿用平台既有权限：裁判或本场双方可查看比赛；队伍只能取本队日志。浏览器播放器不放宽这些权限。

## 构建

安装 Unity 6000.6.8f1 和 Web Build Support 后，从仓库根目录运行：

```powershell
.\tools\build-observer-webgl.ps1 `
    -OutputDirectory .\artifacts\webgl-my-build `
    -ReplayDirectory .\artifacts\3D完整对局体验版-20261127\examples
```

输出目录必须不存在。脚本复制独立工程，不打开或升级原工程。`ReplayDirectory` 可省略；提供时会额外检查短回放、双局 9000 tick、暂停、跳转和无效回放。成功标记为 `OBSERVER_WEB_CHECKS_PASSED`、`OBSERVER_WEBGL_BUILD_COMPLETED`；构建成功与浏览器实际验收应分别记录。

网页专用入口为 `BuildObserverWebGL.Build`。WebGL 协程每 30 tick 让出一帧，使浏览器回收重演临时对象，避免一次同步生成完整比赛时内存耗尽。原 `RelayReplay.Verify` 仍以相同顺序执行相同校验；Windows 加载仍同步执行。

## 静态文件与安全策略

Unity 输出使用内容哈希文件名和 gzip。务必按照文件实际格式发送响应头，且不要再次 gzip 已压缩的文件：

| 文件 | Content-Type | Content-Encoding |
| --- | --- | --- |
| `*.loader.js`、`observer.js` | `application/javascript` | 不设置 |
| `*.framework.js.gz` | `application/javascript` | `gzip` |
| `*.wasm.gz` | `application/wasm` | `gzip` |
| `*.data.gz` | `application/octet-stream` | `gzip` |
| `observer-config.json` | `application/json` | 根据服务器实际压缩设置 |

`index.html`、配置和壳脚本保持 `no-store`；`Build/` 内的哈希资源可以缓存。发布时保留完整目录，并在新文件全部到位后切换页面。

播放器路径的 CSP 需要允许同源脚本、`wasm-unsafe-eval`、同源连接、同源 iframe 父页面，以及 Unity 需要的 `worker-src 'self' blob:`。模板不含内联 JS/CSS，不需要全站 `unsafe-inline` 或 `unsafe-eval`。其他页面不应因播放器而放宽策略。

## 本地浏览器检查

```powershell
python .\tools\serve-observer-check.py `
    --site .\artifacts\webgl-my-build\observer `
    --replays .\artifacts\3D完整对局体验版-20261127\examples
```

打开 `http://127.0.0.1:5197/check.html`。本地检查宿主只监听回环地址，使用给定示例回放模拟接口，不使用正式账号。分别验证短回放、完整第一局和第二局、播放/暂停、跳至中点/终点、中文字号和 401 提示。正式平台还需要验证真实登录、比赛归属和日志权限。

## 中文字体

浏览器不读取 Windows 系统字体。WebGL 使用 125 KB 左右的 `RelayObserverSC.ttf`，由 Google Fonts 的 Noto Sans SC 正常字重生成，保留观战源码中的文字和常用标点，并调整行距以适配原界面。Windows 继续使用原系统字体。

字体来源、固定提交、摘要和修改说明保存在 `game/Assets/Game/Art/ObserverFonts/SOURCE.json`，许可为同目录 `OFL.txt`。构建将它们复制到输出的 `ThirdParty/`。更新界面词汇后，可用 `tools/prepare-observer-font.py` 和 fonttools 重新生成子集。
