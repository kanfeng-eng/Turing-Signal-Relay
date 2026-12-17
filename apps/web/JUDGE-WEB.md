# 裁判工作台（R4）

访问 /judge。仅向服务器会话标记为裁判的账号展示工作台；实际写入由后端角色和 CSRF 再检查。

- 正式赛程：两席选择不同队伍各一个就绪版本，日期按北京时间（UTC+8）。提交前显示队伍、完整版本 ID、时间和种子。重复提交相同请求键不会再产生一场。查阅、改期或取消均保留历史；改期不替换版本和种子，已经领取的赛程不可操作。
- 复核：查看近期提交和最近复核结果，填写理由后再确认。审核通过和取消参赛资格明确区分；后者会改变关联比赛状态，必须再次确认。

## 本地验收

先构建 API 和前端，再运行 apps/web/tests/judge_browser.py，传入 --api、--runtime、--node、--browser 和 --legacy-fixture。只接收 tests/acceptance/work 中带 fakeFixture 标记的旧数据，只使用临时副本和回环服务，不启动 Worker。

本次 `R4_JUDGE_SCHEDULE_PASS`（Windows Edge，结果目录 apps/web/test-results/judge-76srmyg4）：UTC+8 精确换算、同键幂等、预览未写、改期锁定版本和种子、取消后记录仍在、真实批准复核后可见、匿名 401 / 选手 403，360/1366 像素无横溢。此次 UI 验收未执行取消参赛资格，不代表正式评测端到端。
