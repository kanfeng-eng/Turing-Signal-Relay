from pathlib import Path
from html import escape
import json
import fitz
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[2]
WORK = Path(__file__).parent
OUT = ROOT / 'output/pdf'
BASE = 'http://192.0.2.12'
PDF = OUT / '电波接力_玩家完整上手手册.pdf'

def table(headers, rows):
    return '<table><thead><tr>'+''.join('<th>'+h+'</th>' for h in headers)+'</tr></thead><tbody>'+''.join('<tr>'+''.join('<td>'+c+'</td>' for c in row)+'</tr>' for row in rows)+'</tbody></table>'
def steps(items): return '<ol class="steps">'+''.join('<li>'+s+'</li>' for s in items)+'</ol>'
def code(text): return '<pre>'+escape(text)+'</pre>'
def note(title, text): return '<aside><b>'+title+'</b><p>'+text+'</p></aside>'
def shot(name, caption, height=75):
    return f'<figure><img src="{(WORK/name).as_uri()}" style="max-height:{height}mm"><figcaption>{caption}</figcaption></figure>'
def link(path, text): return f'<a href="{BASE+path}">{text}</a>'

pages=[]
def page(kicker,title,content): pages.append((kicker,title,content))

page('PLAYER HANDBOOK · 2026.12','电波接力', '''
<p class="subtitle">玩家完整上手手册</p>
<p class="lead">从领取账号，到写出自己的 AI，<br>再到第一场网页对战与复盘。</p>
'''+shot('../frontline-20261205/frontline-capture.png','新版实战回放。红方守住人数优势后拿下西翼，获得 60 分。',90)+f'''
<div class="entry"><small>比赛平台入口 · 点击地址即可访问</small><br><a href="{BASE}/Login">{BASE}/Login</a></div>
<div class="cover-tags"><span>AI 参赛包</span><span>队伍约战</span><span>浏览器 3D 回放</span></div>
<p class="muted">适用于 2026 年 12 月 5 日前线争夺版 · 面向选手、队长与首次体验者<br>正式比赛通知和裁判公告以主办方发布为准。</p>
''')

page('01 / 先完成第一场','你要做的，就是这六步',steps([
    '<b>领取账号。</b>联系裁判或组织者，获得选手账号、初始密码和所属队伍。网站没有自助注册。',
    '<b>下载模板。</b>登录“AI 版本”，下载 submission-template.zip。解压后应看到 manifest.json 和 ai.cpp。',
    '<b>先提交一次原版模板。</b>模板包含“前线组网”样例，可直接上传。修改策略后重新打包两个文件，并等待“可参加比赛”。',
    '<b>由队长发起约战。</b>另一队也先准备一个可用版本。双方队长选择版本并确认，系统自动创建练习赛。',
    '<b>在“我的比赛”看结果。</b>等比赛完成，打开详情，加载浏览器回放，查看两局得分和本队日志。',
    '<b>修改 ai.cpp，再交新版本。</b>先改一个决策点，比较两次结果，逐步形成自己的策略。'
])+note('第一次不必先安装 Unity','网页路线可以完成上传、约战、评测与观战。编写复杂策略时，可再按第 11 页搭建本地编译环境。')+
table(['阅读路线','页码'],[
    ['了解游戏、账号与下载文件','3-5'],['编写 AI、打包与提交','6-8'],['约战、网页回放与日志','9-10'],['可选：本地运行与离线复盘','11-12'],['正式赛与常见问题','13-14'],['附录：得分与策略速查','15'],['完全同分后的攻防决胜','16']
]))

