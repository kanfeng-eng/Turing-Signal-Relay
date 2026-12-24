from pathlib import Path
import hashlib
here=Path(__file__).resolve().parent
expected={
    "Turing-Signal-Relay-2893be82-r2-source.zip":"99dfb33c7f545f7626c9cbb55b76830e31d8a5331c2a6095b53c3cfacbd28fcd",
    "Turing-Signal-Relay-2893be82-r2-linux-offline.tar.gz":"4eacac0e448aa728de2cba32350e6228d911d0ab212027758447a5e96d841ddd"
}
for k,v in expected.items():assert hashlib.sha256((here/k).read_bytes()).hexdigest()==v
doc="""# 电波接力：2893be82 修复版 R2 本地交接

**使用含 r2 的下列两件制品，以此处摘要和配套 .sha256 为准。** 早期 full-platform-source-20261216 的初版归档，以及此目录 ui-hotfix-source.zip（只含网页修复）都不是完整替代品。不得用旧包直接覆盖新版。独立 replay-ux-local 是未上线的回放按钮优化验证，不属于 R2。这里没有生产数据库、玩家 AI、正式回放、生产口令或密钥打包进下列制品。

"""+''.join(f'- {k}，{(here/k).stat().st_size} 字节，SHA256：{v}\n' for k,v in expected.items())+"""
## 内容边界

- 源包有 174 个文件，含前端缺失的 29 个文件与 Worker 缺失的 2 个输入，以及源码清单、发布门禁、构建和交接说明。第三方 Tabler 1.8.0 许可和来源随附；29 个文件与三套同源副本相同，CSS 使用同站资源。
- Linux 包有 94 个文件。原版 62 个非清单文件完全不变，另加 31 个文件并重算 SHA256SUMS。是资源修复包，不替换或改写核心 DLL、Unity 包、沙箱、SDK 或权限代码。框架依赖运行时仍需单独提供。独立比对发布包 platform/Evaluation.dll 和 worker/Evaluation.dll 两份字节一致。
- 两个输入是原站 fixtures/protocol/relay-full-config.json、fixtures/world/map-v1.json。已与既有项目、原始两版发布目录、公开 SDK 四份数据交叉比对；需放在运行中 Worker 实际 TSR_REPOSITORY 根下，并确认该服务账号可读。服务健康检查不等于比赛能执行。
- 环境配置与数据库不随包。原站使用获准的旧版 OfficialAi:Enabled，以及原站获准的 HTTP 注册例外 Registration:AllowHttp；仅在原站按现有策略保留，检查环境变量是否覆盖，不要把示例默认值直接覆盖到原站。HTTP 不加密，请勿复用其他密码；新环境默认仍按 HTTPS 注册，不继承原站例外。试炼、复赛和结赛登记不是此轮需求。
- 包内 README 请按原约束复核系统环境。仅检查源和发布树的命令：在解压后的 platform-release 运行 python3 tests/verify_webroot.py，python3 tests/verify_worker_inputs.py；对解包的发布目录运行 python3 tests/verify_webroot.py /解包目录/platform/wwwroot --observer 及 python3 tests/verify_worker_inputs.py /解包目录，再于发布根目录运行 sha256sum -c SHA256SUMS。不是自动部署脚本。
- 不得从这份文档假定具备上线条件。必须先按运维约定核对配置、备份、可恢复性、服务用户读权限、SDK 与沙箱；在隔离环境验证编译和完整合成对局，禁止在生产冒用选手账号测试。防漏脚本对缺失静态文件、缺少规则文件、地图摘要变化、Tabler 篡改或关闭观战入口均拒绝。

## 本机回归范围

- 选手界面、移动端导航、注册与登录建队、官方 AI 表单挑战排队均使用合成账号和临时数据；没有创建正式账号或真实排队。注册例外与官方 AI 配置热更新均在同进程验证；注册校验、防伪和限频保留。
- 对局缺少规则或地图均可重现自动尝试两次后失败、无回放。补回两者后的空输入规则测试为 9000 + 9000 + 1800 tick，不代表生产沙箱实赛，更不会自动重跑失败记录。
- 同版独立浏览器使用合成回放确认两局换边、可见双方角色和四档速度，下载只含本队的信息。真实选手个别对局仍需看其实际状态与访问权限。
- 另从 R2 源 ZIP 全新解压，使用本机 SDK 10.0.403 + 已缓存的锁定包做 Platform 与 Worker 的 Linux x64 交叉发布。发布前后门禁均通过，锁定源码文件未变化，既有 Unity 资源加入后校验通过。该测试未执行 Linux 进程，不等于生产环境运行验收，不取代常规联网依赖审计和要求的正式 SDK / 已修补运行时。
"""
(here/'README-R2-使用前必读.md').write_bytes(doc.encode())
print('README',len(doc), 'characters')