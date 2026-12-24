
from pathlib import Path
import json,os,subprocess,sys,time,socket,shutil
from playwright.sync_api import sync_playwright
dest=Path.cwd()
root=dest.parent.parent
tool=root/'tools'/'serve-observer-check.py'
stock=root/'artifacts/webgl-20261215-181600/observer-candidate-final'
arena=dest/'observer'
sources=root/'artifacts/frontline-20261205/core'
replays=dest/'fixture-replays'
replays.mkdir(exist_ok=True)
for a,b in [('relay.replay.json','showcase-1.replay.json'),('frontline-idle.replay.json','showcase-2.replay.json')]:
 shutil.copyfile(sources/a,replays/b)
screen=dest/'screenshots'
screen.mkdir(exist_ok=True)
edge=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
def free_port():
 with socket.socket() as s:
  s.bind(('127.0.0.1',0));return s.getsockname()[1]
def read_state(page):
 raw=page.locator('#state').inner_text()
 return json.loads(raw) if raw.startswith('{') else {}
def run_case(browser,label,site):
 if not (site/'observer-config.json').exists(): raise RuntimeError('No built site '+str(site))
 port=free_port()
 log=(dest/(label+'-http.log')).open('wb')
 host=subprocess.Popen([sys.executable,str(tool),'--site',str(site),'--replays',str(replays),'--decisive-replays',str(sources),'--port',str(port)],stdout=log,stderr=log)
 info={}
 page=None
 try:
  for i in range(75):
   with socket.socket() as s:
    if s.connect_ex(('127.0.0.1',port))==0:break
   time.sleep(.2)
  else:raise RuntimeError('local host not listening')
  for case,query in [('terrain','match=full&game=1'),('relay','match=duel-defense&game=3')]:
   ctx=browser.new_context(viewport={'width':1440,'height':900},device_scale_factor=1)
   page=ctx.new_page()
   errors=[]
   page.on('pageerror',lambda err: errors.append(str(err)))
   start=time.monotonic()
   page.goto(f'http://127.0.0.1:{port}/check.html?{query}')
   page.wait_for_function("""() => { try {const s=JSON.parse(document.querySelector('#state').textContent); return (s.state==='loaded'||s.state==='playback') && s.durationTicks > 0;}catch{return false;} }""",timeout=85000)
   initial=read_state(page)
   ready=round(time.monotonic()-start,2)
   iframe=page.locator('#observer')
   iframe.screenshot(path=str(screen/(label+'-'+case+'-initial.png')))
   start_tick=int(initial['tick'])
   frame=page.frame_locator('#observer')
   if case=='terrain':
    page.locator('#middle').click()
    page.wait_for_function("""() => {let s=JSON.parse(document.querySelector('#state').textContent);return Math.abs(s.tick-Math.floor(s.durationTicks/2))<3;}""",timeout=12000)
    mid=read_state(page)
    iframe.screenshot(path=str(screen/(label+'-'+case+'-middle.png')))
    mid_tick=mid['tick']
    page.locator('#play').click()
    page.wait_for_function("""() => JSON.parse(document.querySelector('#state').textContent).playing===true""",timeout=10000)
    perf=frame.locator('canvas').evaluate("""() => new Promise(resolve => {
      let n=0, first=performance.now(); function frame(now){n++; if(now-first>=1800)resolve({callbacks:n,ms:Math.round(now-first)});else requestAnimationFrame(frame)}requestAnimationFrame(frame)
    })""")
    during=read_state(page)['tick']
    page.locator('#pause').click()
    page.wait_for_function("""() => JSON.parse(document.querySelector('#state').textContent).playing===false""",timeout=10000)
    paused=read_state(page)['tick']
    page.wait_for_timeout(500)
    assert read_state(page)['tick']==paused and during>mid_tick,(mid,during,paused)
   else:
    mid_tick=None;perf=None
    box=iframe.bounding_box()
    page.mouse.move(box['x']+475,box['y']+390)
    page.mouse.wheel(0,-640)
    page.wait_for_timeout(700)
    iframe.screenshot(path=str(screen/(label+'-'+case+'-close.png')))
   assert not errors,errors
   info[case]={'ready_s':ready,'initial_tick':start_tick,'duration_ticks':initial['durationTicks'],
               'middle_tick':mid_tick,'browser_raf_sample':perf}
   ctx.close()
   page=None
 finally:
  if page is not None:page.context.close()
  host.terminate();host.wait(timeout=7);log.close()
 return info
labels=sys.argv[1:] or ['baseline','arena']
report={}
with sync_playwright() as p:
 browser=p.chromium.launch(executable_path=edge,headless=True,args=['--enable-unsafe-swiftshader','--disable-background-timer-throttling','--disable-renderer-backgrounding'])
 for label in labels:
  report[label]=run_case(browser,label,stock if label=='baseline' else arena)
  print(label,report[label],flush=True)
 browser.close()
(dest/('visual-results-'+'-'.join(labels)+'.json')).write_text(json.dumps(report,indent=2)+'\n',encoding='utf8')
