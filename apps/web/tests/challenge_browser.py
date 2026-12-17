"""Exercise real R4 invitation and queue UI using fresh synthetic data; never starts Worker."""
import argparse,json,sqlite3,sys
from pathlib import Path
from uuid import uuid4
ROOT=Path(__file__).resolve().parents[3]
sys.path.insert(0,str(ROOT/'tests/acceptance'))
from acceptance import child,env_base,next_address,local_server,api_login,call,new_context,check
from playwright.sync_api import sync_playwright, expect

def main():
    arg=argparse.ArgumentParser()
    arg.add_argument('--runtime',required=True)
    arg.add_argument('--browser',required=True)
    arg.add_argument('--challenge-page',default='/challenges')
    arg.add_argument('--practice-page',default='/practice')
    args=arg.parse_args()
    for path in (args.challenge_page,args.practice_page):
        check(path.startswith('/') and path.count('/')==1,'loopback paths')
    scratch=ROOT/'tests/acceptance/work'
    scratch.mkdir(exist_ok=True)
    check(scratch.resolve()==scratch,'unredirected synthetic root')
    run=scratch/('challenge-'+uuid4().hex[:10]);run.mkdir()
    env=env_base(run)
    legacy=run/'legacy'; fixture=ROOT/'tests/acceptance/.artifacts/bin/LegacyFixture/release/LegacyFixture.dll'
    child([args.runtime,fixture,legacy,ROOT/'fixtures'],run,env)
    info=json.loads((legacy/'fixture.json').read_text(encoding='utf-8'))
    check(info['fakeFixture'],'synthetic fixture')
    db=legacy/'data/contest.db'; second='synthetic-second'; opp='synthetic-official'
    with sqlite3.connect(db) as conn:
        conn.execute("INSERT INTO Teams(Id,Name,Disqualified) VALUES('0000000000000000000000000000a1ff','Synthetic official',0)")
        for v,team,name in [(second,info['a']['team'],'Second dummy'),(opp,'0000000000000000000000000000a1ff','Synthetic opponent')]:
            conn.execute('''INSERT INTO Submissions ("Id","TeamId","DisplayName","Version","Status","Note","SourceHash","BinaryHash","Compiler","CreatedUtc","Diagnostic","Attempts")
              SELECT ?,?,?,"Version","Status","Note","SourceHash","BinaryHash","Compiler","CreatedUtc","Diagnostic","Attempts" FROM Submissions WHERE Id=?''',(v,team,name,info['selectable']['id']))
        conn.execute("""INSERT INTO MatchInvitations(Id,FromTeamId,ToTeamId,FromSubmissionId,Status,CreatedUtc,ExpiresUtc)
          VALUES(?,?,?,?,'pending',datetime('now'),datetime('now','+2 hours'))""",
          ('legacy-local',info['b']['team'],info['a']['team'],info['opponent']['id']))
    backend,front=next_address(),next_address()
    api_env=dict(env,TSR_DATA=str(legacy/'data'),TSR_REPOSITORY=str(ROOT),ASPNETCORE_URLS=backend,OfficialAi__Enabled='true',MatchQueue__MaxActivePerTeam='3')
    web_env=dict(env,TSR_API_ORIGIN=backend,TSR_VITE_PORT=front.split(':')[-1])
    web=ROOT/'apps/web'
    with local_server('api',[args.runtime,ROOT/'apps/api/bin/Release/net10.0/Platform.dll'],run,run,api_env,backend,'/health'), local_server('web',['node',web/'node_modules/vite/bin/vite.js','preview'],run,web,web_env,front,'/login'), sync_playwright() as pw:
        b=pw.chromium.launch(executable_path=args.browser,headless=True,args=['--disable-background-networking','--no-proxy-server'])
        def user(label):
            ctx=new_context(b,front);p=ctx.new_page();p.goto(front+'/login');api_login(p,info[label]);return p
        a,z,c=(user(i) for i in ('a','b','c'))
        send=lambda: a.get_by_role('button',name='发送约战').click()
        incoming=lambda p:p.locator('details').filter(has=p.locator('summary').filter(has_text='个人来信'))
        a.goto(front+args.challenge_page)
        expect(a.get_by_role('heading',name='约战信箱')).to_be_visible()
        section=a.locator('details').filter(has=a.locator('summary').filter(has_text='旧版队伍邀请'))
        expect(section).not_to_have_attribute('open','')
        section.locator('summary').click()
        expect(section.get_by_text(info['b']['teamName'],exact=True)).to_be_visible()
        section.locator('summary').click()
        for width in (360,1280):
            a.set_viewport_size({'width':width,'height':900})
            check(a.evaluate('document.documentElement.scrollWidth <= window.innerWidth'),f'challenge inbox fits at {width}px')
        a.get_by_label('对方队伍').select_option(info['b']['team'])
        a.get_by_label('发起所用版本',exact=True).select_option(info['selectable']['id'])
        call(a,'/api/invitations',400,method='POST',body={'targetTeamId':info['b']['team'],'submissionId':info['selectable']['id']})
        send();expect(a.get_by_text('已发送约战',exact=True)).to_be_visible()
        a.get_by_text('个人发信',exact=True).click()
        expect(a.get_by_role('button',name='撤回',exact=True)).to_be_visible()
        bystander=call(c,'/api/invitations',200,as_json=True)
        check(not bystander['incoming'] and not bystander['outgoing'],'other team cannot see invitation')
        row=call(a,'/api/invitations',200,as_json=True)['outgoing'][0]
        token=call(c,'/api/session/csrf',200,as_json=True)['token']
        call(c,'/api/invitations/'+row['id']+'/respond',404,method='POST',body={'accept':False},csrf=token)
        z.goto(front+args.challenge_page);incoming(z).get_by_role('button',name='拒绝',exact=True).click()
        z.get_by_role('button',name='确认拒绝').click();expect(z.get_by_text('已拒绝约战',exact=True)).to_be_visible()
        send();expect(a.get_by_text('已发送约战',exact=True)).to_be_visible()
        a.get_by_role('button',name='撤回',exact=True).click();a.get_by_role('button',name='确认撤回').click();expect(a.get_by_text('已撤回约战',exact=True)).to_be_visible()
        send();expect(a.get_by_text('已发送约战',exact=True)).to_be_visible()
        z.reload();incoming(z).get_by_role('button',name='选版并接受').click()
        z.get_by_label('接受所用版本',exact=True).select_option(info['opponent']['id'])
        z.get_by_role('button',name='确认接受').click();expect(z.get_by_text('已接受约战',exact=False)).to_be_visible()
        a.goto(front+args.practice_page);expect(a.get_by_role('heading',name='练习比赛')).to_be_visible()
        a.get_by_label('第一个本队版本',exact=True).select_option(info['selectable']['id'])
        a.get_by_label('第二个本队版本',exact=True).select_option(second)
        a.get_by_role('button',name='加入自测队列').click();expect(a.get_by_role('link',name='查看排队状态')).to_be_visible()
        official=call(a,'/api/official-ai',200,as_json=True)
        check(any(x['id']==opp for x in official),'synthetic official opponent exposed by the enabled feature')
        for width in (360,1280):
            a.set_viewport_size({'width':width,'height':900})
            check(a.evaluate('document.documentElement.scrollWidth <= window.innerWidth'),f'practice page fits at {width}px')
        a.get_by_label('官方对手',exact=True).select_option(opp)
        a.get_by_label('挑战所用版本',exact=True).select_option(info['selectable']['id'])
        a.get_by_role('button',name='加入官方 AI 练习').click();expect(a.get_by_role('link',name='查看排队状态')).to_be_visible()
        with sqlite3.connect(db) as conn:
            rows=conn.execute("select Kind,count(*) from Matches where Status='queued' group by Kind").fetchall()
        check(dict(rows)=={'practice':1,'self-test':1,'official-ai':1},'one queued request per genuine UI action')
        b.close()
    print('R4_CHALLENGES_BROWSER_PASS',flush=True)
if __name__=='__main__':main()
