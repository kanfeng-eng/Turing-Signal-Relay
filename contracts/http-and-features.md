# R3 页面、接口与权限验收表

这是行为契约，不是公网状态报告。看见按钮、路由或迁移文件只算静态覆盖，**登录后按角色走完**才算该用例通过。H01–H41 的字面路由、参数占位和原文件由 [基线清单](r3-baseline.json) 固定。已有用户可继续通过原地址；新 JSON/React 路径只做增量，不静默改变旧响应的字段含义、状态码、下载命名或权限。

## 功能覆盖

| 功能 | 访问入口 | 验收重点 |
| --- | --- | --- |
| F01 注册、登录、退出 | /Register、/Login、/Logout | 注册可留队名空白，也可同时建队当队长；注册成功登录，队长/裁判身份不得由客户端设置；注册限流、登录失败锁定、回跳和 POST 防伪；只保留原部署明确启用的 HTTP 注册例外。 |
| F02 工作台 | / 与 /Index | 本队角色、可用 AI、待回应约战、练习队列和最近比赛；裁判入口与选手入口分开。最近 100 的模型不冒充全量统计；无队/无版本/失败等可读。 |
| F03 队伍管理 | /Team、H22–H28 | 无队可以补建队；改名、向已注册用户名发成员邀请、受邀账号回应、撤回、成员本人退队、队长或裁判移除、移交队长。非管理者不可改队；队长先移交后离队；邀请成员与比赛约战权限独立。 |
| F04 上传、编译与队史 | /History、H03–H07、H41 | ZIP 含 manifest.json 与 ai.cpp，旧单文件仍可用；保存名称/版本/提交时间、队伍、编译状态、失败诊断、按权限下载原源码。热图北京时间近 14 天 × 24，选手只查本队，裁判按队。包模板、C++ SDK、样例与规则下载入口保留。 |
| F05 AI 管理 | /AiVersions、H20 | 搜名称/版号/说明/ID、50 条每页；本人已署名上传可全队移除或恢复；上传者 NULL 的本队旧版可仅个人隐藏或显示。不能代管队友明确署名的提交。编译中、未完比赛、待接受约战绑定的版本和最后一个可用版禁止全队移除。 |
| F06 对战大厅 | /Lobby、H21、H30–H31、H33–H34 | 自测需两个不同合格本队版本；传统官方 AI 选本队与对手各一个版本；跨队邀请锁己方、接受方选己方。登录后允许查看对手公开版本标签，不给其他队源码、私有备注或诊断。 |
| F07 约战信箱 | /Lobby、H29、H34–H36 | 收到、发出、已对战、旧队伍待办分别显示；收到/已对战各 10 条、独立页码；只允许发起人和指定账号操作新邀请；换队长不转交旧收件权。空闲名额满时接受失败，原待办不消失；拒绝不入队。 |
| F08 比赛列表 | /Results、H09 | 可筛自测/跨队/官方 AI/正式，授权最近 100 条；比赛 ID 深链保留，A/B 显示历史实际版本；区分排队、进行中、成功、失败、取消、取消资格。 |
| F09 成绩与复盘 | /Results?id=…、H10–H19 | 结果的总分、单局分、胜因、故障、赛制、每局红蓝及实际发生的决胜局；打开 3D 不等于导出。选手只下载当局本队 TXT/脱敏 JSON；裁判和本队自测可取完整内容。 |
| F10 正式赛程 | /Schedule、H37–H40 | 登录可看全部/仅本队；仅裁判安排、更改未执行排期或取消；请求计划时间带时区，保存 UTC。要换已锁版本/种子，取消后重建。 |
| F11 裁判台 | /Judge、H08 | 即时安排双局赛，按可用提交和种子执行。源码摘要验证、扫描提示、人工复核理由及审计；批准不自动撤销旧惩处；取消资格时保护相关成绩不被并发 Worker 恢复。 |
| F12 观战与下载 | /observer/index.html、/downloads/、H11–H19 | 支持 2D 和 3D，双边可公开模型、视角、暂停、拖动、单步/倍速、缩放、跟随、事件及有权限的账本；桌面可本地打开合适格式或持 1 小时本场令牌读快照。回放不改变比赛。静态客户端可缓存，私有比赛数据不得共享缓存。 |
| F13 评测与维护 | Worker、维护 CLI、SDK、本地裁判 | 保留 migrate、backup、create-judge、import-official-ai 的等效能力；运行队列、隔离编译和评测、状态恢复；包、资源和安全策略另作部署验收。 |
| F14 用原版再赛 | Rematch:Enabled、H32 | 默认关。仅完成练习；自测/传统官方 AI 重新验资格与原提交；跨队必须重新邀请并锁原双方版本；正式赛不支持。 |
| F15 结赛登记 | /Dossier | 默认关。现任队长保存/撤回，PR 可选，邮箱加密，邮箱投递和公布队名两项分别授权，90 天到期。不得推断为自动发信、导出或到期物理清除。 |
| F16 试炼目录 | /TrialCatalog | 默认关，仅裁判验收 6×3＋Boss 槽位。不得当成已绑定的选手对战入口或排行榜；与传统官方 AI 完全分开。 |