page('02 / 认识游戏','让分队协作，比对手得分更多', '''
<p>这是一款双阵营 AI 策略竞赛游戏。红蓝双方在 96×96 格对称地图上运送报文、建设桥梁与中继、架设通信链路，并争取中央枢纽任务。<b>单位只接受 AI 指令，观战时不能用键盘或鼠标直接操控它们。</b></p>
'''+table(['每方单位','数量','主要用途'],[
    ['通信员','3 名','运送报文、架台、译电、压制敌方台站功能'],
    ['工兵','2 名','运输器材、建桥、建设固定中继'],
    ['运输员','2 名','批量运输报文或器材'],
    ['固定指挥所','1 座','接收报文与器材，作为己方链路终点']
])+'''<h2>怎样产生得分</h2><p>主动取送平报，建设并保护通信链路，再分配人手争夺中央和两翼。用增援或台站压制打断对方的夺取进度。9:00 后中央枢纽开放，终局还考察到场人数、链路和器材交付。</p>'''+
table(['任务阶段（局内时间）','可以先观察什么'],[
    ['0:20 起：平报','单位是否及时装报并送至总部或有效台站'],
    ['3:00 起：前线；4:00 起：密报','联通人数能否领先满 8 秒，密报能否按时译电送达'],
    ['6:00 起：通播及天气影响','两个目标点能否持续有效覆盖'],
    ['9:00：枢纽开放；12:00：中央 120 分','人员、器材和通信是否提前准备']
])+note('双局换边与攻防决胜','每局模拟 15 分钟，共 9000 tick。第二局换红蓝阵营，地图和种子相同。依次比较双局总分、单局最高分、前线夺取次数。全部相同后追加最多 3 分钟的攻防决胜，规则见第 16 页。'))

page('03 / 账号与队伍','先确认你在哪一队',steps([
    f'打开 {link("/Login","平台登录页")}，输入裁判发给你的<b>选手账号</b>。账号密码由组织者单独发放。',
    '进入“我的队伍”，核对队名、队长和成员。新队伍的首位成员默认是队长；裁判也可以重新指定。',
    '需要调整成员时，由队长填写已开户的用户名发送邀请。受邀者本人登录“我的队伍”后接受或拒绝。',
    '接受入队邀请会改变所属队伍；不要把它与“邀请对战”混淆。没有收到账号的人，应先联系裁判开户。'
])+shot('captain-team.png','“我的队伍”示例：查看队长、成员与收到的邀请。示例账号不是公开登录凭据。',77)+
table(['身份','可以做什么'],[
    ['普通成员','提交 AI、查看本队版本、比赛、回放及本队日志'],
    ['队长','在成员权限外，管理成员并发起、接受、撤销对战邀请'],
    ['裁判','统一开户、指定队长、安排正式赛程、复核违规并查看双方日志']
])+'''<p class="small">队长离队前先转让身份。已被取消资格的队伍成员需联系裁判处理，不能通过自行转队绕过复核。同队账号共享队伍数据，保管好各自账号。</p>''')

page('04 / 下载与解压','先分清这几个文件', table(['文件','用途与解压方式'],[
    [link('/downloads/submission-template.zip','参赛包模板 ZIP'),'必需。解压到自己的策略目录，编辑里面的 manifest.json 与 ai.cpp；最终仍只打包这两个文件。'],
    [link('/downloads/TuringSignalRelay-sdk.zip','C++ SDK 与本地裁判 ZIP'),'本地开发时下载。完整解压，保留 sdk、runner、fixtures 等目录结构；不要把 SDK 打进参赛包。'],
    [link('/downloads/TuringSignalRelay-windows.zip','Windows 3D 客户端 ZIP'),'可选。完整解压后运行 TuringSignalRelay.exe，离线观看示范或下载的比赛回放。'],
    [link('/downloads/TuringSignalRelay-mobile-reinforcement-AI-v1.2.0.zip','机动增援样例 ZIP'),'可选。可直接上传，作为“前线组网”的对练策略。']
])+'''<h2>推荐目录：SDK 与待上传文件分开</h2>'''+code('C:\\TSR\\sdk-demo\\       # 完整解压 SDK 的目录\n  sdk\\cpp\\              # SDK 头文件与样例\n  runner\\RelayRunner.dll  # 本地裁判\n  fixtures\\              # 配置、规则与地图\n\nC:\\TSR\\submission\\     # 编辑参赛包的目录\n  manifest.json\n  ai.cpp')+
note('压缩包不能直接当文件夹运行','Windows 客户端应先“全部解压”再启动。SDK 的 runner 与 fixtures 要保留在同一根目录下；参赛 ZIP 的根目录则只能有两个指定文件。')+
'''<p>只想先走通网页流程：下载参赛包模板即可，不必下载 Windows 客户端。准备自己编译和本地对战时，再下载完整 SDK。所有下载入口也在工作台或“AI 版本”页面。</p>''')

