# 迁移运行手册｜R3 → R4 → 全新 R3

本工具只迁移**已授权、已停写、在隔离环境中的副本**。兼容基线是文档指定的 R3：8 个准确的 EF 迁移 ID、16 张业务表、117 列，最后一个迁移为 20261216111000_PilotTeamDossierConsent。无历史表、过早版本或未知结构必须停下核对；不要启动平台去“自动修复”原库。默认目标为全新的 SQLite 布局；指定 --postgres 后正向目标为专用 PostgreSQL，反迁源为 PostgreSQL。

## 准备

1. 核查比赛和编译已停写，确保没有 running / compiling。先保留独立可恢复快照，禁止把主库文件当成包含 WAL 的完整备份。只对受控副本运行命令，R3 保持原样。操作员应另行核实加密备份、可用磁盘和内存：本版在内存构建 SQLite 一致副本及结构化行，不是无限规模流式导入器。
2. 两个独立来源：data 内有 contest.db、submissions/{id} 与 matches/{id}/attempt-*，另有 sandbox/submissions/{id}/ai 与编译清单。输入输出目录必须相互独立，不允许目录链接、路径穿越或把导入目标设在扫描树中。根目录和父目录先建好，目标本身必须不存在。Linux 推荐使用私有 0700 目录和 umask 077，Windows 用仅操作员可访问的加密目录。
3. 若含已加密的登记联系方式，必须从可信安全备份恢复对应的 data/keys，并在所有相关步骤指定 --include-keyring。该选项会把密钥复制进目标的受保护 data/keys，工具**不提供磁盘加密**。它用原应用名和用途只验证能否解密，不生成新密钥，不记录地址。默认不复制密钥；缺少必要密钥直接失败。不要使用来自选手的密钥文件，也不要把包含真实数据的根给别人或提交到 Git。
4. 在首次写入前查看预计官方 AI 数量、在用/归档版本数、队伍、末次时间、比赛与产物数，和授权旧库记录独立核对。合成测试的 22 个官方占位项不能补回任何旧 AI。不允许因缺件而重建已删除记录、替换旧版本、执行二进制或重跑比赛。

## 示例：PowerShell，离线新库

从工程根目录运行。先按根目录说明构建。下面路径均为示例，请使用本次批准的新目录。凭据仅由受控环境注入。核验一旦失败，程序返回 2，报告只含错误类别及程序定位；不要继续启动服务。

~~~powershell
$rt = (Get-Command dotnet).Source
$m = 'tools/migrate/bin/Release/net10.0/Migrate.dll'
$src = 'E:\secure\r3-copy\data'
$sb  = 'E:\secure\r3-copy\sandbox'
$dst = 'E:\secure\r4-new'
$back = 'E:\secure\return-new'
$keys = @()    # 仅在已审核的密钥环及受保护目录中改为 @('--include-keyring')
$provider = @() # SQLite。若目标是新的专用 PostgreSQL，改为 @('--postgres')
function Invoke-Migration {
    $r = & $rt $m @args
    if ($LASTEXITCODE -ne 0) { throw '验证失败，停止' }
    ($r -join [Environment]::NewLine) | ConvertFrom-Json
}
$review = Invoke-Migration inspect --source $src --sandbox $sb @keys
$review | ConvertTo-Json -Depth 8
~~~

人工检查上一步。核对状态、数目、时间、文件量及批准的快照 SHA-256。非合成的 import 和 reverse 必须传预检指纹；预检后源有变化就拒绝。若使用 PG，事先由受信配置提供 TSR_POSTGRES，显式指定 Host、Database，库名必须以 r4_ 开头，public 必须全空，不得复用已经投用的库。目标初始 DDL 由锁定的 PG EF 模型生成；只使用 r4-pg-1 标记，**不**把 SQLite EF 历史复制给 PG。

~~~powershell
$sha = $review.snapshotSha256
$import = Invoke-Migration import --source $src --sandbox $sb --dest $dst --expect-sha256 $sha @keys @provider
$check = Invoke-Migration verify --source $src --sandbox $sb --dest $dst --expect-sha256 $sha @keys @provider
$check | ConvertTo-Json -Depth 8
~~~

- 在目标接收任何写入前再运行一次 import。完全相同才返回 already-identical；不同就停止，不合并、不覆盖。verify 应为 identical。只比较数量不够：同时核对主键差集、按声明类型编码的行摘要及文件路径/字节数/SHA-256。PG 还核对迁移标记、表名和列名；不是完整的约束审计。
- 目录内 data 和 sandbox 分开保存。SQLite 目标有 data/contest.db；PG 目标仅写文件，库独立存在。migration-ledger.json 与 manifest.private.jsonl 在目标根中，后者含相对路径，只能在受控环境审阅。未进入目标的运行配置、下载别名、网站静态资源、Linux 助手、工具链和隔离策略必须由运营单独还原。
- SQLite 用 BackupDatabase 读已提交的 WAL。导入会校验队长、本队版本、已接受约战、来源与二进制摘要、登记产物和每局原始回放/结果/两边 stderr；保留允许目录中的其他尝试和同目录文件。请额外复核孤儿、异常权限和旧派生缓存，不以缓存代替回放。非合成 ready 必须有双编译清单、合法摘要和 ELF 文件头。这不代表可执行或有资格参赛，复制时**不恢复原始执行位**，需先对照批准的 SDK、策略与文件归属，再由受控沙箱接管。
- 插入时先用户后队伍再补 TeamId，不关外键；PG 的业务时刻为 .NET UTC ticks，Identity LockoutEnd 用含原始偏移的往返格式。队名原文、ID、null 与空串、上传归属和历史标签不靠猜测改写。
- 中断后可能留下 .r4-import-* 隔离目录。数据库事务和文件改名不是一个分布式事务；如果 PG 已提交但目录未发布，不能拿该库接客，也不能盲目重试到同一非空目标。由运营隔离失败目标，记录证据，重新准备全新目标。禁止删除原数据解决冲突。

## 已产生新写入时如何回退

先停写并保全**当前** R4 库及两个文件根。原始备份只适用于从未接收新写入的情况。下面从当前 R4 的同步副本出发，回退至另一个全新 SQLite 目录；PG 情形须保留同一个 --postgres 选项和受控连接。先运行预检，再复核当前指纹，不能复用首次导入前的指纹。

~~~powershell
$data = Join-Path $dst data
$sandbox = Join-Path $dst sandbox
$now = Invoke-Migration inspect --source $data --sandbox $sandbox @keys @provider
$now | ConvertTo-Json -Depth 8
# 审核当前快照后，才运行下面两行
Invoke-Migration reverse --source $data --sandbox $sandbox --dest $back --expect-sha256 $now.snapshotSha256 @keys @provider
Invoke-Migration verify --reverse --source $data --sandbox $sandbox --dest $back --expect-sha256 $now.snapshotSha256 @keys @provider
~~~

再用独立副本复核账号、历史版本与分局权限、比分、来源、原件、锁定、审核、官方队、后增记录和被保护字段，并测试 Linux 中的执行与隔离。任何无法表达的新字段、缺件、哈希差异或权限异常均阻断切换；保留维护模式，在新系统修复。命令本身不会改配置、切流量或启动 Worker。即使 ledger.verdict=verified 也只表示导入器通过，绝不是完整上线许可。