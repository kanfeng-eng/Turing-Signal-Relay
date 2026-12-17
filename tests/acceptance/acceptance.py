#!/usr/bin/env python3
"""TSR R4 acceptance: generate synthetic R3, migrate and test in isolated loopback Edge."""

import argparse
import contextlib
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import socket
import sqlite3
import subprocess
import time
from urllib.error import URLError
from urllib.request import ProxyHandler, build_opener
from uuid import uuid4

from playwright.sync_api import expect, sync_playwright

BASE = Path(__file__).resolve().parent
ROOT = BASE.parents[1]
PASSWORD = "Synthetic_R4!NotARealPassword_2026"  # Test-only dummy; never use as an actual password.
EXPECTED_TABLES = (
    "AspNetUsers", "AspNetRoles", "AspNetUserRoles", "Teams", "Submissions", "Matches",
    "Artifacts", "MatchInvitations", "PersonalHiddenAiVersions", "AspNetRoleClaims", "AspNetUserClaims",
    "AspNetUserLogins", "AspNetUserTokens", "TeamMemberInvitations", "SubmissionReviews",
    "TeamDossierContacts", "__EFMigrationsHistory",
)
FETCH = """async ({path, method, body, csrf}) => {
    const headers = {};
    if (body !== null) headers['Content-Type'] = 'application/json';
    if (csrf) headers['X-CSRF-TOKEN'] = csrf;
    const r = await fetch(path, {method, credentials: 'same-origin', redirect:'manual',
        cache:'no-store', headers, body:body === null ? undefined : JSON.stringify(body)});
    const data = await r.text();
    return {code:r.status, data,
        mime:r.headers.get('Content-Type') || '', cache:r.headers.get('Cache-Control') || '',
        disposition:r.headers.get('Content-Disposition') || ''};
}"""


def check(value, label):
    if not value:
        raise AssertionError(label)
    print("PASS " + label, flush=True)


def env_base(run):
    # Prevent any operator shell settings from pointing the test at a real service or DB.
    bad = ("TSR_", "ASPNETCORE_", "DOTNET_", "KESTREL__", "CONNECTIONSTRINGS__", "REGISTRATION__",
           "OFFICIALAI__", "TRIALCATALOG__", "DOSSIER__", "REMATCH__", "MATCHQUEUE__", "PG", "VITE_")
    out = {k: v for k, v in os.environ.items() if not k.upper().startswith(bad)}
    for name in list(out):
        if name.upper() in {"HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY"}:
            del out[name]
    out.update(NO_PROXY="127.0.0.1,localhost", DOTNET_CLI_TELEMETRY_OPTOUT="1",
               DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1", DOTNET_CLI_HOME=str(run / "dotnet-home"),
               DOTNET_MULTILEVEL_LOOKUP="0")
    return out


def child(argv, run, env, *, cwd=None):
    completed = subprocess.run([str(a) for a in argv], cwd=cwd or run, env=env, timeout=150,
                               capture_output=True, encoding="utf-8", errors="replace")
    if completed.stdout:
        print(completed.stdout, end="", flush=True)
    if completed.returncode:
        raise RuntimeError(f"{Path(argv[1]).name} exited {completed.returncode}: {completed.stderr[-2400:]}")
    return completed.stdout


def manifest(*roots):
    # Include only this generated dataset. SQLite sidecars are transient; DB bytes are tracked.
    return {f"{root.name}/{p.relative_to(root).as_posix()}": hashlib.sha256(p.read_bytes()).hexdigest()
            for root in roots for p in root.rglob("*")
            if p.is_file() and not p.name.endswith(("-shm", "-wal"))}


def sqlite_snapshot(path):
    if not path.is_file():
        raise AssertionError(f"Fixture DB not found: {path.name}")
    with contextlib.closing(sqlite3.connect(path.as_uri() + "?mode=ro", uri=True)) as conn:
        if conn.execute("PRAGMA quick_check").fetchall() != [("ok",)] or conn.execute("PRAGMA foreign_key_check").fetchall():
            raise AssertionError("SQLite integrity or foreign keys failed")
        return {table: sorted(conn.execute('SELECT * FROM "' + table + '"').fetchall(), key=repr)
                for table in EXPECTED_TABLES}