page('05 / 编写策略','你的 AI 写在 ai.cpp 里', '''
<p>游戏规则与表现使用 C# / Unity 实现；<b>当前选手提交语言是 C++17</b>。用 VS Code、Visual Studio 等文本或代码编辑器修改 ai.cpp，保存为 UTF-8 编码。</p>
<h2>第一轮：直接使用模板策略</h2>
<p>模板包含“前线组网”策略。先完成一次上传与对战，再修改取送报文、建设中继或前线增援逻辑。</p>
<h2>理解 SDK 的每帧循环</h2>'''+code('#include "turing_sdk.hpp"\n#include <iostream>\n\nint main() {\n    tsr::Client ai;\n    while (ai.getframeinfo()) {\n        // 读取 ai.frame()，根据当前可见状态决策。\n        // 调用 moveTo / loadMsg / deliverMsg 等方法。\n        // 调试信息写 std::cerr，不要污染协议输出。\n        ai.submit();\n    }\n}')+
'''<p class="small">这是协议骨架，未加入动作，能够响应帧但不会自动得分。想直接体验有效策略，应先保留模板样例入口。</p>'''+
table(['你会用到的接口','作用'],[
    ['ai.side() / ai.frame()','读取阵营和当前可见状态'],
    ['moveTo / loadMsg / deliverMsg','移动、装载和交付报文'],
    ['setupStation / buildBridge / buildRelay','架台、建桥、建设中继'],
    ['pickup / deliverMaterials / submit','取器材、枢纽交付、提交本帧动作']
])+note('只修改本地辅助头文件不会随包上传','平台只接收 ai.cpp 与清单。自定义函数和策略必须写入 ai.cpp；官方 SDK 头文件由服务器提供。每帧都要 submit()，包括没有动作的帧；不要向 stdout 打印调试文字。'))

page('06 / 标准参赛包','按这个格式打包，不要多一层目录',code('submission.zip\n├── manifest.json\n└── ai.cpp')+
'''<h2>manifest.json 完整示例</h2>'''+code('''{
  "schema": "tsr-submission-v1",
  "name": "接力先锋",
  "version": "1.0.0",
  "entry": "ai.cpp",
  "description": "改进运输路线与通信员协作"
}''')+table(['字段 / 文件','要求'],[
    ['schema / entry','固定为 tsr-submission-v1 / ai.cpp'],
    ['name','1-64 个字符，不能包含控制字符'],
    ['version','1-32 个字符，以字母或数字开头；其余允许字母、数字、. _ + -'],
    ['description','必填字符串，最多 200 字，可以写空字符串'],
    ['manifest.json','UTF-8 JSON，最多 8 KiB；字段不得重复，也不能增加额外字段'],
    ['ai.cpp / 最终 ZIP','源码最多 256 KiB；压缩后 ZIP 最多 288 KiB']
])+steps(['保存两个文件；打开它们所在的文件夹。','<b>选中两个文件本身</b>，压缩为 ZIP。不要选中外层 submission 文件夹一起压缩。','双击 ZIP 检查：打开后第一层就能看到 manifest.json 和 ai.cpp。'])+
note('不要放进参赛包','不要加入 .exe、SDK、其他头文件、构建脚本、子文件夹或 teamId 字段。所属队伍由登录账号确定。文件名需要保持准确，避免隐藏扩展名导致 ai.cpp.txt。'))

page('07 / 提交版本','上传后，等到“可参加比赛”',steps([
    '登录自己的选手账号，进入“AI 版本”，选择“提交 AI 参赛包”。',
    '选择刚生成的 ZIP，点击“提交并编译”。系统解析名称、版本和说明，再对源码进行隔离编译。',
    '在版本列表查看状态；不要只看到上传成功就立即约战。',
    '失败时展开编译诊断，修改 ai.cpp 或 manifest.json，重新打包并提交一个新版本。'
])+shot('player-versions.png','“AI 版本”上传区域示例。截图只展示上传表单，不代表某个版本已编译成功。',62)+
table(['状态','你应该做什么'],[
    ['等待编译 / queued','任务已接收，等待编译器处理'],
    ['正在编译 / compiling','等待编译结束，不必重复上传'],
    ['可参加比赛 / ready','可以由队长选来约战或供裁判排赛'],
    ['编译失败 / failed','打开诊断定位文件、行号或不兼容接口']
])+note('每次提交都是一个版本','每队最多同时存在 5 个等待或正在编译的提交。上传新版本不会替换旧版本，也不会改变已接受邀请或正式赛锁定的版本。建议每次修改递增 version，并在 description 写清改动。')+
'''<p class="small">旧的单文件 ai.cpp 上传仍可使用；初次参赛建议统一使用 ZIP 参赛包。</p>''')

