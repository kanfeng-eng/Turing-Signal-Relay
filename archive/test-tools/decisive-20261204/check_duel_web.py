import json
from pathlib import Path
from playwright.sync_api import sync_playwright, expect

OUT = Path(__file__).parent
BASE = 'http://127.0.0.1:5198'
cases, errors, console_errors = [], [], []
with sync_playwright() as p:
    browser = p.chromium.launch(channel='chrome', headless=True,
        args=['--no-proxy-server', '--enable-unsafe-swiftshader'])
    for match, game, duration in [('duel-attack', 3, 299), ('duel-defense', 3, 1800), ('full', 1, 9000), ('full', 2, 9000)]:
        page = browser.new_page(viewport={'width': 1380, 'height': 1040}, locale='zh-CN')
        page.on('pageerror', lambda error: errors.append(str(error)))
        page.on('console', lambda message: console_errors.append(message.text) if message.type == 'error' else None)
        page.goto(BASE + '/check.html?match=%s&game=%d' % (match, game))
        shell = page.frame_locator('#observer').locator('#observer-shell')
        expect(shell).to_have_attribute('data-state', 'loaded', timeout=180000)
        expect(shell).to_have_attribute('data-duration-ticks', str(duration))
        expect(shell).to_have_attribute('data-frames', str(duration + 1))
        cases.append(match + '-%d validated and loaded' % game)
        page.locator('#pause').click()
        expect(shell).to_have_attribute('data-playing', 'false')
        page.wait_for_timeout(400)
        tick = shell.get_attribute('data-tick')
        page.wait_for_timeout(400)
        assert tick == shell.get_attribute('data-tick')
        cases.append(match + '-%d pause freezes' % game)
        page.locator('#middle').click()
        expect(shell).to_have_attribute('data-tick', str(duration // 2))
        page.locator('#final').click()
        expect(shell).to_have_attribute('data-tick', str(duration))
        cases.append(match + '-%d seek reaches actual final tick' % game)
        page.screenshot(path=str(OUT / ('browser-%s-%d.png' % (match, game))), full_page=True)
        page.close()
    page = browser.new_page()
    page.goto(BASE + '/check.html?match=denied&game=3')
    expect(page.frame_locator('#observer').locator('#observer-shell')).to_have_attribute('data-state', 'error')
    expect(page.frame_locator('#observer').locator('#loading-message')).to_contain_text('登录已过期')
    cases.append('game3 unauthorized replay fails before Unity load')
    browser.close()
assert not errors, errors
assert not any('Content Security Policy' in message for message in console_errors), console_errors
record = {'status': 'passed', 'cases': cases, 'caseCount': len(cases), 'uncaughtJavaScript': errors,
          'consoleErrors': console_errors, 'rendering': 'Chrome software WebGL',
          'decisiveDurations': [299, 1800], 'legacyDurations': [9000, 9000]}
(OUT / 'BROWSER-CHECKS.json').write_text(json.dumps(record, ensure_ascii=False, indent=2), encoding='utf-8')
print(json.dumps({'status': 'passed', 'caseCount': len(cases)}))
