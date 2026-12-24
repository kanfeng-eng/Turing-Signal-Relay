"""Build the review copy of the game's background and competition setting."""
from pathlib import Path

from PIL import Image as RasterImage
from reportlab.lib import colors
from reportlab.lib.enums import TA_LEFT
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import ParagraphStyle
from reportlab.lib.units import mm
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.platypus import Image, PageBreak, Paragraph, SimpleDocTemplate, Spacer, Table, TableStyle

from draw_map import ROOT, WORK, draw_map


TITLE = "《电波接力》游戏背景与比赛环境设置说明"
EVENT = "第十九届中兴图灵杯人工智能程序设计大赛"
HISTORY_URL = "https://www.xinhuanet.com/politics/20261022/39e13c59d8bb4a97985a47966c643ea6/c.html"
RULES_URL = "http://192.0.2.12/downloads/TuringSignalRelay-frontline-rules.md"
OUTPUT = WORK / "背景与比赛环境设置说明.pdf"
CONTENT_WIDTH = A4[0] - 36 * mm - 12
INK = colors.HexColor("#192e3e")
MUTED = colors.HexColor("#526572")
TEAL = colors.HexColor("#11645d")
RULE = colors.HexColor("#d6e1e3")

pdfmetrics.registerFont(TTFont("YaHei", "C:/Windows/Fonts/msyh.ttc", subfontIndex=0))
pdfmetrics.registerFont(TTFont("YaHei-Bold", "C:/Windows/Fonts/msyhbd.ttc", subfontIndex=0))
pdfmetrics.registerFontFamily("YaHei", normal="YaHei", bold="YaHei-Bold", italic="YaHei", boldItalic="YaHei-Bold")

BODY = ParagraphStyle("BodyCN", fontName="YaHei", fontSize=10.85, leading=17.1, textColor=INK,
                      wordWrap="CJK", spaceAfter=8.0)
TITLE_STYLE = ParagraphStyle("TitleCN", parent=BODY, fontName="YaHei-Bold", fontSize=21.2,
                             leading=29, spaceBefore=1, spaceAfter=7, keepWithNext=True)
LEAD = ParagraphStyle("LeadCN", parent=BODY, fontSize=11.4, leading=18.4, spaceAfter=10)
SECTION = ParagraphStyle("SectionCN", parent=BODY, fontName="YaHei-Bold", fontSize=17.5,
                         leading=25, spaceAfter=10, keepWithNext=True)
SUBHEAD = ParagraphStyle("SubheadCN", parent=BODY, fontName="YaHei-Bold", fontSize=12.2,
                         leading=18, spaceBefore=4, spaceAfter=5, keepWithNext=True)
SMALL = ParagraphStyle("SmallCN", parent=BODY, textColor=MUTED, fontSize=8.65, leading=13.4,
                       spaceAfter=7)
LABEL = ParagraphStyle("LabelCN", parent=SMALL, fontName="YaHei-Bold", textColor=TEAL, fontSize=9.8,
                       leading=14, spaceAfter=6, keepWithNext=True)
CAPTION = ParagraphStyle("CaptionCN", parent=SMALL, alignment=TA_LEFT, spaceBefore=4)
CELL = ParagraphStyle("CellCN", parent=BODY, fontSize=10.15, leading=14.95, spaceAfter=0)
CELL_HEAD = ParagraphStyle("CellHeadCN", parent=CELL, fontName="YaHei-Bold")
CARD = ParagraphStyle("CardCN", parent=BODY, fontSize=10.6, leading=16.5, spaceAfter=0)
PAGE_LABELS = ("题材与竞赛定位", "场景与地图设置", "行进路线与赛制", "展示口径与审阅")


def p(text, style=BODY):
    return Paragraph(text, style)


def link(url, label):
    return f'<link href="{url}" color="#11645d"><u>{label}</u></link>'


def table(headers, rows, ratios):
    widths = [CONTENT_WIDTH * ratio for ratio in ratios]
    lines = [[p(c, CELL_HEAD) for c in headers]]
    for row in rows:
        lines.append([p(f"<b>{c}</b>", CELL) if i == 0 else p(c, CELL) for i, c in enumerate(row)])
    grid = Table(lines, colWidths=widths, repeatRows=1, hAlign="LEFT")
    grid.setStyle(TableStyle([
        ("BACKGROUND", (0, 0), (-1, 0), colors.HexColor("#eaf2f2")),
        ("ROWBACKGROUNDS", (0, 1), (-1, -1), [colors.white, colors.HexColor("#f8faf9")]),
        ("LINEBELOW", (0, 0), (-1, -1), 0.42, RULE),
        ("VALIGN", (0, 0), (-1, -1), "TOP"),
        ("LEFTPADDING", (0, 0), (-1, -1), 8),
        ("RIGHTPADDING", (0, 0), (-1, -1), 8),
        ("TOPPADDING", (0, 0), (-1, -1), 6),
        ("BOTTOMPADDING", (0, 0), (-1, -1), 6),
    ]))
    return grid


