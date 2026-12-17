# 电波接力 R4：R3 兼容契约与验收入口

这里的冻结对象是**用户可见行为、数据和裁判判断**，不是旧 UI 的样式，也不是上线许可。R3 源提交为 **bf564ba80c2b48458276c49a596d9e4b3454efb1**；本次参照检出为 **4a770ac6abe21901c5868bc75d8984984060f6b2**，其唯一新增是《重构指导》。以原始字节 SHA-256 为准，不转换换行、不用 Git blob ID 代替。基线不含生产数据库、账号、AI 包或回放。

- **[r3-baseline.json](r3-baseline.json)**：H01–H41 的原方法与路由、13 个 Razor 页面及显式处理器；16 张业务/Identity 表（117 列，键、外键、索引、默认、SQLite 类型/可空性）；8 个迁移；29 个裁判相关 C# 文件、固定 fixtures、SDK 和对照 Runner 的文件清单。
- **[http-and-features.md](http-and-features.md)**：功能覆盖与接口约束。H 编号与 JSON、重构指导一致；“存在路由”不等于权限正确。
- **[persistence-and-judge.md](persistence-and-judge.md)**：迁移不变量与裁判差分边界。
- **[m1.openapi.json](m1.openapi.json)**：5 个 M1 新增操作及 H10 比赛详情的增量 rounds，可用于前端生成类型，不替代其余 40 个旧接口契约。
- **[本地验收记录](local-verification-20261217.md)**：本次已验证的范围、五份合成回放及未测试项。

## 本地复验

在 R4 根目录，提供已审核过的 R3 检出目录；不要指向线上数据、端口或者旧服务。使用 Python 3.10+ 和本地 .NET 10 SDK。固定源只读，可不提供参照目录而仅对 R4 与冻结清单比对。

~~~powershell
python -B tests/contracts/verify_baseline.py --baseline-root 'C:\path\to\reviewed-r3' --api-root apps/api
python -B tests/contracts/check_m1_openapi.py
python -B tests/contracts/run_engine_diff.py --baseline-root 'C:\path\to\reviewed-r3' --dotnet 'C:\path\to\sdk\dotnet.exe' --runtime-dotnet 'C:\path\to\runtime\dotnet.exe'
~~~

1. 第一条逐一检查固定 R3、R4 内核编译源集合、运行样例、SDK、SQLite 迁移源（包括 Designer 和 Snapshot），再检查 EvaluationProcessor / SandboxClient 保持原字节且 Worker 引用同一冻结内核，旧 API 及页面处理器仍在。检查 M1 OpenAPI 的脚本会核对接口数、旧路径重合、操作 ID、Cookie/CSRF 声明和本地引用；装有本地形式校验器时才报告额外形式验证。新增路由可存在；同一旧方法路径的重复注册按失败。省略 --api-root 时该两项打印 NOT_RUN。只看参照可用 --baseline-only。
2. 第二条把固定 R3 Runner 和现有 R4 Runner / Frozen 工程分别快照到本地排除目录，用同一套 SDK 独立编译；仅运行仓库内可信合成样例。NuGet 源清空，不请求网络。对比 check、full-check 的全部制品字节，从双方记录读取逐 tick 状态摘要，再用对方程序重放每个文件、核对最终判定与产物；改写一个合成帧的摘要，要求两边均在同一 tick 拒绝。不会执行真实选手 AI、启动评测 Worker、创建账号、迁移数据库或访问服务器。报告和详细日志在 tests/contracts/.runs 下。
3. 只有摘要的 PASS 才能作为上述本地门槛证据。还必须独立验收：旧库/新库合成快照与旧账号登录、授权和对局读写、R4 Linux 沙箱和 Worker 运行、实际浏览器 3D 与移动端、发布/回滚演练。没有这些证据，不得称“完整等价”或“可切正式流量”。

如需更新审定基线，先记录来源提交、差异原因、测试矩阵和评审人；默认脚本只读。--capture 只允许对已审核的 R3 参照导出期望值，**禁止对 R4 重采样来规避失败**。静态路由解析针对此版本的字面 MapGet / MapPost / MapGroup 结构；更换注册方式时用运行时 EndpointDataSource 检测旧请求，而不是删除对应的验收项。
