"""Extra frontend regression: run production-built UI with a disposable synthetic API database."""
from __future__ import annotations

import argparse
import contextlib
from pathlib import Path
import runpy
import json
import re
import secrets
import shutil
import sqlite3
import tempfile
import types

from playwright.sync_api import expect, sync_playwright

WEB = Path(__file__).resolve().parents[1]
ROOT = WEB.parents[1]
HELPER = runpy.run_path(str(ROOT / "tests" / "acceptance" / "acceptance.py"))
helper = types.SimpleNamespace(**HELPER)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--runtime", type=Path, required=True)
    parser.add_argument("--api", type=Path, required=True)
    parser.add_argument("--legacy-fixture", type=Path, required=True)
    parser.add_argument("--node", type=Path, required=True)
    parser.add_argument("--browser", type=Path, required=True)
    args = parser.parse_args()
    source = args.legacy_fixture.resolve(strict=True)
    if not source.is_relative_to(ROOT / "tests" / "acceptance" / "work"):
        raise RuntimeError("Expected a synthetic acceptance fixture under tests/acceptance/work")
    if not args.api.resolve(strict=True).is_relative_to(ROOT / "apps" / "api" / "bin"):
        raise RuntimeError("Expected the R4 API build")
    fixture = json.loads((source / "fixture.json").read_text(encoding="utf-8"))
    if fixture.get("fakeFixture") is not True:
        raise RuntimeError("No generated fixture marker, refusing to start")
    scratch = WEB / "test-results"
    scratch.mkdir(exist_ok=True)
    run = Path(tempfile.mkdtemp(prefix="browser-", dir=scratch))
    data = run / "data"
    shutil.copytree(source / "data", data)
    # Put 251 synthetic ready versions ahead of the historical visible "selectable" item.
    team = fixture["a"]["team"]
    known = fixture["selectable"]["id"]
    with contextlib.closing(sqlite3.connect(data / "contest.db")) as db:
        fields = "Id,TeamId,Note,SourceHash,BinaryHash,Compiler,Status,Diagnostic,CreatedUtc,Attempts,DisplayName,Version,UploaderUserId,ArchivedUtc"
        for i in range(251):
            db.execute("INSERT INTO Submissions (" + fields + ") VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?)",
                       (secrets.token_hex(16), team, "", "1"*64, "2"*64, "synthetic", "ready", "", "2040-01-01T00:00:00", 1,
                        f"合成分页版本 {i:03}", f"2.{i}", None, None))
        db.commit()
        assert db.execute("PRAGMA foreign_key_check").fetchall() == []
    api_address, ui_address = helper.next_address(), helper.next_address()
    if api_address == ui_address:
        ui_address = helper.next_address()
    env = helper.env_base(run)
    api_env = dict(env, TSR_DATA=str(data), TSR_REPOSITORY=str(ROOT), DOTNET_ENVIRONMENT="Production",
                   ASPNETCORE_ENVIRONMENT="Production", ASPNETCORE_URLS=api_address)
    web_env = dict(env, TSR_API_ORIGIN=api_address, TSR_VITE_PORT=ui_address.rsplit(":", 1)[1])
    vite = WEB / "node_modules" / "vite" / "bin" / "vite.js"
    isolated_web = run / "preview"
    isolated_web.mkdir()
    shutil.copytree(WEB / "dist", isolated_web / "dist")
    shutil.copyfile(WEB / "vite.config.mjs", isolated_web / "vite.config.mjs")
    with helper.local_server("api", [args.runtime, args.api,], run, run, api_env, api_address, "/health"), \
         helper.local_server("web", [args.node, vite, "preview"], run, isolated_web, web_env, ui_address, "/login"), \
         sync_playwright() as p:
        browser = p.chromium.launch(executable_path=str(args.browser), headless=True,
            args=["--disable-background-networking","--disable-component-update","--disable-sync","--no-first-run"])
        try:
            context = helper.new_context(browser, ui_address)
            page = context.new_page()
            client_errors = []
            page.on("pageerror", lambda e: client_errors.append(str(e)))
            page.set_default_timeout(10000)
            page.set_viewport_size({"width":1366,"height":768})
            page.goto(ui_address + "/login")
            expect(page.get_by_test_id("login-submit")).to_be_visible()
            page.screenshot(path=str(run / "login-1366.png"))
            page.get_by_test_id("login-username").fill(fixture["a"]["user"])
            page.get_by_test_id("login-password").fill(helper.PASSWORD)
            page.get_by_test_id("login-submit").click()
            page.wait_for_url("**/lobby")
            expect(page.get_by_test_id("version-option")).to_have_count(25)
            page.screenshot(path=str(run / "lobby-1366.png"))
            expect(page.locator('[data-version-id="' + known + '"]')).to_have_count(0)
            page.get_by_role("button", name="下一页", exact=True).click()
            expect(page.get_by_text(re.compile(r"第 2 / "))).to_be_visible()
            page.get_by_test_id("version-search").fill(known)
            option = page.locator('[data-version-id="' + known + '"]')
            expect(option).to_be_visible()
            expect(page.get_by_test_id("version-option")).to_have_count(1)
            option.get_by_role("radio").check()
            expect(page.get_by_test_id("selected-version")).to_contain_text(known)
            print("PASS server pagination and exact older ID search after 251 newer versions")
            hidden = fixture["hidden"]["id"]
            page.get_by_test_id("version-search").fill(hidden)
            expect(page.locator('[data-version-id="' + hidden + '"]')).to_have_count(0)
            page.get_by_test_id("version-include-hidden").check()
            expect(page.locator('[data-version-id="' + hidden + '"]')).to_be_visible()
            page.get_by_test_id("version-search").fill(fixture["archived"]["id"])
            expect(page.get_by_text("没有匹配的版本")).to_be_visible()
            expect(page.get_by_test_id("version-option")).to_have_count(0)
            page.get_by_test_id("nav-matches").click()
            page.get_by_test_id("open-match").first.click()
            mid = fixture["matchId"]
            page.wait_for_url(re.compile(r"/matches/" + mid + r"(?:[?#].*)?$"))
            expect(page.get_by_test_id("round-side-summary")).to_contain_text("红方：A 方")
            expect(page.get_by_test_id("seat-a-version")).to_contain_text(fixture["archived"]["name"])
            page.set_viewport_size({"width":1920,"height":1080})
            page.screenshot(path=str(run / "results-1920.png"))
            for width,height in [(1366,768),(768,1024),(390,844),(360,800)]:
                page.set_viewport_size({"width":width,"height":height})
                expect(page.get_by_test_id("round-2")).to_be_visible()
                assert page.evaluate("()=>document.documentElement.scrollWidth===innerWidth")
            page.screenshot(path=str(run / "results-360.png"))
            mobile = page.get_by_role("button", name="打开导航")
            mobile.focus(); page.keyboard.press("Enter")
            expect(page.get_by_role("dialog", name="赛事菜单")).to_be_visible()
            page.keyboard.press("Escape");expect(mobile).to_be_focused()
            expect(page.get_by_role("dialog", name="赛事菜单")).to_have_count(0)
            assert page.get_by_role("button",name="关闭导航").count() == 0
            print("PASS four viewport widths without overflow, modal Escape restores focus")
            page.set_viewport_size({"width":1366,"height":768})
            retained = []
            def hold(route):
                retained.append(route)  # leave the first request pending while switching
            route1 = re.compile(r"/api/matches/" + mid + "/logs/1/download$")
            page.route(route1, hold)
            page.get_by_test_id("load-own-log").click()
            page.wait_for_timeout(500)
            assert retained, "round one request was not triggered"
            page.get_by_test_id("round-2").click()
            expect(page.get_by_test_id("own-side")).to_have_text("本队：蓝方")
            expect(page.get_by_test_id("round-side-summary")).to_contain_text("红方：B 方")
            expect(page.get_by_test_id("own-log")).to_have_count(0)
            page.get_by_test_id("load-own-log").click()
            text = page.get_by_test_id("own-log")
            expect(text).to_contain_text("game=2 side=blue")
            for route in retained:
                try: route.continue_()  # no effect if the earlier request was aborted
                except Exception: pass
            page.wait_for_timeout(550)
            expect(text).to_contain_text("game=2 side=blue")
            expect(text).not_to_contain_text("game=1 side=red")
            page.unroute(route1,hold)
            with page.expect_download() as event:
                page.get_by_test_id("download-own-log").click()
            txt = event.value
            assert txt.suggested_filename == "game-2-own-ai.stderr.txt"
            assert "game=2 side=blue" in txt.path().read_text(encoding="utf-8")
            print("PASS delayed round-one log cannot overwrite round two, exact downloadable blue-side log")
            page.goto(ui_address + "/Results?id=" + mid + "&game=2")
            expect(page.get_by_test_id("own-side")).to_have_text("本队：蓝方")
            page.route("**/observer/observer-config.json", lambda route: route.fulfill(status=503))
            page.get_by_test_id("open-3d").click()
            expect(page.get_by_test_id("replay-3d-unavailable")).to_be_visible()
            page.get_by_test_id("open-2d").click()
            expect(page.get_by_test_id("replay-2d-canvas")).to_be_visible()
            assert page.get_by_test_id("replay-2d-canvas").evaluate("c=>!!c.getContext('2d')")
            page.screenshot(path=str(run / "results-2d-1366.png"))
            page.get_by_test_id("logout").click()
            try:
                expect(page.get_by_test_id("login-submit")).to_be_visible(timeout=6000)
            except AssertionError:
                print("LOGOUT_DEBUG", page.url, client_errors, flush=True)
                page.screenshot(path=str(run / "logout-failure.png"))
                raise
            expect(page.get_by_test_id("seat-a-version")).to_have_count(0)
            assert context.cookies(ui_address) == [c for c in context.cookies(ui_address) if c["name"] != "tsr.session"]
            page.goto(ui_address + "/Results?id=" + mid + "&game=2")
            expect(page.get_by_test_id("login-submit")).to_be_visible()
            assert "/login" in page.url
            page.get_by_test_id("login-username").fill(fixture["a"]["user"])
            page.get_by_test_id("login-password").fill(helper.PASSWORD)
            page.get_by_test_id("login-submit").click()
            expect(page.get_by_test_id("own-side")).to_have_text("本队：蓝方")
            assert page.url.endswith("?game=2"), page.url
            assert not client_errors, client_errors
            print("PASS logout and anonymous legacy bookmark login return to exact game=2")
            print("R4_WEB_BROWSER_PASS",run)
            context.close()
        finally: browser.close()


if __name__ == "__main__":
    main()
