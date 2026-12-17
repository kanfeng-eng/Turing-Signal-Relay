# M3：真正隔离的 Linux 沙箱验收

**状态：未执行。** 现有 Windows/Cloud 只能证明构建、队列事务、合成回放和文件验收器。不能据此启用正式 Worker，不能把假审计、宿主直跑、R3 历史或真实队伍比赛当作 R4 隔离证据。

## 一次性隔离环境

使用**单独授权的 Linux x86-64 虚机/主机**。不可使用线上服务器、实验室训练机、含正式备份的机器或已在运行其他 Worker 的沙箱目录。单站只绑定回环，不开放注册公网入口。需要：

- 支持的 .NET SDK，.NET / ASP.NET Core 10.0.16 或更新的同系列安全补丁。
- 审过的原版 helper、固定提交 d8415bc8eea43cdd413daba25af63127019a1189 的 nsjail、编译和运行 seccomp 策略、g++-13 与字节一致的 R4 C++ SDK。
- 实际挂载并正确配置的 cgroup v2，memory、pids、cpu 由受控监督器使用；仍使用原进程、内存和时间上限，不关闭 seccomp、网络、目录或权限隔离。
- 独立最低权限的服务身份和预置的 R4 沙箱独占锁。日志、源码、沙箱二进制、编译诊断、运行目录与数据目录拒绝普通账户访问。R3 参考安装脚本不是 R4 部署器：在嵌套目录运行它会算错 SDK 根，也不准备 R4 的锁及这次的权限门。由负责该隔离主机的运维核对安装和路径，不能拿旧命令覆盖正式机器。

使用服务身份运行只读门（不使用 sudo，不启动 nsjail）：

~~~bash
python3 -B tests/worker/linux_lab_gate.py --runtime /path/to/audited/dotnet \
  --nsjail-sha256 <audited-binary-digest> --data /path/to/disposable/data
~~~

该门拒绝沙箱编译/运行目录和合成赛场数据可被其他用户直接读写的模式，也不接受未经专门复核的命名 ACL。它不测试真实服务 UID/组配置、核准委托写入、sudoers 或当前监督器能运行任务。另以**独立普通的合成系统用户**对已知的合成样本做只读权限判断：先由授权人员确认样本真实存在，再确认普通用户不能列目录、读取编译二进制/编译信息/日志/回放（也不能写流程控制文件）；检查有效组不属于服务组。不读任何正式记录，不为测试执行文件，不自动改宿主权限。任一项非绿即停止。

## 真验收流程

1. 用固定基线自带的迁移入口在隔离目录建**空** R3 库，使用正常迁移预检、快照 SHA256、导入和核验还原到全新的专用 SQLite 目标。对于实际完整校验过的空库，可按常规迁移流程得到真实的 verified 账本；不要使用放宽校验的 --fixture，不改写 fixture 标记，不伪造 PG 标记。按 Worker README 由运维批准专用根与 sandbox，使用真实接管材料分别跑 verify-config 和 verify-database。PG 版在另一专用库独立设定标记、核对 advisory lock 和同会话所有权，SQLite 通过不能替代 PG。
2. 在新目录生成三份无策略的固定测试源码包：两个分别接受每帧但不发指令，第三个只产生可预期的编译诊断。不编译或运行下载的样例，不让选手参与。

   ~~~bash
   python3 -B tests/worker/linux_lab_sources.py /path/to/new-canary-sources
   ~~~

   在**回环** R4 页面/API 使用新合成团队上传，保存两个成功提交的 ID、源码摘要及故意编译失败的 ID。确认任务实际入队后，才获准启动本机临时 Worker，固定 TSR_WORKER_RESULT_PROTOCOL=r4-atomic-v1。同机只有一个监督器和消费进程，开始前保留队列、日志、配置和时间线；不安装或改动正式服务。
3. 检查两个正常编译由同版 SDK/verifier 产生，状态 ready，确切源码/二进制摘要绑定。故意错误的编译应 failed 尝试一次，不把选手代码错误当基础设施重试。用该队两个版本提交一场**队内自测**，记下比赛 ID、初始种子、已锁版本和预定攻方。正常两边镜像各 9,000 tick，0:0 才有第 3 局，守方在 1,800 tick 超时获胜；终局记录按局次及双方提交对齐。检查两边及各局的真实监督器日志、cgroup CPU/memory/PID 表、现场无公网暴露，不能只看结果 JSON 中的一个布尔值。
4. 同一隔离运行另测两类恢复，各用单独合成比赛：
   - 在**确认为本次实验 Worker** 的活动局、结果尚未封存时受控停止。记录当时状态，重启相同协议一次，预期原尝试留作证据、新 attempt=2，最终只有一份登记，没有重复比分/赛程/队员数据。必须实际观察停止点；竞速没命中就记“未覆盖”。
   - 在封存/原子发布完成且 DB 尚未登记时受控中断，重启应继续登记**同一次尝试**，不重新启动比赛、不重复记产物。捕获不到真实窗口就保留原有可移植的注入证据，不能拿它冒充现场恢复。文件缺件、错和冲突不自动删证据。
5. 线下归档前停写并做一致的 **SQLite** 快照。专用证据根需包含 m3-lab-plan.json 与 data/（库、固定两份源码与 compilation.json、所选合成赛的结果树和其必要的前次未封存目录）。不包含密钥、真实项目、可执行文件或真实参赛记录。离线核验：
   ~~~bash
   python3 -B tests/worker/linux_result_evidence.py /path/to/local-synthetic-evidence \
       --runtime /path/to/audited/dotnet --runner /path/to/frozen/RelayRunner.dll
   ~~~

   计划在入队时登记，不从结果反推预期。字段定义：schema=tsr-worker-lab-v1、syntheticOnly=true、matchId（32 位小写十六进制）、submissionIds（按 A/B 两个固定 ID）、sourceSha256（同序，各 64 位小写）、seed（实际已锁种子）、attempt（1 或 2）、mode（clean、interrupted-before-seal、resumed-sealed-attempt），expectedFailedSubmission 是可选的本次故意错误源码提交 ID。不要将 SQLite WAL 主文件单独当快照。离线检查即使全过，也只证明快照、封签、报表语义和冻结引擎重放相符；真正的沙箱运行、cgroup 限额、普通账号不可访问、断点与清理，需要相应的隔离主机时间线和独立见证。

成功用例和失败/恢复用例同时通过，且日志/编译二进制权限异常为零，才关闭 M3 的真实隔离门。仍不能因此自行启动正式系统。

## 本地只读/纯规则自测

~~~powershell
python -B tests/worker/test_linux_evidence.py --runtime <patched-dotnet> --runner <RelayRunner.dll>
~~~

测试由冻结规则新生成两局与决胜的真实**合成**回放。编译状态、监督器日志和 cgroup 字段是刻意的测试替身；验证路径、摘要、源/版本锁定及规则回放用，不代表实际执行。不会编译/运行任何 AI，不调用 sudo，不启动 Worker 或沙箱。
