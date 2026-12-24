# 完整示范对局

本轮示范由两支 C++17 AI 实际运行产生。每支 AI 调度全部 7 名机动单位，规则版本为 signal-relay-1.0。比分来自裁判账本，回放保存逐帧指令和状态摘要。

## 打开体验版

完整解压客户端，双击 TuringSignalRelay.exe，客户端自动加载 examples/showcase-1.replay.json 并从开局播放。1 倍速对应 15 分钟演习时间，第二局换边回放为 examples/showcase-2.replay.json。

顶部常驻显示红蓝队伍比分、剩余时间和当前阶段。时间轴下方显示最近一笔得分的时间、队伍、分值及原因。右侧顶部展示两队枢纽人数、器材、通信链路与建设进度，向下滚动可以查看各单位任务、背包及完整得分分账。

| 按钮 | 观看内容 |
| --- | --- |
| 从头观看 | 初始分工、兵站取材、通信员前往报点 |
| 首次得分 | 跳到首笔真实得分前两秒，观察比分与得分原因 |
| 急报争夺 | 第一份公共急报出现前五秒，观察双方中央调度 |
| 枢纽冲刺 | 枢纽开放前五秒，观察人员、器材与链路条件 |
| 终局分账 | 暂停在结算帧，查看最终得分和目标完成情况 |

计分以红蓝队伍为单位，单位任务列表用于观察每名通信员、工兵和运输员的贡献过程。

## 两种样例策略

showcase_engineering.cpp 和 showcase_transport.cpp 共用 showcase_policy.hpp。前者偏重前沿报点驻守，后者更早派通信员进入中央区域。双方都执行以下任务。

- 三名通信员架台、参与密报译电，中央通信员争取急报、总攻令及压制可见的敌方台站。
- 两名工兵从己方兵站补充器材，建设桥梁和从指挥所延伸至中央区域的固定中继。
- 两名运输员执行报文运输及枢纽器材运输，并在后期集中至中央区域。
- 链路接通后自动传送覆盖范围内的报文，两个指定报点持续连通时完成通播。
- 终局同时争取枢纽人数、通信、器材三项独立得分。

策略从初始化地图读取出生点、报点、兵站、枢纽和架桥点，根据己方观察信息行动。节点位置从公开地图推导，压制目标从当前可见敌方单位及设施中选择。策略按当前默认配置安排任务时序。

## 修改和本地复验

在仓库根目录执行以下命令，需要 C++17 MSVC 工具链与 .NET10。每轮使用新的输出目录。

```powershell
./tools/build-sample-ai.ps1 -OutputDirectory "$PWD/artifacts/showcase-build"
dotnet run --project tools/RelayRunner/RelayRunner.csproj -- series "$PWD" "$PWD/artifacts/showcase-build/showcase_engineering.exe" "$PWD/artifacts/showcase-build/showcase_transport.exe" "$PWD/artifacts/showcase-series" --full-rules
python tools/check-showcase.py --series artifacts/showcase-series
```

检查要求两局均正常完成 9000 tick、14 个机动单位均收到实际任务、两队均获得十类任务与建设得分，并核对账本合计与最终比分。检查结果写入 SHOWCASE_CHECKS.json。

新回放路径为输出目录下 game-1/relay.replay.json 和 game-2/relay.replay.json，在客户端右侧填写完整路径后点击“打开回放”。正式打包工具会生成这两局示范，并分别保存为 examples/showcase-1.replay.json 和 showcase-2.replay.json。

源码入口为 [示范策略](../sdk/cpp/examples/showcase_policy.hpp)、[真实快照与得分说明](../game/Assets/Game/Presentation/ObserverSnapshotBuilder.cs)和[观战界面](../game/Assets/Game/Presentation/ObserverHud.cs)。
