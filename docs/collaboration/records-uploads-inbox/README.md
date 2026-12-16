# 电波接力：比赛记录与约战信箱的协作补丁

此包只提供三个已审阅功能的源码差异：历史双 AI 版本标签、512 KiB 单源文件上限、个人信箱折叠与分页。它需要项目组现有的 ASP.NET Core / EF Core 10.0.14 工作基线；当前公开 main 的文档本身不能编译这些差异。公开观战源码的提交 2348fd44fcdb76e1140a798166ace86408a48471 只包含观战端，也不是后端基线。

## 应用

在具备平台工作树的干净分支上，先核对 source-integrity.json 的基础文件摘要（UTF-8 文本 BOM 去除、换行统一 LF）。再从项目根目录执行：

    git apply --unidiff-zero --check <本包>/collaboration.patch
    git apply --unidiff-zero <本包>/collaboration.patch
    python <本包>/rebuild_migration_designer.py
    dotnet build server/Platform/Platform.csproj

生成器使用补丁打过的本地模型快照重建 EF migration designer，避免随补丁公开无关旧数据库模型。若上下文、哈希或迁移生成器不匹配，不要强套补丁。

## 验收

- 在隔离数据库先运行旧版迁移，创建合成账号、约战/比赛/提交，再备份，运行新版迁移两次，检查旧记录未改和外键完整；历史标签按记录的 SubmissionId，不改成绩、回放和源码权限。
- 用两队、同队不同账号、裁判和外队看成绩列表和详情；双方看到精确版本名/版本号，外队不能看；拒绝越权下载、读取对手日志、操作他人的邀请。
- 新约战发给对方队长；旧邀请继续按原队伍权限。验证信箱默认折叠、两栏各 10 条/页、刷新位置不丢；保留每队 1 个进行中或待评测的练习名额。
- 在临时 Linux 环境验证单份 UTF-8 ai.cpp 512 KiB、ZIP 544 KiB、代理/Kestrel 请求体 576 KiB；恰好达限通过，超 1 字节拒绝。验证先后缀名、目录结构、禁止符号链接及解包大小限制，编译一个相同边界的合成提交。
- 不包含早期 AI 版本移除、扩大队列、规约修改、完整后端镜像、私有设置、数据库、账号、日志、真实回放或构建产物。

补丁 SHA-256：16749dc40fc1c4f4d26b66b863235da702bb0b09cd9df6cab5f264af66964496
