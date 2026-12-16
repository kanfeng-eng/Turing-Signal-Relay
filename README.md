# 电波接力 · 图灵杯 AI 对战平台

在这个仓库拉取一次即可获得比赛平台、评测后端、完整 Unity 观战工程、C++17 SDK 和构建/交接说明。不用再从历史分支拿补丁或拼装观战源码。安装工具链和提供各环境批准的配置仍然是必要步骤。

| 目录 | 内容 |
| --- | --- |
| game/ | Unity 6.0.6 的项目设置、素材与观战端；纯 C# 规则同时供后端评测引用 |
| server/Platform/ | ASP.NET Core 网站、API、队伍与 AI 版本、比赛结果及回放 |
| server/Evaluation/、server/Worker/ | 规则集成、SQLite 迁移、编译评测及队列 |
| sdk/cpp/、tools/RelayRunner/ | 按固定协议接入的 C++17 SDK、示范和本地评测工具 |
| deploy/、fixtures/、tests/ | 构建脚本、部署模板、固定规则和测试 |

## 构建

1. **WebGL 观战端**：在安装 Unity **6000.6.8f1** 及 Web Build Support 的 Windows 上，从仓库根运行：
   ~~~powershell
   pwsh -File tools/build-observer-webgl.ps1
   ~~~
   使用新的 `artifacts/webgl-*/observer/` 输出目录；不加回放参数时用合成演示。桌面端生成方法、模型和字体来源见 [3D 观战说明](OBSERVER_SOURCE.md)。
2. **Linux 服务端**：在 x86_64 Linux 上安装受支持的 .NET 10 SDK 和 .NET / ASP.NET Core 10.0.16 或其后的 10.0 稳定安全补丁。把上一步的完整 WebGL 目录带到构建机，确认文件来源，然后运行：
   ~~~bash
   bash deploy/build-release.sh /path/to/new-release /path/to/observer
   ~~~
   这会锁定依赖、构建 Platform 和 Worker、比对共同的 Evaluation.dll、检查 3D 资源及两份固定评测输入，再生成 SHA256SUMS。它不会连接生产、迁移正式数据库、启动服务或开启功能。
3. **下载区**：运行 `python3 tools/package-downloads.py /path/to/new-downloads` 生成 SDK、参赛包模板与前线规则说明。观战客户端需按第 1 步中的桌面构建说明另行打包；站点 /downloads/ 不由 .NET 发布目录自动覆盖。更多见[同事上线交接](docs/DEPLOYMENT-HANDOFF.md)。

日常开发和分支协作见 [CONTRIBUTING.md](CONTRIBUTING.md)。仓库只收录代码、可再生构建材料、规则和明确可公开的合成示例；不包括生产账号/库/数据/密钥、选手提交和回放、真实服务器配置、Unity 编辑器或部署二进制。主分支上的代码不代表线上已经部署。
