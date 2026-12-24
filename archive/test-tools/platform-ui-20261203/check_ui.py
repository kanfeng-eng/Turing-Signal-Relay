from pathlib import Path
from playwright.sync_api import sync_playwright,expect
import io,json,os,secrets,zipfile
ROOT=Path(r'C:/Users/Example/Desktop/图灵杯');OUT=ROOT/'artifacts/platform-ui-20261203';BASE='http://127.0.0.1:5199';SHOTS=OUT/'screenshots';SHOTS.mkdir(exist_ok=True)
suffix=secrets.token_hex(3);password=secrets.token_urlsafe(18)+'aA8!';alpha='ui-alpha-'+suffix;beta='ui-beta-'+suffix;member='ui-member-'+suffix
team_a='星火接力·'+suffix;team_b='云帆调度·'+suffix;renamed='星火接力·实测'+suffix
errors=[];failures=[];cases=[]
def record(name):cases.append(name);print('PASS',name,flush=True)
def listen(page):
    page.on('pageerror',lambda error: errors.append(str(error)))
    page.on('console',lambda message: errors.append('console:'+message.text) if message.type=='error' else None)
def ready(page,path):
    page.goto(BASE+path);page.wait_for_load_state('networkidle');
    for box in page.locator('.alert-danger:visible').all():
        if box.inner_text().strip():failures.append({'path':path,'error':box.inner_text()})
def login(context,username,pwd):
    page=context.new_page();listen(page);page.goto(BASE+'/Login');page.locator('[name=Username]').fill(username);page.locator('[name=Password]').fill(pwd)
    page.get_by_role('button',name='登录工作台').click();page.wait_for_url(lambda u:'/Login' not in str(u));page.wait_for_load_state('networkidle');return page