def migrate(args, run, env):
    legacy, r4 = run / "legacy", run / "r4"
    child([args.runtime, args.fixture_dll, legacy, ROOT / "fixtures"], run, env)
    meta = json.loads((legacy / "fixture.json").read_text(encoding="utf-8"))
    assert meta["fakeFixture"] is True
    source, sand = legacy / "data", legacy / "sandbox"
    before = manifest(source, sand)
    source_db = sqlite_snapshot(source / "contest.db")
    check(len(source_db["__EFMigrationsHistory"]) == 8 and len(source_db["AspNetUsers"]) == 4
          and len(source_db["Artifacts"]) == 3, "legacy fixture is an eight-migration R3 database with four accounts and three recorded artifacts")
    if args.fixture_copy_only:
        # Development-only startup to validate the browser harness while migrator is under construction.
        shutil.copytree(source, r4 / "data")
        shutil.copytree(sand, r4 / "sandbox")
        print("NOT CHECKED: migration (fixture-copy-only; no migration acceptance credit)", flush=True)
    else:
        argv = [args.runtime, args.migrate_dll]
        opts = ["--source", source, "--sandbox", sand, "--dest", r4, "--fixture"]
        child(argv + ["import"] + opts, run, env)
        child(argv + ["verify"] + opts, run, env)
        repeated = json.loads(child(argv + ["import"] + opts, run, env))
        check(repeated.get("result") == "already-identical", "rerunning import verifies the target without overwriting it")
    target_data, target_sand = r4 / "data", r4 / "sandbox"
    actual = sqlite_snapshot(target_data / "contest.db")
    check(actual == source_db, "every row of all 16 R3 business/identity tables and migration history matches, including roles, hashes, archived/hidden versions and result references")
    after = manifest(target_data, target_sand)
    expected_files = {k:v for k,v in before.items() if k.startswith(("data/submissions/", "data/matches/", "sandbox/submissions/"))}
    check(len(expected_files) >= 20 and all(after.get(k) == v for k,v in expected_files.items()),
          f"all {len(expected_files)} known source/binary/result/replay/log files match SHA-256")
    check(manifest(source, sand) == before, "source SQLite and synthetic artifact tree unchanged")
    if args.reverse:
        rev = run / "reverse"
        reverse_opts = ["--source", target_data, "--sandbox", target_sand, "--dest", rev, "--fixture"]
        child([args.runtime, args.migrate_dll, "reverse", *reverse_opts], run, env)
        child([args.runtime, args.migrate_dll, "verify", "--reverse", *reverse_opts], run, env)
        check(sqlite_snapshot(rev / "data" / "contest.db") == source_db, "reverse SQLite export keeps every checked row")
        reversed_files = manifest(rev / "data", rev / "sandbox")
        check(all(reversed_files.get(k) == v for k, v in expected_files.items()), "reverse SQLite export keeps all fixture source, binary and replay files")
    return r4, meta, before



def prepare_scoring_note_cases(target, fixture):
    """Add comparable synthetic result summaries only after the migration checks concluded."""
    assert fixture["fakeFixture"] is True and target.name == "r4" and target.parent.parent == BASE / "work"
    data = target / "data"
    db = data / "contest.db"
    assert db.is_file()
    cases = {}
    with contextlib.closing(sqlite3.connect(db.as_uri() + "?mode=rw", uri=True)) as conn, conn:
        conn.row_factory = sqlite3.Row
        conn.execute("PRAGMA foreign_keys=ON")
        reference = dict(conn.execute("SELECT * FROM Matches WHERE Id=?", (fixture["matchId"],)).fetchone())
        assert reference["SeriesRulesVersion"] == "signal-relay-series-1"
        assert all(re.fullmatch(r"[A-Za-z][A-Za-z0-9_]*", name) for name in reference)
        for label, rule, status in (("v2", 2, "completed"), ("v3", 3, "completed"), ("pending", 3, "queued")):
            mid = uuid4().hex
            cases[label] = mid
            version = f"signal-relay-series-{rule}"
            folder = f"matches/{mid}/attempt-1" if status == "completed" else ""
            values = dict(reference, Id=mid, RequestKey=uuid4().hex, SeriesRulesVersion=version,
                          Status=status, ResultDirectory=folder, Attempts=int(bool(folder)))
            columns = ",".join('"' + name + '"' for name in values)
            placeholders = ",".join("?" for _ in values)
            conn.execute(f"INSERT INTO Matches ({columns}) VALUES ({placeholders})", tuple(values.values()))
            if folder:
                # This browser case verifies authorization and rendering only: no replay or re-evaluation is claimed.
                games = [{"teamBySide": seats, "forfeit": False, "faultSide": -1,
                          "result": {"finalSnapshot": {"tick": 9000, "scoreHalfPoints": points}}}
                         for seats, points in (([0, 1], [90, 30]), ([1, 0], [30, 90]))]
                summary = {"type": "relay-series-result", "status": "completed", "decision": "total-score",
                           "seriesRulesVersion": version, "winnerTeam": 0, "decisiveAttackerTeam": 0,
                           "totalScoreHalfPoints": [180, 60], "bestGameScoreHalfPoints": [90, 30],
                           "urgentDeliveredCounts": [0, 0], "frontlineCaptures": [1, 0] if rule == 3 else None,
                           "games": games, "decisiveGame": None}
                result = data / folder / "series.result.json"
                result.parent.mkdir(parents=True)
                result.write_text(json.dumps(summary), encoding="utf-8")
    return cases

