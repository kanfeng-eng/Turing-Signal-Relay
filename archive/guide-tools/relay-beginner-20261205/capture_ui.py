"""Capture the current upload form with a disposable local demonstration account."""
import importlib.util
import os
from pathlib import Path
import secrets
import socket
import subprocess
import time
import urllib.request

from playwright.sync_api import expect, sync_playwright

WORK = Path(__file__).resolve().parent
ROOT = WORK.parents[2]
DOTNET = Path("D:/ExampleUser/dotnet10/dotnet.exe")
PLATFORM = WORK / "platform/Platform.dll"
SOURCE = ROOT / "server/Platform"
spec = importlib.util.spec_from_file_location("platform_check", ROOT / "tools/check-platform.py")
api = importlib.util.module_from_spec(spec)
spec.loader.exec_module(api)
with socket.socket() as listener:
    listener.bind(("127.0.0.1", 0))
    port = listener.getsockname()[1]
base = f"http://127.0.0.1:{port}"
data = WORK / ("session-" + secrets.token_hex(4))
env = dict(os.environ, TSR_DATA=str(data), TSR_REPOSITORY=str(ROOT),
           DOTNET_ROOT=str(DOTNET.parent), Logging__LogLevel__Default="Warning")
password = "GuideDemo!" + secrets.token_hex(10)
with (WORK / "local-platform.log").open("wb") as log:
    subprocess.run([DOTNET, PLATFORM, "create-judge", "guide-judge"], input=(password + "\n").encode(),
                   cwd=SOURCE, env=env, stdout=log, stderr=log, check=True, timeout=30)
    server = subprocess.Popen([DOTNET, PLATFORM, "--urls", base],
                              cwd=SOURCE, env=env, stdout=log, stderr=log)
    try:
        for _ in range(50):
            if server.poll() is not None:
                raise RuntimeError("Disposable platform stopped")
            try:
                with urllib.request.urlopen(base + "/health", timeout=1):
                    break
            except OSError:
                time.sleep(0.2)
        judge = api.Client(base)
        judge.login("guide-judge", password)
        for user, team in (("demo-a", "示范 A 队"), ("demo-b", "示范 B 队")):
            status, _ = judge.form("/Judge?handler=Account", {"Username": user, "Password": password, "TeamName": team})
            assert status == 200
        with sync_playwright() as playwright:
            browser = playwright.chromium.launch(channel="chrome", headless=True, args=["--no-proxy-server"])
            page = browser.new_page(viewport={"width": 1280, "height": 900}, locale="zh-CN", device_scale_factor=1.5)
            page.goto(base + "/Login")
            page.get_by_label("用户名").fill("demo-a")
            page.get_by_label("密码").fill(password)
            page.get_by_role("button", name="登录工作台").click()
            expect(page.get_by_role("heading", name="参赛资料")).to_be_visible()
            page.goto(base + "/History")
            upload = page.locator("#upload")
            expect(upload.get_by_role("heading", name="提交 AI 参赛包")).to_be_visible()
            official_zip = ROOT / "output/frontline-20261205/TuringSignalRelay-frontline-network-AI-v1.2.0.zip"
            upload.locator("#package-file").set_input_files({
                "name": "submission-template.zip", "mimeType": "application/zip", "buffer": official_zip.read_bytes()})
            upload.screenshot(path=str(WORK / "upload-form.png"), animations="disabled")
            with page.expect_response(lambda response: response.url.endswith("/api/submission-packages")) as submitted:
                upload.get_by_role("button", name="提交并编译").click()
            assert submitted.value.status == 202
            expect(page.locator("#upload-state")).to_contain_text("等待编译")
            browser.close()
    finally:
        server.terminate()
        server.wait(timeout=15)
print("GUIDE_UPLOAD_UI_CHECK_PASSED")
