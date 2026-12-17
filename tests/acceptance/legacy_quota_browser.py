"""R4 compatibility test for teams who still open /Lobby using the server-rendered UI. Loopback only, seeded synthetic copy, no Worker."""
import argparse
import contextlib
from hashlib import sha256
import json
from pathlib import Path
import re
from shutil import copytree
import sqlite3
import sys
from uuid import uuid4

from playwright.sync_api import expect, sync_playwright

R4 = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(R4 / "apps/web/tests"))
from invitation_quota_browser import add_targets
from acceptance import PASSWORD, call, check, env_base, local_server, new_context, next_address

def main():
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("--api", type=Path, required=True)
    args.add_argument("--runtime", type=Path, required=True)
    args.add_argument("--browser", type=Path, required=True)
    args.add_argument("--fixture", type=Path, required=True)
    a = args.parse_args()
    source = R4
    api = a.api.resolve(strict=True)
    fixture = a.fixture.resolve(strict=True)
    check(api.name == "Platform.dll" and api.is_relative_to(source / "apps/api/bin"), "local candidate API only")
    check(fixture.name == "legacy" and fixture.is_relative_to(R4 / "tests/acceptance/work"), "synthetic fixture path")
    info = json.loads((fixture / "fixture.json").read_text(encoding="utf-8"))
    check(info.get("fakeFixture") is True, "synthetic acceptance data only")
    out = R4 / "tests/acceptance/work" / ("quota-legacy-" + uuid4().hex[:10])
    out.mkdir()
    data = fixture / "data"
    check(data.resolve(strict=True) == data and not any(x.is_symlink() or x.resolve() != x for x in data.rglob("*")), "no links in fixture")
    copytree(data, out / "data")
    db = out / "data/contest.db"
    targets = add_targets(db, info)
    origin = next_address()
    env = dict(env_base(out), TSR_DATA=str(out / "data"), TSR_REPOSITORY=str(source),
               ASPNETCORE_URLS=origin, ASPNETCORE_ENVIRONMENT="Production", DOTNET_ENVIRONMENT="Production",
               ASPNETCORE_WEBROOT=str(source / "apps/api/wwwroot"))
    with local_server("api", [a.runtime, api], out, out, env, origin, "/health"), sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=str(a.browser), headless=True,
                                     args=["--disable-background-networking","--no-proxy-server"])
        ctx = new_context(browser, origin)
        page = ctx.new_page()
        trouble = []
        page.on("pageerror", lambda e: trouble.append(str(e)))
        page.goto(origin + "/Login")
        page.locator("#Username").fill(info["a"]["user"])
        page.locator("#Password").fill(PASSWORD)
        page.get_by_role("button", name=re.compile("登录工作台")).click()
        page.wait_for_url(re.compile(r"/(?:Index)?(?:[?#].*)?$", re.I))
        page.goto(origin + "/Lobby?inboxOpen=1")
        asset = page.request.get(origin + "/js/platform.js")
        actual = sha256(asset.body()).hexdigest()
        wanted = sha256((source / "apps/api/wwwroot/js/platform.js").read_bytes()).hexdigest()
        check(asset.ok and actual == wanted, "Edge uses the exact patched platform.js")
        quota = page.locator("#invitation-quota-count")
        expect(quota).to_have_text("1 / 5")
        old_mail = call(page, "/api/invitations", 200, as_json=True)
        check(old_mail["pendingInvitationCount"] == 1 and old_mail["incomingPendingCount"] == 0,
              "legacy team invitation counts but not personal inbox; expired pending excluded")
        old = page.locator("#inbox-legacy")
        old.locator("summary").click()
        old.locator("[data-action='battle-decline'][data-id='quota-legacy']").click()
        expect(quota).to_have_text("0 / 5")
        old_mail = call(page, "/api/invitations", 200, as_json=True)
        check(old_mail["pendingInvitationCount"] == 0, "old respond route frees the legacy invitation slot")
        outgoing = page.locator("#battle-outgoing")
        page.locator("details").filter(has=outgoing).last.locator("summary").click()
        target_button = lambda t: page.locator(f"button[data-action='battle-create'][data-id='{t}']")

        def send(target, amount):
            button = target_button(target)
            expect(button).to_be_enabled()
            button.click()
            page.locator("#battle-submission").select_option(info["selectable"]["id"])
            with page.expect_response(lambda r:r.url == origin+"/api/invitations" and r.request.method=="POST") as sent:
                page.locator("#battle-submit").click()
            check(sent.value.ok, "legacy /api/invitations POST worked")
            expect(quota).to_have_text(f"{amount} / 5")
            expect(page.locator("#battle-dialog")).not_to_be_visible()

        def withdraw(amount, team=None):
            source = outgoing if team is None else outgoing.locator("article").filter(has=page.get_by_text(team, exact=True))
            with page.expect_response(lambda r:r.url.endswith("/cancel") and r.request.method=="POST") as cancelled:
                source.locator("[data-action='battle-cancel']").first.click()
            check(cancelled.value.ok, "legacy cancellation route worked")
            expect(quota).to_have_text(f"{amount} / 5")

        for _ in range(5):
            send(info["b"]["team"], 1)
            withdraw(0)
        send(info["b"]["team"], 1)
        page.locator("#invitation-team-quota").screenshot(path=str(out / "after-five-withdrawals.png"))
        print("PASS Razor UI: five send+withdraw loops and sixth invitation accepted by API", flush=True)
        for i, key in enumerate(targets[:4], 2):
            send(key, i)
        expect(target_button(targets[4])).to_be_disabled()
        expect(page.locator("#invitation-quota-help")).to_contain_text("本队待回应邀请已满")
        for width in (1280,360):
            page.set_viewport_size({"width":width,"height":900})
            check(page.evaluate("document.documentElement.scrollWidth <= innerWidth"), f"lobby fits at {width}px")
        page.locator("#invitation-team-quota").screenshot(path=str(out / "true-five-full-mobile.png"))
        csrf = call(page, "/api/csrf", 200, as_json=True)["token"]
        deny = call(page, "/api/invitations", 400, method="POST", body={
            "targetTeamId": targets[4], "submissionId": info["selectable"]["id"]}, csrf=csrf, as_json=True)
        check(re.search(r"待回应|待答复|待应答", deny["error"]) and re.search(r"最多|上限|已满", deny["error"]),
              "legacy POST still rejects a truly full team with a recognizable capacity reason")
        withdraw(4, "合成名额对手 4")
        send(targets[4], 5)
        # Simulate another tab of the same test account cancelling while the page displays 5 / 5.
        fresh_mail = call(page, "/api/invitations", 200, as_json=True)
        remote_id = next(row["id"] for row in fresh_mail["outgoing"] if row["canCancel"] and row["toTeamId"] == targets[4])
        call(page, "/api/invitations/" + remote_id + "/cancel", 200, method="POST", body={}, csrf=csrf, as_json=True)
        expect(target_button(targets[4])).to_be_disabled()
        page.get_by_role("button", name="刷新邀请名额", exact=True).click()
        expect(quota).to_have_text("4 / 5")
        expect(target_button(targets[4])).to_be_enabled()
        send(targets[4], 5)
        print("PASS lease stays blocked at stale 5 until explicit refresh sees cancellation, and then sends", flush=True)
        def older_response(route):
            response = route.fetch()
            data = response.json()
            data.pop("pendingInvitationCount", None); data.pop("pendingInvitationLimit", None)
            route.fulfill(response=response, json=data)
        page.route(re.compile(r"/api/invitations\?incomingPage="), older_response)
        page.get_by_role("button", name="刷新邀请名额", exact=True).click()
        expect(quota).to_have_text("暂未显示")
        target_button(targets[3]).click()
        page.locator("#battle-submission").select_option(info["selectable"]["id"])
        page.locator("#battle-submit").click()
        expect(page.locator("#battle-dialog-error")).to_contain_text(re.compile(r"待(?:回应|答复|应答)(?:约战)?邀请已满"))
        check(not trouble, "no browser JavaScript errors")
        with contextlib.closing(sqlite3.connect(db)) as conn:
            check(conn.execute("SELECT COUNT(*) FROM Matches WHERE Status='queued'").fetchone() == (0,), "no actual match queued")
        print("R4_RAZOR_INVITATION_BROWSER_PASS", out, "platform.js_sha256=" + wanted, flush=True)
        browser.close()


if __name__ == "__main__":
    main()

