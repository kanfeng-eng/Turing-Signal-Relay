# 电波接力 · Turing Signal Relay

图灵杯双队 AI 策略赛。参赛者编写 C++17 程序，指挥通信员、工兵和运输员送报、架桥、组网，争夺前线。比赛由裁判推进，Unity 观战端负责展示和回放。

[Windows 观战包](https://github.com/kanfeng-eng/Turing-Signal-Relay/raw/refs/heads/main/downloads/TuringSignalRelay-Windows-x64.zip) · [浏览器观战包](https://github.com/kanfeng-eng/Turing-Signal-Relay/raw/refs/heads/main/downloads/RelayObserver-r4-motion.zip) · [参赛模板](https://github.com/kanfeng-eng/Turing-Signal-Relay/raw/refs/heads/main/downloads/submission-template.zip) · [C++ SDK](https://github.com/kanfeng-eng/Turing-Signal-Relay/raw/refs/heads/main/downloads/TuringSignalRelay-sdk.zip) · [规则](docs/FRONTLINE_RULES.md) · [沙盘截图与实测](docs/diorama/README.md)

![常规赛第 1800 步的电波沙盘](docs/diorama/images/regular-1800.png)

## 先看一局

- **Windows**　下载并完整解压 [Windows x64 包](downloads/TuringSignalRelay-Windows-x64.zip)。进入 TuringSignalRelay 文件夹，双击「普通浏览.cmd」或「决赛演播.cmd」。保留 Player 下的配套文件。示例回放在 Player/examples 中，无需安装 Unity 编辑器。
- **网页**　[观战入口](http://8.133.239.90:8080/observer/index.html) 和 [比赛平台](http://8.133.239.90:8080/) 是赛事部署时的地址，服务可用性取决于主办方。HTTP 连接未加密，勿复用其他服务的密码。
- **复盘**　滚轮定点缩放，拖动平移，点击人物查看信息，点击小地图跳转。导播可关闭，手动操作立即接管。可切换普通与决赛画质、沙盘与旧模型。浏览器不支持 3D 时可使用 2D 视图。

## 写第一个 AI

1. 解压 [SDK](downloads/TuringSignalRelay-sdk.zip)，阅读 [接口说明](sdk/cpp/README.md) 和 [示例策略](sdk/cpp/examples)。每步从标准输入读观测，把指令写到标准输出。请把调试信息写到标准错误。
2. 另行解压 [提交模板](downloads/submission-template.zip)，修改 `ai.cpp` 和 `manifest.json` 中的队伍版本信息。ZIP 根目录直接放这两个文件，不要再套一层目录。也可参考公开样例 [前线组网](downloads/TuringSignalRelay-frontline-network-AI-v1.2.0.zip) 和 [机动增援](downloads/TuringSignalRelay-mobile-reinforcement-AI-v1.2.0.zip)。
3. 在赛事平台登录，创建或加入队伍，从「AI 版本」上传 ZIP，查看编译结果。选择本队两个可用版本自测，或向其他队伍发出练习邀请。正式赛由裁判安排。赛后从比赛记录中按局查看比分、回放和权限内的日志。
4. 常规赛换边两局，每局 15 分钟。前线版依次比较总分、最高单局分、夺取前线次数。全部相同才进入最多 3 分钟的攻防决胜。以[前线版规则](docs/FRONTLINE_RULES.md)为准，[旧版说明](docs/SERIES_RULES_V2.md)可查决胜阶段的具体操作。历史比赛沿用创建时的规则。

## 从源码开始

根目录是 R4 工程及 r4-motion 观战版本。[历史目录](archive/README.md)保留 R3、原型和历次实现，独立于当前构建。旧交接记录中的本机路径、上线计划和候选名称仅反映写作当时的状态。

| 入口 | 内容 |
| --- | --- |
| [apps/web](apps/web) · [apps/api](apps/api) | React、TypeScript、Vite 工作台与 ASP.NET Core API |
| [apps/worker](apps/worker) · [src](src) | 评测、存储、队伍和比赛服务 |
| [engine](engine) · [tools/RelayRunner](tools/RelayRunner) | 共享 C# 规则、命令行判局与回放 |
| [observer](observer) · [预编译网页](preview-assets/r4-motion) | Unity 6000.6.8f1，Built-in 管线，Windows 和 WebGL |
| [sdk](sdk) · [示例回放](examples/replays) | 选手 C++17 SDK、完整与稀疏回放 |
| [contracts](contracts) · [tests](tests) · [ops](ops) | 协议、测试、打包与本地预览 |
| [数据迁移](tools/migrate/README.md) · [历史交接](docs/重构交接文档.md) | 数据核对、回退和版本背景 |

在仓库根目录执行。需要 Python 3.11+、.NET 10 SDK、Node.js 22.12+ 和 npm。独立网页资源校验只需 Python。

~~~powershell
python -B ops/observer_preview.py r4-motion
npm --prefix apps/web ci
npm --prefix apps/web run build
python -B ops/build.py --dotnet-only
~~~

完整构建用 `python -B ops/build.py`。本地演示还需要带安全补丁的 .NET 和 ASP.NET Core 10.0.16 或更高的 10.0.x 运行时。构建和校验通过后，运行 `python -B ops/demo.py --observer r4-motion --open`，按终端提示使用临时演示账号。演示使用合成数据，不启动正式评测。WebGL 资源需要正确的 gzip 和 MIME 响应头，不能双击 HTML 代替宿主服务。

**归档时的验证边界**　前端与 11 个 .NET 项目编译通过，r4-motion 的 12 项网页资源通过完整性校验。构建末尾的 R3 基线检查仍报 5 项已有差异，单独运行旧 M1 OpenAPI 检查也会报告缺少 rounds。本次未修改基线，不能据此认定整套服务可直接重建上线。只体验观战可直接使用上面的 Windows 包。

[下载文件校验值](downloads/SHA256SUMS) · [观战验收记录](docs/diorama/verification/unity-checks.txt) · [代码与素材归档范围](archive/README.md)

公开仓库不提供隐藏官方对手、考官策略、真实参赛提交、比赛数据库、管理员密码或部署密钥。素材及第三方依赖按各自随附的许可与来源说明使用。
