# 电波接力 R4 · Web 最小闭环（M1）

React 19、TypeScript、Vite、TanStack Router / Query / Table。组件采用统一色板及按钮、抽屉、卡片、列表语义，无远程字体或浏览器持久化赛事数据。开发只连接回环 API；正式静态站点的 API、观战、下载分发由运维在同域配置。

## 构建与本地预览

在本目录用 Node.js 24（或受 Vite 当前发行版支持的 Node.js）：

~~~powershell
npm.cmd ci --ignore-scripts
npm.cmd run build

# 仅使用单独启动的本机测试 API；下方为默认端口，可按实际覆盖
$env:TSR_API_ORIGIN = 'http://127.0.0.1:5184'
$env:TSR_VITE_PORT = '5173'
npm.cmd run preview
~~~

打开 http://127.0.0.1:5173。开发可改用 npm.cmd run dev。使用独立合成数据库，不要把真实账号、AI、比赛或密钥放入 public、dist 或 test-results。preview 用于本机验收，不是正式环境服务器。

npm.cmd run types:gen 从 contracts/m1.openapi.json 生成 src/api.generated.ts。构建用 types:check 阻断规范与生成文件不一致，API 适配层另外校验线上 JSON 形状，R3 统计与历史版本兼容数据不直接进入 UI。

## 本阶段可以验收

- 原参赛账号 → 登录后进入对战大厅。只选本队的服务器筛选候选；关键词支持名称、版本号、ID；先搜索后分页。个人隐藏可临时纳入，归档永不进入新选单。
- 我的比赛 → 选一场历史比赛 → 当时锁定的 A/B 版本。单局由服务端给出红蓝映射和本队阵营；URL 保留局次；没有决胜局就没有第三个按钮。
- 第二局 → 查看/下载本队日志与本队回放 JSON。链接按局次限制为精确的同域路径，后端再次验证权限；仅按需读取日志。切局放弃前一份数据。旧书签 /Results?id=…&game=2 转入新路由。
- 3D 仅在点击后尝试加载同源宿主与获准回放，配置或资源不可用时提供明确标记的 2D 位置简图。真正的 3D 验收依赖配套 WebGL 编译产物，不打包进这个前端源码目录。
- 正常登录/退出有 CSRF 与会话 Cookie，前端不存密码/角色文件。本地历史被当前权限重新验证。

队伍写入、上传/归档、发送和接受约战、大厅队列及裁判写入，不属于此 M1 实现。未接入的动作不提供假成功。自测/裁判完整原件和角色专属体验保留到后续接口与 UI，不透过本队下载入口提供。

## 浏览器回归

跨组件入口以根目录 tests/acceptance/README.md 为准。本目录 tests/browser_regression.py 增加：用已标注的旧合成样本建立临时副本，加入 251 个虚拟版本，真实 Edge 检查服务器分页与较早 ID 检索、窄屏与键盘抽屉、延迟日志不串局、本队文件下载、2D 回退与退出后的书签回跳。端口仅回环，测试副本/截图写入已忽略的 test-results。脚本接受 --runtime、--api、--legacy-fixture、--node、--browser 五个本机现有路径；只允许复用 tests/acceptance/work 中标注假数据的合成样本。

## 约战名额回归

后续约战模块入口为 /challenges。本队待回应邀请与练习比赛排队、个人来信分别展示。只读 GET /api/invitations 的队级计数；不同的旧接口响应不返回计数时，不拿个人信箱或历史行推断。跨队练习在接受有效邀请后才占用独立的比赛排队名额。发送或撤回后刷新服务器数据；遇到他人同时占用最后一个名额，服务器仍会重新校验。

tests/invitation_quota_browser.py 用现有合成旧库的本地副本和已构建的 API/Web，在真实 Edge 核验五次撤回后可再次发送、真满额不许发、过期和旧版记录边界、旧接口与窄屏。也用另一个合成队员验证撤回后手动刷新、本队或对方满额分别显示、发送遭遇最新满额时自动刷新。参数为 --runtime、--browser 和 --legacy-fixture，可用 --api-sha256 核对 Windows 构建；fixture 必须来自 tests/acceptance/work，内含标注合成的 fixture.json。不启动 Worker。