## H01–H41 请求级不变量

| 编号 | 方法与路径 | 兼容调用与安全 |
| --- | --- | --- |
| H01 | GET /health | 匿名 200，表示 Web 存活，不等同 Worker 或裁判就绪。 |
| H02 | GET /api/csrf | 登录后返回 token；变更请求使用旧防伪和会话方式。 |
| H03 | GET /api/submissions/activity-heatmap | teamId 可选/裁判要求明确选队；队员越权查其他队 403。字段 offset、total、ready、days 语义不变。 |
| H04 | GET /api/submissions | 本队或裁判范围，按提交时间倒序，旧接口近 100。 |
| H05 | POST /api/submissions | multipart source=ai.cpp、note，成功 202 + Location。 |
| H06 | GET /api/submissions/{id} | 本队或裁判读取，越权 404。历史项可保留资料。 |
| H07 | GET /api/submissions/{id}/source | 同 H06，校验后下载 ai.cpp，禁止对手或官方 AI 源码外露。 |
| H08 | POST /api/matches | Judge + CSRF：teamASubmissionId、teamBSubmissionId、seed、requestKey，成功 202 + Location。 |
| H09 | GET /api/matches | 本队参与/裁判，具 teamAVersionLabel/ teamBVersionLabel；旧练习邀请 ID 不向比赛读者泄露。 |
| H10 | GET /api/matches/{id} | match + result，未完成 result 为空，完成按角色返回概要或完整；产物损坏/缺失明确失败，不编造结果。 |
| H11 | GET /api/matches/{id}/view-replay/{game:int} | 角色允许后送观战帧，兼容 download 查询；普通选手视图有公开双方模型但不是原始包。 |
| H12 | GET /api/matches/{id}/own-replay/{game:int}/download | 有明确本队侧别时导出，文件 game-N-own-replay.json；拒绝无本队侧别。 |
| H13 | GET /api/matches/{id}/artifacts | Judge/自测完整角色，返回 name、sha256、bytes。参赛队外 404，跨队双方普通账号 403。 |
| H14 | GET /api/matches/{id}/artifacts/{name} | 同 H13，按相对路径读取、校验摘要后以 name.json 送出；不提供任意路径下载。 |
| H15 | POST /api/matches/{id}/spectator-token | 仅完整角色 + CSRF，token/ expiresInSeconds 3600，只能访问该场只读快照。 |
| H16 | GET /api/matches/{id}/logs/{game:int}/own | 按局映射本队侧别读取自己的标准错误输出。 |
| H17 | GET /api/matches/{id}/logs/{game:int}/{side:int} | side 0/1；对战者禁止读取对手侧，裁判/自测可选择双方。 |
| H18 | GET /api/matches/{id}/logs/{game:int}/download | 本队文字下载 game-N-own-ai.stderr.txt。 |
| H19 | GET /api/matches/{id}/snapshot | 合格会话或该场有效 Bearer，支持 game 查询，未就绪 202，已取消资格 410；号码/权限失败不泄露快照。 |
| H20 | GET /api/me/hidden-legacy-versions | 私有非缓存，调用者当前队伍的个人隐藏 ID，不混入队友或其他队。 |
| H21 | GET /api/teams | 登录队伍目录，剔除专用官方 AI 队和取消资格队；仅本队/裁判可见私有说明。 |
| H22 | GET /api/team | 可选 teamId；本队或裁判选队，成员邀请按人物归属。 |
| H23 | POST /api/team | name、可选 teamId，队长/裁判改名；不是建队 API。 |
| H24 | POST /api/team/member-invitations | username、可选 teamId，邀请对象必须已注册。 |
| H25 | POST /api/team/member-invitations/{id}/respond | 被邀请人提交 accept，队伍/队长资格重检。 |
| H26 | POST /api/team/member-invitations/{id}/cancel | 发邀团队管理者有权撤回待回应邀请。 |
| H27 | POST /api/team/members/{userId}/remove | 本人离队或获授权移除；原队长身份受保护。 |
| H28 | POST /api/team/captain | userId、可选 teamId，只能移交给现有队员。 |
| H29 | GET /api/invitations | incomingPage、playedPage 独立；账号先过滤，再分页；旧邀请单列。 |
| H30 | GET /api/official-ai | 传统官方 AI 独立开关；只列适用、已编译、非归档对手；正式迁移按实际导快照，不写死数量。 |
| H31 | POST /api/official-ai/challenges | ownSubmissionId、opponentId、requestKey；选手可发；官方对手必须来自专用队。 |
| H32 | POST /api/matches/{id}/rematch | requestKey；开关关时 404；禁止正式赛自行复赛。 |
| H33 | POST /api/self-tests | firstSubmissionId、secondSubmissionId、requestKey，两个不同且未归档的本队已编译提交。 |
| H34 | POST /api/invitations | targetTeamId、submissionId；由后端选对方现任队长，调用者不提供私自指定的接收人。 |
| H35 | POST /api/invitations/{id}/respond | accept、submissionId；接受锁版本并入队，拒绝不创建比赛。 |
| H36 | POST /api/invitations/{id}/cancel | 发件人或旧邀请兼容的授权队员，未到期且待回应。 |
| H37 | GET /api/schedule | 登录看正式赛程，不把普通约战当赛程。 |
| H38 | POST /api/schedule | 仅裁判；双方提交、scheduledUtc（含时区）、eventName、roundName、seed、requestKey。 |
| H39 | POST /api/schedule/{id} | 仅裁判，未执行的排期；版本/种子禁止原位替换。 |
| H40 | POST /api/schedule/{id}/cancel | 仅裁判，未执行可取消，重复请求不创建或再撤一场。 |
| H41 | POST /api/submission-packages | 登录选手 multipart，源 ZIP 544 KiB，内层 ai.cpp 512 KiB / manifest 8 KiB；总请求保护上限 576 KiB。成功仍 202。 |

### 不应漏测的组合

- 匿名、无队、参赛 A、参赛 B、非参赛 C、队长、普通队员、裁判；旧历史版有真实锁定标签的场次与缺记场次各一。匿名 401 与跨队 404、参与队无原始权限 403 分开断言。
- 第一局 A 红 B 蓝，第二局反转，决胜以已固定攻方决定红方。对两边模拟账号各验屏幕/下载/日志和错局/越权拒绝；模型和位置允许展示，不等同允许读取对手指令、私有事件、日志或源码。
- 两个账号同一请求键、重复接受、队满后重新尝试、换队长后的旧邀请、缺失产物、已取消资格、旧版权限与开关默认关闭；不要拿一条健康检查代替这些测试。
