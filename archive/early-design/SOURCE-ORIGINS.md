# 本次源码来源

- 平台及评测基线：2893be82c6a54b679aac2788e57e15d9c35a7681，经 R2 补齐静态页、本地字体/形状依赖、官方评测固定输入、构建保护和许可证。
- Unity 源码基线：既有公开提交 2348fd44fcdb76e1140a798166ace86408a48471。纯 C# 引擎和评测共用仓库根 game/ 对应文件；保留已公开的现代观战渲染和权限边界。没有二次提交 Unity 构建产物。
- 平台静态组件 Tabler 1.8.0：MIT 许可及每文件摘要位于 server/Platform/wwwroot/vendor/tabler/1.8.0/。
- nlohmann/json 3.12.0：MIT 许可及固定提交位于 sdk/cpp/third_party/nlohmann/。
- Unity 客户端授权及来源按 OBSERVER_SOURCE.md 和 game/Assets/Game/Art/ 的清单。真实参赛文件和正式数据不属于源码。
- 旧协作文档保留在主分支历史及 docs/。历史内容不代表现在的部署或功能状态。
