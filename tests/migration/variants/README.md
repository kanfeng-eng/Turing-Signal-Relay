# R3 历史边界合成夹具

仅在 tests/acceptance/work 下生成一次性 R3 副本，完全不读生产。构建根项目后再运行：

    dotnet build tests/migration/variants/Variants.csproj -c Release -p:RestoreLockedMode=true
    python -B tests/migration/variants/run.py C:/path/to/patched/dotnet.exe

自动运行冻结 Runner full-check：两局复用同一可信前线空指令样例但交换席位，第三局使用实际攻防回放。逐帧重演验证每局，用 RelaySeries.Aggregate 证明确实进入决胜、B 红方进攻而 A 蓝方防守获胜，按 SHA 登记原件，保每局双方的样例 stderr。另加入独立无队伍用户、没有按账户归属标记且未过期的旧队伍范围约战、一场两次中断后失败且只有两个尝试日志的记录，不伪造失败赛果。

2026-12-17 实跑 SQLite 正向导入/verify、反向导出/verify 全部成功（46 文件、3,724,679 B，决胜局 1,800 ticks）。独立对比各源文件 SHA、旧库字节、三局换边与胜者、第三局本队标记、失败重试归属、未入队及旧邀请归属、外键。没有用这套夹具另跑 PG，也未验浏览器旧邀请或第三局下载操作。