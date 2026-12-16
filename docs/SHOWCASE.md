# 本地示范

SDK 样例位于 sdk/cpp/examples/，不是线上选手提交。可用 sdk/cpp/build-linux.sh 或 tools/build-sample-ai.ps1 构建 C++17 可执行文件。自行构建的可信样例在本机开发环境使用 tools/RelayRunner/；不要在此模式运行未经审核的文件。

从仓库根执行以下命令，生成两个源代码示范包，原文件不改动：

~~~bash
python3 tools/package-showcase.py --frontline --output /path/to/new-example-output
~~~

用 Unity 打开 game/ 后可按照 [观战说明](../OBSERVER_SOURCE.md) 构建客户端或加载测试回放；WebGL 默认使用合成示例，不需要真实比赛文件。生产沙箱必须通过单独批准的隔离验收。
