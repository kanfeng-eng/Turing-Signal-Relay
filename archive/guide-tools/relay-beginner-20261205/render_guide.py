"""Typeset the beginner guide and verify pages, text, link targets and example results."""
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
from urllib.request import build_opener, ProxyHandler, Request

import pymupdf
from playwright.sync_api import sync_playwright

WORK = Path(__file__).resolve().parent
ROOT = WORK.parents[2]
PDF = WORK / "beginner-guide.pdf"

with sync_playwright() as playwright:
    browser = playwright.chromium.launch(channel="chrome", headless=True, args=["--no-proxy-server"])
    page = browser.new_page()
    page.goto((WORK / "guide.html").as_uri(), wait_until="load")
    page.emulate_media(media="print")
    page.evaluate("document.fonts.ready")
    missing_images = page.locator("img").evaluate_all("(images) => images.filter(i => !i.naturalWidth).map(i => i.src)")
    assert not missing_images, missing_images
    headings = page.locator("h1").all_text_contents()
    layout = page.locator(".sheet").evaluate_all("""(sheets) => sheets.map((sheet, index) => {
        const body = sheet.querySelector(".content").getBoundingClientRect();
        const footer = sheet.querySelector(".footer").getBoundingClientRect();
        const overflowing = [...sheet.querySelectorAll("pre")].some(el => el.scrollWidth > el.clientWidth + 1);
        return {page: index + 1, footerGap: Math.round(footer.top - body.bottom), overflowing};
    })""")
    assert all(row["footerGap"] >= 16 and not row["overflowing"] for row in layout), layout
    page.pdf(path=str(PDF), print_background=True, prefer_css_page_size=True, display_header_footer=False, tagged=True)
    browser.close()

links = set()
with pymupdf.open(PDF) as document:
    assert len(document) == len(headings) == 6
    document.set_metadata({"title": "电波接力 · 新手上手指南", "subject": "前线争夺版玩家操作手册",
                           "keywords": "电波接力, 图灵杯, 前线争夺, C++17"})
    document.set_toc([[1, title, number] for number, title in enumerate(headings, 1)])
    for i, page in enumerate(document):
        text = page.get_text()
        assert headings[i] in text and f"{i + 1} / 6" in text and "\ufffd" not in text, i + 1
        assert abs(page.rect.width - 595.28) < 2 and abs(page.rect.height - 841.89) < 2
        links.update(link["uri"] for link in page.get_links() if "uri" in link)
    local = document[4].get_text()
    assert all(token in local for token in ("--frontline", "runner\\RelayRunner.dll", "CPP_AI_SERIES_COMPLETED", "opponent.cpp"))
    assert "提交并编译" in document[2].get_text() and "确认版本并接受" in document[3].get_text()
    document.saveIncr()

def check_url(url):
    opener = build_opener(ProxyHandler({}))
    with opener.open(Request(url, method="HEAD"), timeout=15) as response:
        assert response.status == 200, (url, response.status)

assert len(links) == 6, links
with ThreadPoolExecutor() as executor:
    list(executor.map(check_url, sorted(links)))

test = json.loads((WORK / "sdk-demo/local-result/series.result.json").read_text(encoding="utf-8"))
known = json.loads((ROOT / "docs/FRONTLINE_VALIDATION.json").read_text(encoding="utf-8"))
assert test["seriesRulesVersion"] == "signal-relay-series-3"
assert [game["result"]["stateHash"] for game in test["games"]] == known["linuxSamples"]["stateHashes"]
(WORK / "guide-validation.json").write_text(json.dumps(
    {"pages": len(headings), "layout": layout, "workingLinks": sorted(links),
     "replayedTicks": [g["result"]["finalSnapshot"]["tick"] for g in test["games"]]},
    ensure_ascii=False, indent=2), encoding="utf-8")
print("BEGINNER_GUIDE_CHECKS_PASSED", len(headings), "pages", len(links), "links")
