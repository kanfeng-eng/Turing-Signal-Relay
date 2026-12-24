"""Draw the current match map and one legal bridge route for each starting side."""
from heapq import heappop, heappush
import json
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


WORK = Path(__file__).resolve().parent
ROOT = WORK.parents[2]
FONT = Path("C:/Windows/Fonts/msyh.ttc")
BOLD = Path("C:/Windows/Fonts/msyhbd.ttc")
TERRAIN = {"0": "#dce6d3", "1": "#f7eed9", "2": "#83b8d3", "3": "#b2b4ac"}
TEAM_COLORS = ("#a53e32", "#15578a")
INK = "#223745"
HUB = "#22665f"
FORWARD = "#966412"


def dry_path(rows, start, target):
    terrain_cost = {"0": 14, "1": 10, "3": 22}
    previous = {}
    costs = {start: 0}
    queue = [(0, start)]
    while queue:
        cost, point = heappop(queue)
        if point == target:
            path = [point]
            while path[-1] != start:
                path.append(previous[path[-1]])
            return path[::-1]
        if cost != costs[point]:
            continue
        x, y = point
        for neighbour in ((x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)):
            nx, ny = neighbour
            if not (0 <= ny < len(rows) and 0 <= nx < len(rows[ny])):
                continue
            step = terrain_cost.get(rows[ny][nx])
            if step is None or cost + step >= costs.get(neighbour, float("inf")):
                continue
            costs[neighbour] = cost + step
            previous[neighbour] = point
            heappush(queue, (cost + step, neighbour))
    raise ValueError(f"No ground route from {start} to {target}")


