(() => {
    const id = name => document.getElementById(name);
    const canvas = id('view-replay-canvas'), picker = id('view-replay-game');
    if (!canvas || !picker) return;
    const ctx = canvas.getContext('2d');
    const base = document.createElement('canvas');
    base.width = canvas.width; base.height = canvas.height;
    const seek = id('view-replay-seek'), play = id('view-replay-play'), status = id('view-replay-status');
    let data = null, timer = null, generation = 0;
    const speed = id('view-replay-speed');
    const load2d = id('view-replay-load'), open3d = id('own-replay-3d');
    const hint = () => open3d && !open3d.hidden
        ? '查看双方人物请打开 3D 回放（新标签页）；2D 简图只显示位置。'
        : '选择局次后加载 2D 简图，查看双方位置。';
    load2d.textContent = '加载 2D 简图';
    play.textContent = '播放 2D';
    speed?.setAttribute('aria-label', '2D 播放倍速');
    seek.setAttribute('aria-label', '2D 回放进度');
    status.textContent = hint();
    const start = () => {
        play.textContent = '暂停 2D';
        timer = setInterval(() => {
            if (seek.value === seek.max) { stop(); return; }
            seek.value = String(Number(seek.value) + 1); show();
        }, 1000 / Number(speed?.value || 1));
    };
    speed?.addEventListener('change', () => { if (timer !== null) { stop(); start(); } });
    const stop = () => { clearInterval(timer); timer = null; play.textContent = '播放 2D'; };
    function show() {
        const frame = data.frames[Number(seek.value)], scale = canvas.width / 96;
        ctx.drawImage(base, 0, 0);
        for (const [unit, side, x, y] of frame.units) {
            ctx.beginPath(); ctx.fillStyle = side === 0 ? '#ae2d24' : '#1b5697';
            ctx.arc((x + .5) * scale, (y + .5) * scale, 3.8, 0, Math.PI * 2); ctx.fill();
            ctx.font = '10px system-ui'; ctx.fillText(String(unit % 100 + 1), (x + 1.4) * scale, (y + .4) * scale);
        }
        const seconds = Math.floor(frame.tick / 10);
        const time = String(Math.floor(seconds / 60)).padStart(2, '0') + ':' + String(seconds % 60).padStart(2, '0');
        id('view-replay-clock').textContent = time + ' · 红 ' + frame.scores[0] / 2 + ' : ' + frame.scores[1] / 2 + ' 蓝';
    }
    function reset() {
        stop();
        data = null;
        play.disabled = seek.disabled = canvas.hidden = true;
        id('view-replay-clock').textContent = '';
    }
    async function load() {
        const own = ++generation;
        reset();
        status.textContent = '正在加载 2D 简图…';
        const match = id('match-detail').dataset.matchId;
        try {
            const response = await fetch('/api/matches/' + encodeURIComponent(match) + '/view-replay/' + picker.value,
                { credentials:'same-origin', cache:'no-store' });
            if (!response.ok) throw new Error();
            const value = await response.json();
            if (own !== generation) return;
            if (value.type !== 'tsr-view-replay-v1' || value.terrain?.length !== 96 || !value.frames?.length) throw new Error();
            data = value;
            const layer = base.getContext('2d'), scale = canvas.width / 96, colors = ['#e8eadb','#bbcbaf','#89b0b7','#d5c6a3'];
            for (let y = 0; y < 96; y++) for (let x = 0; x < 96; x++) {
                layer.fillStyle = colors[Number(value.terrain[y][x])] || colors[0];
                layer.fillRect(x * scale, y * scale, Math.ceil(scale), Math.ceil(scale));
            }
            seek.max = String(data.frames.length - 1); seek.value = '0';
            seek.disabled = false; play.disabled = data.frames.length < 2; canvas.hidden = false;
            show(); status.textContent = '2D 简图已载入。';
        } catch {
            if (own === generation) {
                reset();
                status.textContent = '2D 简图暂时不可用，请稍后重试。';
            }
        }
    }
    const set3dLink = () => {
        if (open3d) open3d.href = '/observer/index.html?view=own&match=' +
            encodeURIComponent(id('match-detail').dataset.matchId) + '&game=' + picker.value;
    };
    if (open3d) fetch('/observer/observer-config.json', { cache: 'no-store' })
        .then(response => response.ok ? response.json() : null)
        .then(conf => {
            if (conf?.ownReplaySupported !== true) return;
            const wasHint = status.textContent === hint();
            set3dLink();
            open3d.classList.replace('btn-outline-primary', 'btn-primary');
            open3d.setAttribute('aria-label', '打开 3D 回放，查看双方人物（新标签页）');
            open3d.hidden = false;
            load2d.classList.replace('btn-primary', 'btn-outline-primary');
            if (wasHint) status.textContent = hint();
        })
        .catch(() => {});
    picker.addEventListener('change', () => {
        set3dLink();
        const download = id('own-replay-download');
        if (download) download.href = '/api/matches/' + encodeURIComponent(id('match-detail').dataset.matchId)
            + '/own-replay/' + picker.value + '/download';
        ++generation;
        reset();
        status.textContent = hint();
    });
    load2d.addEventListener('click', load);
    seek.addEventListener('input', () => { if (data) show(); });
    play.addEventListener('click', () => {
        if (!data) return;
        if (timer !== null) { stop(); return; }
        if (seek.value === seek.max) { seek.value = '0'; show(); }
        start();
    });
})();