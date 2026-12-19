# 电波接力 · Windows / WebGL 3D 观战源码

这里是新版 3D 观战客户端的完整 Unity 项目：地图与对局数据的可视化、角色和场景美术、Windows 观战程序、WebGL 播放器与宿主页模板。评测、服务端和交接位于同仓库的 apps/、ops/ 与 docs/。这里说明 3D 客户端构建；仓库不含生产数据、正式回放、真实选手文件及运行日志。

## 从源码构建

安装 Unity **6000.6.8f1**。按目标添加 Windows Build Support 或 Web Build Support 模块。源码不附带 Unity 编辑器。若当前交付包内带有经复核的 R3 WebGL 二进制，可用 python -B ops/restore_observer.py 复验；它不是新场景的构建结果。

- WebGL：在仓库根目录运行 PowerShell 的 `tools/build-observer-webgl.ps1`，输出在新建的 `artifacts/webgl-*/observer/`。脚本调用编辑器生成模型及动画并构建 WebGL。只用本地静态网页访问时，服务器需给 `.wasm.gz`、`.data.gz` 等资源正确的 `Content-Encoding: gzip` 和内容类型；不带比赛参数可直接看内置合成演示。
- Windows：打开 `observer/` 项目，先用 Unity CLI 的 `-executeMethod TuringSignalRelay.Editor.Relay3DAssets.Prepare` 生成道具和角色资源，再从菜单 **Turing Signal Relay → Build Windows Bootstrap** 构建。运行输出目录的 `TuringSignalRelay.exe`。自有回放可在「观战来源」选取；默认是仓库内合成演示。
- 新场地模型源头是 `observer/Assets/Game/Editor/RelayArenaArt.cs`；生成的场景网格/预制件不作为源码提交。

## 许可与来源

- 原有模型留在其用户供给及权属清单 `observer/Assets/Game/Art/LegacyManifest.json` 对应范围。
- KayKit 角色和环境资产为 **CC0 1.0**，保留原始许可和逐资产 SHA 来源清单 `observer/Assets/Game/Art/Relay3D/SOURCE.json`。
- 观战字体源自 Noto Sans SC，按 **SIL OFL 1.1** 发布；许可、版本与加工记录保留在 `observer/Assets/Game/Art/ObserverFonts/`。
- 长征山地方案在棋盘外缘使用原创连续山地网格，并实际复用 Kay Lousberg [Medieval Hexagon Pack 的山体网格](https://github.com/KayKit-Game-Assets/KayKit-Medieval-Hexagon-Pack-1.0/blob/84fa4e91af6a88989be7c99e0891cede11f2ca38/addons/kaykit_medieval_hexagon_pack/Assets/fbx%28unity%29/decoration/nature/mountain_A_grass.fbx)，[CC0 1.0 许可](https://github.com/KayKit-Game-Assets/KayKit-Medieval-Hexagon-Pack-1.0/blob/84fa4e91af6a88989be7c99e0891cede11f2ca38/LICENSE.txt)。现有 `mountain_A_grass.fbx` 不作修改。构建时把 FBX 原网格和现有图集另存为 `Resources/Relay3D/mountain_A_grass_cc0.prefab`，棋盘外实例仅缩放、旋转和使用哑光石色材质；这个独立资源不被棋盘原有同名的程序化物件覆盖；不依赖下载，也不影响棋盘内的地貌与规则。
- 原创新无线电站、渡桥、补给箱和自然景物使用 Unity 编辑器原语生成。仓库不附加新的开放许可证。
