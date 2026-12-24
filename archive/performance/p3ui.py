from p3edge import *
from pathlib import Path
shots=qa/'browser';shots.mkdir(exist_ok=True)
tests=[]
def record(page,name):
    state=page.evaluate("""() => {
      const shell=document.querySelector('#observer-shell'), c=document.querySelector('#unity-canvas'), f=c.parentElement;
      const visible=[...document.querySelectorAll('header button')].every(b=>b.getBoundingClientRect().left>=0 && b.getBoundingClientRect().right<=innerWidth);
      return {name:'',...shell.dataset,visible,dpr:devicePixelRatio,screen:[innerWidth,innerHeight],css:[f.clientWidth,f.clientHeight],canvas:[c.width,c.height]};
    }""")
    state['name']=name
    print(name,state,flush=True)
    assert state['visible']
    tests.append(state)
    (shots/'checks.json').write_text(json.dumps(tests,indent=2))
    page.screenshot(path=str(shots/(name+'.png')))
    return state
def wait(page,expr):
    page.wait_for_function("() => {const d=document.querySelector('#observer-shell').dataset; return "+expr+"}",timeout=15000)
def run_ui(p):
    with browser(p) as b:
        for dpr in [1,2]:
            page=page_for(b,dpr)
            page.goto(base+'&quality=finals')
            ready(page,9001,'finals')
            command(page,dict(command='seek',tick=1595))
            wait(page,"d.tick=='1595'")
            for w,h in ((1366,768),(1920,1080),(3840,2160),(390,844)):
                page.set_viewport_size(dict(width=w,height=h));page.wait_for_timeout(1300)
                d=record(page,f'dpr{dpr}-{w}x{h}')
                cw,ch=d['css'];scale=min(dpr,3840/cw,2160/ch,(8294400/(cw*ch))**.5)
                assert abs(cw*scale-d['canvas'][0])<=1.1 and abs(ch*scale-d['canvas'][1])<=1.1
            page.set_viewport_size(dict(width=1600,height=900));page.wait_for_timeout(650)
            page.click('#fullscreen');wait(page,"d.fullscreen!='off'")
            state=record(page,f'fullscreen-{dpr}')
            assert state['fullscreen']=='native'
            page.keyboard.press('Escape');wait(page,"d.fullscreen=='off'")
            page.evaluate("document.querySelector('#observer-shell').requestFullscreen=undefined")
            page.click('#fullscreen');wait(page,"d.fullscreen=='focus'")
            page.keyboard.press('Escape');wait(page,"d.fullscreen=='off'")
            assert page.evaluate("document.activeElement.id=='fullscreen'")
            page.click('#quality');wait(page,"d.finals=='0'");page.click('#quality');wait(page,"d.finals=='1'")
            page.click('#director');wait(page,"d.director=='1'")
            page.click('#director');wait(page,"d.director=='0'")
            page.mouse.move(575,445)
            for _ in range(14):
                page.mouse.wheel(0,-1200);page.wait_for_timeout(100)
            page.wait_for_timeout(650)
            wait(page,"d.lod=='0'")
            record(page,f'switch-zoom-{dpr}')
            page.evaluate("document.querySelector('#unity-canvas').getContext('webgl2').getExtension('WEBGL_lose_context').loseContext()")
            page.locator('#fallback').wait_for(state='visible',timeout=8000)
            page.click('#fallback');wait(page,"d.state=='radar'")
            assert page.evaluate("document.querySelector('#radar').getContext('2d').getImageData(document.querySelector('#radar').width/2,document.querySelector('#radar').height/2,1,1).data[3]===255")
            record(page,f'radar-{dpr}');page.close()
        for view in ['public','own']:
            page=page_for(b)
            calls=[]
            page.on('request',lambda r:calls.append(urllib.parse.urlparse(r.url).path) if '/api/' in r.url else None)
            page.goto(base+'&view='+view)
            ready(page,21,'ordinary')
            assert calls==['/api/matches/local/'+('public-replay' if view=='public' else 'view-replay')+'/1']
            assert page.locator('#director').is_disabled()
            record(page,view);page.close()
        page=page_for(b)
        calls=[]
        page.on('request',lambda r:calls.append(r.url) if '/api/' in r.url else None)
        page.goto(base+'&view=bad');wait(page,"d.state=='error'");assert not calls
        print('P3_EDGE_UI_PASSED',flush=True)
try:
    with sync_playwright() as p:run_ui(p)
finally:server.shutdown()
