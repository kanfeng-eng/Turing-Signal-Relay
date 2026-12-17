# R4 第一阶段验收：旧账号 → 历史比赛 → 换边回放/下载

只使用本机环回地址、临时合成账号和生成的 R3 数据，从不读取正式库、真实选手提交或部署配置，不启动 Worker、不访问生产。二进制夹具是不可执行的标记文本。真实 Edge/Chromium 浏览器允许的网络请求仅指向本次测试地址。

## 运行

准备带安全补丁的 .NET 10 SDK/ASP.NET Core 运行时（至少 10.0.16）、Python 3 + Playwright、Edge/Chromium，以及按前端锁文件安装好的 Node 依赖。从 TSR-R4 根目录运行：

```powershell
dotnet build tests/acceptance/LegacyFixture/LegacyFixture.csproj -c Release --artifacts-path tests/acceptance/.artifacts
dotnet build tools/migrate/Migrate.csproj -c Release
dotnet build apps/api/Platform.csproj -c Release
npm --prefix apps/web run build
python tests/acceptance/acceptance.py --reverse --runtime dotnet --browser 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
```

整个过程使用独立运行目录，输出在 **tests/acceptance/work/**（Git 忽略），其中 **receipt.json** 记录是否执行真实迁移、反向校验、API/页面浏览器检查，**edge-round2.png** 是合成比赛第二局截图。可以用 **--api-only** 只运行浏览器 API 及迁移检查；**--fixture-copy-only** 用于调试，跳过迁移，不能作为迁移验收依据。

## 读验收结果

- R3 夹具用固定八个 SQLite 迁移、R3 Identity 兼容密码哈希、合成两队和独立第三队/裁判。两局各 1600 ticks 的原始回放均通过 R3 引擎逐帧回放校验；A 队先红后蓝，红 / 蓝半分分别是 50:0、0:50。
- 导入后对 16 个数据表、迁移历史和 31 个源代码、沙箱标记、原始结果、回放和日志文件验证；旧库/文件树不变。反向恢复验证的是**这一份合成 SQLite 数据**，不代表 PostgreSQL、正式库或切换后新增写入已演练。
- Edge 浏览器验证旧账号及裁判角色、归档版本标签、红蓝换边、双方各自 TXT/JSON 下载、资源访问隔离（对手日志/原始产物 403、其他队 404、匿名 401），并检查展示投影允许显示双方模型。不把投影或 2D 测试算作 Unity WebGL 播放验证。
## 真实 3D 与缺资源回退是两项测试

默认不挂 WebGL 静态资源：点击「打开 3D 回放」必须有明确不可用提示，2D 简图仍须能播放、拖动和显示正确比分。若已用项目的本地资源校验脚本恢复了可信的 R3 公共观察器资源，可在上面的 Python 命令再加：

    --webgl-dir apps/api/wwwroot/observer

此时测试要求第二局的 Unity iframe 请求真实蓝侧回放，并验证 Unity 实际加载、帧数、时长与播放 tick 推进；生成 edge-round2-unity.png。此项通过代表已验收 R4 接入复用的 WebGL 成品，不代表已重新构建 Unity、验证桌面客户端或通过生产切换。没有静态包时勿使用该参数。
