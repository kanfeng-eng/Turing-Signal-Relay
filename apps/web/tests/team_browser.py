"""React M2 team/version browser smoke on a synthetic SQLite copy, with no worker."""
from pathlib import Path
import argparse
import contextlib
import io
import json
import zipfile
import runpy
import shutil
import sqlite3
import tempfile
import types
from playwright.sync_api import expect, sync_playwright

WEB = Path(__file__).resolve().parents[1]
ROOT = WEB.parents[1]
helper = types.SimpleNamespace(**runpy.run_path(str(ROOT / 'tests/acceptance/acceptance.py')))

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for k in ('runtime', 'api', 'browser', 'node', 'legacy-fixture'):
        parser.add_argument('--' + k, type=Path, required=True)
    args = parser.parse_args()
    source = args.legacy_fixture.resolve(strict=True)
    assert source.is_relative_to(ROOT / 'tests/acceptance/work'), 'Use only the synthetic fixture folder'
    assert args.api.resolve(strict=True).is_relative_to(ROOT / 'apps/api/bin')
    fixture = json.loads((source/'fixture.json').read_text(encoding='utf-8'))
    assert fixture.get('fakeFixture') is True
    scratch = WEB/'test-results'
    scratch.mkdir(exist_ok=True)
    assert not scratch.is_symlink() and scratch.resolve() == scratch
    run = Path(tempfile.mkdtemp(prefix='team-', dir=scratch))
    data = run/'data'
    shutil.copytree(source/'data', data)
    names = ('synthetic-team-maker', 'synthetic-team-invitee')
    a = fixture['a']['user']
    with contextlib.closing(sqlite3.connect(data/'contest.db')) as db, db:
        for j, user in enumerate(names):
            db.execute('''INSERT INTO AspNetUsers(Id,UserName,NormalizedUserName,EmailConfirmed,PhoneNumberConfirmed,TwoFactorEnabled,LockoutEnabled,AccessFailedCount,PasswordHash,SecurityStamp,ConcurrencyStamp)
                         SELECT ?,?,?,0,0,0,1,0,PasswordHash,?,? FROM AspNetUsers WHERE UserName=?''',
                       ('teamtest'+str(j), user, user.upper(), 'testsecurity'+str(j), 'testlock'+str(j), a))
        # Add a spare ready row to exercise archive without breaking the last-ready safeguard.
        db.execute("""INSERT INTO Submissions(Id,TeamId,Note,SourceHash,BinaryHash,Compiler,Status,Diagnostic,CreatedUtc,Attempts,DisplayName,Version,UploaderUserId,ArchivedUtc)
                      SELECT 'teamtestspare',TeamId,'',SourceHash,BinaryHash,Compiler,'ready','','2040-01-01 00:00:00',1,'合成可用替补','1.0',UploaderUserId,NULL
                      FROM Submissions WHERE Id=?""", (fixture['selectable']['id'],))
        assert not db.execute('PRAGMA foreign_key_check').fetchall()
    api = helper.next_address()
    ui = helper.next_address()
    while api == ui:
        ui = helper.next_address()
    env = helper.env_base(run)
    api_env = dict(env, TSR_DATA=str(data), TSR_REPOSITORY=str(ROOT), DOTNET_ENVIRONMENT='Production',
                   ASPNETCORE_ENVIRONMENT='Production', ASPNETCORE_URLS=api,
                   Registration__AllowHttp='true', Registration__OpensUtc='2020-01-01T00:00:00Z',
                   Registration__ClosesUtc='2050-01-01T00:00:00Z')
    web_env = dict(env, TSR_API_ORIGIN=api, TSR_VITE_PORT=ui.rsplit(':', 1)[1])
    vite = WEB/'node_modules/vite/bin/vite.js'
    preview = run/'preview'; preview.mkdir()
    shutil.copytree(WEB/'dist', preview/'dist')
    shutil.copyfile(WEB/'vite.config.mjs', preview/'vite.config.mjs')
    with helper.local_server('api',[args.runtime.resolve(strict=True),args.api.resolve(strict=True)],run,run,api_env,api,'/health'), \
         helper.local_server('web',[args.node.resolve(strict=True),vite,'preview'],run,preview,web_env,ui,'/login'), sync_playwright() as p:
        browser = p.chromium.launch(executable_path=str(args.browser),headless=True,
                                    args=['--disable-background-networking','--disable-component-update','--disable-sync','--no-first-run'])
        def login(name):
            page = helper.new_context(browser, ui).new_page()
            page.goto(ui+'/login')
            page.get_by_test_id('login-username').fill(name)
            page.get_by_test_id('login-password').fill(helper.PASSWORD)
            page.get_by_test_id('login-submit').click()
            page.wait_for_url('**/lobby')
            return page
        maker = login(names[0]); maker.goto(ui+'/team')
        expect(maker.get_by_role('button', name='创建队伍')).to_be_visible()
        maker.get_by_label('队伍名称').fill('合成通讯队')
        maker.get_by_role('button',name='创建队伍').click()
        expect(maker.get_by_text('队长：'+names[0])).to_be_visible()
        maker.get_by_label('被邀请人的用户名').fill(names[1])
        maker.get_by_role('button',name='发出入队邀请').click()
        expect(maker.get_by_role('button',name='撤回')).to_be_visible()
        invitee = login(names[1]); invitee.goto(ui+'/team')
        expect(invitee.get_by_role('button',name='接受')).to_be_visible()
        invitee.get_by_role('button',name='接受').click()
        expect(invitee.get_by_text('队长：'+names[0])).to_be_visible()
        expect(invitee.get_by_role('button',name='发出入队邀请')).to_have_count(0)
        maker.reload()
        expect(maker.get_by_role('button',name='转让队长')).to_be_visible()
        print('PASS team create, captain sends invitation, recipient accepts, noncaptain controls absent')
        north = login(a)
        north.goto(ui+'/versions')
        expect(north.get_by_role('heading',name='AI 版本管理')).to_be_visible()
        for width in (360,1366):
            north.set_viewport_size({'width':width,'height':768})
            assert north.evaluate('document.documentElement.scrollWidth <= window.innerWidth')
        submitted = fixture['selectable']['id']
        search = north.get_by_role('searchbox', name='搜索管理版本')
        search.fill(submitted)
        expect(north.get_by_text(submitted, exact=True)).to_be_visible()
        north.get_by_role('button',name='归档',exact=True).click()
        north.get_by_role('button',name='确认归档').click()
        expect(north.get_by_text('归档成功。')).to_be_visible()
        north.get_by_label('查看归档').check()
        expect(north.get_by_text(submitted, exact=True)).to_be_visible()
        north.get_by_role('button',name='恢复',exact=True).click()
        expect(north.get_by_text('恢复成功。')).to_be_visible()
        north.get_by_label('查看归档').uncheck()
        expect(north.get_by_text(submitted, exact=True)).to_be_visible()
        old_hidden = fixture['hidden']['id']
        search.fill(old_hidden)
        north.get_by_label('查看归档').check()
        expect(north.get_by_text(old_hidden, exact=True)).to_be_visible()
        north.get_by_role('button',name='取消个人隐藏',exact=True).click()
        expect(north.get_by_text('取消个人隐藏成功。')).to_be_visible()
        north.get_by_label('查看归档').uncheck()
        expect(north.get_by_text(old_hidden, exact=True)).to_be_visible()
        north.get_by_role('button',name='仅对我隐藏',exact=True).click()
        expect(north.get_by_text('仅对我隐藏成功。')).to_be_visible()
        print('PASS attributed version archive/restore and personal hide/show of legacy version')
        file = north.get_by_label('选择参赛文件')
        oversize = 512 * 1024 + 1
        file.set_input_files({'name':'ai.cpp','mimeType':'text/plain','buffer':b' ' * oversize})
        north.get_by_role('button',name='提交编译').click()
        expect(north.get_by_text('ai.cpp 不能为空，且最多 512 KiB。')).to_be_visible()
        stub = b'// Browser fixture; not executed\nint main(){return 0;}\n'
        cpp = stub + b' ' * (512 * 1024 - len(stub))
        file.set_input_files({'name':'ai.cpp','mimeType':'text/plain','buffer':cpp})
        with north.expect_response(lambda r: r.url.endswith('/api/submissions') and r.request.method == 'POST') as upload:
            north.get_by_role('button',name='提交编译').click()
        assert upload.value.status == 202
        expect(north.get_by_text('服务器已接收',exact=False)).to_be_visible()
        expect(north.get_by_text('排队中',exact=True)).to_be_visible()
        buf = io.BytesIO()
        with zipfile.ZipFile(buf,'w',compression=zipfile.ZIP_DEFLATED) as packed:
            packed.writestr('ai.cpp',stub)
            packed.writestr('manifest.json',json.dumps({'name':'合成 ZIP 选手','schema':'tsr-submission-v1','entry':'ai.cpp',
                            'version':'2.0-test','description':'仅提交不执行'},ensure_ascii=False))
        file.set_input_files({'name':'fixture.zip','mimeType':'application/zip','buffer':buf.getvalue()})
        with north.expect_response(lambda r: r.url.endswith('/api/submission-packages') and r.request.method == 'POST') as upload:
            north.get_by_role('button',name='提交编译').click()
        assert upload.value.status == 202
        expect(north.get_by_text('合成 ZIP 选手',exact=False)).to_be_visible()
        print('PASS 512 KiB boundary and ZIP manifest through actual multipart routes')
        north.screenshot(path=str(run/'versions.png'))
        print('PASS actual upload accepted, displays queued; desktop/mobile no horizontal overflow')
        browser.close()
    print('R4_TEAM_BROWSER_PASS',run.relative_to(ROOT))
if __name__=='__main__': main()
