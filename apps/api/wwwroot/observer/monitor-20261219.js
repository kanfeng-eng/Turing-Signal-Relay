'use strict';
(() => {
  const shell = document.getElementById('observer-shell');
  const loading = document.getElementById('loading');
  const label = document.getElementById('loading-message');
  const progress = document.getElementById('loading-progress');
  const help = document.getElementById('loading-help');
  const params = new URLSearchParams(location.search);
  const match = params.get('match');
  const autoplay = params.get('autoplay') === '1';
  let autoPlayed = false;
  const view = params.get('view');
  const ownOnly = view === 'own';
  let simple = ownOnly || view === 'public';
  const game = params.get('game') || '1';
  const urlBorderless = params.get('stage') === '1';
  let stage = urlBorderless;
  // Standalone full-screen tab defaults directly to our upgraded 1:35 Pure Diorama unless ?classic=1
  let standaloneStage = !urlBorderless && params.get('classic') !== '1';
  if (urlBorderless) {
    shell.dataset.stage = '1';
    shell.dataset.chromeless = '1';
  } else {
    shell.dataset.standaloneStage = standaloneStage ? '1' : '0';
  }

  let instance = null;
  let ready = false;
  let readyData = null;
  let replay = null;
  let sent = false;
  const pendingCommands = [];

  const SHOT_NAMES = ['全局巡航', '河道架桥', '电波组网', '前线争夺', '双翼推进', '报文得分', '电磁压制', '物资投送', '总枢纽冲刺', '终场定格'];

  const full = document.getElementById('fullscreen');
  const fullLabel = document.getElementById('fullscreen-label');
  const canvas = document.getElementById('unity-canvas');
  const feed = canvas.parentElement;
  const status = document.getElementById('mode-state');
  const sessionClock = document.getElementById('session-clock');
  const sessionProgress = document.getElementById('session-progress');
  const sessionSeek = document.getElementById('session-seek');
  const footPlay = document.getElementById('foot-play');
  const stageToggle = document.getElementById('stage-toggle');
  const liveRedScore = document.getElementById('live-red-score');
  const liveBlueScore = document.getElementById('live-blue-score');
  const lensReadout = document.getElementById('lens-readout');
  const camButtons = Array.from(document.querySelectorAll('.cam-preset'));
  const speedButtons = Array.from(document.querySelectorAll('.speed-pill'));
  const chapterButtons = Array.from(document.querySelectorAll('.chapter-pill'));
  const scopeLabel = document.getElementById('scope-label');
  scopeLabel.textContent = /^[123]$/.test(game) ? '第 ' + game + ' 局 · ' + (ownOnly ? '本方视图' : simple ? '公开实况' : match ? '完整全视角' : '演示') : '回放';
  const quality = document.getElementById('quality');
  const director = document.getElementById('director');
  const fallback = document.getElementById('fallback');
  const radar = document.getElementById('radar');
  let finals = params.get('quality') === 'finals' || ((stage || standaloneStage) && params.get('quality') !== 'ordinary');
  let directing = !simple && (params.get('director') === '1' || ((stage || standaloneStage) && params.get('director') !== '0'));
  let lost = false, snapshot = null, controlsReady = false;
  let isPlayingNow = false;
  let activePreset = 'corridor';
  let currentSpeed = 1;

  function syncSpeedHighlight(val) {
    currentSpeed = val;
    for (const btn of speedButtons) {
      const sp = Number(btn.getAttribute('data-speed'));
      btn.classList.toggle('is-active', Math.abs(sp - val) < 0.05);
    }
  }

  function syncPresetHighlight(preset) {
    activePreset = preset;
    for (const btn of camButtons) {
      btn.classList.toggle('is-active', !directing && btn.getAttribute('data-preset') === preset);
    }
  }

  function applyStageMode() {
    const useStageInUnity = stage || standaloneStage;
    if (urlBorderless) {
      shell.dataset.stage = stage ? '1' : '0';
    } else {
      shell.dataset.standaloneStage = standaloneStage ? '1' : '0';
      if (stageToggle) {
        stageToggle.setAttribute('aria-pressed', String(standaloneStage));
        stageToggle.textContent = standaloneStage ? '纯净沙盘 · 开' : '原版详单面板';
      }
    }
    if (instance) {
      instance.SendMessage('ObserverRoot', 'PresentationCommand', useStageInUnity ? 'stage-on' : 'stage-off');
      requestCanvasSize();
    }
  }

  function applyMode(button) {
    const high = button === quality;
    const on = high ? finals : directing;
    button.setAttribute('aria-pressed', String(on));
    button.textContent = high ? (on ? '4K 超采' : '标准画质') : (on ? 'AI 导播 · 开' : 'AI 导播 · 关');
    if (instance) {
      instance.SendMessage('ObserverRoot', 'PresentationCommand',
        high ? (on ? 'finals' : 'ordinary') : (on ? 'director-on' : 'director-off'));
    }
    if (!high) syncPresetHighlight(activePreset);
    if (high) requestCanvasSize();
  }

  function enableControls() {
    if (!ready || !instance || controlsReady || lost) return;
    controlsReady = true;
    quality.disabled = false;
    director.disabled = simple;
    if (stageToggle) stageToggle.disabled = false;
    if (footPlay) footPlay.disabled = false;
    if (sessionSeek) sessionSeek.disabled = false;
    for (const btn of camButtons) btn.disabled = false;
    for (const btn of speedButtons) btn.disabled = false;
    for (const btn of chapterButtons) btn.disabled = false;
    if (simple) director.title = '精简视图仅提供全景和手动机位';
    applyStageMode();
    applyMode(quality);
    if (!simple) applyMode(director);
  }

  quality.addEventListener('click', () => { finals = !finals; applyMode(quality); });
  director.addEventListener('click', () => { directing = !directing; applyMode(director); });
  if (stageToggle) {
    stageToggle.addEventListener('click', () => {
      standaloneStage = !standaloneStage;
      if (standaloneStage && !finals) {
        finals = true;
        applyMode(quality);
      }
      applyStageMode();
    });
  }
  for (const btn of camButtons) {
    btn.addEventListener('click', () => {
      const preset = btn.getAttribute('data-preset');
      if (!instance || !preset) return;
      if (!simple && directing) {
        directing = false;
        applyMode(director);
      }
      syncPresetHighlight(preset);
      instance.SendMessage('ObserverRoot', 'PresentationCommand', 'camera-preset:' + preset);
    });
  }
  for (const btn of speedButtons) {
    btn.addEventListener('click', () => {
      const val = Number(btn.getAttribute('data-speed'));
      if (!instance || !Number.isFinite(val)) return;
      syncSpeedHighlight(val);
      instance.SendMessage('ObserverRoot', 'ReplayCommand', 'speed:' + val);
    });
  }
  for (const btn of chapterButtons) {
    btn.addEventListener('click', () => {
      const target = Number(btn.getAttribute('data-tick'));
      if (!instance || !Number.isFinite(target)) return;
      const maxDur = Number(shell.dataset.durationTicks || '9000');
      const clamped = Math.max(0, Math.min(maxDur, target));
      instance.SendMessage('ObserverRoot', 'ReplayCommand', (isPlayingNow ? 'seek-play:' : 'seek:') + clamped);
    });
  }
  if (footPlay) {
    footPlay.addEventListener('click', () => {
      if (!instance) return;
      autoPlayed = true;
      const curTick = Number(shell.dataset.tick || '0');
      const maxTick = Number(shell.dataset.durationTicks || '9000');
      if (!isPlayingNow && maxTick > 0 && curTick >= maxTick) {
        instance.SendMessage('ObserverRoot', 'ReplayCommand', 'seek-play:0');
      } else {
        instance.SendMessage('ObserverRoot', 'ReplayCommand', isPlayingNow ? 'pause' : 'play');
      }
    });
  }
  if (sessionSeek) {
    sessionSeek.addEventListener('input', () => {
      if (!instance) return;
      const target = Math.max(0, Math.round(Number(sessionSeek.value)));
      instance.SendMessage('ObserverRoot', 'ReplayCommand', (isPlayingNow ? 'seek-play:' : 'seek:') + target);
    });
  }

  function drawRadar() {
    if (!snapshot || radar.hidden) return;
    radar.width = canvas.width; radar.height = canvas.height;
    const ctx = radar.getContext('2d');
    const [w,h,red,blue] = snapshot.info;
    const unit = Math.min(radar.width / (w + 6), radar.height / (h + 16));
    const x = (radar.width - w * unit) / 2, y = (radar.height - h * unit) / 2 + unit * 3;
    ctx.fillStyle = '#203743'; ctx.fillRect(x, y, w*unit, h*unit);
    ctx.strokeStyle = '#496573';
    for (let i=0; i<=8; i++) {
      ctx.beginPath(); ctx.moveTo(x + w*unit*i/8,y); ctx.lineTo(x + w*unit*i/8,y+h*unit);
      ctx.moveTo(x,y + h*unit*i/8); ctx.lineTo(x+w*unit,y+h*unit*i/8); ctx.stroke();
    }
    ctx.textAlign='center'; ctx.fillStyle=(stage || standaloneStage) ? '#2a251d' : '#e6dfd3';
    ctx.font = 'bold ' + Math.max(12,unit*3.4) + 'px sans-serif';
    ctx.fillText('2D 战术快照 · ' + clock(snapshot.tick) + '    红 ' + red/2 + '   蓝 ' + blue/2,
      radar.width/2, y-unit*4, radar.width-12);
    for (const [side,kind,px,py] of snapshot.units) {
      const cx=x+px*unit/100, cy=y+(h-py/100)*unit;
      const r=unit*1.45;
      ctx.fillStyle=side===0?'#ff9272':'#81cef9';
      ctx.beginPath();
      if (side===0) ctx.arc(cx,cy,r,0,Math.PI*2);
      else ctx.rect(cx-r,cy-r,2*r,2*r);
      ctx.fill();
    }
  }
  canvas.addEventListener('webglcontextlost', event => {
    event.preventDefault();
    lost = true;
    quality.disabled = director.disabled = true;
    if (stageToggle) stageToggle.disabled = true;
    loading.hidden = false; progress.hidden = true;
    loading.querySelector('strong').textContent = '3D 图形上下文已丢失';
    label.textContent = snapshot ? '可查看丢失前最后一帧的可见单位与比分。' : '尚无可用的比赛快照。';
    help.textContent = '刷新页面可重新加载 3D 回放。';
    fallback.hidden = !snapshot;
    notify('error', { message: '3D 图形上下文已丢失' });
  });
  fallback.addEventListener('click', () => {
    if (!snapshot) return;
    loading.hidden = true; radar.hidden = false;
    shell.dataset.state = 'radar'; shell.dataset.playing = 'false';
    status.textContent = '2D 快照'; sessionClock.textContent = clock(snapshot.tick);
    drawRadar();
  });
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

  let scheduledResize = 0;
  let resolutionQuery = null;
  function resizeCanvas() {
    const cssWidth = feed.clientWidth;
    const cssHeight = feed.clientHeight;
    if (!cssWidth || !cssHeight) return;
    const scale = Math.min(3, (window.devicePixelRatio || 1) * (window.visualViewport?.scale || 1), 3840 / cssWidth, 2160 / cssHeight, Math.sqrt((finals ? 8294400 : 4500000) / (cssWidth * cssHeight)));
    const width = Math.max(1, Math.floor(cssWidth * scale));
    const height = Math.max(1, Math.floor(cssHeight * scale));
    if (canvas.width !== width) canvas.width = width;
    if (canvas.height !== height) canvas.height = height;
    canvas.dataset.renderSize = width + '×' + height;
    drawRadar();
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
    if (lost) return;
    loading.hidden = false;
    label.textContent = message;
    help.textContent = '请返回比赛结果页，确认登录状态后重新打开回放。';
    progress.hidden = true;
    notify('error', { message });
  }

  function dispatchCommand(data) {
    if (!instance) return false;
    if (data.command === 'play' || data.command === 'pause') {
      autoPlayed = true;
      instance.SendMessage('ObserverRoot', 'ReplayCommand', data.command);
      return true;
    }
    if ((data.command === 'seek' || data.command === 'seek-play') && Number.isSafeInteger(data.tick) && data.tick >= 0) {
      autoPlayed = true;
      const shouldPlay = data.command === 'seek-play' || Boolean(data.play);
      instance.SendMessage('ObserverRoot', 'ReplayCommand', (shouldPlay ? 'seek-play:' : 'seek:') + data.tick);
      return true;
    }
    if (data.command === 'speed' && Number.isFinite(data.value) && data.value >= 0.25 && data.value <= 4) {
      syncSpeedHighlight(Number(data.value));
      instance.SendMessage('ObserverRoot', 'ReplayCommand', 'speed:' + Number(data.value));
      return true;
    }
    if (data.command === 'director' && typeof data.enabled === 'boolean' && !simple) {
      directing = data.enabled;
      applyMode(director);
      return true;
    }
    if (data.command === 'stage' && typeof data.enabled === 'boolean') {
      stage = data.enabled;
      applyStageMode();
      if (stage) {
        finals = true;
        applyMode(quality);
      }
      return true;
    }
    if (data.command === 'quality' && typeof data.finals === 'boolean') {
      finals = data.finals;
      applyMode(quality);
      return true;
    }
    if (data.command === 'camera') {
      if (typeof data.preset === 'string' && /^[a-z-]+$/.test(data.preset)) {
        syncPresetHighlight(data.preset);
        instance.SendMessage('ObserverRoot', 'PresentationCommand', 'camera-preset:' + data.preset);
        return true;
      }
      if (Number.isFinite(data.zoom) && Number.isFinite(data.x) && Number.isFinite(data.y)) {
        const hold = Number.isFinite(data.hold) ? Math.max(0, data.hold) : 8;
        instance.SendMessage('ObserverRoot', 'PresentationCommand',
          'camera:' + data.zoom + ',' + data.x + ',' + data.y + ',' + hold);
        return true;
      }
    }
    return false;
  }

  function flushPendingCommands() {
    if (!instance || shell.dataset.state !== 'loaded' || pendingCommands.length === 0) return;
    while (pendingCommands.length > 0) {
      dispatchCommand(pendingCommands.shift());
    }
  }

  function loadReplay() {
    enableControls();
    if (!ready || !instance || !replay || sent || lost) return;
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
    isPlayingNow = Boolean(data.playing);
    if (footPlay) footPlay.textContent = isPlayingNow ? '⏸ 暂停' : '▶ 播放';
    shell.dataset.tick = String(data.tick);
    shell.dataset.durationTicks = String(data.durationTicks);
    shell.dataset.frames = String(data.frames);
    shell.dataset.playing = String(data.playing);
    if (Number.isFinite(data.tick) && Number.isFinite(data.durationTicks)) {
      sessionClock.textContent = clock(data.tick) + ' / ' + clock(data.durationTicks);
      const maxDur = Math.max(1, data.durationTicks);
      const curVal = Math.max(0, data.tick);
      sessionProgress.max = maxDur;
      sessionProgress.value = curVal;
      if (sessionSeek) {
        sessionSeek.max = String(maxDur);
        sessionSeek.value = String(curVal);
      }
    }
    notify(data.state, data);
  }

  window.addEventListener('tsr-unity-message', event => {
    if (lost) return;
    const data = event.detail;
    if (data.state === 'radar') {
      if (match && shell.dataset.frames !== String(data.frames)) return;
      const [info,...units] = data.message.split('|').map(row => row.split(',').map(Number));
      snapshot = { tick:data.tick, info, units };
      if (liveRedScore && Number.isFinite(info[2])) liveRedScore.textContent = String(info[2] / 2);
      if (liveBlueScore && Number.isFinite(info[3])) liveBlueScore.textContent = String(info[3] / 2);
      shell.dataset.viewport = info.slice(4,7).join('x');
      shell.dataset.tier = String(info[7]);
      shell.dataset.finals = String(info[8]);
      shell.dataset.lod = String(info[9]);
      shell.dataset.director = String(info[10]);
      if (info.length >= 18) {
        shell.dataset.zoom = String(info[11]);
        shell.dataset.pitch = String(info[14]);
        shell.dataset.shot = String(info[15]);
        if (urlBorderless || !standaloneStage) {
          shell.dataset.stage = String(info[16]);
        }
        shell.dataset.speed = String(info[17]);
        if (lensReadout) {
          const zStr = (info[11] / 100).toFixed(2) + '×';
          const pStr = Math.round(info[14] / 10) + '°';
          const sName = info[10] === 1 ? ('AI 导播：' + (SHOT_NAMES[info[15]] || '巡航')) : '手动机位';
          lensReadout.textContent = sName + ' · ' + zStr + ' · ' + pStr;
        }
      }
      quality.title = ['原生分辨率','降低渲染比例','关闭柔和投影','简化模型'][info[7]];
      if (embedded) {
        window.parent.postMessage({
          type: 'tsr-observer-radar',
          game: Number(game),
          tick: data.tick,
          durationTicks: data.durationTicks,
          info,
          units
        }, location.origin);
      }
      return;
    }
    if (data.state === 'ready') {
      ready = true;
      readyData = data;
      notify('ready');
      loadReplay();
      if (!match && instance) {
        showPlayback({ ...data, state: 'loaded' });
        flushPendingCommands();
      }
    } else if (data.state === 'error') fail(data.message);
    else if (data.state === 'loaded' || data.state === 'playback') {
      showPlayback(data);
      if (data.state === 'loaded') {
        applyStageMode();
        if (!simple && directing) applyMode(director);
        else if (standaloneStage && instance) {
          instance.SendMessage('ObserverRoot', 'PresentationCommand', 'camera-preset:corridor');
        }
        flushPendingCommands();
      }
      if (autoplay && !autoPlayed && instance && data.state === 'loaded' && !data.playing) {
        autoPlayed = true;
        instance.SendMessage('ObserverRoot', 'ReplayCommand', 'play');
      }
    }
  });

  window.addEventListener('message', event => {
    if (lost || event.origin !== location.origin || event.source !== window.parent) return;
    const data = event.data;
    if (!data || data.type !== 'tsr-observer-command') return;
    if (data.command === 'exit-focus') { if (focusedFallback) setFocusMode(false); return; }
    if (!instance || shell.dataset.state !== 'loaded') {
      if (pendingCommands.length < 32) pendingCommands.push(data);
      return;
    }
    dispatchCommand(data);
  });

  async function fetchReplayWithFallback(matchId) {
    const base = '/api/matches/' + encodeURIComponent(matchId);
    const primary = view === 'public' ? '/public-replay/' + game : ownOnly ? '/view-replay/' + game : '/artifacts/replay-' + game;
    const opts = { credentials: 'same-origin', redirect: 'error', headers: { Accept: 'application/json' } };
    let res = await fetch(base + primary, opts);
    if (res.status === 404 && !simple) {
      const fallbackRes = await fetch(base + '/public-replay/' + game, opts);
      if (fallbackRes.ok) {
        simple = true;
        directing = false;
        return fallbackRes;
      }
    }
    return res;
  }

  async function start() {
    if (view !== null && !simple && view !== 'full') throw new Error('不支持此回放视角。');
    if (game !== '1' && game !== '2' && game !== '3') throw new Error('局次必须为 1、2 或攻防决胜 3。');
    if (match !== null) {
      if (!match || match.length > 160 || /[\x00-\x1f/\\]/.test(match)) throw new Error('比赛编号无效。');
      label.textContent = '正在读取第 ' + game + ' 局比赛回放…';
      const response = await fetchReplayWithFallback(match);
      if (response.status === 401) throw new Error('登录已过期，请重新登录后打开回放。');
      if (response.status === 403) throw new Error('当前账号没有观看这场比赛的权限。');
      if (response.status === 404) throw new Error('回放尚未生成，或当前账号无权查看该比赛。');
      if (!response.ok) throw new Error('回放暂时不可用（HTTP ' + response.status + '）。');
      if (!(response.headers.get('Content-Type') || '').includes('application/json')) throw new Error('服务器未返回有效回放，请先确认登录状态。');
      replay = await response.text();
      const header = JSON.parse(replay);
      if (simple ? (header.type !== 'tsr-view-replay-v1' || ![0,1].includes(header.ownSide)) : (header.type !== 'relay-replay' && header.type !== 'observer-recording')) throw new Error('服务器返回了不支持的回放格式。');
    }
    label.textContent = '正在下载并启动 3D 观战场景…';
    const configResponse = await fetch('observer-config.json', { credentials: 'same-origin' });
    if (!configResponse.ok) throw new Error('3D 场景配置加载失败。');
    const config = await configResponse.json();
    if (simple && config.ownReplaySupported !== true) throw new Error('本队 3D 回放资源尚未更新。');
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
    if (!match && ready) {
      showPlayback({ ...dataSafe(readyData), state: 'loaded' });
      flushPendingCommands();
    }
  }
  function dataSafe(d) {
    return d || { tick: 0, durationTicks: 300, frames: 301, playing: false };
  }
  window.addEventListener('unhandledrejection', event => fail('3D 回放运行失败：' + String(event.reason?.message || event.reason)));
  start().catch(error => fail(error.message));
})();