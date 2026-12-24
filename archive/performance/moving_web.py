from motionedge import *
def test(p):
    with browser(p) as browser_session:
        for view in ('own','public'):
            page=page_for(browser_session)
            calls=[]
            page.on('request',lambda r:calls.append(urllib.parse.urlparse(r.url).path) if '/api/' in r.url else None)
            page.goto(base+'&view='+view+'&autoplay=1')
            ready(page,9001,'ordinary')
            assert calls==['/api/matches/local/'+('public-replay' if view=='public' else 'view-replay')+'/1']
            def status():
                return page.evaluate("Object.assign({},document.querySelector('#observer-shell').dataset)")
            def wait_for(expr):
                page.wait_for_function("() => {const d=document.querySelector('#observer-shell').dataset;return "+expr+";}", timeout=20000)
            wait_for("Number(d.tick)>4 && d.playing=='true'")
            command(page,dict(command='pause'))
            wait_for("d.playing=='false'")
            command(page,dict(command='seek',tick=1269))
            wait_for("d.tick=='1269'")
            page.wait_for_timeout(400)
            assert status()['tick']=='1269'
            page.screenshot(path=str(perf/(view+'-paused.png')))
            command(page,dict(command='play'))
            wait_for("Number(d.tick)>1282 && d.playing=='true'")
            command(page,dict(command='pause'))
            wait_for("d.playing=='false'")
            observed=status()
            assert observed['state']=='loaded'
            print('MOTION_WEB_OK',view,calls,observed,flush=True)
            (perf/(view+'.json')).write_text(json.dumps(dict(browser=browser_session.version,requests=calls,paused=1269,resume=observed),indent=2))
            page.close()
try:
    with sync_playwright() as p:test(p)
finally:server.shutdown()
