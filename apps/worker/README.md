# R4 Worker：独立运行和验收

构建入口 apps/worker/Worker.csproj。唯一的正式入口 serve 要求独立已批准的 Linux 环境，不能靠修改环境变量把开发机当正式沙箱。R4 重构阶段不启动正式服务。

- verify-config：只读取明确指定的配置、审核文件、两份冻结输入，核对权限、摘要和范围；不打开数据库、不给评测开闸。
- verify-database：同样先验配置，再只读验证目标。SQLite 必须已迁移；PostgreSQL 要求目标数据表 R4Migration 的 r4-pg-1 标记、源快照校验值与 Verdict（verified）均匹配。不启动 Worker。
- serve：另需原 Linux helper、全机共享且预置的交接锁和数据根独占锁；PostgreSQL 在非池化、持续打开的评测连接持有同数据库级独占会话锁。验证不通过、丢失会话或遇到其他所有者时停止，不降级、不开第二个 Worker。
- 旧 bootstrap 命令仅用于开发者自建的可信 Unity 裁判，不可以传选手或下载的可执行文件。

## 运营方提供

TSR_DATA 和 TSR_REPOSITORY 必须是独立的绝对本地路径。数据根含实际 submissions 和 matches 目录；SQLite 还需迁移后的 contest.db。设置 TSR_POSTGRES 明确选择 PostgreSQL；连接由服务自身的私有配置提供，不写到接管证据。Worker 不建库、不迁移，不调用生产反向恢复，也不发起验收比赛。

TSR_WORKER_ADMISSION 指向两个根目录之外的运营方私有 JSON。schema 固定 tsr-worker-admission-v1；字段 provider（sqlite / postgresql）、verdict（verified）、dataRoot、repositoryRoot、sandboxHelper（/usr/local/libexec/tsr-sandbox）、sandboxRunsRoot（/var/lib/tsr-sandbox/runs）、snapshotSha256（64 位小写）。SQLite 另需数据根同级 migration-ledger.json，schema=tsr-migration-v1，provider=sqlite，verdict=verified，snapshotSha256 一致。fixture 不能进入 serve。PostgreSQL 的迁移标记在目标数据库中，不能用本地报告替代。真正的数据/文件/身份恢复仍由迁移演练批准，这些检查不是自动授权。

Linux 启动前服务运行者须准备 /var/lib/tsr-sandbox/worker-r4.lock，仅开放给获准 Worker；只能在旧 Worker 已停止且这套 runner 目录确定为本实例独占后交接。防止 R3 和 R4 对同一目录同时写入属于上线前提。长任务期间不持数据库事务；队列、固定匹配与裁判规则仍由受控的存储评测器承载。

## 本机自测

    python apps/worker/tests/test_local_admission.py WORKER_DLL --dotnet PATCHED_DOTNET

用已知的 R3 Platform.dll 可另加 --baseline-platform 测试空库迁移后的只读检查。脚本从不执行 serve，不调用 sandbox，不编译或启动任何对手。
## M3 候选：短事务领取、原子发布和恢复

原 R3 处理器继续作为默认（r3-compatible）。新增 **TSR_WORKER_RESULT_PROTOCOL=r4-atomic-v1** 仅供经批准的隔离 Linux 验真，不降低既有文件/数据库/主机锁的准入检查。新的处理器复用原 SandboxClient、规则、队列优先级、两次基础设施尝试和回放校验。正式切换前不能仅凭本文或本地测试启用。

- 领取先选到期正式赛，然后最早待编译，最后普通比赛。同优先级有稳定 ID 排序；条件更新包含旧状态与尝试号。耗时运行不持数据库事务。
- 结果先写私有 evaluation-staging/{id}/attempt-{n}；只有通过原规则生产并匹配本次尝试、文件摘要完整后，才在同文件系统内改名为原路径 matches/{id}/attempt-{n}。阶段目录不是迁移目标；载入时使用审核过的文件根。比赛运行中只有旧观战令牌及原有可见角色能读按局的 snapshot。
- 恢复优先检查已封存的暂存或已发布未登记的记录，不重新评测同一已验证结果。旧 claim、损坏摘要、无封签不准结算，终态按原权限核查。失败文件保留作隔离证据，不擅自删除。
- 数据库以 ID、running、尝试号和路径条件提交状态及原件登记；两个操作必须同事务。在恢复过程中不要切另一协议。进程/事务在不同时刻崩溃的注入只覆盖本地文件/数据库，不能声称实际隔离组件异常都已经验完。

运行具有安全补丁的本机 SDK build 后复验：

    python -B tests/worker/proof.py --runtime <patched-dotnet>
    python -B tests/worker/proof.py --runtime <patched-dotnet> --pg-bin <local-disposable-pg-bin>

测试只用生成的公开合成样例、临时 SQLite/PG 和纯结果发布；不执行 Worker serve、第三方 AI 或 sandbox 指令。


 
## M3 真隔离验收交接

使用 [Linux 专用验收手册](../../tests/worker/LINUX-LAB-ACCEPTANCE.md)。该手册区分只读主机/权限门、固定合成源码、真正隔离的编译/对局和离线封签回放核对。普通用户可读写沙箱或赛场私有文件、缺 cgroup v2 或隔离监督器，都必须停止。Windows 测试替身与冻结规则重放不是 Linux Worker 通过，不能据此上线。

### 私有回环：真实测试进程中断与接管

复用已有 QueueProof 项目（不新增 csproj）。先按根 README 构建 R4 API、Worker、Migrate、LegacyFixture，再执行：

    dotnet build tests/worker/QueueProof/QueueProof.csproj -c Release -p:RestoreLockedMode=true --artifacts-path tests/worker/.build
    python -B tests/worker/process_recovery.py --runtime <patched-dotnet>

脚本在全新临时合成库、回环站点和两个自建子进程上验证：已领取但未封签的任务重试、封签改名后但未登记的结果恢复同一尝试且不重复结算；活动进程持锁时拒绝接管，不按墙钟抢占；旧尝试不能改进度或结果。裁判仍可读当前局实时快照，本队日志只能在完成后下载，失败仍显示已获准的诊断。SQLite 正例还用独立空库严格迁移执行只读 CLI，核对源、目标、队列不变。

已有本机 PostgreSQL 工具时可加 --pg-bin <approved-local-pg-bin>，只创建和清理测试自己的临时 127.0.0.1 集群，额外核对同库独占会话；不接收既有数据库地址。这里的强制结束子进程不等于主机断电、真正 Linux Worker serve、编译或对局验收，也不替代上面的专用 Linux 真验收。