page('08 / 双方队长约战','确认双方版本后，自动开赛', '''<p>开始前，两队都需要至少一个“可参加比赛”的版本。普通成员可以写代码和上传；<b>发送与接受对战邀请由队长操作</b>。</p>'''+steps([
    '<b>发起方：</b>进入“对战大厅”，找到另一支队伍，发起约战并选择本队已编译的 AI 版本。',
    '<b>接收方：</b>登录自己的队长账号，在“收到的约战”中选择接受或拒绝；接受时再选择本队具体 AI 版本。',
    '<b>确认后：</b>平台自动创建一场练习赛。双方的提交 ID 被锁定，不会悄悄切换成后来上传的“最新版”。',
    '<b>查看进度：</b>进入“我的比赛”，找到这场练习赛，查看等待、运行或完成状态。无需再找裁判手动启动。',
    '<b>完成后：</b>打开详情，对比两局结果；结合回放和日志准备下一版策略。'
])+table(['约战规则','当前限制'],[
    ['邀请有效期','24 小时；接受前可由发起方撤销'],
    ['待回应邀请','每队最多 5 个，收到与发出合并计数'],
    ['练习赛占额','每队最多同时有 1 场等待或运行中的练习赛'],
    ['重复点击接受','同一邀请返回同一场比赛，不会反复创建'],
    ['练习与正式','练习赛单独标识，不混入正式赛成绩']
])+note('没有对手时怎么办','联系另一支队伍的队长；两边都先上传并编译成功。只有一个选手账号或只有一支队伍，不能自己和自己发起这类平台练习。组织者可以为体验活动准备两支测试队伍。')+
'''<p>“等待评测”不等于 AI 已出错。正式赛到期后优先处理，但不会中断已经运行中的比赛；实际等待受服务器队列影响。</p>''')

page('09 / 网页观战与复盘','把比分、动作和日志放在一起看',shot('../frontline-20261205/frontline-game-1.png','顶部显示西翼红 6 对蓝 5 和 2.7 秒夺取进度。地图中可看到双方在西翼交汇。',87)+steps([
    '在“我的比赛”打开一场已完成的比赛，先看双局总分、每局得分和故障原因。',
    '点击“加载浏览器回放”。首次需要下载播放器资源并重演回放，等待加载完成。推荐在桌面 Chrome 或 Edge 中观看。',
    '选择第一局、第二局或“攻防决胜”。常规局可点击“前线争夺”跳到 03:00，再拖到 04:30 查看两翼。',
    '观察单位路线、架台与建设、得分变化。镜头可缩放、平移，界面支持选中与跟随单位。',
    '在日志面板选择局次并读取本队日志。换边后，本队在第二局的颜色会改变。'
])+note('回放不是 MP4，也不能接管 AI','JSON 回放由播放器还原比赛；拖动只改变观看位置。日志在对应单局结束后保存，不是实时流。选手只能读取本队日志，裁判可查看双方。不要把其他队伍的源码或日志当作公开资料。'))

page('10 / 可选的本地测试','在 Windows 本地跑一场双局', '''<p>网页路线已经能完成参赛。下面适合希望在上传前自行编译、快速定位问题的选手。</p>
<h2>先准备环境与文件</h2><p>安装带“使用 C++ 的桌面开发”组件的 Visual Studio 或 Build Tools，以及 .NET 10 SDK。完整解压 SDK ZIP 到 <code>C:\\TSR\\sdk-demo</code>；把自己的 ai.cpp 复制到该目录根部。编译器需要支持 C++17，旧 Dev-C++ 的 GCC 4.9 不适用。</p>
<p><b>以下命令在“x64 Native Tools Command Prompt for VS”中执行，使用 CMD 语法。</b>行末 ^ 表示续行，不是 PowerShell 语法。</p>
<h2>1. 进入 SDK 根目录，编译自己的 AI</h2>'''+code('cd /d C:\\TSR\\sdk-demo\ncl /nologo /std:c++17 /O2 /EHsc /MT /utf-8 /DNOMINMAX ^\n /Isdk\\cpp /Isdk\\cpp\\examples ai.cpp /Fe:my-ai.exe')+
'''<h2>2. 编译官方对手样例</h2>'''+code('cl /nologo /std:c++17 /O2 /EHsc /MT /utf-8 /DNOMINMAX ^\n sdk\\cpp\\examples\\showcase_transport.cpp /Fe:opponent.exe')+
'''<h2>3. 运行双局裁判</h2>'''+code('dotnet runner\\RelayRunner.dll series . ^\n my-ai.exe opponent.exe local-result --frontline')+
'''<p>成功时出现 <code>CPP_AI_SERIES_COMPLETED</code>，local-result 中生成两局回放与总结果；完全同分时还有 game-3 决胜回放。每次测试换一个新输出目录。</p>'''+note('直接双击 my-ai.exe 不是开始游戏','AI 通过标准输入输出与裁判交互，直接启动时等待输入是正常现象。平台上传源码ZIP，不上传.exe。本地首个程序默认是决胜攻方，可交换参数测试另一角色；平台另行保存轮换历史。'))

