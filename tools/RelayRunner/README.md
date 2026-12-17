# R4 RelayRunner

纯 C# 规则从同一独立的 Frozen.csproj 引用，不复制另一套裁判逻辑。旧命令参数、产出规则和文件格式保留。

    dotnet run --project tools/RelayRunner -- check ROOT NEW_OUTPUT
    dotnet run --project tools/RelayRunner -- full-check ROOT NEW_OUTPUT
    dotnet run --project tools/RelayRunner -- verify REPLAY NEW_RESULT_JSON
    dotnet run --project tools/RelayRunner -- compare REFERENCE_REPLAY CANDIDATE_REPLAY

compare 不运行 AI，也不改输入文件。它分别重演并核对两份回放的原始约定，再逐 tick 比较指令、两方观察帧、状态、事件、账本与终止原因，差异报告到首个 tick。它不比较编译器、AI 二进制和 SDK 的来源元数据；运行来源需另行核对。同一对局总胜负与换边由系列回归覆盖，不以单场 compare 替代。仅使用合成或明确批准的本地文件。

旧 ai、series、bridge-check 是本地受信任的开发命令，不能运行选手或陌生程序，且不用于正式评测。正式评测走单独的 Linux 隔离适配器。