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
  const autoplay = params.get('autoplay') === '1';
  const game = params.get('game') || '1';
  let instance = null;
  let ready = false;
  let readyData = null;
  let replay = null;
  let sent = false;
  let autoPlayed = false;

  const full = document.getElementById('fullscreen');
  const fullLabel = document.getElementById('fullscreen-label');
  const canvas = document.getElementById('unity-canvas');
  const feed = canvas.parentElement;
  const status = document.getElementById('mode-state');
  const sessionClock = document.getElementById('session-clock');
  const sessionProgress = document.getElementById('session-progress');
  const scopeLabel = document.getElementById('scope-label');
  scopeLabel.textContent = /^[123]$/.test(game) ? '第 ' + game + ' 局 · ' + (ownOnly ? '本方视图' : publicView ? '公开实况' : match ? '完整回放' : '演示') : '回放';
  const clock = tick => {
    if (!Number.isFinite(tick)) return '--:--';
    const seconds = Math.floor(Math.max(0, tick) / 10);
    return String(Math.floor(seconds / 60)).padStart(2, '0') + ':' + String(seconds % 60).padStart(2, '0');
  };

  let focusedFallback = false;
  let fullscreenPending = false;
  let focusReturn = null;
  const embedded = window.parent !== window;
  function syncFullscreen(restore = true) {
    const wasExpanded = shell.dataset.fullscreen !== 'off';
    const mode = document.fullscreenElement === shell ? 'native' : focusedFallback ? 'focus' : 'off';
    shell.dataset.fullscreen = mode;
    full.setAttribute('aria-pressed', String(mode !== 'off'));
    fullLabel.textContent = mode === 'off' ? '全屏' : mode === 'native' ? '退出全屏' : '退出放大';
    if (mode === 'off' && wasExpanded && restore) {
      const back = focusReturn?.isConnected ? focusReturn : full;
      back.focus({ preventScroll: true });
      focusReturn = null;
    }
    requestCanvasSize();
  }
  function setFocusMode(next) {
    if (focusedFallback === next) return;
    focusedFallback = next;
    if (embedded) window.parent.postMessage({ type: 'tsr-observer-focus', game: Number(game), expanded: next }, location.origin);
    syncFullscreen();
    if (next) full.focus({ preventScroll: true });
  }
  async function toggleFullscreen() {
    if (fullscreenPending) return;
    if (focusedFallback) { setFocusMode(false); return; }
    fullscreenPending = true;
    try {
      if (document.fullscreenElement === shell) {
        await document.exitFullscreen();
        return;
      }
      focusReturn = document.activeElement instanceof HTMLElement ? document.activeElement : full;
      if (typeof shell.requestFullscreen !== 'function' || document.fullscreenEnabled === false) {
        setFocusMode(true);
        return;
      }
      try { await shell.requestFullscreen(); full.focus({ preventScroll: true }); }
      catch { setFocusMode(true); }
    } finally { fullscreenPending = false; syncFullscreen(); }
  }
  full.addEventListener('click', () => void toggleFullscreen());
  document.addEventListener('fullscreenchange', () => syncFullscreen());
  document.addEventListener('keydown', event => {
    if (event.key === 'Escape' && document.fullscreenElement === shell) { void document.exitFullscreen().catch(() => undefined); return; }
    if (event.key === 'Escape' && focusedFallback) {
      event.preventDefault(); event.stopPropagation(); setFocusMode(false);
    }
  }, true);
  window.addEventListener('pagehide', () => { if (focusedFallback) setFocusMode(false); });

  // Size the actual WebGL drawing buffer, not just the CSS box. The explicit
  // cap bounds render-target pixels and memory on large displays.
  let scheduledResize = 0;
  let resolutionQuery = null;
  function resizeCanvas() {
    const cssWidth = feed.clientWidth;
    const cssHeight = feed.clientHeight;
    if (!cssWidth || !cssHeight) return;
    const scale = Math.min(3, (window.devicePixelRatio || 1) * (window.visualViewport?.scale || 1), 3840 / cssWidth, 2160 / cssHeight, Math.sqrt(4500000 / (cssWidth * cssHeight)));
    const width = Math.max(1, Math.floor(cssWidth * scale));
    const height = Math.max(1, Math.floor(cssHeight * scale));
    if (canvas.width !== width) canvas.width = width;
    if (canvas.height !== height) canvas.height = height;
    canvas.dataset.renderSize = width + '×' + height;
  }
  function requestCanvasSize() {
    if (scheduledResize) return;
    scheduledResize = requestAnimationFrame(() => { scheduledResize = 0; resizeCanvas(); });
  }
  function watchResolution() {
    resolutionQuery?.removeEventListener('change', watchResolution);
    resolutionQuery = matchMedia('(resolution: ' + (window.devicePixelRatio || 1) + 'dppx)');
    resolutionQuery.addEventListener('change', watchResolution, { once: true });
    requestCanvasSize();
  }
  if ('ResizeObserver' in window) new ResizeObserver(requestCanvasSize).observe(feed);
  window.addEventListener('resize', requestCanvasSize);
  window.visualViewport?.addEventListener('resize', requestCanvasSize);
  watchResolution();


  function notify(state, extra = {}) {
    shell.dataset.state = state === 'playback' ? 'loaded' : state;
    const labelText = state === 'error' ? '回放失败' : state === 'loaded' || state === 'playback'
      ? (extra.playing ? '播放中' : '已暂停') : '正在加载';
    if (status.textContent !== labelText) status.textContent = labelText;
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
    if (Number.isFinite(data.tick) && Number.isFinite(data.durationTicks)) {
      sessionClock.textContent = clock(data.tick) + ' / ' + clock(data.durationTicks);
      sessionProgress.max = Math.max(1, data.durationTicks);
      sessionProgress.value = Math.max(0, data.tick);
    }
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
      if (autoplay && !autoPlayed && instance && data.state === 'loaded' && !data.playing) {
        autoPlayed = true;
        try { instance.SendMessage('ObserverRoot', 'ReplayCommand', 'play'); } catch { /* ignore */ }
      }
    }
  });

  window.addEventListener('message', event => {
    if (event.origin !== location.origin || event.source !== window.parent) return;
    const data = event.data;
    if (!data || data.type !== 'tsr-observer-command') return;
    if (data.command === 'exit-focus') { if (focusedFallback) setFocusMode(false); return; }
    if (!instance || shell.dataset.state !== 'loaded') return;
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
    resizeCanvas();
    instance = await createUnityInstance(canvas, {
      ...config,
      matchWebGLToCanvasSize: false,
      errorHandler: message => { fail('3D 场景运行失败：' + message); return true; },
      showBanner: (message, type) => { if (type === 'error') fail('3D 场景运行失败：' + message); }
    }, value => { progress.value = value; });
    requestCanvasSize();
    loadReplay();
    if (!match && ready) showPlayback({ ...readyData, state: 'loaded' });
  }
  window.addEventListener('unhandledrejection', event => fail('3D 回放运行失败：' + String(event.reason?.message || event.reason)));
  start().catch(error => fail(error.message));
})();
