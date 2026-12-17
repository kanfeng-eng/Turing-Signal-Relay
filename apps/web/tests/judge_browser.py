"""R4 judge workflow through Edge with a private synthetic database. Never starts a Worker."""
from datetime import datetime, timedelta, timezone
from pathlib import Path
import argparse
import json
import runpy
import shutil
import tempfile
import types
from playwright.sync_api import expect, sync_playwright

WEB = Path(__file__).resolve().parents[1]
ROOT = WEB.parents[1]
helper = types.SimpleNamespace(**runpy.run_path(str(ROOT / 'tests/acceptance/acceptance.py')))

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for k in ('runtime', 'api', 'browser', 'node', 'legacy-fixture'):
        parser.add_argument('--' + k,type=Path,required=True)
    args=parser.parse_args()
    source=args.legacy_fixture.resolve(strict=True)
    dll=args.api.resolve(strict=True)
    assert source.is_relative_to(ROOT/'tests/acceptance/work') and dll.is_relative_to(ROOT/'apps/api/bin')
    fixture=json.loads((source/'fixture.json').read_text(encoding='utf-8'))
    assert fixture.get('fakeFixture') is True
    scratch=WEB/'test-results'; scratch.mkdir(exist_ok=True)
    assert not scratch.is_symlink() and scratch.resolve()==scratch
    run=Path(tempfile.mkdtemp(prefix='judge-',dir=scratch))
    data=run/'data'; shutil.copytree(source/'data',data)
    preview=run/'preview'; preview.mkdir()
    shutil.copytree(WEB/'dist',preview/'dist')
    shutil.copyfile(WEB/'vite.config.mjs',preview/'vite.config.mjs')
    api=helper.next_address(); ui=helper.next_address()
    while api==ui: ui=helper.next_address()
    env=helper.env_base(run)
    api_env=dict(env,TSR_DATA=str(data),TSR_REPOSITORY=str(ROOT),DOTNET_ENVIRONMENT='Production',
                 ASPNETCORE_ENVIRONMENT='Production',ASPNETCORE_URLS=api)
    ui_env=dict(env,TSR_API_ORIGIN=api,TSR_VITE_PORT=ui.rsplit(':',1)[1])
    vite=WEB/'node_modules/vite/bin/vite.js'
    with helper.local_server('api',[args.runtime.resolve(strict=True),dll],run,run,api_env,api,'/health'), \
         helper.local_server('web',[args.node.resolve(strict=True),vite,'preview'],run,preview,ui_env,ui,'/login'), sync_playwright() as p:
        browser=p.chromium.launch(executable_path=str(args.browser.resolve(strict=True)),headless=True,
                                  args=['--disable-background-networking','--disable-component-update','--disable-sync','--no-first-run'])
        def login(user):
            page=helper.new_context(browser,ui).new_page()
            page.goto(ui+'/login')
            page.get_by_test_id('login-username').fill(user)
            page.get_by_test_id('login-password').fill(helper.PASSWORD)
            page.get_by_test_id('login-submit').click()
            page.wait_for_url('**/lobby')
            return page
        judge=fixture['judge']
        page=login(judge if isinstance(judge,str) else judge['user'])
        player=login(fixture['a']['user'])
        anon=helper.new_context(browser,ui)
        player.goto(ui+'/judge')
        expect(player.get_by_role('heading',name='裁判工作台')).to_have_count(0)
        assert anon.request.post(ui+'/api/schedule',data={}).status==401
        assert anon.request.get(ui+'/api/judge/reviews').status==401
        csrf=player.request.get(ui+'/api/session/csrf').json()['token']
        assert player.request.get(ui+'/api/judge/reviews').status==403
        assert player.request.post(ui+'/api/judge/reviews',headers={'X-CSRF-TOKEN':csrf},data={}).status==403
        assert player.request.post(ui+'/api/schedule',headers={'X-CSRF-TOKEN':csrf},data={}).status==403
        page.goto(ui+'/judge')
        expect(page.get_by_role('heading',name='裁判工作台')).to_be_visible()
        for width in (360,1366):
            page.set_viewport_size({'width':width,'height':768})
            assert page.evaluate('document.documentElement.scrollWidth <= window.innerWidth')
        for side,label,item in (('a','A 席','selectable'),('b','B 席','opponent')):
            box=page.get_by_role('group',name=label)
            box.get_by_label('队伍').select_option(fixture[side]['team'])
            version=fixture[item]['id']
            box.get_by_label('筛选可用版本').fill(version)
            box.get_by_role('radio').check()
        future=datetime.now(timezone(timedelta(hours=8))).replace(second=0,microsecond=0)+timedelta(hours=16)
        page.get_by_label('赛事名称').fill('合成正式排期')
        page.get_by_label('比赛轮次').fill('第一轮')
        page.get_by_label('北京时间（UTC+8）').fill(future.strftime('%Y-%m-%dT%H:%M'))
        page.get_by_role('button',name='核对赛程').click()
        expect(page.get_by_text('创建正式赛程？')).to_be_visible()
        assert not page.request.get(ui+'/api/schedule').json()
        with page.expect_request(lambda r: r.url.endswith('/api/schedule') and r.method=='POST') as req:
            page.get_by_role('button',name='确认保存').click()
        expected=req.value.post_data_json
        assert len(expected['requestKey'])==32
        assert datetime.fromisoformat(expected['scheduledUtc'].replace('Z','+00:00'))==future
        expect(page.get_by_text('已加入正式赛程。')).to_be_visible()
        csrf=page.request.get(ui+'/api/session/csrf').json()['token']
        duplicate=page.request.post(ui+'/api/schedule',headers={'X-CSRF-TOKEN':csrf},data=expected)
        assert duplicate.ok, 'same schedule request key must be idempotent'
        rows=page.request.get(ui+'/api/schedule').json()
        assert len(rows)==1 and rows[0]['status']=='queued'
        old=rows[0]
        page.get_by_role('button',name='改期').click()
        page.get_by_label('比赛轮次').fill('调整轮次')
        new_time=future+timedelta(hours=2)
        page.get_by_label('北京时间（UTC+8）').fill(new_time.strftime('%Y-%m-%dT%H:%M'))
        page.get_by_role('button',name='核对修改').click()
        page.get_by_role('button',name='确认保存').click()
        expect(page.get_by_text('赛程已更新。')).to_be_visible()
        row=page.request.get(ui+'/api/schedule').json()[0]
        assert row['id']==old['id'] and row['firstSubmissionId']==old['firstSubmissionId'] and row['seed']==old['seed']
        assert row['roundName']=='调整轮次' and datetime.fromisoformat(row['scheduledUtc'].replace('Z','+00:00'))==new_time
        page.get_by_role('button',name='取消赛程',exact=True).click()
        page.get_by_role('button',name='返回检查').click()
        assert page.request.get(ui+'/api/schedule').json()[0]['status']=='queued'
        page.get_by_role('button',name='取消赛程',exact=True).click()
        page.get_by_role('button',name='确认取消').click()
        expect(page.get_by_text('已取消赛程，保留记录。')).to_be_visible()
        row=page.request.get(ui+'/api/schedule').json()[0]
        assert row['id']==old['id'] and row['status']=='cancelled'
        page.screenshot(path=str(run/'judge-schedule.png'))
        expect(page.get_by_role('heading',name='参赛提交复核')).to_be_visible()
        submit_id=fixture['selectable']['id']
        page.get_by_label('查找提交').fill(submit_id)
        page.get_by_label('复核提交').select_option(submit_id)
        page.get_by_label('复核理由').fill('合成裁判验收：审批已记录。')
        page.get_by_role('button',name='核对复核结论').click()
        assert not page.request.get(ui+'/api/judge/reviews').json()['reviews']
        page.get_by_role('button',name='确认复核').click()
        expect(page.get_by_text('已保存复核结论。')).to_be_visible()
        saved=page.request.get(ui+'/api/judge/reviews').json()['reviews']
        assert len(saved)==1 and saved[0]['submissionId']==submit_id and saved[0]['decision']=='approved'
        assert player.request.get(ui+'/api/judge/reviews').status==403
        assert anon.request.get(ui+'/api/judge/reviews').status==401
        page.screenshot(path=str(run/'judge-review.png'))
        browser.close()
    print('R4_JUDGE_SCHEDULE_PASS',run.relative_to(ROOT),flush=True)
if __name__=='__main__': main()
