"""Exercise team invitation capacity through real R4 Edge clicks and old same-origin API routes."""
import argparse
import contextlib
import hashlib
import json
import re
from pathlib import Path
import shutil
import sqlite3
import sys
from uuid import uuid4

from playwright.sync_api import expect, sync_playwright

WEB = Path(__file__).resolve().parents[1]
ROOT = WEB.parents[1]
sys.path.insert(0, str(ROOT / "tests/acceptance"))
from acceptance import api_login, call, check, env_base, local_server, new_context, next_address


def add_targets(database, info, number=5):
    """Make disposable opponents (captains cannot sign in). Do not run Worker."""
    ids = []
    with contextlib.closing(sqlite3.connect(database)) as conn:
        conn.execute("PRAGMA foreign_keys = ON")
        for i in range(1, number + 1):
            team, captain, version = f"quota-target-{i}", f"quota-captain-{i}", f"quota-version-{i}"
            ids.append(team)
            conn.execute("INSERT INTO Teams(Id,Name,Disqualified) VALUES(?,?,0)", (team, f"合成名额对手 {i}"))
            conn.execute("""INSERT INTO AspNetUsers(Id,TeamId,UserName,NormalizedUserName,EmailConfirmed,PhoneNumberConfirmed,
                           TwoFactorEnabled,LockoutEnabled,AccessFailedCount,SecurityStamp,ConcurrencyStamp)
                           VALUES(?,?,?,?,0,0,0,0,0,?,?)""", (captain, team, captain, captain.upper(), captain, captain))
            conn.execute("UPDATE Teams SET CaptainUserId=? WHERE Id=?", (captain, team))
            conn.execute("""INSERT INTO Submissions(Id,TeamId,DisplayName,Version,Status,Note,SourceHash,BinaryHash,Compiler,CreatedUtc,Diagnostic,Attempts)
                           SELECT ?,?,?,'1.0','ready','',SourceHash,BinaryHash,Compiler,CreatedUtc,'',1 FROM Submissions WHERE Id=?""",
                         (version, team, f"合成名额版本 {i}", info["selectable"]["id"]))
        # The first counts even though it is a legacy team invitation, not personal incoming mail.
        conn.execute("""INSERT INTO MatchInvitations(Id,FromTeamId,ToTeamId,FromSubmissionId,Status,CreatedUtc,ExpiresUtc)
                        VALUES(?,?,?,?,'pending',datetime('now'),datetime('now','+2 hours'))""",
                     ("quota-legacy", info["b"]["team"], info["a"]["team"], info["opponent"]["id"]))
        # Pending status alone is insufficient: this older invitation has expired.
        conn.execute("""INSERT INTO MatchInvitations(Id,FromTeamId,ToTeamId,FromSubmissionId,Status,CreatedUtc,ExpiresUtc)
                        VALUES(?,?,?,?,'pending',datetime('now','-3 hours'),datetime('now','-2 hours'))""",
                     ("quota-expired", info["a"]["team"], ids[0], info["selectable"]["id"]))
        conn.commit()
        check(not conn.execute("PRAGMA foreign_key_check").fetchall(), "fixture relational invariants")
    return ids


def add_teammate_and_full_opponent(database, info, targets):
    teammate = {"user": "quota-teammate", "team": info["a"]["team"]}
    user = teammate["user"]
    with contextlib.closing(sqlite3.connect(database)) as conn:
        conn.execute("PRAGMA foreign_keys = ON")
        result = conn.execute('''INSERT INTO AspNetUsers(Id,TeamId,UserName,NormalizedUserName,PasswordHash,
                              EmailConfirmed,PhoneNumberConfirmed,TwoFactorEnabled,LockoutEnabled,AccessFailedCount,
                              SecurityStamp,ConcurrencyStamp)
                              SELECT ?,TeamId,?,?,PasswordHash,0,0,0,0,0,?,? FROM AspNetUsers
                              WHERE TeamId=? AND NormalizedUserName=?''',
                              (user, user, user.upper(), user, user, teammate["team"], info["a"]["user"].upper()))
        check(result.rowcount == 1, "add a real second sign-in for the synthetic team only")
        for i, target in enumerate(targets[:-1], 1):
            conn.execute('''INSERT INTO MatchInvitations(Id,FromTeamId,ToTeamId,FromSubmissionId,Status,CreatedUtc,ExpiresUtc)
                            VALUES(?,?,?,?,'pending',datetime('now'),datetime('now','+2 hours'))''',
                         (f"quota-full-opponent-{i}", target, targets[-1], f"quota-version-{i}"))
        conn.commit()
        check(not conn.execute("PRAGMA foreign_key_check").fetchall(), "teammate/full opponent fixture invariants")
    return teammate


