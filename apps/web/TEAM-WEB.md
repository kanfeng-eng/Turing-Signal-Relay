# 队伍与版本管理（M2）

React 队伍和版本页共用同域登录、CSRF 和服务端权限。加入队伍后刷新会话；队长可发邀请和处理成员。版本列表区分队伍归档和旧版个人隐藏；归档不会删掉历史对局。CPP 源码必须命名 ai.cpp，最多 512 KiB；ZIP 参赛包最多 544 KiB，源码解压后仍须不超过 512 KiB。服务器返回接收后，页面显示等待编译，不冒称已通过。

浏览器验收：按项目 README 构建，运行 tests/team_browser.py，参数 --runtime、--api、--node、--browser、--legacy-fixture。旧数据仅允许使用 tests/acceptance/work 目录中带 fakeFixture 标记的测试副本。该脚本不启动 Worker，不访问生产。