def callout(text):
    card = Table([[p(text, CARD)]], colWidths=[CONTENT_WIDTH], hAlign="LEFT")
    card.setStyle(TableStyle([
        ("BACKGROUND", (0, 0), (0, 0), colors.HexColor("#edf6f3")),
        ("LINEBEFORE", (0, 0), (0, 0), 2.8, TEAL),
        ("LEFTPADDING", (0, 0), (0, 0), 10),
        ("RIGHTPADDING", (0, 0), (0, 0), 10),
        ("TOPPADDING", (0, 0), (0, 0), 8),
        ("BOTTOMPADDING", (0, 0), (0, 0), 8),
    ]))
    return card


def picture(path, width):
    with RasterImage.open(path) as source:
        height = width * source.height / source.width
    image = Image(str(path), width=width, height=height)
    image.hAlign = "CENTER"
    return image


def running_page(canvas, document):
    page = document.page
    canvas.saveState()
    if 1 <= page <= len(PAGE_LABELS):
        key = f"section-{page}"
        canvas.bookmarkPage(key)
        canvas.addOutlineEntry(PAGE_LABELS[page - 1], key, level=0)
    canvas.setFont("YaHei", 8.5)
    canvas.setFillColor(MUTED)
    canvas.drawString(18 * mm, A4[1] - 11.8 * mm, "电波接力    赛事设置说明")
    canvas.drawRightString(A4[0] - 18 * mm, A4[1] - 11.8 * mm, "供主办方审阅")
    canvas.setStrokeColor(RULE)
    canvas.setLineWidth(0.55)
    canvas.line(18 * mm, A4[1] - 14.1 * mm, A4[0] - 18 * mm, A4[1] - 14.1 * mm)
    canvas.line(18 * mm, 13 * mm, A4[0] - 18 * mm, 13 * mm)
    canvas.drawString(18 * mm, 8.5 * mm, "2026 年 12 月 12 日")
    canvas.drawRightString(A4[0] - 18 * mm, 8.5 * mm, f"第 {page} 页")
    canvas.restoreState()


