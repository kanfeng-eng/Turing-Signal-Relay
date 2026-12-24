from pathlib import Path
import argparse, http.cookiejar, os, re, sqlite3, subprocess, sys, secrets, urllib.error, urllib.parse, urllib.request, time, socket
from playwright.sync_api import sync_playwright, expect
parser=argparse.ArgumentParser(description='Check the competition dashboard with a fresh loopback-only ASP.NET Core instance and browser.')
parser.add_argument('--dotnet',default='dotnet',help='Path to a .NET 10 SDK (on PATH by default)')
parser.add_argument('--browser',help='Optional Chromium or Edge executable; defaults to Playwright Chromium.')
parser.add_argument('--output',type=Path,required=True,help='New output directory for the isolated database and test artifacts.')
args=parser.parse_args()
repo=Path(__file__).resolve().parent.parent
os.chdir(repo)
qa=args.output.resolve()
qa.mkdir(parents=True,exist_ok=False)
print(f'QA_DIR={qa}',flush=True)
dotnet=args.dotnet
env={**os.environ,'TSR_DATA':str(qa/'test-data'),'TSR_REPOSITORY':str(repo),'DOTNET_CLI_TELEMETRY_OPTOUT':'1'}
with socket.socket() as s:
 s.bind(('127.0.0.1',0));port=s.getsockname()[1]
url=f'http://127.0.0.1:{port}'
env['ASPNETCORE_URLS']=url
env['ASPNETCORE_ENVIRONMENT']='Development'
bin=qa/'platform'
build=[dotnet,'build','server/Platform/Platform.csproj','--no-restore','-c','Release','-o',str(bin)]
with (qa/'build.log').open('wb') as f: res=subprocess.run(build,stdout=f,stderr=subprocess.STDOUT,env=env,timeout=110)
print('BUILD_EXIT='+str(res.returncode),flush=True)
if res.returncode:
 print((qa/'build.log').read_text(encoding='utf-8',errors='replace')[-3500:])
 sys.exit(res.returncode)