page('11 / 离线观战与改进','打开本地回放，找出一个具体问题', '''<h2>用 Windows 客户端打开本地结果</h2>'''+steps([
    '完整解压 Windows 3D 客户端 ZIP，双击 TuringSignalRelay.exe。可先观看自带示范对局。',
    '完成本地双局后，第一局回放位于 local-result\\game-1\\relay.replay.json；第二局位于 game-2 下同名文件。',
    '在客户端回放路径输入区填入文件的完整路径，点击“打开回放”。不要填写整个结果目录，也不要选 series.result.json。',
    '也可以从网站比赛详情下载“第一局回放”或“第二局回放”，在客户端中打开对应 JSON 文件。'
])+code('C:\\TSR\\sdk-demo\\local-result\\\n  series.result.json         # 双局结果\n  game-1\\relay.replay.json  # 第一局回放\n  game-2\\relay.replay.json  # 第二局回放')+
'''<h2>每一轮只验证一个改动</h2>'''+table(['看到的现象','下一轮可以检查的方向'],[
    ['移动很多却很少得分','是否装到了报文；是否真正送达己方指挥所或有效链路'],
    ['河边长时间停住','是否有可通行桥或开放渡口；是否发生过河排队'],
    ['台站没有形成网络','节点之间是否足够近，是否确实连到指挥所；是否受天气影响'],
    ['后期任务总是来不及','是否提前准备器材、路线与枢纽人员，而非到点才出发']
])+note('保留可比较的实验记录','给每次提交写版本号与改动说明，保留对应结果和回放。比较相同对手与种子时更容易判断改动影响；不要只凭一场胜负推断策略普遍更强。')+
'''<p class="small">先让样例跑通，再做稳定的取报送达，随后加入建设、前线调度和密报。示范策略在 SDK 的 examples/showcase_*.cpp 与 showcase_policy.hpp 中。提交时将自己的策略写入 ai.cpp。</p>''')

page('12 / 正式比赛与运行约束','练习之后，怎样参加正式赛', '''<h2>选手要做什么</h2>'''+steps([
    '按主办方通知完成队伍信息与报名。网页账号不等于自动获得正式赛事资格。',
    '在截止前上传并编译好最终版本，把要使用的具体版本告知裁判；不要只说“使用最新版”。',
    '在“正式赛程”确认赛事名称、轮次、对手、版本和计划时间；开赛与成绩争议联系裁判。'
])+'''<h2>裁判如何安排</h2><p>双方均有可用版本后，裁判进入“正式赛程”，填写赛事、轮次、双方版本、时间和随机种子。创建后版本与种子锁定；尚未执行时可改时间或取消，需要换版本则取消后新建。计划时间是最早开始时间，排队中的正式赛到期后优先领取，不会中断正在运行的比赛。首期采用手动编排，不自动生成小组或淘汰赛。</p>'''+
table(['AI 运行约束','选手需要注意'],[
    ['每方每 tick：10 ms CPU','累计 3 次计算超时判整场负；不要在每帧做昂贵的全图穷举'],
    ['100 ms 墙钟兜底；初始化 2 秒','避免阻塞、长时间等待或不回复协议'],
    ['内存 256 MiB','控制缓存与数据结构规模'],
    ['每帧最多 128 动作；stdout 单行 64 KiB','stdout 只输出 SDK 协议，调试写 stderr'],
    ['隔离运行','不得依赖文件读写、联网、多线程或外部进程'],
    ['日志总量有上限','stderr 最多保存 1 MiB，不要每帧打印大量状态']
])+note('动作无效与程序故障不一样','普通非法动作会被忽略；无效 JSON、错 tick、崩溃、内存超限和隔离违规属于选手故障。详情页查看故障原因。基础设施错误由平台重试或交由裁判处理，不应自行把分数空白当作最终输赢。'))

