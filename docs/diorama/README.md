# 电波沙盘 · r4-motion

[返回项目](../../README.md) · [常规全景](images/regular-1800.png) · [2 倍调度](images/regular-1800-2x.png) · [4 倍近景](images/regular-1800-4x.png) · [过桥](images/crossing-1538-4x.png) · [决胜岛](images/attack-255.png)

![三职业近景](images/roles-study-4x.png)

正交相机重新取景，远景增强角色和设施轮廓，近景收回比例。移动从可见、合法的样本区间插值，暂停、单步和跳转按回放位置采样。手动操作可接管导播。详见[完整与稀疏回放](../../examples/replays)、[逐帧对照](逐帧对照.html)和[位置记录](verification/motion-trace.csv)。逐帧页请连同同目录图片一起下载后打开。

## 归档的实测记录

常规、突破、守住时限三个场景分别为 9,000、309、1,800 步，共 11,109 步。[Unity 检查输出](verification/unity-checks.txt)包含三组终局哈希、选人、迷雾、暂停、重载、镜头接管和导播检查。60 Hz 直行窗口每帧位移约 0.01852 格，转向窗口最大角差约 7.50°。这些数值仅适用于所测片段。

| 普通画质环境 | P3 参考 FPS / P95 | 动作版 FPS / P95 |
| --- | --- | --- |
| Windows，1600×900，D3D11 | 347.90 / 3.876 ms | 321.73 / 3.9602 ms |
| Edge WebGL | 144.02 / 7 ms | 144.02 / 7 ms |

参考列为三轮中位数，动作版为单轮约 60 秒。样本量不同，无法据此推断所有硬件的性能变化。见[原始数据](verification/performance.json)、[表现层摘要](verification/current-source.sha256)与[冻结文件摘要](verification/frozen-after.sha256)。

在 Unity 6000.6.8f1 中打开仓库的 observer 目录。编辑器检查入口位于 Assets/Game/Editor，包含 Observer3DChecks、ObserverInteractionChecks、FieldChecks、DirectorChecks 和 MotionChecks。Windows 构建入口为 DioramaChecks.Build，WebGL 使用 BuildObserverWebGL.Build 并通过 `-observerWebOutput` 指定不存在的新目录。网页包位于 [r4-motion](../../preview-assets/r4-motion)，宿主页、资源清单和压缩文件须一同保留。