def build():
    map_image = draw_map()
    replay = ROOT / "artifacts/frontline-20261205/frontline-capture.png"
    assert replay.is_file()
    source = link(HISTORY_URL, "新华社受权发布的纪念大会讲话")
    rules = link(RULES_URL, "平台公开的前线争夺规则")
    contents = [
        p(EVENT, LABEL),
        p(TITLE, TITLE_STYLE),
        p("纪念中国工农红军长征胜利 90 周年主题说明", SMALL),
        Spacer(1, 8),
        p("一、题材与竞赛定位", SECTION),
        p("2026 年是中国工农红军长征胜利 90 周年。《电波接力》以纪念长征胜利、弘扬伟大长征精神为背景，"
          "将比赛设定为一场<strong>虚拟通信保障演练</strong>。参赛队编写 AI，指挥分队在资源有限、道路复杂的环境中送报、组网、建桥和协同调度。"
          f"赛事介绍着重呈现团结协作、艰苦奋斗和克服困难。{source}", LEAD),
        p("建议在赛事开场、宣传说明和背景页介绍纪念主题。虚拟赛场以山地、草地、道路和河流为主要地形。"
          "指挥所、报点、兵站、桥梁和联合枢纽按功能命名，供参赛队安排送报、补给和过河。"),
        p("红蓝双方的角色设置", SUBHEAD),
        table(["岗位", "每方人数", "游戏中的职责"], [
            ("通信员", "3 名", "运送报文、架设临时台站、译电，并在对抗中短时压制对方通信台站。"),
            ("工兵", "2 名", "取用器材，在预设架桥点修桥，或建设固定中继扩展己方网络。"),
            ("运输员", "2 名", "批量运送报文或器材，为送报链路、工程和终局枢纽任务提供补给。"),
        ], (0.21, 0.17, 0.62)),
        Spacer(1, 8),
        p("红、蓝表示本局的参赛席位，两方使用相同的岗位、人数、资源规则和任务。队伍编写的 AI 自动控制全部单位。"
          "场上人物以岗位、装备和颜色辨识，场外解说以参赛队名或红蓝方称呼。"),
        callout("<b>赛事叙事围绕通信保障展开。</b> 观众可以从一份报文的接力、一条中断链路的恢复、"
                "一次桥梁施工和一次前线增援，看见分队如何协作完成任务。"),

        PageBreak(),
        p("二、场景与地图设置", SECTION),
        p("当前常规赛使用 <b>96×96 格</b>地图，按 <b>180° 旋转对称</b>布置。红蓝指挥所位于对角，"
          "两侧报点、兵站及过河设施成对分布。赛场中央设公共补给区、联合枢纽和分时开放的前线争夺区。"),
        picture(map_image, CONTENT_WIDTH),
        p("图 1　虚拟竞赛地图及两侧路线示意。地形、设施和过河点取自常规赛地图，"
          "争夺区取自前线争夺版配置。红蓝细线各展示一条经既有桥进入中央区域的可选路线。", CAPTION),
        table(["场景位置", "当前布置及作用"], [
            ("双方起始区域", "每方 1 座指挥所、3 处前沿报点、2 处兵站，分别用于接收报文、领取任务和取得器材。"),
            ("河流与两岸", "地图设 2 座既有铁索桥、2 处定时渡口、6 处预设架桥点。既有桥和可用渡口承担过河通行，工兵可以增建通道。"),
            ("中央与两翼", "中央公共补给可供双方争取。中央、西翼、东翼按局内时刻开放争夺。联合枢纽用于后段部署和终局结算。"),
        ], (0.24, 0.76)),
        Spacer(1, 7),
        p("场景用语采用设施功能名，例如「前沿报点」「既有铁索桥」「定时渡口」「中央公共补给区」「联合枢纽」。"
          "面向公众的地图和截图可统一标注「虚拟通信保障演练地图」。", SMALL),

        PageBreak(),
        p("三、行进路线与赛制", SECTION),
        p("路线由各队 AI 根据任务地点、地形、设施状态和本方可见情况自主规划。"
          "道路移动较快，草地和山地耗时更长。单位沿上下左右移动，过河走专用通道。图 1 展示了对称的通行条件。"),
        table(["路线选择", "比赛中的设置", "需要协调的行动"], [
            ("己方送报路线", "从己方报点装载平报，送至己方指挥所或有效台站。平报产生 90 秒后失效。", "安排取报、交接、送达和台站驻守。"),
            ("过河与补给路线", "选择既有桥、开放中的渡口，或使用工兵建成的桥梁。器材可取自己方兵站和中央公共资源。", "根据过河排队、渡口开放和器材消耗安排队员。"),
            ("前线增援路线", "进入中央或两翼后，依靠连回己方指挥所的有效通信网络维持联通人数。", "架设台站、补充中继、调派人员，必要时恢复断开的链路。"),
            ("枢纽部署路线", "09:00 后可向枢纽交付器材。终局核验到场人数、通信覆盖和交付量。", "以至少 3 名单位到场、总部链路覆盖及累计交付 6 份器材为三项独立目标。"),
        ], (0.20, 0.42, 0.38)),
        Spacer(1, 8),
        p("争夺发生在同一片任务区域", SUBHEAD),
        p("03:00 起，中央与东西两翼交替开放，每轮持续 75 秒。夺取区域需要至少 <b>2 名联通单位</b>，并连续保持人数领先 <b>8 秒</b>。"
          "率先达成的一方获得本轮积分。人数被追平或链路中断，夺取计时清零。"),
        p("通信台站之间以位置和有效覆盖半径判定连通。两个同方有效节点的距离需在两者有效覆盖半径的较小值内。"
          "例如基础半径 9 格的临时台站与基础半径 12 格的固定中继，在晴天可在 9 格以内直接连接。"),
        p("每场常规赛打两局，每局 15 分钟局内时间，双方用同一地图、种子和任务时序换边。"
          "正常完赛依次比较总分、最高单局分和前线夺取次数。三项全同则加赛最多 3 分钟的攻防决胜，"
          f"赛前公布攻守，按枢纽突破或守住时限决出胜负。{rules}"),

        PageBreak(),
        p("四、展示口径与审阅", SECTION),
        p("观战画面以俯视 3D 地形、红蓝底座、岗位道具和通信连线展示任务。"
          "台站受压制时，回放会出现短时状态反应和信号脉冲。现场解说可用「台站暂时失效」「链路恢复」说明双方行动对结果的影响。"),
        picture(replay, 146 * mm),
        p("图 2　当前前线争夺版的实际示范回放。红方在 05:02 夺取西翼并记 60 分，"
          "画面上方显示区域归属，下方列出本次得分。", CAPTION),
        table(["审阅位置", "核对内容"], [
            ("主题与宣传文案", "以主办方审定的纪念主题统一推文、海报、主持词和参赛说明。引用长征史实、历史图片或标志时核对出处和表述。"),
            ("场景与人物画面", "图注写明虚拟演练。场地采用功能名和虚拟坐标，人物采用通用岗位造型。用红蓝标识、参赛队名区分竞赛席位。"),
            ("地图与路线图", "检查指挥所、桥渡、报点、枢纽和争夺区与客户端一致。示例线体现对称起点及可选通道。"),
            ("回放与结果解说", "查看双局换边、台站状态、过河、建设、得分和加赛画面。公开截图优先选送报、组网、增援和计分片段。"),
        ], (0.23, 0.77)),
        Spacer(1, 7),
        p("本说明以当前平台前线争夺版为游戏设置依据。建议审阅时并看图 1 的静态场景、图 2 的实际回放"
          "及拟发布的赛事开场文案，确认历史背景、画面用语和玩法说明一致。", SMALL),
    ]
    doc = SimpleDocTemplate(str(OUTPUT), pagesize=A4, rightMargin=18 * mm, leftMargin=18 * mm,
                            topMargin=20 * mm, bottomMargin=19 * mm, title=TITLE,
                            subject="长征主题的虚拟通信保障演练及场景路线说明")
    doc.build(contents, onFirstPage=running_page, onLaterPages=running_page)
    print(OUTPUT)


if __name__ == "__main__":
    build()
