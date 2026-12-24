import json
from pathlib import Path
from playwright.sync_api import sync_playwright

root = Path(__file__).resolve().parents[2]
output = root / 'artifacts/ui-refresh'
credentials = json.loads((root / 'artifacts/stage5/initial-judge.json').read_text(encoding='utf-8'))
origin = 'http://192.0.2.11'
checks = []
with sync_playwright() as playwright:
    browser = playwright.chromium.launch(args=['--no-proxy-server'])
    context = browser.new_context(viewport={'width': 1440, 'height': 1000}, reduced_motion='reduce')
    page = context.new_page()
    errors = []
    page.on('pageerror', lambda error: errors.append(str(error)))
    response = page.goto(origin + '/Login', wait_until='networkidle')
    assert response.status == 200
    assert page.locator('.signal-map svg').is_visible()
    assert page.locator('#Username').get_attribute('autocomplete') == 'username'
    page.screenshot(path=str(output / 'login-desktop.png'), full_page=True)
    for width in [375, 390, 768, 1440]:
        page.set_viewport_size({'width': width, 'height': 900})
        assert page.evaluate('document.documentElement.scrollWidth <= innerWidth'), width
        assert page.locator('button[type=submit]').is_visible()
        checks.append({'page': 'login', 'width': width, 'overflow': False})
        if width == 390:
            page.screenshot(path=str(output / 'login-mobile.png'), full_page=True)
    page.set_viewport_size({'width': 1440, 'height': 1000})
    page.keyboard.press('Tab')
    assert page.locator('.skip-link').evaluate('(e) => e === document.activeElement')
    page.locator('#Username').fill('ui-check-nonexistent-user')
    page.locator('#Password').fill('WrongPassword-UI-Only-928!')
    page.get_by_role('button', name='登录工作台').click()
    assert page.get_by_role('alert').inner_text().find('用户名或密码错误') >= 0
    assert page.locator('#Password').input_value() == ''
    page.screenshot(path=str(output / 'login-error.png'))
    page.locator('#Username').fill(credentials['username'])
    page.locator('#Password').fill(credentials['password'])
    page.get_by_role('button', name='登录工作台').click()
    page.wait_for_url(origin + '/')
    for route, label in [('/', 'workspace'), ('/Judge', 'judge'), ('/History', 'history'), ('/Results', 'results')]:
        page.goto(origin + route, wait_until='networkidle')
        assert page.locator('nav [aria-current=page]').count() == 1
        for width in [1440, 390]:
            page.set_viewport_size({'width': width, 'height': 1000})
            assert page.evaluate('document.documentElement.scrollWidth <= innerWidth'), (route, width)
            page.screenshot(path=str(output / (label + '-' + str(width) + '.png')))
            checks.append({'page': label, 'width': width, 'overflow': False})
    result_link = page.locator('a[href^="/Results?id="]').first
    if result_link.count():
        page.goto(origin + result_link.get_attribute('href'), wait_until='networkidle')
        assert page.locator('.scores article').count() == 2
        assert page.evaluate('document.documentElement.scrollWidth <= innerWidth')
        page.screenshot(path=str(output / 'result-detail-mobile.png'))
    assert not errors, errors
    context.close()
    browser.close()
(output / 'browser-checks.json').write_text(json.dumps({'status': 'passed', 'viewports': checks, 'keyboardSkipLink': 'passed', 'invalidLoginAndPasswordClear': 'passed', 'judgeLogin': 'passed', 'browserErrors': errors}, indent=2) + '\n')
print('BROWSER_UI_CHECKS_PASSED')
