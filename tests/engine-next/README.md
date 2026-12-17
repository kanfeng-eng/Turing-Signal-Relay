# 候选裁判与 R3 的独立对照

从根目录执行，只使用审核过的旧 R3 源码目录（冻结清单逐文件校验）、本工程固定公开合成夹具和已安装的 .NET SDK/运行时；没有依赖下载，不调用 Worker 或不可信 AI。

    python -B tests/engine-next/diff.py --baseline-root C:\path\to\pinned-r3 --dotnet C:\path\to\sdk\dotnet.exe --runtime C:\path\to\runtime\dotnet.exe

工具分别重新构建 R3 和候选（NuGet 清空），只调用 check、full-check 与 verify。11 份产物比较完整文件字节，因而覆盖初帧、命令序列、逐 tick 状态摘要和采集到的最终结果。5 个回放也逐一以另一边重新播放并比较结果；手动改坏第 4501 tick 的摘要时两边都必须拒绝、不得生成结果。

候选 Runner 可单独构建 tests/engine-next/RunnerNext.csproj，刻意不提供 AI 运行、系列队列、服务和部署入口。带新聚合器的内置测试还覆盖换边归因、前线目标优先、精确平分、决胜攻防和双方故障规则；这些检查是合成断言，不替代真实裁判、沙箱或生产切换验收。保留旧模块见 src/engine-next/README.md。

## M4 扩展验证

phase_diff.py 参数同 diff.py；只测边界可加 --boundary-only。pair_diff.py 取该脚本成功的目录作输入，参数为 --behavior-run <本地目录> --dotnet <SDK> --runtime <运行时>。完整结果见 [M4 本地等价验收](M4-local-evidence.md)。

## 独立编译与会话

- verify_independence.py --dotnet <SDK> 核对实际 MSBuild 输入，只允许三个候选目录的源文件；常规 ops/build.py 已调用。
- session_diff.py 参数同 diff.py。以固定基线中未改动的 RelayAiSession 对照新会话驱动；R3 测试工程明确省去原系统进程桥，用内存夹具提供协议。检查握手、超时累计、单方/双方故障、终局、动作数与字节边界，不会执行 AI。
- session 用于受监督数据流。R4 的测试传输不等价于真实隔离进程，不允许用它代替审核过的 Linux 监督器。
