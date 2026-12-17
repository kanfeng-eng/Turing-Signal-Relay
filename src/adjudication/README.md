# R4 M4 独立规则候选

不接管生产 API、Worker 或 Unity。候选用独立数据类型，不从浏览器或参赛程序信任判分输入。原冻结内核继续作为对照。

- Adjudicator：旧版兼容平局、半分差直接分胜负、最高单局、目标数、故障、决胜。
- Topology：以并查集求游戏中的通信连通，稳定展现原排序；独立计算可见性掩码。
- TraversalGrid：稳定选路、阻塞、渡河与等代价，不处理动态运动调度和占用。
- Contention：前线和决胜状态机，保留严格领先、持续帧、关闭/终止临界、账本。

经本机测试 9,014 系列判定、9 拒绝、482 空间图、840 路线、前线和决胜窗口逐帧均与原算法一致。剩余物资、报文、天气、调度、身份与协议未独立重写，不能宣称完整新裁判已验证。先用 ops/build.py 构建，取合成夹具的 series.result.json，仅作比对：

    dotnet tests/adjudication/.build/bin/SeriesProof/release/SeriesProof.dll <合成旧局series.result.json> fixtures/protocol/relay-full-config.json fixtures/world/map-v1.json