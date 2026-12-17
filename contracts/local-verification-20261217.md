# 本地兼容验收记录（2026-12-17，北京时间）

**通过的是冻结内核、固定输入和源码层契约；不是生产切换验收。** R3 参照的实际 Git HEAD 为 4a770ac6，工作区当时干净；与正式源基线 bf564ba8 的差异只有新增重构指导。冻结清单 SHA-256：11923487548dfa3327d3314fb0ee80a722def7aafae8c8eb3bdadac49fc1c4b5。

| 门槛 | 结果 | 范围 |
| --- | --- | --- |
| R3 参照与 R4 内核 | PASS | 29 个裁判/快照 C# 原字节及 Frozen 项目编译链接一致；12 个 fixtures JSON、13 个 C++ SDK 文件逐字节一致。 |
| R4 评测器引用 | PASS | EvaluationProcessor / SandboxClient 与 R3 完全相同；确认 Worker → Evaluation → Frozen 项目依赖。未启动 Linux 沙箱或 Worker。 |
| SQLite 兼容层 | PASS（源码） | 8 次原迁移及设计器/快照保留，模型 16 表 / 117 列。不是实际数据库迁移回放。 |
| HTTP / Razor | PASS（源码） | 41/41 原方法+路径各有一处静态注册；13/13 原页面和显式处理器匹配。R4 新路线不纳入旧接口计数。 |
| 防漂移负例 | PASS | 测试替换一个 fixture 的摘要、隐去 H18、重复 H01，静态校验均报失败；未改源文件。 |
| R3 / R4 双 Runner | PASS | Windows；SDK 10.0.403、运行时 10.0.16。两份独立离线构建；check + full-check 共 11 个制品字节相同，状态哈希逐 tick 比较 29,099 个。规则检查 77 项，决胜 19 项，前线 22 项的成功标记在两端一致。 |
| 交叉格式 / 完整性 | PASS | 5 份回放双向读取，10/10 跑到同一最终哈希及同一结果字节；替换合成帧 4501 的摘要时两端在该帧拒绝，未生成结果。 |

| 合成回放 | tick 数 | 最终状态 SHA-256 |
| --- | ---: | --- |
| check 普通样例 | 9000 | 0e79c061531bb5d5ca0f3ca6dfda012d3d040270332e55280c35412030252ac2 |
| full-check 完整规则样例 | 9000 | 73a0868230a8c7d0b06b70bcd3dc086eba2846287bc0e440cbdf5ff892b1e4e4 |
| full-check V3 前线空动作 | 9000 | 7f17d07c8e0ac281781d838834f8f1b8224cad201d8e225d91d480aad39a71fd |
| full-check 提前完成的攻方决胜 | 299 | 2012db38107d2d4169cbebdf1ffd55f96859cf9f11252073a346dc7c30cdd4b9 |
| full-check 时限完成的守方决胜 | 1800 | e1678245a5863f3acf9dd25c27822199c571ead8e9dfc0ff86a5f4cf561ae6ff |

复验见 [README](README.md)。可审计的本次完整输出位于本机忽略目录 tests/contracts/.runs/engine-diff-6wx5reue/summary.json，无须将编译文件、合成回放或日志推上仓库。

**本记录未验收**：真实选手 AI、隔离 Linux 资源限制和调度、线上账号和权限、旧库实际迁移、Unity 画面/WebGL、多设备、公网开站。