page('13 / 排错与出场清单','遇到问题，先看这里',table(['现象','先做这一步'],[
    ['没有注册按钮','联系裁判领取账号；确认登录的是选手账号及正确队伍。'],
    ['ZIP 上传被拒','打开 ZIP，第一层只能看到 manifest.json 和 ai.cpp；检查额外字段、UTF-8、文件大小和扩展名。'],
    ['编译失败','看“编译诊断”。使用 C++17 和官方 SDK，去掉 Windows 专用 API；提交源码而不是 .exe。'],
    ['不能发起 / 接受约战','确认自己是队长、版本可参赛、对方是另一队且邀请未过期；检查 5 邀请与 1 练习占额。'],
    ['回放一直在加载','使用桌面 Chrome / Edge，等待首次下载与重演；检查登录是否有效，比赛是否完成。'],
    ['没有日志或不能看对手日志','等待单局结束并保存日志。普通选手只可查看本队在该局的阵营。'],
    ['正式赛到点未开始','核对设备时区；计划时间是最早启动时间，仍可能等待当前比赛结束。'],
    ['提示暂时无法确认操作结果','先查看列表确认是否成功，保持当前页面重试；不要反复新建同一安排。'],
    ['手机能打开但 3D 很慢','手机布局可用不代表手机 3D 性能有保障；优先使用桌面浏览器观看。']
])+'''<h2>交给裁判前，逐项自查</h2>
<div class="checklist">□ 我知道自己队伍、队长和参赛账号。<br>□ ZIP 根目录只有两个文件，清单版本与说明准确。<br>□ AI 已在服务器编译成功，记下了具体版本。<br>□ 看过至少一场完整双局的结果、回放和日志。<br>□ 正式赛锁定的是想用的版本，时间与轮次已核对。</div>
<p class="small">联系裁判时提供：队伍名、提交 ID / 比赛 ID、操作时间、页面错误文字、局次和相关截图。不要在群聊中发送密码。</p>
<div class="entry"><b>现在开始：</b>'''+link('/Login',BASE+'/Login')+'''<br><span class="small">本手册依据当前项目使用指南、SDK、已批准规则及实际界面编写。截图均为验收测试示例，不含公开裁判密码。网站地址与规则如有更新，以组织者通知为准。</span></div>''')

page('附录 / 得分与策略速查','先送得稳，再争取更高收益', '''<p>按比赛详情的规则版本核对得分。下表适用于新建的前线争夺赛。</p>'''+table(['项目','当前得分 / 完成条件'],[
    ['平报','主动装载并送达。60 秒内得 15 分，随后 30 秒得 10 分，更晚失效。'],
    ['密报','架台译电 5 秒后送达。90 秒内得 37.5 分，随后 30 秒得 25 分，更晚失效。'],
    ['中央争夺','03:00、06:00、09:00 各 90 分，12:00 为 120 分。'],
    ['两翼争夺','04:30、07:30、10:30、13:30 同时开放东西两翼，每侧各 60 分。'],
    ['通播','两个指定点同时被连接至指挥所的有效节点连续覆盖 3 秒；每轮 20 分，任务时限 60 秒。'],
    ['建设桥梁 / 固定中继','桥每座 20 分，最多 3 座计分；中继每座 15 分，最多 4 座计分。'],
    ['终局枢纽','人数、通信、器材是三项独立条件：至少 3 个己方单位在场、有效连到指挥所、累计交付至少 6 份器材；每项 40 分。'],
    ['器材结余','按规则计入的器材每份 1 分，最多 10 分。以终局账本为准。']
])+'''<p class="small">每轮争夺开放 75 秒。区内至少 2 个单位接通己方总部链路，并连续 8 秒保持人数领先，便可夺取积分。追平或断链会清零进度。JSON 内的积分以半分存储，除以 2 得显示分数。</p><h2>写策略时别忽略这些条件</h2>'''+steps([
    '<b>链路不是“覆盖到就行”。</b>节点还要彼此有效连接并最终接到己方指挥所。移动、天气和压制会改变台站功能。',
    '<b>器材与人手都有机会成本。</b>工兵建桥与建中继、运输员送报与运材，需要根据阶段取舍。只允许取己方兵站和中央公共器材。',
    '<b>只能根据允许观察的信息决策。</b>静态地图可知，但敌人和可变资源受视野限制；“没看到”不等于“库存为零”。',
    '<b>看两局，而不是只看一边。</b>用红蓝换边后的整体表现判断路线、出生点与策略是否偏向某个阵营。'
]))