def next_address():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return f"http://127.0.0.1:{sock.getsockname()[1]}"


@contextlib.contextmanager
def local_server(name, args, run, cwd, env, address, probe):
    assert address.startswith("http://127.0.0.1:")
    log = run / (name + ".log")
    with log.open("wb") as output:
        p = subprocess.Popen([str(a) for a in args], cwd=cwd, env=env, stdin=subprocess.DEVNULL,
                             stdout=output, stderr=subprocess.STDOUT,
                             creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        try:
            proxyless = build_opener(ProxyHandler({}))
            until = time.monotonic() + 55
            while time.monotonic() < until:
                if p.poll() is not None:
                    break
                try:
                    with proxyless.open(address + probe, timeout=1) as response:
                        if response.status == 200:
                            break
                except (URLError, TimeoutError, OSError):
                    pass
                time.sleep(.25)
            else:
                raise RuntimeError(f"{name} loopback startup timed out: {log.read_text(encoding='utf-8', errors='replace')[-2400:]}")
            if p.poll() is not None:
                raise RuntimeError(f"{name} stopped: {log.read_text(encoding='utf-8', errors='replace')[-2400:]}")
            yield address
        finally:
            if p.poll() is None:
                p.terminate()
                try:
                    p.wait(8)
                except subprocess.TimeoutExpired:
                    p.kill()
                    p.wait()


def call(page, path, code, *, method="GET", body=None, csrf=None, as_json=False):
    if not path.startswith("/") or path.startswith("//"):
        raise AssertionError("Only same-origin endpoint paths are accepted")
    answer = page.evaluate(FETCH, dict(path=path, method=method, body=body, csrf=csrf))
    if answer["code"] != code:
        raise AssertionError(f"{method} {path}: expected {code}, got {answer['code']}")
    return json.loads(answer["data"]) if as_json else answer


def verify_session(page, account, *, is_judge=False):
    username = account if is_judge else account["user"]
    team = None if is_judge else account["team"]
    session = call(page, "/api/session", 200, as_json=True)
    check([session.get(k) for k in ("username", "teamId", "isJudge")] == [username, team, is_judge],
          f"migrated account retains username, team and role ({username})")
    cookie = [c for c in page.context.cookies() if c["name"] == "tsr.session"]
    check(len(cookie) == 1 and cookie[0]["httpOnly"] and cookie[0]["sameSite"] == "Strict",
          f"session is HttpOnly and SameSite=Strict ({username})")


def api_login(page, account, *, is_judge=False, checks=False):
    username = account if is_judge else account["user"]
    path = "/api/session/login"
    payload = {"username": username, "password": PASSWORD}
    if checks:
        call(page, path, 400, method="POST", body=payload)
        token = call(page, "/api/session/csrf", 200, as_json=True)["token"]
        call(page, path, 401, method="POST", body={**payload, "password":"wrong-fixture-password"}, csrf=token)
        check(True, "login rejects missing CSRF and a wrong password without creating a session")
    token = call(page, "/api/session/csrf", 200, as_json=True)["token"]
    call(page, path, 200, method="POST", body=payload, csrf=token)
    verify_session(page, account, is_judge=is_judge)


def marker(game, side, team):
    return f"FIXTURE game={game} side={'red' if side == 0 else 'blue'} team={team}"


def replay(payload, side):
    assert payload["type"] == "tsr-view-replay-v1" and payload["ownSide"] == side
    assert payload["frames"][0]["tick"] == 0 and payload["frames"][-1]["tick"] == 1600
    assert any(frame["units"] for frame in payload["frames"]), "empty replay cannot establish filtering"
    assert all(all(u[1] == side for u in frame["units"]) and not frame.get("models") for frame in payload["frames"])


def participant(page, actor, fixture):
    match_path = "/api/matches/" + fixture["matchId"]
    matchlist = call(page, "/api/matches", 200, as_json=True)
    check(any(row["id"] == fixture["matchId"] for row in matchlist), f"{actor}: historical match appears in match list")
    detail = call(page, match_path, 200, as_json=True)
    archived, opponent = fixture["archived"], fixture["opponent"]
    row = detail["match"]
    check(row["teamASubmissionId"] == archived["id"] and row["teamBSubmissionId"] == opponent["id"] and
          all(v in row["teamAVersionLabel"] for v in (archived["name"], archived["version"])) and
          all(v in row["teamBVersionLabel"] for v in (opponent["name"], opponent["version"])),
          f"{actor}: history shows pinned archived A and pinned opponent B; never current replacement")
    games = detail["result"]["games"]
    check([g["teamBySide"] for g in games] == [[0, 1], [1, 0]] and
          [g["scoreHalfPoints"] for g in games] == fixture["scores"] and
          detail["result"]["totalScoreHalfPoints"] == fixture["total"] and
          "finalSnapshot" not in json.dumps(detail) and "aiSourceHashes" not in json.dumps(detail),
          f"{actor}: exact R3 score summary and seat swap, no raw snapshot/source hashes")
    check([r["game"] for r in detail["rounds"]] == [1,2], f"{actor}: no phantom third round")
    for game, round_info in enumerate(detail["rounds"], start=1):
        side = game - 1 if actor == "A" else 2 - game
        log = f"{match_path}/logs/{game}/download"
        rep = f"{match_path}/own-replay/{game}/download"
        check(round_info["ownSide"] == side and (round_info["redSeat"], round_info["blueSeat"]) == (
              ("A","B") if game == 1 else ("B","A")) and round_info["ownLogUrl"] == log and round_info["ownReplayUrl"] == rep,
              f"{actor}: round {game} own side and download links follow the selected round")
        answer = call(page, log, 200)
        check(answer["data"].strip() == marker(game, side, actor) and "attachment" in answer["disposition"]
              and "no-store" in answer["cache"], f"{actor}: round {game} TXT is the correct private side")
        answer = call(page, rep, 200)
        replay(json.loads(answer["data"]), side)
        check("application/json" in answer["mime"] and "attachment" in answer["disposition"] and "no-store" in answer["cache"],
              f"{actor}: round {game} download contains own replay units only, with no shared-cache exposure")
        call(page, f"{match_path}/logs/{game}/{1-side}", 403)
    screen = call(page, match_path + "/view-replay/2", 200, as_json=True)
    sides = {int(model["side"]) for frame in screen["frames"] for model in (frame.get("models") or [])}
    check({0,1}.issubset(sides), f"{actor}: allowed screen-replay projection has models for both red and blue")
    call(page, match_path + "/artifacts/replay-2", 403)
    call(page, match_path + "/artifacts/result", 403)
    call(page, match_path + "/logs/3/download", 400)
    check(True, f"{actor}: opponent logs, raw replay and raw result rejected")
    if actor == "A":
        lobby = call(page, "/api/lobby", 200, as_json=True)
        check([v["id"] for v in lobby["versions"] if v["canSelect"]] == [fixture["selectable"]["id"]],
              "archived and personally hidden versions aren't offered for ordinary new matches")
        visible = call(page, "/api/lobby?includeHidden=true", 200, as_json=True)["versions"]
        ids = {v["id"]:v for v in visible}
        check(ids[fixture["hidden"]["id"]]["hidden"] and fixture["archived"]["id"] not in ids
              and fixture["opponent"]["id"] not in ids and fixture["other"]["id"] not in ids,
              "own opt-in hidden version remains present; archived/opponent/third team choices stay out")
        by_id = lambda version: call(page, "/api/lobby?q=" + version["id"], 200, as_json=True)["versions"]
        check([v["id"] for v in by_id(fixture["selectable"])] == [fixture["selectable"]["id"]]
              and not by_id(fixture["archived"]) and not by_id(fixture["opponent"]),
              "version ID search finds selectable own versions but not archived or other teams' submitted versions")


def new_context(browser, origin):
    context = browser.new_context(locale="zh-CN", service_workers="block", accept_downloads=True,
                                  viewport={"width": 1280, "height": 900})
    context.set_default_timeout(12000)
    context.route("**/*", lambda route: route.continue_()
                  if route.request.url == origin or route.request.url.startswith(origin + "/") else route.abort())
    return context


def exercise_3d(page, run, fixture):
    path = "/api/matches/" + fixture["matchId"] + "/view-replay/2"
    with page.expect_response(lambda r: r.url.endswith(path) and r.ok, timeout=30000) as stream:
        page.get_by_test_id("open-3d").click()
    check(stream.value.json()["ownSide"] == 1, "Unity iframe requested the actual authorized blue-side round-two projection")
    iframe = page.get_by_test_id("observer-frame")
    expect(iframe).to_have_attribute("src", re.compile(r"/observer/index\.html\?view=own&match=.*&game=2$"))
    observation = page.frame_locator('[data-testid="observer-frame"]')
    shell = observation.locator("#observer-shell")
    try:
        expect(shell).to_have_attribute("data-state", "loaded", timeout=45000)
    except AssertionError:
        if observation.locator("#loading-message").count():
            print("Unity observer status: " + (observation.locator("#loading-message").text_content() or ""), flush=True)
        raise
    expect(shell).to_have_attribute("data-duration-ticks", "1600")
    expect(observation.locator("#unity-canvas")).to_be_visible()
    check(int(shell.get_attribute("data-frames") or "0") >= 161, "real Unity runtime accepted all fixture replay frames")
    starting_tick = int(shell.get_attribute("data-tick") or "0")
    if shell.get_attribute("data-playing") != "true":
        # Public same-origin host command; no test-only state injection in the WebGL player.
        iframe.evaluate("(f) => f.contentWindow.postMessage({type:'tsr-observer-command', command:'play'}, location.origin)")
    page.wait_for_function("""start => {
      const f = document.querySelector('[data-testid="observer-frame"]');
      const shell = f?.contentDocument?.querySelector("#observer-shell");
      return shell?.dataset.state === "loaded" && Number(shell.dataset.tick) > start;
    }""", arg=starting_tick, timeout=20000)
    page.screenshot(path=str(run / "edge-round2-unity.png"), full_page=True)
    check(True, "actual embedded Unity WebGL second-round playback tick advances, not a cover image or mocked data")


def ui_acceptance(page, origin, run, fixture, has_webgl):
    page.goto(origin + "/login")
    page.get_by_test_id("login-username").fill(fixture["a"]["user"])
    page.get_by_test_id("login-password").fill(PASSWORD)
    with page.expect_response(lambda r: r.url.endswith("/api/session/login") and r.request.method == "POST") as login:
        page.get_by_test_id("login-submit").click()
    check(login.value.status == 200, "old account/password authenticated by clicking the R4 login form in Edge")
    page.wait_for_url(re.compile(r"/lobby(?:[?#].*)?$"))
    verify_session(page, fixture["a"])
    search = page.get_by_test_id("version-search")
    search.fill(fixture["archived"]["id"])
    expect(page.get_by_text("没有匹配的版本", exact=True)).to_be_visible()
    search.fill(fixture["hidden"]["id"])
    check(page.get_by_test_id("version-include-hidden").is_checked() is False, "personal hidden toggle defaults off")
    page.get_by_test_id("version-include-hidden").check()
    expect(page.get_by_test_id("version-option")).to_contain_text(fixture["hidden"]["name"])
    expect(page.get_by_test_id("version-option")).to_contain_text("个人隐藏")
    page.get_by_test_id("version-include-hidden").uncheck()
    search.fill(fixture["selectable"]["id"])
    expect(page.get_by_test_id("version-option")).to_contain_text(fixture["selectable"]["name"])
    page.get_by_test_id("version-option").get_by_role("radio").check()
    expect(page.get_by_test_id("selected-version")).to_contain_text(fixture["selectable"]["id"])
    check(True, "Edge version picker finds the current own version by complete ID and preserves opt-in personal hiding")
    page.get_by_role("navigation", name="赛事导航").get_by_test_id("nav-matches").click()
    row = page.locator('[data-testid="match-row"][data-match-id="' + fixture["matchId"] + '"]')
    expect(row).to_be_visible()
    link = row.get_by_role("link")
    (link.first if link.count() else row).click()
    page.wait_for_url(re.compile(r"/matches/" + fixture["matchId"] + r"(?:[?#].*)?$"))
    expect(page.get_by_test_id("seat-a-version")).to_contain_text(fixture["archived"]["name"])
    expect(page.get_by_test_id("seat-a-version")).to_contain_text(fixture["archived"]["version"])
    expect(page.get_by_test_id("seat-b-version")).to_contain_text(fixture["opponent"]["version"])
    visible = call(page, "/api/matches/" + fixture["matchId"], 200, as_json=True)["match"]
    expect(page.get_by_test_id("match-seed")).to_have_text(str(visible["seed"]))
    expect(page.get_by_test_id("match-conditions")).to_contain_text(fixture["seriesRulesVersion"])
    expect(page.get_by_test_id("match-conditions")).to_contain_text("重新抽取种子")
    check(True, "completed React detail exposes only the already-authorized seed, rules and repeat explanation")
    expect(page.get_by_test_id("round-3")).to_have_count(0)
    expect(page.get_by_test_id("own-side")).to_contain_text(re.compile(r"红|red", re.I))
    page.get_by_test_id("round-2").click()
    page.wait_for_url(re.compile(r"[?&]game=2(?:[&#]|$)"))
    expect(page.get_by_test_id("own-side")).to_contain_text(re.compile(r"蓝|blue", re.I))
    page.get_by_test_id("load-own-log").click()
    expect(page.get_by_test_id("own-log")).to_contain_text(marker(2, 1, "A"))
    with page.expect_download() as grabbed:
        page.get_by_test_id("download-own-log").click()
    check(grabbed.value.path().read_text(encoding="utf-8-sig").strip() == marker(2, 1, "A"),
          "Edge UI click downloads round-two blue-side TXT with no opposing log")
    with page.expect_download() as grabbed:
        page.get_by_test_id("download-own-replay").click()
    replay(json.loads(grabbed.value.path().read_text(encoding="utf-8-sig")), 1)
    check(True, "Edge UI click downloads valid round-two blue-side JSON with no opposing units")
    side_summary = page.get_by_test_id("round-side-summary")
    expect(side_summary.locator(".red")).to_contain_text("B")
    expect(side_summary.locator(".blue")).to_contain_text("A")
    if has_webgl:
        exercise_3d(page, run, fixture)
    else:
        # A missing Unity build must be called unavailable and not presented as a rendered round.
        page.get_by_test_id("open-3d").click()
        expect(page.get_by_test_id("replay-3d-unavailable")).to_be_visible()
        expect(page.get_by_test_id("observer-frame")).to_have_count(0)
    page.get_by_test_id("open-2d").click()
    canvas = page.get_by_test_id("replay-2d-canvas")
    expect(canvas).to_be_visible()
    check(canvas.evaluate("(c) => c.getContext('2d').getImageData(20,20,1,1).data[3] === 255"),
          "Round-two real replay renders a nonempty 2D canvas")
    flat = page.get_by_test_id("replay-2d")
    speeds = flat.get_by_label("倍速")
    assert speeds.locator("option").evaluate_all("(options) => options.map(o => o.value)") == ["1","1.5","2","3"]
    speeds.select_option("3")
    clock = flat.get_by_label("回放时间")
    expect(clock).to_have_text("00:00")
    flat.get_by_role("button", name="播放", exact=True).click()
    expect(clock).not_to_have_text("00:00")
    flat.get_by_role("button", name="暂停", exact=True).click()
    page.get_by_label("2D 回放进度").press("End")
    expect(clock).to_have_text("02:40")
    expect(flat).to_contain_text(re.compile(r"蓝方.*25"))
    check(True, "actual 2D playback progresses, exposes 1/1.5/2/3 speed and reaches swapped round's final score")
    page.screenshot(path=str(run / "edge-round2.png"), full_page=True)
    page.get_by_test_id("round-1").click()
    expect(page.get_by_test_id("own-side")).to_contain_text("红")
    expect(page.get_by_test_id("own-log")).to_have_count(0)
    expect(page.get_by_test_id("replay-2d")).to_have_count(0)
    page.get_by_test_id("round-2").click()
    page.reload()
    expect(page.get_by_test_id("own-side")).to_contain_text(re.compile(r"蓝|blue", re.I))
    expect(page.get_by_test_id("seat-a-version")).to_contain_text(fixture["archived"]["version"])
    check(True, "switching rounds clears stale replay/log state; Edge reload preserves selected round and archived version label")



def check_scoring_note(browser, origin, api_origin, fixture, args, run):
    v1 = fixture["matchId"]
    cases = fixture["scoringNote"]
    expected = ("前线夺取取代旧规则的加急报文和突击报文得分", "本场没有这两项得分是规则设定，不是漏计",
                "历史场次仍按各自的规则计分")

    def authorized(base):
        ctx = new_context(browser, base)
        page = ctx.new_page()
        page.goto(base + "/health")
        api_login(page, fixture["a"])
        return ctx, page

    def cover(base, react):
        ctx, p = authorized(base)
        note = p.get_by_test_id("frontline-scoring-note") if react else p.locator("#frontline-scoring-note")
        match_url = lambda mid: base + (("/matches/" + mid + "?game=1") if react else "/Results?id=" + mid)
        try:
            for label, mid in (("v3", cases["v3"]), ("v2", cases["v2"]), ("v1", v1), ("pending", cases["pending"])):
                p.goto(match_url(mid))
                if react:
                    expect(p.get_by_role("heading", name="比赛详情", exact=True)).to_be_visible()
                else:
                    expect(p.locator("#match-detail")).to_be_visible()
                if label == "v3":
                    expect(note).to_be_visible()
                    for sentence in expected:
                        expect(note).to_contain_text(sentence)
                    if react:
                        p.screenshot(path=str(run / "edge-frontline-scoring-note.png"), full_page=True)
                else:
                    expect(note).to_have_count(0)
            check(True, ("React" if react else "Razor") + ": only completed authorized v3 shows the urgent/assault replacement note; v1/v2/queued do not")
        finally:
            ctx.close()

    cover(api_origin, react=False)
    if not args.api_only:
        cover(origin, react=True)
    unrelated = new_context(browser, api_origin)
    guest = new_context(browser, api_origin)
    try:
        page = unrelated.new_page()
        page.goto(api_origin + "/health")
        api_login(page, fixture["c"])
        denied = call(page, "/Results?id=" + cases["v3"], 404)
        check("frontline-scoring-note" not in denied["data"], "legacy fallback denies the unrelated team without sending the v3 note")
        resp = guest.request.get(api_origin + "/Results?id=" + cases["v3"], max_redirects=0)
        check(resp.status in (302, 303) and "frontline-scoring-note" not in resp.text(),
              "legacy fallback redirects anonymous browser without sending the v3 note")
    finally:
        unrelated.close()
        guest.close()
    if not args.api_only:
        for label in ("guest", "other"):
            ctx = new_context(browser, origin)
            try:
                page = ctx.new_page()
                page.goto(origin + "/login")
                if label == "other":
                    api_login(page, fixture["c"])
                wanted = origin + "/matches/" + cases["v3"]
                page.goto(wanted)
                if label == "guest":
                    expect(page.get_by_test_id("login-username")).to_be_visible()
                else:
                    expect(page.get_by_role("alert")).to_contain_text("没有找到这个内容")
                expect(page.get_by_test_id("frontline-scoring-note")).to_have_count(0)
            finally:
                ctx.close()
        check(True, "React reveals no v3 note to anonymous or unrelated browsers")

def browser_tests(origin, ready_url, run, fixture, args, api_origin):
    path = "/api/matches/" + fixture["matchId"]
    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=str(args.browser) if args.browser else None, headless=True,
            args=["--disable-background-networking","--disable-default-apps","--disable-component-update",
                  "--disable-sync","--no-first-run","--no-proxy-server"])
        try:
            check_scoring_note(browser, origin, api_origin, fixture, args, run)
            for label in ("anon", "A", "B", "C", "judge"):
                ctx = new_context(browser, origin)
                page = ctx.new_page()
                page.goto(origin + ready_url)
                if label == "anon":
                    for target in ("/api/session", "/api/csrf", path, path+"/logs/2/download", path+"/own-replay/2/download"):
                        call(page, target, 401)
                    check(True, "anonymous browser requests for history, own TXT and replay JSON denied with 401")
                elif label == "judge":
                    api_login(page, fixture["judge"], is_judge=True)
                    call(page, path+"/artifacts/replay-2", 200)
                    check(True, "preserved referee role can read recorded raw artifact")
                else:
                    api_login(page, fixture[label.lower()], checks=label == "A")
                    if label == "C":
                        for target in (path, path+"/logs/2/download", path+"/own-replay/2/download", path+"/view-replay/2"):
                            call(page, target, 404)
                        check(True, "authenticated unrelated team cannot discover or download the historical match, 404")
                    else:
                        participant(page, label, fixture)
                ctx.close()
            if not args.api_only:
                ctx = new_context(browser, origin)
                ui_acceptance(ctx.new_page(), origin, run, fixture, args.webgl_dir is not None)
                ctx.close()
                other = new_context(browser, origin)
                p = other.new_page()
                p.goto(origin + "/login")
                api_login(p, fixture["c"])
                p.goto(origin + "/matches/" + fixture["matchId"] + "?game=2")
                expect(p.get_by_role("alert")).to_contain_text("没有找到这个内容")
                expect(p.get_by_test_id("download-own-log")).to_have_count(0)
                expect(p.get_by_test_id("download-own-replay")).to_have_count(0)
                expect(p.get_by_test_id("match-conditions")).to_have_count(0)
                check(True, "unrelated browser login shows no historical labels or private download actions")
                other.close()
            else:
                print("NOT CHECKED: frontend routes and clickable downloads (--api-only)", flush=True)
        finally:
            browser.close()


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--runtime", default="dotnet", help="Path to patched .NET 10 dotnet runtime host")
    ap.add_argument("--fixture-dll", type=Path, default=BASE / ".artifacts/bin/LegacyFixture/release/LegacyFixture.dll")
    ap.add_argument("--migrate-dll", type=Path, default=ROOT / "tools/migrate/bin/Release/net10.0/Migrate.dll")
    ap.add_argument("--api-dll", type=Path, default=ROOT / "apps/api/bin/Release/net10.0/Platform.dll")
    ap.add_argument("--node", default="node")
    ap.add_argument("--browser", type=Path, help="Chromium browser executable (e.g. Edge); Playwright default otherwise")
    ap.add_argument("--api-only", action="store_true")
    ap.add_argument("--webgl-dir", type=Path, help="Optional verified, local public observer static directory under TSR-R4")
    ap.add_argument("--fixture-copy-only", action="store_true", help="Development-only; do NOT count as migration acceptance")
    ap.add_argument("--reverse", action="store_true", help="Also verify a separate reverse SQLite transfer")
    args = ap.parse_args()
    if not __debug__:
        ap.error("Do not suppress assertions")
    if args.reverse and args.fixture_copy_only:
        ap.error("--reverse requires actual migration")
    if args.webgl_dir is not None:
        args.webgl_dir = args.webgl_dir.resolve(strict=True)
        cfg = args.webgl_dir / "observer-config.json"
        if args.api_only or args.webgl_dir.name != "observer" or not args.webgl_dir.is_relative_to(ROOT) or not cfg.is_file():
            ap.error("--webgl-dir must be a local observer directory inside TSR-R4 and requires browser UI")
        if json.loads(cfg.read_text(encoding="utf-8-sig")).get("ownReplaySupported") is not True:
            ap.error("The verified WebGL package must advertise the R3 own-replay contract")
    for dll in (args.fixture_dll, args.api_dll, *([] if args.fixture_copy_only else [args.migrate_dll])):
        if not dll.is_absolute() or not dll.is_file() or not dll.is_relative_to(ROOT):
            ap.error(f"Require an existing fixture build DLL inside TSR-R4: {dll}")
    run = BASE / "work" / ("run-" + uuid4().hex[:12])
    run.mkdir(parents=True)
    env = env_base(run)
    versions = subprocess.check_output([args.runtime, "--list-runtimes"], text=True, env=env).splitlines()
    for name in ("Microsoft.AspNetCore.App", "Microsoft.NETCore.App"):
        if not any(line.startswith(name+" 10.0.") and int(line.split()[1].split(".")[2]) >= 16 for line in
                   versions if re.match(r"^[\w.]+ 10\.0\.\d+ \[", line)):
            raise SystemExit("Acceptance requires patched .NET and ASP.NET runtimes 10.0.16 or newer .NET 10 patch")
    print("SYNTHETIC_ONLY " + str(run), flush=True)
    target, fixture, before = migrate(args, run, env)
    fixture["scoringNote"] = prepare_scoring_note_cases(target, fixture)
    address = next_address()
    api_env = dict(env, TSR_DATA=str(target / "data"), TSR_REPOSITORY=str(run),
                   DOTNET_ENVIRONMENT="Production", ASPNETCORE_ENVIRONMENT="Production",
                   ASPNETCORE_URLS=address, TrialCatalog__Enabled="false", Dossier__Enabled="false")
    if args.webgl_dir is not None:
        api_env["ASPNETCORE_WEBROOT"] = str(args.webgl_dir.parent)
    with local_server("api", [args.runtime, args.api_dll], run, run, api_env, address, "/health"):
        if args.api_only:
            browser_tests(address, "/health", run, fixture, args, address)
        else:
            web = ROOT / "apps" / "web"
            vite = web / "node_modules/vite/bin/vite.js"
            ui_origin = next_address()
            port = ui_origin.rsplit(":", 1)[1]
            web_env = dict(env, TSR_API_ORIGIN=address, TSR_VITE_PORT=port)
            if not (web / "dist" / "index.html").is_file():
                raise RuntimeError("Build apps/web via its lockfile before acceptance")
            web_cmd = [args.node, vite, "preview", "--host", "127.0.0.1", "--strictPort", "--port", port]
            with local_server("web", web_cmd, run, web, web_env, ui_origin, "/login"):
                browser_tests(ui_origin, "/login", run, fixture, args, address)
    check(manifest(run / "legacy" / "data", run / "legacy" / "sandbox") == before,
          "browser test left the legacy dataset untouched")
    receipt = {"fixture": "synthetic", "apiBrowser": True, "frontendBrowser": not args.api_only,
               "migration": not args.fixture_copy_only, "reverse": args.reverse, "webglExecuted": args.webgl_dir is not None,
               "scores": fixture["scores"], "testedMatch": fixture["matchId"], "runtimes": versions,
               "frontlineNoteRazor": True, "frontlineNoteReact": not args.api_only}
    (run / "receipt.json").write_text(json.dumps(receipt, indent=2)+"\n", encoding="utf-8")
    print("R4_ACCEPTANCE_PASS" if not (args.api_only or args.fixture_copy_only)
          else "R4_PARTIAL_ACCEPTANCE_PASS", flush=True)


if __name__ == "__main__":
    main()