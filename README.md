# 电波接力 R4｜本机可运行候选

**交接入口：** [重构交接文档](docs/重构交接文档.md)。同事请先按文档接手 M3 Linux 沙箱验收、M4 真进程规则对照与 M5 迁移演练；R4 尚未上线，生产 R3 仍单独维护。

**最新：** [M3 进程恢复、M4 独立裁判与本地复核](docs/M3-M4-20261217.md)。已在全新临时目录离线构建并启动合成预览。真实 Linux 隔离评测尚未通过，勿将本包切入生产。

**先用合成数据验证这条路线：登录 → 比赛记录 → 历史版本 → 第二局蓝方 → 3D 实播 → 本队日志/JSON。** 新工程与原 R3 并列，原代码和原数据库无需先升级。当前已验证队伍、版本、三类练习、裁判、历史回放和双向迁移的本机流程。隔离 Linux、正式旧库和发布仍需独立验收。

- [本轮验收与剩余门槛](docs/后续验收.md) · [第一阶段验收](docs/验收记录.md) · [切换与回退准备](docs/上线准备与回退.md) · [数据迁移和退回手册](tools/migrate/README.md) · [重构指导原文](docs/重构指导.md)
- [HTTP、数据和裁判契约](contracts/README.md) · [前端说明](apps/web/README.md) · [Worker 只读检查](apps/worker/README.md) · [Unity 来源与构建](docs/OBSERVER_SOURCE.md)

## 1. 快速体验

**原 Windows 工作目录**有一个本机专用的「本地合成演示.cmd」。依赖和临时 .NET 运行时仍在本机时，双击即可。等待输出本机地址后打开登录页。示例账号 **fixture-r4-north**，示例密码 **Synthetic_R4!NotARealPassword_2026**。这是脚本临时生成的测试账号，不是正式账号。登录后进入“我的比赛”，打开“旧北岸灯塔”对局，选择**第二局**。A 队切至蓝方，本队日志应有 team=A，下载 JSON 的 ownSide=1；3D 可见双方，导出仅本队。

该入口只使用回环端口，不开放局域网，不连接 PostgreSQL 或正式服务，不启动 Worker。按 Ctrl+C 或等待 30 分钟会停止并清理本次样例。若本机临时运行时已被清理，改用下方可移植命令。

**从交付包启动**：解压到新的空目录，打开 PowerShell，进入包含本说明的 TSR-R4 目录。需要 Python 3.11+、.NET 10 SDK（本次 10.0.403）、带安全补丁的 .NET/ASP.NET Core 10.0.16 或以上 10.0.x 运行时、Node.js 22.12+ 及 npm（建议 Node 24）。构建需 NuGet 与 npm 包源或事先准备好的离线缓存。

~~~powershell
python -B ops/build.py
if ($LASTEXITCODE) { throw '构建失败' }
python -B ops/demo.py --open
~~~

- SDK 和运行时若不在同一路径：构建传 --sdk 指向 SDK 的 dotnet，演示传 --runtime 指向带完整 ASP.NET Core 运行时的 dotnet；--check 只测启动后退出，不开浏览器。
- 构建固定 NuGet 锁文件和 npm 锁文件，核验旧源契约、OpenAPI 与生成的 TypeScript；可用 --nuget-source 指向审核过的离线源、--installed-web 跳过已安装的 npm 依赖，或 --dotnet-only 仅构建 .NET。
- 本地交付 ZIP 含已校验的 R3 WebGL 10 个静态资源及来源许可。执行 `python -B ops/restore_observer.py` 可验证字节、gzip 和四个资源链接。纯源码检出没有这些二进制时，可附加 --archive 指向原 R3 canary-v1 归档；只提取匹配摘要的 10 个文件。没有资源时显示 2D 回退，不把它当作 3D 成功。
- 手动调试采用同域代理：Vite 默认 127.0.0.1:5173 → 测试 API 127.0.0.1:5184。两者都不应面向公网；严禁把 TSR_DATA 或 TSR_POSTGRES 指向正在使用的源库。SQLite API 启动时会做兼容升级，所以不要用 API 盘点原数据。

## 2. 工程分工

| 目录 | 用途 |
|---|---|
| apps/web | React + TypeScript：会话、建队与成员邀请、AI 上传管理、约战信箱、自测/官方 AI、裁判、历史比分和回放 |
| apps/api · src/contest | ASP.NET Core 会话、候选分页、按局权限；旧 HTTP/Razor 暂作兼容适配器 |
| src/storage | SQLite 旧迁移、PG 映射、Identity、R3 事务与评测兼容实现 |
| apps/worker · tools/RelayRunner | 服务准入、单实例检查、配置/库只读核验；命令行重放、逐帧差分 |
| engine · observer · sdk · fixtures | 冻结裁判的编译入口、Unity 工程、C++ SDK、评测固定输入 |
| tools/migrate | 独立只读预检、导入、双向核对和回退工具，不需要运行 Web 或 Worker |
| contracts · tests | R3 行为清单、OpenAPI、对照回放、R3 合成数据、浏览器及数据库测试 |
| ops | 本地调试、固定资源恢复、交付自检；r3-reference 仅是旧运维配置参照，不能按原路径部署 R4 |

## 3. 复验与下一步

从上往下运行。浏览器检查需已安装 Python Playwright 和兼容的 Edge/Chromium。本机临时 PostgreSQL 要求可执行的 initdb、pg_ctl、createdb、psql 和完整 share/lib，脚本自行创建/停止本次专用实例，不能传入已有连接。Linux 请用普通非 root 用户。

~~~powershell
$rt = (Get-Command dotnet).Source
$edge = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
python -B tests/migration/rejections.py --runtime $rt
python -B tests/acceptance/acceptance.py --reverse --webgl-dir apps/api/wwwroot/observer --runtime $rt --browser $edge
python -B tests/migration/roundtrip.py --runtime $rt --pg-bin 'C:\path\to\pgsql\bin' --api apps/api/bin/Release/net10.0/Platform.dll
~~~

真实迁移前必须看[迁移手册](tools/migrate/README.md)。只跑合成用例绝不代表获准切换，**不要用 --fixture 跳过真实数据校验**。M2 工作台和本地回放主项已过，仍应补低配真机。M3 隔离 Linux 沙箱、M4 的真实隔离进程规则对照、M5 获准真实旧数据与故障恢复、M6 切换未签字。此交付不含真实账号、正式比赛、参赛源码、私钥、生产配置、官方 AI 包或部署凭据。
## 4. 本轮新入口

- 登录后侧栏：我的队伍、AI 版本、练习、约战信箱；裁判账号显示裁判工作台。AI 版本页面提供生成的 SDK、参赛模板、规则说明。原 R3 继续保留 HTTP 和 Razor 兼容接口。
- 若已把单独的候选资源解压进本工程，先执行 python -B ops/observer_preview.py r4-wide，再执行 python -B ops/demo.py --observer r4-wide --open，可以试新的宽屏、山谷及决胜岛；默认演示仍用已核验的 R3 包，不混用。
- 复查 [M5 规模演练](docs/M5-演练.md)、[新规则候选](src/adjudication/README.md) 和 [可恢复评测](apps/worker/README.md)。测试窗口没有真实数据，也不会启动评测。