page('附录 / 攻防决胜','完全同分，也要靠目标决出胜负', '''<p>新建比赛采用 series-v3。常规两局总分、最高单局分、前线夺取次数三项全部相同后，自动追加攻防决胜，保留常规比分。</p><h2>赛前先确认攻守</h2><p>比赛详情提前公布攻方与守方。同一对手后续交锋轮换。决胜红方固定为攻方，蓝方固定为守方。AI 进程重启，在专用对称小地图重新开局。</p><h2>攻方连续满足三个条件 10 秒，即胜</h2>'''+steps([
    '<b>人到枢纽：</b>至少1个己方机动单位位于枢纽格。通信员、工程兵或运输员均可。',
    '<b>己方链路接通：</b>与己方总部连通的有效通信网络覆盖至少1个枢纽格。',
    '<b>敌方链路断开：</b>守方与总部连通的网络没有覆盖任何枢纽格。'
])+note('守方坚持3分钟，即胜','任意条件中断，攻方持续时间清零。最多1800 tick（3分钟）；攻方恰好在最后一tick完成完整100 tick控制仍获胜，否则守方胜。决胜没有常规报文任务，移动、取材、建设和压制仍可使用。')+table(['在哪里查看','操作与含义'],[
    ['比赛结果','常规两局分数保留，另外显示突破成功或守住时限。'],
    ['浏览器回放 / 日志','选择“攻防决胜”，可暂停、拖动进度、查看本队日志，下载第3局回放。'],
    ['AI开发','检测config.featureSet == relay-duel-v2；按新地图和红蓝侧调整策略。showcase示例已含决胜策略。'],
    ['故障 / 历史比赛','单方故障判负；双方故障和服务器故障仍需裁判处理。升级前创建的旧版比赛保留原规则及结果。']
])+'''<p class="small">正常合法完成的比赛一定产生胜者。“双方违规”属于无效比赛，不能伪造成一次正常胜利。建议分别测试进攻与防守，不要只根据一次约战判断策略强弱。</p>''')