app=[dotnet,str(bin/'Platform.dll')]
work=repo/'server'/'Platform'
judge='dot_review_judge'
player='dot_review_player'
pw='Aa7!'+secrets.token_urlsafe(19); pp='Bb8!'+secrets.token_urlsafe(19)
subprocess.run([*app,'create-judge',judge],cwd=work,input=pw+'\n',text=True,env=env,stdout=subprocess.DEVNULL,check=True,timeout=45)
with (qa/'production-http.log').open('wb') as f:
 probe=subprocess.Popen(app,cwd=work,env={**env,'ASPNETCORE_ENVIRONMENT':'Production'},stdout=f,stderr=subprocess.STDOUT,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
 try:
  for _ in range(80):
   try:
    opener=urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
    register=opener.open(url+'/Register',timeout=1).read().decode('utf-8')
    break
   except (OSError,urllib.error.URLError): time.sleep(.2)
  else: raise RuntimeError('Production HTTP preflight app did not start')
  assert '注册需要 HTTPS' in register and '<input ' not in register
  login_html=opener.open(url+'/Login').read().decode('utf-8')
  token=re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"',login_html)[1]
  form=urllib.parse.urlencode({'__RequestVerificationToken':token,'Username':'forbidden_http_signup','Password':pp,'ConfirmPassword':pp}).encode()
  try:
   opener.open(url+'/Register',data=form,timeout=4)
   raise AssertionError('Production HTTP accepted signup')
  except urllib.error.HTTPError as exc: assert exc.code==403,exc.code
  print('PASS Production HTTP: no signup form, valid antiforgery POST forbidden',flush=True)
 finally:
  probe.terminate()
  try: probe.wait(timeout=10)
  except subprocess.TimeoutExpired: probe.kill();probe.wait()
with (qa/'platform.log').open('wb') as lf:
 proc=subprocess.Popen(app,cwd=work,env=env,stdout=lf,stderr=subprocess.STDOUT,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
 try:
  for i in range(80):
   try:
    with urllib.request.urlopen(url+'/Login',timeout=1) as r:
     assert r.status==200; break
   except Exception:
    if proc.poll() is not None: raise RuntimeError('Server exited early; see platform.log')
    time.sleep(.2)
  else: raise RuntimeError('Local server did not start')
  with sync_playwright() as p:
   browser=p.chromium.launch(executable_path=args.browser,args=['--disable-dev-shm-usage'])
   def login(page,user,secret):
    page.goto(url+'/Login')
    expect(page.locator('#Username')).to_have_attribute('placeholder','输入用户名')
    signup=page.get_by_role('link',name='注册选手账号')
    expect(signup).to_have_attribute('href','/Register')
    assert signup.bounding_box()['height']>=44
    if page.viewport_size['width']==390:
     page.screenshot(path=qa/'login-registration-390.png',full_page=True,animations='disabled')
    page.locator('#Username').fill(user);page.locator('#Password').fill(secret)
    page.get_by_role('button',name='登录工作台').click()
    expect(page.get_by_role('heading',name='工作台',exact=True)).to_be_visible()
   judge_page=browser.new_page()
   login(judge_page,judge,pw)
   expect(judge_page.locator('.desk-step').first).to_have_attribute('href','/Judge')
   expect(judge_page.locator('.desk-step').nth(2)).to_have_attribute('href','/Schedule')
   judge_page.goto(url+'/Judge')
   expect(judge_page.get_by_role('button',name='创建参赛账号')).to_have_count(0)
   print('PASS judge: real login, correct dashboard destinations, no account provisioning UI',flush=True)
   def register_player(page, username, secret, team=None, confirm=None):
    page.goto(url+'/Login')
    page.get_by_role('link',name='注册选手账号').click()
    page.locator('#Username').fill(username)
    page.locator('#Password').fill(secret)
    page.locator('#ConfirmPassword').fill(secret if confirm is None else confirm)
    if team:page.locator('#TeamName').fill(team)
    page.get_by_role('button',name='创建账号并登录').click()
   player_page=browser.new_page()
   register_player(player_page,player,pp,'前线组网队')
   expect(player_page.get_by_role('heading',name='工作台',exact=True)).to_be_visible()
   expect(player_page.get_by_role('status').filter(has_text='注册成功')).to_be_visible()
   assert player_page.context.request.get(url+'/Judge').status==403
   duplicate=browser.new_page(viewport={'width':390,'height':940})
   duplicate.goto(url+'/Register')
   assert duplicate.evaluate('document.documentElement.scrollWidth === innerWidth')
   duplicate.screenshot(path=qa/'registration-390.png',full_page=True,animations='disabled')
   register_player(duplicate,'dot_review_duplicate',pp,'前线组网队')
   expect(duplicate.get_by_role('alert')).to_contain_text('队名已被使用')
   assert duplicate.locator('#Password').input_value()==''
   register_player(duplicate,player,pp,'不应留下的队伍')
   expect(duplicate.get_by_role('alert')).to_contain_text('该用户名已被使用')
   register_player(duplicate,'dot_review_mismatch',pp,confirm=pp+'x')
   expect(duplicate.get_by_role('alert')).to_contain_text('两次输入的密码不一致')
   member=browser.new_page()
   register_player(member,'dot_review_member',pp)
   expect(member.get_by_role('heading',name='工作台',exact=True)).to_be_visible()
   member.goto(url+'/Team')
   expect(member.get_by_role('heading',name='还没有队伍资料')).to_be_visible()
   player_page.goto(url+'/Team')
   expect(player_page.get_by_role('heading',name='前线组网队')).to_be_visible()
   player_page.locator('#invite-username').fill('dot_review_member')
   player_page.get_by_role('button',name='发送成员邀请').click()
   expect(player_page.get_by_role('status').filter(has_text='成员邀请已发送')).to_be_visible()
   member.reload()
   member.get_by_role('button',name='接受邀请').click()
   expect(member.get_by_role('heading',name='前线组网队')).to_be_visible()
   with sqlite3.connect(qa/'test-data'/'contest.db') as db:
    assert not db.execute("select 1 from Teams where Name='不应留下的队伍'").fetchone()
    assert not db.execute("select 1 from AspNetUsers where UserName='dot_review_duplicate'").fetchone()
   request=browser.new_context().request
   no_csrf=request.post(url+'/Register',form={'Username':'dot_review_no_csrf','Password':pp,'ConfirmPassword':pp})
   assert no_csrf.status==400,no_csrf.status
   throttle=request.post(url+'/Register',form={'Username':'dot_review_no_csrf','Password':pp,'ConfirmPassword':pp})
   assert throttle.status==429,throttle.status
   assert 'retry-after' in throttle.headers
   print('PASS signup: new captain, invite-only existing team, no judge role, duplicates rollback, password mismatch, CSRF, rate limit',flush=True)
   for width in (320,390,768,1440):
    page=browser.new_page(viewport={'width':width,'height':940},device_scale_factor=1,has_touch=width<768)
    errors=[];page.on('pageerror',lambda e:errors.append(str(e)))
    page.emulate_media(reduced_motion='no-preference')
    login(page,player,pp)
    assert page.locator('.desk-route').evaluate("(el)=>getComputedStyle(el).animationName")=='desk-in'
    expect(page.locator('#stat-ready')).to_have_text('0')
    expect(page.get_by_role('heading',name='还没有比赛记录')).to_be_visible()
    assert page.evaluate('document.documentElement.scrollWidth === innerWidth'), width
    assert page.locator('.desk-step').evaluate_all("(xs) => xs.map(x => x.getAttribute('href'))")==['/History#upload','/History','/Lobby','/Results']
    assert page.locator('.page-heading h1').evaluate("(e) => parseFloat(getComputedStyle(e).fontSize)") >= 26
    assert page.locator('.desk-step strong').first.evaluate("(e) => parseFloat(getComputedStyle(e).fontSize)") >= 14
    assert page.locator('.desk-step small').first.evaluate("(e) => parseFloat(getComputedStyle(e).fontSize)") >= 13
    ratios=page.evaluate("""() => {
        function rgb(el, prop) {
            return getComputedStyle(el)[prop].match(/[0-9.]+/g).slice(0,3).map(Number);
        }
        function light(values) {
            return values.map(x => x / 255).map(x => x <= .04045 ? x / 12.92 : ((x+.055)/1.055)**2.4)
                .reduce((sum,val,i) => sum+val*[.2126,.7152,.0722][i],0);
        }
        function ratio(a,b) {
            const x=light(a),y=light(b); return (Math.max(x,y)+.05)/(Math.min(x,y)+.05);
        }
        const cta=document.querySelector('.page-heading .btn-primary');
        const text=document.querySelector('.desk-step small');
        const card=document.querySelector('.desk-route');
        return [ratio(rgb(cta,'color'),rgb(cta,'backgroundColor')),ratio(rgb(text,'color'),rgb(card,'backgroundColor'))];
    }""")
    assert min(ratios)>=4.5, ratios
    if width<=620:
     rail=page.locator('#desk-steps')
     prev=page.locator('#desk-scroll-prev'); nxt=page.locator('#desk-scroll-next')
     expect(nxt).to_be_visible()
     expect(prev).to_have_attribute('aria-disabled','true')
     rail.scroll_into_view_if_needed()
     nxt.focus();page.keyboard.press('Enter')
     page.wait_for_function("() => document.querySelector('#desk-steps').scrollLeft > 25")
     expect(prev).to_have_attribute('aria-disabled','false')
     prev.click()
     page.wait_for_function("() => document.querySelector('#desk-steps').scrollLeft < 2")
     if width==390:
      box=rail.bounding_box()
      cdp=page.context.new_cdp_session(page)
      y=round(box['y'] + box['height']/2); x=round(box['x'] + box['width']*.86)
      cdp.send('Input.dispatchTouchEvent',{'type':'touchStart','touchPoints':[{'x':x,'y':y}]})
      for dx in range(20,180,20):
       cdp.send('Input.dispatchTouchEvent',{'type':'touchMove','touchPoints':[{'x':x-dx,'y':y}]})
       page.wait_for_timeout(18)
      cdp.send('Input.dispatchTouchEvent',{'type':'touchEnd','touchPoints':[]})
      page.wait_for_function("() => document.querySelector('#desk-steps').scrollLeft > 25")
      print('PASS 390px native touch swipe',flush=True)
     page.emulate_media(reduced_motion='reduce')
     # Reload before the reduced-motion check to clear native swipe momentum.
     page.reload()
     expect(prev).to_have_attribute('aria-disabled','true')
     nxt.focus()
     page.keyboard.press('Enter')
     page.wait_for_function("() => document.querySelector('#desk-steps').scrollLeft > 25",timeout=5000)
     expect(prev).to_have_attribute('aria-disabled','false')
     expect(nxt).to_be_focused()
     rail.evaluate("(el)=>el.scrollTo({left:0,behavior:'instant'})")
     page.emulate_media(reduced_motion='no-preference')
     page.evaluate('scrollTo(0,0)')
    else:
     expect(page.locator('#desk-scroll-controls')).to_be_hidden()
    if width<768:
     button=page.get_by_role('button',name='打开导航')
     assert page.locator('#main-sidebar').evaluate('(el)=>el.inert')
     button.click()
     expect(button).to_have_attribute('aria-expanded','true')
     expect(page.get_by_role('button',name='关闭导航')).to_be_focused()
     assert page.locator('.relay-workspace').evaluate('(el)=>el.inert')
     page.keyboard.press('Shift+Tab')
     expect(page.get_by_role('link',name='正式赛程',exact=True)).to_be_focused()
     page.keyboard.press('Tab')
     expect(page.get_by_role('button',name='关闭导航')).to_be_focused()
     page.keyboard.press('Escape')
     expect(button).to_be_focused()
     button.click();page.mouse.click(width-2,400);expect(button).to_be_focused()
     if width==390:page.screenshot(path=qa/'mobile.png',full_page=True,animations='disabled')
     button.click();page.set_viewport_size({'width':1024,'height':940})
     page.wait_for_function("() => !document.querySelector('.relay-workspace').inert && !document.querySelector('#main-sidebar').inert")
     page.set_viewport_size({'width':width,'height':940})
     page.wait_for_function("() => document.querySelector('#main-sidebar').inert")
    else:
     expect(page.locator('.relay-nav')).to_be_visible()
    if width in (390,1440):page.screenshot(path=qa/f'dashboard-{width}.png',full_page=True,animations='disabled')
    page.emulate_media(reduced_motion='reduce')
    assert page.locator('.desk-route').evaluate("(el)=>getComputedStyle(el).animationName")=='none'
    assert page.locator('.relay-sidebar').evaluate("(el)=>getComputedStyle(el).transitionDuration")=='0s'
    assert not errors, errors
    page.locator('.desk-step').first.click()
    expect(page.locator('#upload')).to_be_visible()
    page.close()
    print(f'PASS player {width}px: real Razor/login/API, no horizontal overflow, upload entry; mobile drawer and reduced motion when applicable',flush=True)
   fresh=browser.new_page(viewport={'width':1440,'height':940})
   fresh.route('**/api/invitations',lambda route:route.fulfill(status=503,json={'error':'暂时不可用'}))
   login(fresh,player,pp)
   expect(fresh.locator('#dashboard-error')).to_have_text('暂时不可用')
   expect(fresh.locator('#dashboard-matches')).to_contain_text('请重试')
   fresh.unroute('**/api/invitations')
   fresh.locator('#dashboard-retry').click()
   expect(fresh.locator('#stat-ready')).to_have_text('0')
   expect(fresh.locator('#dashboard-retry')).to_be_hidden()
   expect(fresh.locator('#main-content')).to_be_focused()
   print('PASS forced single API failure and retry with focus recovery',flush=True)
   fresh.route('**/api/invitations',lambda route:route.fulfill(status=503,json={'error':'暂时不可用'}))
   fresh.reload()
   expect(fresh.locator('#dashboard-retry')).to_be_visible()
   fresh.unroute('**/api/invitations')
   def keep_user_focus(route):
    fresh.locator('.logout-link').focus()
    route.continue_()
   fresh.route('**/api/invitations',keep_user_focus)
   fresh.locator('#dashboard-retry').click()
   expect(fresh.locator('#dashboard-retry')).to_be_hidden()
   expect(fresh.locator('.logout-link')).to_be_focused()
   print('PASS retry does not steal focus after user moves it',flush=True)
   browser.close()
 finally:
  proc.terminate()
  try: proc.wait(timeout=10)
  except subprocess.TimeoutExpired: proc.kill();proc.wait()