def main():
    arg = argparse.ArgumentParser(description=__doc__)
    arg.add_argument("--runtime", required=True, type=Path)
    arg.add_argument("--browser", required=True, type=Path)
    arg.add_argument("--legacy-fixture", required=True, type=Path)
    arg.add_argument("--api-sha256", help="Expected SHA-256 of the local Release Platform.dll")
    args = arg.parse_args()
    api = ROOT / "apps/api/bin/Release/net10.0/Platform.dll"
    api_sha = hashlib.sha256(api.read_bytes()).hexdigest()
    if args.api_sha256:
        check(api_sha == args.api_sha256.lower(), "exact candidate API DLL")
    print("API_DLL_SHA256", api_sha, flush=True)
    check((WEB / "dist/index.html").is_file(), "build the web app before the test")
    work = WEB / "test-results" / ("invitation-quota-" + uuid4().hex[:10])
    work.mkdir(parents=True)
    legacy = work / "legacy"
    env = env_base(work)
    fixture = args.legacy_fixture.resolve(strict=True)
    check(fixture.name == "legacy" and fixture.is_relative_to(ROOT / "tests/acceptance/work"),
          "existing acceptance folder with a generated legacy fixture")
    info = json.loads((fixture / "fixture.json").read_text(encoding="utf-8"))
    check(info.get("fakeFixture") is True, "synthetic acceptance fixture only")
    shutil.copytree(fixture / "data", legacy / "data")
    database = legacy / "data/contest.db"
    targets = add_targets(database, info, number=6)
    teammate_actor = add_teammate_and_full_opponent(database, info, targets)
    own_full_text = "本队待应答约战邀请已满（上限 5 条）；可撤回已发邀请或处理收到的邀请。"
    opponent_full_text = "对方队伍待应答约战邀请已满，请稍后重试或选择其他队伍。"
    old_full_text = "每队最多保留5个待回应对战邀请。"
    backend, front = next_address(), next_address()
    if backend == front:
        front = next_address()
    api_env = dict(env, TSR_DATA=str(legacy / "data"), TSR_REPOSITORY=str(ROOT), ASPNETCORE_URLS=backend)
    web_env = dict(env, TSR_API_ORIGIN=backend, TSR_VITE_PORT=front.rsplit(":", 1)[1])
    vite = WEB / "node_modules/vite/bin/vite.js"
    isolated = work / "preview"
    isolated.mkdir()
    shutil.copytree(WEB / "dist", isolated / "dist")
    shutil.copyfile(WEB / "vite.config.mjs", isolated / "vite.config.mjs")
    with local_server("api", [args.runtime, api], work, work, api_env, backend, "/health"), \
         local_server("web", ["node", vite, "preview"], work, isolated, web_env, front, "/login"), \
         sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=str(args.browser), headless=True,
                                     args=["--disable-background-networking", "--no-proxy-server"])
        context = new_context(browser, front)
        page = context.new_page()
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.goto(front + "/login")
        api_login(page, info["a"])
        page.goto(front + "/challenges")
        stat = page.get_by_test_id("team-invitation-quota")
        expect(stat).to_have_text("1 / 5")
        mail = call(page, "/api/invitations", 200, as_json=True)
        check(mail["incomingPendingCount"] == 0 and mail["pendingInvitationCount"] == 1,
              "team-wide legacy quota is not the personal incoming count; expired pending excluded")
        legacy_panel = page.locator("details").filter(has=page.locator("summary").filter(has_text="旧版队伍邀请"))
        legacy_panel.locator("summary").click()
        legacy_panel.get_by_role("button", name="拒绝", exact=True).click()
        legacy_panel.get_by_role("button", name="确认拒绝", exact=True).click()
        expect(stat).to_have_text("0 / 5")
        check(call(page, "/api/invitations", 200, as_json=True)["pendingInvitationCount"] == 0,
              "legacy respond route releases the quota")
        legacy_panel.locator("summary").click()
        page.get_by_label("发起所用版本", exact=True).select_option(info["selectable"]["id"])
        team_input = page.get_by_label("对方队伍", exact=True)
        send_button = page.get_by_role("button", name="发送约战", exact=True)
        outgoing = page.locator("details").filter(has=page.locator("summary").filter(has_text="个人发信"))
        outgoing.locator("summary").click()

        def send(team, expected):
            team_input.select_option(team)
            expect(send_button).to_be_enabled()
            with page.expect_response(lambda r: r.url == front + "/api/invitations" and r.request.method == "POST") as sent:
                send_button.click()
            check(sent.value.ok, "legacy create invitation endpoint succeeded")
            expect(stat).to_have_text(f"{expected} / 5")
            expect(page.get_by_text("已发送约战", exact=True)).to_be_visible()

        def withdraw(expected, team_name=None):
            row = outgoing if team_name is None else outgoing.locator("li").filter(has=page.get_by_text(team_name, exact=True))
            row.get_by_role("button", name="撤回", exact=True).first.click()
            with page.expect_response(lambda r: r.url.endswith("/cancel") and r.request.method == "POST") as cancelled:
                outgoing.get_by_role("button", name="确认撤回", exact=True).click()
            check(cancelled.value.ok, "legacy cancel endpoint succeeded")
            expect(stat).to_have_text(f"{expected} / 5")
            expect(page.get_by_text("已撤回约战", exact=True)).to_be_visible()

        for _ in range(5):
            send(info["b"]["team"], 1)
            withdraw(0)
        send(info["b"]["team"], 1)
        page.locator(".challenge-quota").screenshot(path=str(work / "after-five-withdrawals.png"))
        print("PASS five consecutive create/withdraw cycles do not block sixth invitation", flush=True)
        for i, team in enumerate(targets[:3], 2):
            send(team, i)

        teammate_context = new_context(browser, front)
        teammate = teammate_context.new_page()
        teammate.goto(front + "/login")
        api_login(teammate, teammate_actor)
        teammate_token = call(teammate, "/api/session/csrf", 200, as_json=True)["token"]

        def teammate_send():
            invite = call(teammate, "/api/invitations", 200, method="POST",
                          body={"targetTeamId": targets[3], "submissionId": info["selectable"]["id"]},
                          csrf=teammate_token, as_json=True)
            check(invite["status"] == "pending", "separately signed-in teammate creates their own invitation")
            return invite["id"]

        teammate_invite = teammate_send()
        refresh = page.get_by_role("button", name="刷新邀请名额", exact=True)
        expect(stat).to_have_text("4 / 5")
        refresh.click()
        expect(stat).to_have_text("5 / 5")
        team_input.select_option(targets[4])
        expect(send_button).to_be_disabled()
        expect(page.get_by_text("本队待回应邀请已满。", exact=False)).to_be_visible()
        for width in (1280, 360):
            page.set_viewport_size({"width": width, "height": 880})
            check(page.evaluate("document.documentElement.scrollWidth<=window.innerWidth"),
                  f"no horizontal overflow at {width}px")
        page.locator(".challenge-quota").screenshot(path=str(work / "true-five-full-360.png"))
        csrf = call(page, "/api/session/csrf", 200, as_json=True)["token"]
        err = call(page, "/api/invitations", 400, method="POST",
                   body={"targetTeamId": targets[4], "submissionId": info["selectable"]["id"]},
                   csrf=csrf, as_json=True)
        check(err["error"] == own_full_text, "old POST route returns the exact own-team capacity message")

        call(teammate, "/api/invitations/" + teammate_invite + "/cancel", 200,
             method="POST", body={}, csrf=teammate_token)
        expect(stat).to_have_text("5 / 5")
        expect(send_button).to_be_disabled()
        expect(outgoing.get_by_text("合成名额对手 4", exact=True)).to_have_count(0)
        refresh.click()
        expect(stat).to_have_text("4 / 5")
        expect(send_button).to_be_enabled()
        print("PASS another teammate withdraws their own invite; explicit refresh makes sending available", flush=True)
        page.locator(".challenge-quota").screenshot(path=str(work / "after-teammate-withdrawal.png"))

        def deny_from_ui(target, text):
            team_input.select_option(target)
            expect(send_button).to_be_enabled()
            with page.expect_response(lambda r: r.url == front + "/api/invitations" and
                                      r.request.method == "POST") as response:
                send_button.click()
            check(response.value.status == 400, "real server returns capacity error")
            check(response.value.json()["error"] == text, "exact quota error response body")
            expect(page.get_by_role("alert").filter(has_text=text)).to_have_text(text)

        deny_from_ui(targets[5], opponent_full_text)
        expect(stat).to_have_text("4 / 5")
        expect(send_button).to_be_enabled()
        teammate_invite = teammate_send()
        expect(stat).to_have_text("4 / 5")
        deny_from_ui(targets[4], own_full_text)
        expect(stat).to_have_text("5 / 5")
        expect(send_button).to_be_disabled()
        print("PASS distinct exact UI messages; a race at the last team slot refreshes the team quota", flush=True)
        call(teammate, "/api/invitations/" + teammate_invite + "/cancel", 200,
             method="POST", body={}, csrf=teammate_token)
        refresh.click()
        expect(stat).to_have_text("4 / 5")
        send(targets[4], 5)
        count = call(page, "/api/invitations", 200, as_json=True)
        check(count["pendingInvitationCount"] == 5 and count["pendingInvitationLimit"] == 5,
              "server quota agrees with UI after reopen")
        teammate_context.close()
        # An older server might not yet send the two additive fields. Never infer a cap from history.
        intercepted = re.compile(r"/api/invitations\?incomingPage=")
        def without_quota(route):
            response = route.fetch()
            payload = response.json()
            payload.pop("pendingInvitationCount", None)
            payload.pop("pendingInvitationLimit", None)
            route.fulfill(response=response, json=payload)
        page.route(intercepted, without_quota)
        refresh.click()
        expect(stat).to_have_text("暂未显示")
        deny_from_ui(targets[3], own_full_text)
        # Translate only the exact local denial to the response used by pre-hotfix servers.
        def older_post(route):
            if route.request.method != "POST":
                route.continue_()
                return
            response = route.fetch()
            if response.status == 400 and response.json().get("error") == own_full_text:
                route.fulfill(response=response, json={"error": old_full_text})
            else:
                route.fulfill(response=response)
        page.route(re.compile(r"/api/invitations$"), older_post)
        expect(send_button).to_be_enabled()
        send_button.click()
        expect(page.get_by_role("alert").filter(has_text="有一方队伍的待回应邀请已满")).to_be_visible()
        check(not errors, "no frontend JavaScript errors")
        with contextlib.closing(sqlite3.connect(database)) as conn:
            # This test never accepts a match and cannot alter any real match record.
            check(conn.execute("SELECT count(*) FROM Matches WHERE Status='queued'").fetchone()[0] == 0,
                  "invitation tests enqueued no matches and started no Worker")
        print("PASS true 5 blocks both UI and old endpoint, withdraw frees slot, and legacy response fallback checks server", flush=True)
        browser.close()
    print("R4_INVITATION_QUOTA_BROWSER_PASS", work, flush=True)


if __name__ == "__main__":
    main()

