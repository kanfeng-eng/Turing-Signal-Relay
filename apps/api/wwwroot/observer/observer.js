'use strict';
(() => {
  const shell = document.getElementById('observer-shell');
  const loading = document.getElementById('loading');
  const label = document.getElementById('loading-message');
  const progress = document.getElementById('loading-progress');
  const help = document.getElementById('loading-help');
  const params = new URLSearchParams(location.search);
  const match = params.get('match');
  const viewMode = params.get('view');
  const ownOnly = viewMode === 'own';
  const publicView = viewMode === 'public';
  const usesViewReplay = ownOnly || publicView;
  const game = params.get('game') || '1';
  let instance = null;
  let ready = false;
  let readyData = null;
  let replay = null;
  let sent = false;

  function notify(state, extra = {}) {
    shell.dataset.state = state === 'playback' ? 'loaded' : state;
    const message = { ...extra, type: 'tsr-observer', state, game: Number(game) };
    if (window.parent !== window) window.parent.postMessage(message, location.origin);
    window.dispatchEvent(new CustomEvent('tsr-observer-state', { detail: message }));
  }

  function fail(message) {
    loading.hidden = false;
    label.textContent = message;
    help.textContent = '请返回比赛结果页，确认登录状态后重新打开回放。';
    progress.hidden = true;
    notify('error', { message });
  }

  function loadReplay() {
    if (!ready || !instance || !replay || sent) return;
    sent = true;
    label.textContent = '正在校验完整对局并生成 3D 回放…';
    notify('loading', { message: label.textContent });
    requestAnimationFrame(() => setTimeout(() => {
      try { instance.SendMessage('ObserverRoot', 'LoadReplayText', replay); }
      catch (error) { fail('回放读取失败：' + error.message); }
      replay = null;
    }, 0));
  }

  function showPlayback(data) {
    loading.hidden = true;
    shell.dataset.tick = String(data.tick);
    shell.dataset.durationTicks = String(data.durationTicks);
    shell.dataset.frames = String(data.frames);
    shell.dataset.playing = String(data.playing);
    notify(data.state, data);
  }

  window.addEventListener('tsr-unity-message', event => {
    const data = event.detail;
    if (data.state === 'ready') {
      ready = true;
      readyData = data;
      notify('ready');
      loadReplay();
      if (!match && instance) showPlayback({ ...data, state: 'loaded' });
    } else if (data.state === 'error') fail(data.message);
    else if (data.state === 'loaded' || data.state === 'playback') {
      showPlayback(data);
    }
  });

  window.addEventListener('message', event => {
    if (event.origin !== location.origin || event.source !== window.parent || !instance || shell.dataset.state !== 'loaded') return;
    const data = event.data;
    if (!data || data.type !== 'tsr-observer-command') return;
    if (data.command === 'play' || data.command === 'pause') instance.SendMessage('ObserverRoot', 'ReplayCommand', data.command);
    else if (data.command === 'seek' && Number.isSafeInteger(data.tick) && data.tick >= 0)
      instance.SendMessage('ObserverRoot', 'ReplayCommand', 'seek:' + data.tick);
  });

  async function start() {
    if (game !== '1' && game !== '2' && game !== '3') throw new Error('局次必须为 1、2 或攻防决胜 3。');
    if (match !== null) {
      if (!match || match.length > 160 || /[\x00-\x1f/\\]/.test(match)) throw new Error('比赛编号无效。');
      label.textContent = '正在读取第 ' + game + ' 局比赛回放…';
      const endpoint = ownOnly ? '/view-replay/' + game : publicView ? '/public-replay/' + game : '/artifacts/replay-' + game;
      const response = await fetch('/api/matches/' + encodeURIComponent(match) + endpoint,
        { credentials: 'same-origin', redirect: 'error', headers: { Accept: 'application/json' } });
      if (response.status === 401) throw new Error('登录已过期，请重新登录后打开回放。');
      if (response.status === 403) throw new Error('当前账号没有观看这场比赛的权限。');
      if (response.status === 404) throw new Error('回放尚未生成，或当前账号无权查看该比赛。');
      if (!response.ok) throw new Error('回放暂时不可用（HTTP ' + response.status + '）。');
      if (!(response.headers.get('Content-Type') || '').includes('application/json')) throw new Error('服务器未返回有效回放，请先确认登录状态。');
      replay = await response.text();
      const header = JSON.parse(replay);
      if (usesViewReplay ? (header.type !== 'tsr-view-replay-v1' || ![0,1].includes(header.ownSide)) : (header.type !== 'relay-replay' && header.type !== 'observer-recording')) throw new Error('服务器返回了不支持的回放格式。');
    }
    label.textContent = '正在下载并启动 3D 观战场景…';
    const configResponse = await fetch('observer-config.json', { credentials: 'same-origin' });
    if (!configResponse.ok) throw new Error('3D 场景配置加载失败。');
    const config = await configResponse.json();
    if (usesViewReplay && config.ownReplaySupported !== true) throw new Error('本队 3D 回放资源尚未更新。');
    const script = document.createElement('script');
    script.src = config.loaderUrl;
    await new Promise((resolve, reject) => {
      script.onload = resolve;
      script.onerror = () => reject(new Error('3D 场景加载器下载失败。'));
      document.head.appendChild(script);
    });
    instance = await createUnityInstance(document.getElementById('unity-canvas'), {
      ...config,
      devicePixelRatio: Math.min(window.devicePixelRatio || 1, 1.5),
      fullscreenElementID: 'observer-shell',
      errorHandler: message => { fail('3D 场景运行失败：' + message); return true; },
      showBanner: (message, type) => { if (type === 'error') fail('3D 场景运行失败：' + message); }
    }, value => { progress.value = value; });
    document.getElementById('fullscreen').addEventListener('click', () => instance.SetFullscreen(1));
    loadReplay();
    if (!match && ready) showPlayback({ ...readyData, state: 'loaded' });
  }
  window.addEventListener('unhandledrejection', event => fail('3D 回放运行失败：' + String(event.reason?.message || event.reason)));
  start().catch(error => fail(error.message));
})();