def draw_map():
    data = json.loads((ROOT / "fixtures/world/map-v1.json").read_text(encoding="utf-8"))
    rules = json.loads((ROOT / "fixtures/rules/series-v3.json").read_text(encoding="utf-8"))
    rows = data["rows"]
    extent = data["width"]
    assert data["height"] == extent == len(rows) == 96
    assert all(r == opposite[::-1] for r, opposite in zip(rows, rows[::-1]))
    assert all(sum(c["kind"] == kind for c in data["crossings"]) == count
               for kind, count in ((0, 2), (1, 2), (2, 6)))

    origin = 20
    cell = 9
    figure = Image.new("RGB", (1500, 904), "#f7f9f8")
    draw = ImageDraw.Draw(figure)
    heading = ImageFont.truetype(str(BOLD), 32)
    label = ImageFont.truetype(str(FONT), 27)
    small = ImageFont.truetype(str(FONT), 25)

    def coordinate(x, y):
        return (origin + (x + 0.5) * cell, origin + (extent - y - 0.5) * cell)

    for y, row in enumerate(rows):
        for x, symbol in enumerate(row):
            px = origin + x * cell
            py = origin + (extent - 1 - y) * cell
            draw.rectangle((px, py, px + cell - 1, py + cell - 1), fill=TERRAIN[symbol])
    draw.rectangle((origin, origin, origin + extent * cell, origin + extent * cell), outline="#687b7b", width=2)

    rope = next(c for c in data["crossings"] if c["kind"] == 0 and c["fromY"] < extent / 2)
    start = (rope["fromX"], rope["fromY"])
    end = (rope["toX"], rope["toY"])
    red_hq = next((s["x"], s["y"]) for s in data["sites"] if s["kind"] == "headquarters" and s["side"] == 0)
    first_report = next((s["x"], s["y"]) for s in data["sites"] if s["kind"] == "report" and s["side"] == 0)
    hub = next((s["x"], s["y"]) for s in data["sites"] if s["kind"] == "hub")
    red = dry_path(rows, red_hq, first_report) + dry_path(rows, first_report, start)[1:] + dry_path(rows, end, hub)
    blue = [(extent - 1 - x, extent - 1 - y) for x, y in red]
    rope_edges = {((c["fromX"], c["fromY"]), (c["toX"], c["toY"]))
                  for c in data["crossings"] if c["kind"] == 0 and c["enabled"]}
    for points, color in zip((red, blue), TEAM_COLORS):
        assert all(abs(x - nx) + abs(y - ny) == 1 or ((x, y), (nx, ny)) in rope_edges
                   for (x, y), (nx, ny) in zip(points, points[1:]))
        pixels = [coordinate(*point) for point in points]
        draw.line(pixels, fill="#ffffff", width=10, joint="curve")
        draw.line(pixels, fill=color, width=5, joint="curve")

    for min_x, max_x in rules["frontline"]["boundsX"].values():
        min_y = rules["frontline"]["minimumY"]
        max_y = rules["frontline"]["maximumY"]
        left, top = coordinate(min_x - 0.5, max_y + 0.5)
        right, bottom = coordinate(max_x + 0.5, min_y - 0.5)
        draw.rectangle((left, top, right, bottom), outline="#ffffff", width=7)
        draw.rectangle((left, top, right, bottom), outline=FORWARD, width=4)

    def marker(x, y, shape, fill):
        if shape == "square":
            draw.rectangle((x - 9, y - 9, x + 9, y + 9), fill=fill, outline="white", width=2)
        elif shape == "circle":
            draw.ellipse((x - 8, y - 8, x + 8, y + 8), fill=fill, outline="white", width=2)
        else:
            draw.polygon(((x, y - 10), (x + 10, y), (x, y + 10), (x - 10, y)), fill=fill, outline="white", width=2)

    crossing_palette = (("#304959", "square"), ("#2b7683", "circle"), ("#776432", "diamond"))
    for crossing in data["crossings"]:
        x, y = coordinate((crossing["fromX"] + crossing["toX"]) / 2,
                          (crossing["fromY"] + crossing["toY"]) / 2)
        color, shape = crossing_palette[crossing["kind"]]
        marker(x, y, shape, color)
    for site in data["sites"]:
        x, y = coordinate(site["x"], site["y"])
        if site["kind"] == "hub":
            continue
        if site["kind"] == "central-depot":
            marker(x, y, "circle", HUB)
        else:
            shape = {"headquarters": "square", "report": "circle", "depot": "diamond"}[site["kind"]]
            marker(x, y, shape, TEAM_COLORS[site["side"]])
    marker(*coordinate(47.5, 47.5), "diamond", HUB)

    legend_x = 930

    def legend_item(y, text, shape, color):
        swatches = color if isinstance(color, tuple) else (color,)
        for i, swatch in enumerate(swatches):
            marker(legend_x + 13 + i * 24, y + 16, shape, swatch)
        draw.text((legend_x + 59, y), text, fill=INK, font=label)

    draw.text((legend_x, 27), "地形与设施", fill=INK, font=heading)
    for i, (name, symbol) in enumerate((("道路", "1"), ("草地", "0"), ("山地", "3"), ("河道", "2"))):
        lx, ly = legend_x + (i % 2) * 241, 82 + (i // 2) * 42
        draw.rounded_rectangle((lx + 2, ly + 4, lx + 26, ly + 25), radius=3, fill=TERRAIN[symbol], outline="#829293", width=1)
        draw.text((lx + 37, ly), name, fill=INK, font=label)
    draw.line((legend_x, 180, 1468, 180), fill="#cfd9d9", width=2)
    legend_item(204, "指挥所（红蓝按席位标示）", "square", TEAM_COLORS)
    legend_item(246, "前沿报点", "circle", TEAM_COLORS)
    legend_item(288, "己方兵站", "diamond", TEAM_COLORS)
    legend_item(330, "公共补给点", "circle", HUB)
    legend_item(372, "联合枢纽", "diamond", HUB)
    draw.rectangle((legend_x + 4, 421, legend_x + 24, 440), outline=FORWARD, width=3)
    draw.text((legend_x + 59, 414), "西翼、中央和东翼争夺区", fill=INK, font=label)
    draw.line((legend_x, 474, 1468, 474), fill="#cfd9d9", width=2)
    for i, name in enumerate(("既有铁索桥", "定时渡口", "预设架桥点")):
        color, shape = crossing_palette[i]
        legend_item(498 + i * 42, name, shape, color)
    draw.line((legend_x, 652, 1468, 652), fill="#cfd9d9", width=2)
    draw.text((legend_x, 674), "示例路线", fill=INK, font=heading)
    for i, direction in enumerate(("红侧示例", "蓝侧示例")):
        y = 731 + i * 38
        draw.line((legend_x + 2, y + 17, legend_x + 30, y + 17), fill=TEAM_COLORS[i], width=5)
        draw.text((legend_x + 42, y), direction, fill=INK, font=label)
    draw.text((legend_x, 817), "经报点和既有桥进入中央区域。", fill=INK, font=small)
    draw.text((legend_x, 851), "实际行进由参赛 AI 自主决定。", fill=INK, font=small)
    output = WORK / "比赛地图与路线示意.png"
    figure.save(output)
    return output


if __name__ == "__main__":
    print(draw_map())