style='''
@page{size:A4;margin:0}*{box-sizing:border-box}body{margin:0;color:#203344;font:11pt/1.65 "Microsoft YaHei","Noto Sans SC",sans-serif;background:#e8edf0}a{color:#086b88;text-decoration:none;overflow-wrap:anywhere}b,strong{font-weight:700}p{margin:0 0 4mm}h1{font-size:25pt;line-height:1.3;letter-spacing:-.5pt;margin:8mm 0 6mm;color:#163f52}h2{font-size:13.2pt;line-height:1.4;margin:5mm 0 3mm;color:#12576c}.sheet{width:210mm;height:297mm;padding:15mm 18mm 19mm;position:relative;background:white;break-after:page}.sheet:last-child{break-after:auto}.mast{display:flex;justify-content:space-between;align-items:center;border-bottom:1px solid #d8e2e8;padding-bottom:3mm;font-size:9pt;color:#748795}.brand{color:#155269;font-weight:bold;letter-spacing:1pt}.kicker{font-size:9pt;color:#147c8a;letter-spacing:1pt;margin-top:6mm}.footer{position:absolute;bottom:9mm;left:18mm;right:18mm;border-top:1px solid #d8e2e8;padding-top:2.5mm;font-size:8pt;color:#748795;display:flex;justify-content:space-between}.subtitle{font-size:21pt;color:#15566e;margin:0 0 7mm}.lead{font-size:15pt;line-height:1.8;color:#426275}.cover h1{font-size:40pt;letter-spacing:1pt;margin-bottom:1mm}.cover .entry{background:#163f52;color:white}.cover .entry a{color:#c3e9ef;font-size:17pt}.cover-tags{display:flex;gap:3mm;margin:5mm 0}.cover-tags span{border:1px solid #c9dce2;padding:1mm 3mm;color:#336273;font-size:9pt}.muted,.small,figcaption{font-size:9pt;color:#617785;line-height:1.6}.muted{margin-top:5mm}.entry{background:#edf5f8;border-left:3px solid #2b8699;padding:4mm 5mm;margin:5mm 0}table{width:100%;border-collapse:collapse;margin:3mm 0 5mm;font-size:10pt;line-height:1.55}th{text-align:left;background:#eaf2f6;color:#155269;font-weight:bold}td,th{padding:2.4mm 3mm;border-bottom:1px solid #dce5e9;vertical-align:top}td:first-child{color:#235368;font-weight:500}tr{break-inside:avoid}pre{font:9pt/1.65 Consolas,"Microsoft YaHei",monospace;white-space:pre-wrap;overflow-wrap:anywhere;background:#eff4f7;border:1px solid #dae5ea;border-radius:3px;padding:3.5mm;margin:3mm 0 4mm;color:#203f51}code{font:9.4pt Consolas,"Microsoft YaHei",monospace;color:#155269}aside{background:#f0f7f8;border-left:3px solid #4595a3;padding:3mm 4mm;margin:4mm 0}aside>b{color:#155269;font-size:11pt}aside p{font-size:10pt;margin:1.5mm 0 0;line-height:1.65}.steps{list-style:none;counter-reset:step;padding:0;margin:3mm 0 5mm}.steps li{counter-increment:step;position:relative;padding-left:10mm;margin-bottom:3.2mm}.steps li:before{content:counter(step);position:absolute;left:0;top:1px;display:flex;align-items:center;justify-content:center;width:6mm;height:6mm;background:#e7f2f6;color:#1a637a;border-radius:50%;font:700 10pt/1 "Microsoft YaHei"}figure{margin:4mm 0}figure img{display:block;width:100%;object-fit:contain;object-position:center;border:1px solid #d4e2e8}figcaption{margin-top:2mm;font-size:8.4pt}.checklist{padding:4mm;background:#f1f6f8;font-size:10.4pt;line-height:1.9;margin:3mm 0}
'''
style+='''.sheet:nth-child(6) pre,.sheet:nth-child(7) pre{line-height:1.5;padding:3mm}.sheet:nth-child(14) table{font-size:9.5pt;line-height:1.4}.sheet:nth-child(14) td,.sheet:nth-child(14) th{padding:1.8mm 2.8mm}.sheet:nth-child(14) h1{margin:5mm 0 4mm}.sheet:nth-child(14) .checklist{line-height:1.7;padding:3mm}.sheet:nth-child(15) td,.sheet:nth-child(15) th{padding:2mm 3mm}.sheet:nth-child(15) h1{margin-top:6mm}'''
html='<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><title>电波接力 - 玩家完整上手手册</title><style>'+style+'</style></head><body>'
for i,(k,t,c) in enumerate(pages,1):
    html+=f'<section class="sheet {"cover" if i==1 else ""}"><div class="mast"><span class="brand">电波接力 / TURING SIGNAL RELAY</span><span>玩家手册 · 2026.12</span></div><div class="content"><div class="kicker">{k}</div><h1>{t}</h1>{c}</div><div class="footer"><span>从策略到赛场 · 玩家操作指南</span><span>{i:02d} / {len(pages):02d}</span></div></section>'
html+='</body></html>'
(WORK/'handbook.html').write_text(html,encoding='utf-8')
OUT.mkdir(parents=True,exist_ok=True)
with sync_playwright() as p:
    browser=p.chromium.launch(channel='chrome',headless=True)
    tab=browser.new_page();tab.goto((WORK/'handbook.html').as_uri(),wait_until='networkidle');tab.emulate_media(media='print')
    tab.evaluate('document.fonts.ready')
    overflow=tab.locator('.sheet').evaluate_all('(xs)=>xs.map((s,i)=>({page:i+1,bottom:s.querySelector(".content").getBoundingClientRect().bottom,limit:s.querySelector(".footer").getBoundingClientRect().top-12})).filter(x=>x.bottom>x.limit)')
    (WORK/'layout-check.json').write_text(json.dumps(overflow,indent=2),encoding='utf-8')
    if overflow: raise RuntimeError('Page overflow: '+str(overflow))
    tab.pdf(path=str(PDF),format='A4',print_background=True,prefer_css_page_size=True,display_header_footer=False)
    browser.close()
with fitz.open(PDF) as document:
    document.set_toc([[1, title, index] for index, (_, title, _) in enumerate(pages, 1)])
    document.saveIncr()
print(json.dumps({'pdf':str(PDF),'pages':len(pages),'bytes':PDF.stat().st_size,'layoutOverflow':overflow},ensure_ascii=False))