def shot(page,name):page.screenshot(path=str(SHOTS/name),full_page=True)
with sync_playwright() as p:
    browser=p.chromium.launch(channel='msedge',headless=True)
    ctx=browser.new_context(viewport={'width':1440,'height':1024},locale='zh-CN',timezone_id='Asia/Shanghai')
    public=ctx.new_page();listen(public);ready(public,'/Login');shot(public,'01-login-desktop.png');record('real-login-page-renders')
    judge=login(ctx,'judge',os.environ['TSR_UI_LOCAL_TEST_PASSWORD']);record('judge-login-real-cookie')
    ready(judge,'/Judge')
    for username,team in [(alpha,team_a),(beta,team_b),(member,team_b)]:
        form=judge.locator('form[action*="handler=Account"]');form.locator('[name=TeamName]').fill(team);form.locator('[name=Username]').fill(username);form.locator('[name=Password]').fill(password)
        with judge.expect_navigation():form.get_by_role('button',name='创建参赛账号').click()
        expect(judge.locator('.alert-success')).to_contain_text('已创建')
    record('three-test-accounts-created-through-judge-ui');shot(judge,'02-judge-desktop.png');ctx.storage_state(path=str(OUT/'judge-test-storage.json'))
    ac=browser.new_context(viewport={'width':1440,'height':1024},locale='zh-CN',timezone_id='Asia/Shanghai');captain=login(ac,alpha,password)
    ready(captain,'/');expect(captain.locator('#stat-ready')).to_have_text('0');shot(captain,'03-dashboard-desktop.png');record('dashboard-live-empty-statistics')
    ready(captain,'/Team');expect(captain.locator('#team-name')).to_have_value(team_a)
    captain.locator('#team-name').fill(renamed);captain.get_by_role('button',name='保存名称').click();expect(captain.locator('.team-identity h2')).to_have_text(renamed);record('captain-renames-team-via-csrf-api')
    captain.locator('#invite-username').fill(member);captain.get_by_role('button',name='发送成员邀请').click();expect(captain.locator('#app-notice')).to_contain_text('成员邀请已发送');record('member-invitation-created')
    mc=browser.new_context(viewport={'width':1440,'height':1024},locale='zh-CN',timezone_id='Asia/Shanghai');mp=login(mc,member,password)
    ready(mp,'/Team');expect(mp.locator('#member-incoming')).to_contain_text(renamed);mp.get_by_role('button',name='接受邀请',exact=True).click();expect(mp.locator('.team-identity h2')).to_have_text(renamed);record('invited-member-accepts-real-invitation')
    ready(captain,'/Team');expect(captain.locator('tbody')).to_contain_text(member);shot(captain,'04-team-desktop.png')
    ready(mp,'/Lobby');expect(mp.locator('#lobby-role-note')).to_be_visible();expect(mp.locator('button[data-action=battle-create]').first).to_be_disabled();record('ordinary-member-cannot-challenge-in-ui')
    forbidden=mp.request.get(BASE+'/Judge');assert forbidden.status==403,forbidden.status;record('ordinary-member-judge-route-is-403')
    ready(captain,'/History');manifest={'schema':'tsr-submission-v1','name':'星火策略·'+suffix,'version':'1.0.0','entry':'ai.cpp','description':'本地UI验收：真实ZIP提交'}
    package=io.BytesIO()
    with zipfile.ZipFile(package,'w',compression=zipfile.ZIP_DEFLATED) as z:
        z.writestr('manifest.json',json.dumps(manifest,ensure_ascii=False));z.writestr('ai.cpp','#include "turing_sdk.hpp"\nint main(){tsr::Client ai;while(ai.getframeinfo()){ai.submit();}}\n')
    captain.locator('#package-file').set_input_files({'name':'strategy.zip','mimeType':'application/zip','buffer':package.getvalue()})
    captain.get_by_role('button',name='提交并编译').click();expect(captain.locator('#versions-list')).to_contain_text(manifest['name']);expect(captain.locator('#versions-list')).to_contain_text('等待编译');record('real-zip-upload-shows-server-queued-version');shot(captain,'05-ai-versions-desktop.png')
    template=captain.request.get(BASE+'/downloads/submission-template.zip');assert template.status==200,template.status;record('real-submission-template-download-200')
    ready(captain,'/Lobby');expect(captain.locator('#lobby-teams')).to_contain_text(renamed);expect(captain.locator('#lobby-teams')).to_contain_text(team_b);shot(captain,'06-lobby-desktop.png');record('lobby-lists-real-teams-and-uncompiled-state')
    ready(captain,'/Results');expect(captain.locator('#matches-empty')).to_be_visible();shot(captain,'07-matches-empty.png');record('matches-empty-state-reflects-real-api')
    ready(judge,'/Schedule');expect(judge.locator('#schedule-form')).to_be_visible();shot(judge,'08-schedule-judge.png');record('judge-schedule-editor-available')
    ready(mp,'/Schedule');assert mp.locator('#schedule-form').count()==0;record('schedule-editor-hidden-for-member')
    ready(captain,'/Team');captain.once('dialog',lambda d:d.accept());captain.get_by_role('button',name='设为队长').click();expect(captain.locator('#team-content')).to_contain_text('队员');assert captain.locator('#member-invite-form').count()==0;record('captain-transfer-updates-management-permissions')
    ac.storage_state(path=str(OUT/'alpha-test-storage.json'));mc.storage_state(path=str(OUT/'member-test-storage.json'))
    captain.set_viewport_size({'width':390,'height':844});ready(captain,'/History');assert captain.evaluate('document.documentElement.scrollWidth <= innerWidth+1');shot(captain,'09-ai-versions-mobile.png')
    captain.get_by_role('button',name='打开导航').click();expect(captain.locator('body')).to_have_class('platform-app nav-open');captain.locator('[data-action=close-nav]').click();record('mobile-390px-layout-and-menu')
    (OUT/'UI-CHECKS.json').write_text(json.dumps({'status':'passed' if not errors and not failures else 'review-needed','source':'real-local-ASP.NET-platform','url':BASE,'syntheticFixtures':{'alpha':alpha,'beta':beta,'member':member},'cases':cases,'browserErrors':errors,'visibleApiErrors':failures,'screenshots':[x.name for x in SHOTS.glob('*.png')],'limits':['Windows local service has no Linux sandbox worker: queued compilation shown honestly; full match/replay needs Linux and final WebGL artifact.']},ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    browser.close()
print('UI_CHECKS_FINISHED cases='+str(len(cases))+' browserErrors='+str(len(errors))+' visibleApiErrors='+str(len(failures)),flush=True)
if errors or failures:print(json.dumps({'browserErrors':errors,'visibleApiErrors':failures},ensure_ascii=True));raise SystemExit(1)
