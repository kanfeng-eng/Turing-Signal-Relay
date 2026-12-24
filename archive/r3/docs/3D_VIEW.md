# 3D 场景与人物动画

更新于 2026-11-27，工程使用 Unity 6000.6.8f1。当前工作区已构建 Windows 本地 3D 体验包，客户端位于 `artifacts/3D完整对局体验版-20261127`，压缩包位于同级同名 ZIP。逐项结果见[3D验收记录](3D_VALIDATION.json)。

完整解压后双击 TuringSignalRelay.exe，自动播放完整示范对局。点击“首次得分”或“急报争夺”跳到关键阶段，在主地图上滚轮放大，点击人物并选择“跟随选中单位”，即可查看行走与工作动画。第二局位于 examples/showcase-2.replay.json。

## 玩家会看到什么

主地图采用倾斜俯视的 3D 相机，显示立体人物、帐篷、桥梁、器材箱、树木与山体。红蓝底座标识阵营，人物的背包、工兵头盔和通信天线帮助区分职责。

三类机动单位共用 Rogue 基础人物模型。人物使用 FBX 骨骼动画，按比赛中的移动、架台、建设、译电和受压制状态切换动作。

| 比赛状态 | 画面表现 |
| --- | --- |
| 待命或驻守 | 待机动作 |
| 前往目标 | 行走动作与朝向变化 |
| 架台、建设或译电 | 交互工作动作 |
| 发起台站压制 | 工作动作与信号脉冲 |
| 台站受压制 | 受击反应动作与紫色脉冲 |
| 有效通信链路 | 节点之间的连线 |

这里的对抗表现对应已有的台站压制玩法。压制的目标、持续时间与冷却由已批准的比赛规则计算，3D 表现层把快照中的活动和受压制状态转换为动作与特效。

## 地图与观战操作

96×96 地形、桥渡位置和设施坐标继续来自[规则地图](../fixtures/world/map-v1.json)。场景按比赛快照布置地形与实体，树木、山体和营地资源用于增强空间辨识度。

2D 小地图与原有回放读取入口沿用。玩家可通过打开回放、播放、暂停、单步、倍速和时间轴查看比赛，也可滚轮缩放、拖动平移、点击单位以及跟随选中单位或事件。小地图点击位置映射到主地图视角。

完整的客户端与回放操作见[游戏使用报告](如何玩这个游戏的使用报告.md)。

## 素材来源与许可

素材由 Kay Lousberg 制作并分发，两套资源均采用 CC0 1.0，允许个人、教育和商业项目使用。上游许可文件随素材保存，仓库另保留来源与摘要，便于之后核对版本。

| 资源包 | 本轮导入内容 | 固定提交 |
| --- | --- | --- |
| KayKit Character Pack — Adventurers 1.0 | Rogue 人物、贴图与内置骨骼动画 | `672074b73ba276876a19e8816ecdc5241817ab47` |
| KayKit Medieval Hexagon Pack 1.0 | 树木、山体、岩石、帐篷、桥梁、器材箱与贴图 | `84fa4e91af6a88989be7c99e0891cede11f2ca38` |

上游仓库为[人物包](https://github.com/KayKit-Game-Assets/KayKit-Character-Pack-Adventures-1.0)和[场景包](https://github.com/KayKit-Game-Assets/KayKit-Medieval-Hexagon-Pack-1.0)。逐文件的原始路径、目标路径、字节数与 SHA256 见[SOURCE.json](../game/Assets/Game/Art/Relay3D/SOURCE.json)，许可原文见[人物许可](../game/Assets/Game/Art/Relay3D/Characters/LICENSE.txt)和[场景许可](../game/Assets/Game/Art/Relay3D/Environment/LICENSE.txt)。

## 在 Unity 中查看原始模型

1. 在 Unity Hub 中添加仓库下的 `game` 文件夹，使用 Unity 6000.6.8f1 打开。
2. 在 Project 窗口进入 `Assets/Game/Art/Relay3D/Characters`，选择 `Rogue.fbx`。
3. 展开 Inspector 下方的 Preview，拖动预览查看人物。进入模型导入设置的 Animation 页，可查看并预览内置动画片段。
4. 在 `Assets/Game/Art/Relay3D/Environment` 选择树木、帐篷或桥梁 FBX，以同样方式查看场景模型。
5. 生成后的材质与预制体位于 `Assets/Game/Resources/Relay3D`，可从这里查看运行时使用的角色和场景资源。

## 重新生成运行时资源

编辑器入口为 `TuringSignalRelay.Editor.Relay3DAssets.Prepare`。它将 Rogue 导入为 Legacy 骨骼动画，选取待机、行走、工作和反应片段，绑定贴图材质并生成运行时预制体。

关闭正在使用同一工程的 Unity Editor 后，从仓库根目录执行以下 PowerShell 命令。Unity 安装在其他位置时，修改可执行文件路径。

```powershell
New-Item -ItemType Directory -Force .\artifacts | Out-Null

& 'C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe' `
    -batchmode -quit `
    -projectPath "$PWD\game" `
    -executeMethod TuringSignalRelay.Editor.Relay3DAssets.Prepare `
    -logFile "$PWD\artifacts\relay3d-prepare.log"
```

完成后检查日志中的 `RELAY_3D_ASSETS_PREPARED` 标记，再执行当前项目的构建与验收流程。工程的[包配置](../game/Packages/manifest.json)启用了 Unity 内置 Animation 与 Physics 模块。

## 实现位置

| 文件 | 作用 |
| --- | --- |
| [Relay3DAssets.cs](../game/Assets/Game/Editor/Relay3DAssets.cs) | 导入 FBX、选择动画、绑定材质并生成预制体 |
| [ObserverWorld3D.cs](../game/Assets/Game/Presentation/ObserverWorld3D.cs) | 生成 3D 地形与实体，采样人物动作，绘制链路和信号效果 |
| [ObserverMap.cs](../game/Assets/Game/Presentation/ObserverMap.cs) | 将 3D 相机画面接入主地图，处理选中、缩放、平移与小地图定位 |
| [ObserverSnapshotBuilder.cs](../game/Assets/Game/Presentation/ObserverSnapshotBuilder.cs) | 将比赛状态转换为观战实体与活动信息 |
| [ObserverPlayback.cs](../game/Assets/Game/Presentation/ObserverPlayback.cs) | 读取回放、控制播放位置并提供帧间进度 |

比赛由共享 C# 规则核心推进，AI 根据规则观察与指令接口参与比赛。3D检查覆盖四个持久化动画、骨骼行走、逐边位置插值、暂停保持、桥梁状态、敌方模型隐藏、在线插值及保持状态，Unity完整检查、Windows构建和原生9000tick均通过。实际窗口已检查自动播放和首次得分跳转。本轮体验包来自当前工作区，构建元数据标记 sourceModified=true。
