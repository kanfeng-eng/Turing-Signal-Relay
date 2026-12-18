(() => {
    'use strict';
    const $ = id => document.getElementById(id);
    const escapeHtml = value => String(value ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
    const idPath = value => encodeURIComponent(String(value ?? ''));
    const page = document.body.dataset.page;
    const isJudge = document.body.dataset.role === 'judge';
    const state = { teams: [], team: null, submissions: [], invitations: { incoming: [], outgoing: [] }, matches: [], schedule: [], battle: null, scheduleEdit: null, scheduleRequestKey: null };
    let csrfToken, noticeTimer, versionsTimer, matchTimer, selfTestRequest;
    const statuses = { queued:'等待评测', compiling:'正在编译', ready:'编译通过', running:'正在比赛', completed:'比赛完成', failed:'处理失败', disqualified:'成绩作废', pending:'等待回应', accepted:'已接受', declined:'已拒绝', cancelled:'已取消', expired:'已过期', approved:'复核通过' };
    const icon = name => `<svg aria-hidden="true"><use href="/images/relay-icons.svg#${name}"></use></svg>`;
    const chip = (status, submission = false) => `<span class="status-chip status-${Object.hasOwn(statuses, status) ? status : 'unknown'}">${escapeHtml(submission && status === 'queued' ? '等待编译' : statuses[status] || status || '未知状态')}</span>`;
    const kindLabel = value => value === 'self-test' ? '队内自测' : value === 'official-ai' ? '挑战官方 AI' : value === 'practice' ? '跨队练习' : '正式赛';
    const kind = value => `<span class="kind-chip kind-${value === 'official' ? 'official' : 'practice'}">${kindLabel(value)}</span>`;
    const submissionName = item => item.displayName || item.name || item.note || 'AI 版本';
    const versionName = item => [submissionName(item), item.version].filter(Boolean).join(' · ');
    const teamName = id => state.teams.find(t => t.id === id)?.name || String(id || '').slice(0, 8) || '未指定队伍';
    const shortId = id => String(id || '').slice(0, 8);
    const requestKey = () => Array.from(crypto.getRandomValues(new Uint8Array(16)), byte => byte.toString(16).padStart(2, '0')).join('');
    function time(value) {
        if (!value) return '待安排';
        const text = String(value), date = new Date(/(?:Z|[+-]\d\d:\d\d)$/i.test(text) ? text : text + 'Z');
        return Number.isNaN(date.getTime()) ? '时间暂不可用' : new Intl.DateTimeFormat('zh-CN', { timeZone:'Asia/Shanghai', month:'2-digit', day:'2-digit', hour:'2-digit', minute:'2-digit', hourCycle:'h23' }).format(date);
    }
    function errorBox(id, error) {
        const box = $(id);
        if (!box) { if (error) notify(error.message || String(error), true); return; }
        box.hidden = !error;
        box.textContent = error ? error.message || String(error) : '';
    }
    function notify(message, error = false) {
        const box = $('app-notice');
        box.textContent = message; box.classList.toggle('notice-error', error); box.hidden = false;
        clearTimeout(noticeTimer); noticeTimer = setTimeout(() => { box.hidden = true; }, error ? 7000 : 4000);
    }
    async function csrf() {
        if (csrfToken) return csrfToken;
        const response = await fetch('/api/csrf', { credentials:'same-origin', cache:'no-store', headers:{ Accept:'application/json' } });
        if (!response.ok) throw new Error(response.status === 401 ? '登录已过期，请重新登录。' : '无法获取操作凭据，请刷新页面后重试。');
        const result = await response.json();
        if (!result.token) throw new Error('操作凭据无效，请刷新页面。');
        return (csrfToken = result.token);
    }
    async function api(url, body) {
        const options = { credentials:'same-origin', cache:'no-store', headers:{ Accept:'application/json' } };
        if (body !== undefined) {
            options.method = 'POST'; options.headers['X-CSRF-TOKEN'] = await csrf();
            if (body instanceof FormData) options.body = body;
            else { options.headers['Content-Type'] = 'application/json'; options.body = JSON.stringify(body); }
        }
        let response;
        try { response = await fetch(url, options); }
        catch { throw new Error('网络连接中断，暂时无法确认操作结果。请保持当前页面并重试。'); }
        const text = await response.text();
        let result;
        try { result = text ? JSON.parse(text) : null; } catch { result = null; }
        if (!response.ok) throw new Error(result?.error || result?.detail || (response.status === 401 ? '登录已过期，请重新登录。' : response.status === 403 ? '当前账号无权进行此操作。' : response.status === 413 ? '文件超过平台上传限制，请检查参赛包。' : `请求未完成（HTTP ${response.status}），请刷新后重试。`));
        if (text && result === null) throw new Error('平台返回了无法识别的数据，请刷新后重试。');
        return result;
    }
    async function perform(button, work, errorId) {
        if (button?.disabled) return;
        if (button) { button.disabled = true; button.setAttribute('aria-busy', 'true'); }
        errorBox(errorId, null);
        try { await work(); } catch (error) { errorBox(errorId, error); }
        finally { if (button) { button.disabled = false; button.removeAttribute('aria-busy'); } }
    }
    function run(loader, errorId) { return loader().catch(error => errorBox(errorId, error)); }
    function options(items, label = versionName) {
        return '<option value="">请选择已编译版本</option>' + items.map(item => `<option value="${escapeHtml(item.id)}">${escapeHtml(label(item))}</option>`).join('');
    }
    function matchVersus(match) {
        let first = teamName(match.teamAId), second = match.kind === 'official-ai' ? match.roundName || '官方 AI' : teamName(match.teamBId);
        if (match.kind === 'self-test') {
            first = `版本 A：${match.teamAVersionLabel || '历史版本未记录'}`;
            second = `版本 B：${match.teamBVersionLabel || '历史版本未记录'}`;
        }
        return `${escapeHtml(first)} <span class="muted-text">vs</span> ${escapeHtml(second)}`;
    }
    function matchVersionDetails(match) {
        const av = match.teamAVersionLabel || '历史版本未记录', bv = match.teamBVersionLabel || '历史版本未记录';
        return `<small class="muted-text" data-match-versions>A：${escapeHtml(av)} · B：${escapeHtml(bv)}</small>`;
    }
    function matchItem(match) {
        return `<a class="match-item" href="/Results?id=${idPath(match.id)}"><span class="match-item-icon">${icon('swords')}</span><span class="match-item-content"><strong>${matchVersus(match)}</strong><small>${kindLabel(match.kind)} · ${time(match.createdUtc)}</small></span>${chip(match.status)}<span class="match-item-arrow" aria-hidden="true">↗</span></a>`;
    }
    async function refreshDashboard() {
        const retry = $('dashboard-retry');
        const recent = $('dashboard-matches');
        const submissionNote = $('stat-submissions');
        if (!retry || !recent || !submissionNote || retry.disabled) return;
        const recoverFocus = document.activeElement === retry;
        retry.disabled = true;
        errorBox('dashboard-error', null);
        recent.setAttribute('aria-busy', 'true');
        recent.innerHTML = '<p class="loading-copy">正在读取比赛记录…</p>';
        submissionNote.textContent = '正在读取提交记录';
        try {
            await loadDashboard();
            if (recoverFocus && (document.activeElement === retry || document.activeElement === document.body)) $('main-content')?.focus();
            retry.hidden = true;
        } catch (error) {
            errorBox('dashboard-error', error);
            recent.innerHTML = '<p class="empty-inline">暂时无法读取比赛记录，请重试。</p>';
            submissionNote.textContent = '暂时无法读取提交记录';
            retry.hidden = false;
        } finally {
            retry.disabled = false;
            recent.removeAttribute('aria-busy');
            if (recoverFocus && !retry.hidden && document.activeElement === document.body) retry.focus();
        }
    }
    async function loadDashboard() {
        const [submissions, matches, invitations, team, teams] = await Promise.all([api('/api/submissions'), api('/api/matches'), api('/api/invitations'), api('/api/team'), api('/api/teams')]);
        state.teams = teams; errorBox('dashboard-error', null);
        $('dashboard-team').textContent = team.team?.name || (isJudge ? '裁判工作台' : '尚未加入队伍');
        $('stat-ready').textContent = submissions.filter(s => s.status === 'ready' && !s.archivedUtc).length;
        $('stat-submissions').textContent = `最近 ${submissions.length} 份提交中`;
        $('stat-completed').textContent = matches.filter(m => m.status === 'completed').length;
        $('stat-invitations').textContent = invitations.incomingPendingCount;
        $('stat-queued').textContent = matches.filter(m => m.status === 'queued' || m.status === 'running').length;
        $('dashboard-matches').innerHTML = matches.length ? matches.slice(0, 5).map(matchItem).join('') : '<div class="empty-state">' + icon('swords') + '<h3>还没有比赛记录</h3><p>编译好首个 AI 版本后，前往对战大厅寻找对手。</p><a class="btn btn-outline-primary" href="/Lobby">前往对战大厅</a></div>';
    }
    let activityGeneration = 0;
    function setActivityTeams(teams) {
        const picker = $('activity-team');
        if (!picker) return;
        const prev = picker.value;
        picker.innerHTML = '<option value="">请选择队伍</option>' + teams.map(t =>
            `<option value="${escapeHtml(t.id)}">${escapeHtml(t.name)}</option>`).join('');
        if (teams.some(t => t.id === prev)) picker.value = prev;
    }
    async function renderActivity() {
        const panel = $('submission-activity');
        if (!panel?.open) return;
        const generation = ++activityGeneration, picker = $('activity-team');
        const info = $('activity-status'), grid = $('activity-grid');
        grid.textContent = '';
        if (picker && !picker.value) { info.textContent = '请选择一支队伍。'; return; }
        info.textContent = '正在读取提交次数…';
        try {
            const query = picker ? '?teamId=' + idPath(picker.value) : '';
            const result = await api('/api/submissions/activity-heatmap' + query);
            if (generation !== activityGeneration) return;
            const fz = result.freeze || {};
            const helpTip = fz.reason
                ? `${fz.reason}（当日 < ${fz.dailyThreshold ?? 2} 次覆霜；连续 ${fz.emptyRunThreshold ?? 3} 小时空窗覆霜；今日 ≥ ${fz.warmThawThreshold ?? 4} 次起每多 ${fz.warmThawStep ?? 2} 次融化前 ${fz.warmThawLookbackDays ?? 7} 天内 1 个冰封日）`
                : '';
            const hours = Array.from({length:24},(_,h)=>`<th scope="col">${String(h).padStart(2,'0')}</th>`).join('');
            const dates = result.days.map(d => {
                const rowFrozen = Boolean(d.frozen);
                const rowWarm = d.freezeState === 'warm-thawed';
                const rowClass = d.freezeState === 'frozen' ? 'hm-row-frozen' : d.freezeState === 'frosted' ? 'hm-row-frosted' : rowWarm ? 'hm-row-warm-thawed' : '';
                const dayBadge = '';
                const cells = d.counts.map((n,h) => {
                    const slotIce = Array.isArray(d.frozenHours) && d.frozenHours[h];
                    const baseHeat = n === 0 ? '' : n < 3 ? 'bg-blue-lt' : n < 7 ? 'bg-azure-lt' : 'bg-indigo-lt';
                    const cls = n === 0
                        ? (slotIce ? 'hm-slot-frozen' : '')
                        : (rowFrozen ? `${baseHeat} hm-slot-frosted-hit` : baseHeat);
                    const tip = n === 0
                        ? `${String(h).padStart(2,'0')} 时：0 次${slotIce ? ' · 覆霜' : ''}`
                        : `${String(h).padStart(2,'0')} 时：${n} 次${rowFrozen ? ' · 薄霜' : ''}`;
                    return `<td class="text-center ${cls}" title="${escapeHtml(tip)}">${n || '·'}</td>`;
                }).join('');
                return `<tr class="${rowClass}"><th scope="row">${escapeHtml(d.date)}${dayBadge}</th>${cells}</tr>`;
            }).join('');
            grid.innerHTML = `<table class="table table-sm table-vcenter text-nowrap"><caption>北京时间每小时提交数${helpTip ? ` <span class="hm-help-badge" tabindex="0" title="${escapeHtml(helpTip)}" aria-label="${escapeHtml(helpTip)}">?</span>` : ''}</caption><thead><tr><th scope="col">日期／时</th>${hours}</tr></thead><tbody>${dates}</tbody></table>`;
            info.textContent = `提交 ${result.total} 次，当前通过 ${result.ready} 次。`;
        } catch {
            if (generation === activityGeneration) info.textContent = '暂时无法读取热力图；请确认已加入队伍或刷新重试。';
        }
    }
    $('submission-activity')?.addEventListener('toggle', () => { if ($('submission-activity').open) void renderActivity(); else activityGeneration++; });
    $('activity-team')?.addEventListener('change', () => void renderActivity());
    $('refresh-activity')?.addEventListener('click', () => void renderActivity());
    async function loadVersions() {
        const [items, teams] = await Promise.all([api('/api/submissions'), isJudge ? api('/api/teams') : Promise.resolve([])]);
        state.submissions = items; if (isJudge) state.teams = teams; errorBox('versions-error', null);
        setActivityTeams(teams);
        $('versions-list').innerHTML = items.map(s => `<tr><td><div class="record-primary"><strong class="record-name">${escapeHtml(submissionName(s))}</strong>${s.version ? `<span class="version-tag">${escapeHtml(s.version)}</span>` : ''}</div><small class="record-secondary"><span class="record-id" title="${escapeHtml(s.id)}">${escapeHtml(shortId(s.id))}</span>${isJudge ? `<span>${escapeHtml(teamName(s.teamId))}</span>` : ''}</small>${s.note && s.note !== submissionName(s) ? `<small>${escapeHtml(s.note)}</small>` : ''}</td><td class="cell-date"><time datetime="${escapeHtml(s.createdUtc)}">${time(s.createdUtc)}</time></td><td>${s.archivedUtc ? '<span class="status-chip">已从选择列表移除</span>' : chip(s.status, true)}</td><td><details><summary>编译诊断</summary><pre class="diagnostic-output">${escapeHtml(s.diagnostic || '尚无编译诊断。')}</pre><small class="mono muted-text">源码 SHA256：${escapeHtml(s.sourceHash || '')}</small></details><a class="text-link" href="/api/submissions/${idPath(s.id)}/source">下载源码</a></td></tr>`).join('');
        $('versions-empty').hidden = items.length > 0;
        clearTimeout(versionsTimer);
        if (!document.hidden && items.some(s => s.status === 'queued' || s.status === 'compiling')) versionsTimer = setTimeout(() => run(loadVersions, 'versions-error'), 6000);
    }
    async function upload(form, button) {
        const data = new FormData(form), packaged = form.dataset.upload === 'package';
        const file = data.get(packaged ? 'package' : 'source');
        if (!(file instanceof File) || !file.size) throw new Error('请选择一个非空的参赛文件。');
        if (!packaged && file.name !== 'ai.cpp') throw new Error('兼容提交的文件必须命名为 ai.cpp。');
        if (packaged && !file.name.toLowerCase().endsWith('.zip')) throw new Error('请选择 ZIP 格式的 AI 参赛包。');
        if ($('upload-state')) $('upload-state').textContent = '正在上传并验证参赛文件…';
        let result;
        try {
            result = await api(packaged ? '/api/submission-packages' : '/api/submissions', data);
            if (!result?.id) throw new Error('平台未返回提交编号，请刷新版本列表确认。');
        } catch (error) {
            if ($('upload-state')) $('upload-state').textContent = '未确认提交结果，请先刷新版本列表，再决定是否重试。';
            throw error;
        }
        const label = result.name || result.displayName || 'AI 版本';
        const status = result.status === 'queued' ? '等待编译' : statuses[result.status] || result.status;
        const summary = label + ' 已提交 · ' + status + ' · 编号 ' + shortId(result.id);
        if ($('upload-state')) $('upload-state').textContent = summary;
        form.reset();
        notify('参赛版本已提交，可在列表查看编译进度。');
        try { await loadVersions(); }
        catch {
            if ($('upload-state')) $('upload-state').textContent = summary + '。列表暂未刷新，请稍后刷新，无需重新上传。';
        }
    }
    function teamContext() { return isJudge && state.team?.team ? { teamId: state.team.team.id } : {}; }
    function memberInvitations(items, incoming) {
        return items.length ? items.map(item => `<div class="member-invitation"><div><strong>${escapeHtml(incoming ? item.teamName : item.username)}</strong><small>${incoming ? '来自 ' + escapeHtml(item.inviterUsername || '队伍管理员') : '成员邀请'} · ${time(item.createdUtc)} · ${statuses[item.status] || escapeHtml(item.status)}</small></div><div class="button-group">${item.canRespond ? `<button class="btn btn-sm btn-primary" data-action="member-accept" data-id="${escapeHtml(item.id)}">接受邀请</button><button class="btn btn-sm btn-outline-secondary" data-action="member-decline" data-id="${escapeHtml(item.id)}">拒绝</button>` : ''}${item.canCancel ? `<button class="text-button" data-action="member-cancel" data-id="${escapeHtml(item.id)}">撤回邀请</button>` : ''}</div></div>`).join('') : `<p class="empty-inline">${incoming ? '还没有收到成员邀请。' : '暂无已发出的成员邀请。'}</p>`;
    }
    async function loadTeam() {
        let selected = new URLSearchParams(location.search).get('teamId') || '';
        if (isJudge) {
            state.teams = await api('/api/teams');
            if (!selected && state.teams.length) selected = state.teams[0].id;
            $('judge-team-select').innerHTML = '<option value="">请选择队伍</option>' + state.teams.map(t => `<option value="${escapeHtml(t.id)}">${escapeHtml(t.name)}</option>`).join('');
            $('judge-team-select').value = selected;
        }
        const info = await api('/api/team' + (isJudge && selected ? '?teamId=' + idPath(selected) : ''));
        state.team = info; errorBox('team-error', null);
        if ($('create-team-section')) $('create-team-section').hidden = Boolean(info.team);
        $('member-incoming').innerHTML = memberInvitations(info.incomingInvitations, true);
        if (!info.team) {
            $('team-content').innerHTML = '<section class="card"><div class="empty-state">' + icon('team') + '<h3>还没有队伍资料</h3><p>' + (isJudge ? '暂时没有队伍。选手可注册并创建队伍。' : '请让现有队伍的队长邀请你，再在下方接受邀请。') + '</p></div></section>'; return;
        }
        const t = info.team, manage = info.isCaptain || info.isJudge;
        $('team-content').innerHTML = `<div class="team-overview"><section class="card"><div class="card-body"><div class="team-identity"><span class="team-emblem" aria-hidden="true">${escapeHtml(t.name.slice(0,1))}</span><div><h2>${escapeHtml(t.name)}</h2><p class="mono">队伍编号 ${escapeHtml(shortId(t.id))} ${t.disqualified ? '· 参赛资格已取消' : ''}</p></div></div><div class="team-meta"><div>队长<strong>${escapeHtml(t.captainUsername || '暂未指定')}</strong></div><div>成员<strong>${info.members.length} 人</strong></div><div>我的权限<strong>${info.isJudge ? '裁判管理' : info.isCaptain ? '队长' : '队员'}</strong></div></div>${manage ? `<form id="team-rename-form" class="team-rename"><label class="form-label" for="team-name">队伍名称</label><div class="button-group"><input id="team-name" name="name" class="form-control" maxlength="80" required value="${escapeHtml(t.name)}"><button class="btn btn-outline-primary" type="submit">保存名称</button></div></form>` : '<p class="form-hint team-rename">队伍资料和成员邀请由队长管理。</p>'}</div></section><section class="card"><div class="card-body"><div class="icon-tile">${icon('team')}</div><h2>成员与权限</h2><p class="muted-text">全队共享 AI 版本与比赛记录，队员均可自测和约战。队长负责成员管理，也可转让队长权限。</p>${manage ? '<form id="member-invite-form"><label for="invite-username" class="form-label">邀请已注册的选手</label><input id="invite-username" name="username" class="form-control" maxlength="64" required placeholder="输入对方用户名"><button class="btn btn-outline-primary mt-3" type="submit">发送成员邀请</button></form>' : ''}</div></section></div><section class="card"><div class="card-header"><h2 class="card-title">队伍成员</h2><span class="muted-text">${info.members.length} 人</span></div><div class="table-responsive"><table class="table table-vcenter relay-table"><thead><tr><th>成员</th><th>身份</th><th>操作</th></tr></thead><tbody>${info.members.map(member => `<tr><td><strong>${escapeHtml(member.username)}</strong>${member.username === document.body.dataset.user ? '<small>当前账号</small>' : ''}</td><td>${member.isCaptain ? '<span class="kind-chip">队长</span>' : '队员'}</td><td><div class="team-member-actions">${manage && !member.isCaptain ? `<button class="text-button" data-action="transfer-captain" data-id="${escapeHtml(member.id)}" data-name="${escapeHtml(member.username)}">设为队长</button>` : ''}${!member.isCaptain && (manage || member.username === document.body.dataset.user) ? `<button class="text-button" data-action="remove-member" data-id="${escapeHtml(member.id)}" data-name="${escapeHtml(member.username)}">${member.username === document.body.dataset.user ? '退出队伍' : '移出队伍'}</button>` : '<span class="muted-text">—</span>'}</div></td></tr>`).join('')}</tbody></table></div></section>${manage ? '<section class="card"><div class="card-header"><h2 class="card-title">已发出的成员邀请</h2></div><div class="card-body">' + memberInvitations(info.outgoingInvitations, false) + '</div></section>' : ''}`;
    }
    let hiddenLegacy = new Set(), showHiddenLegacy = false;
    function ownReady() { return state.teams.find(t => t.id === state.team?.team?.id)?.readySubmissions || []; }
    function ownChoices(keep = []) {
        return ownReady().filter(item => showHiddenLegacy || !hiddenLegacy.has(item.id) || keep.includes(item.id));
    }
    function hasHiddenChoices() { return ownReady().some(item => hiddenLegacy.has(item.id)); }
    function setOwnOptions(select, label) {
        const previous = select.value;
        const list = ownChoices([previous]);
        select.innerHTML = options(list, label);
        if (list.some(item => item.id === previous)) select.value = previous;
    }
    function renderLegacyControls() {
        $('legacy-version-filter').hidden = !hasHiddenChoices();
        $('battle-hidden-legacy-label').hidden = Boolean(state.battle?.requiredId) || !hasHiddenChoices();
        $('show-hidden-legacy').checked = $('battle-show-hidden-legacy').checked = showHiddenLegacy;
    }
    async function setShowHiddenLegacy(value) {
        showHiddenLegacy = value;
        renderLegacyControls();
        renderSelfTest();
        if ($('battle-dialog').open) renderBattleChoices();
        await renderOfficialChallenge();
    }
    function battleInvitations(items, incoming) {
        return items.length ? items.map(item => `<article class="invitation-item"><div class="invitation-top"><strong>${escapeHtml(incoming ? item.fromTeamName : item.toTeamName)}</strong>${chip(item.status)}</div><p>${incoming ? '对方版本' : '我方版本'}：${escapeHtml([item.fromDisplayName || 'AI 版本',item.fromVersion].filter(Boolean).join(' · '))}${Number.isInteger(item.requestedSeed) ? `<br>锁定原场种子：${item.requestedSeed}（同种子复测）` : ''}<br>${time(item.createdUtc)} 发出 · ${time(item.expiresUtc)} 到期</p><div class="button-group">${item.canRespond ? `<button class="btn btn-primary" data-action="battle-accept" data-id="${escapeHtml(item.id)}">选择版本并接受</button><button class="btn btn-outline-secondary" data-action="battle-decline" data-id="${escapeHtml(item.id)}">拒绝约战</button>` : ''}${item.canCancel ? `<button class="btn btn-outline-secondary" data-action="battle-cancel" data-id="${escapeHtml(item.id)}">撤回邀请</button>` : ''}${item.matchId ? `<a class="text-link" href="/Results?id=${idPath(item.matchId)}">查看练习赛 →</a>` : ''}</div></article>`).join('') : '<p class="empty-inline">' + (incoming ? '暂时没有收到约战，先向对手发出邀请。' : '发出邀请后，可在这里跟进对方回应。') + '</p>';
    }
    function invitationTeamQuota() {
        const { pendingInvitationCount: count, pendingInvitationLimit: limit } = state.invitations;
        return Number.isSafeInteger(count) && count >= 0 && Number.isSafeInteger(limit) && limit > 0
            ? { count, limit, full: count >= limit } : null;
    }
    const invitationCapMessage = '本队待回应邀请已满。撤回有效发信、处理来信，或等邀请过期后再发送。';
    function renderInvitationQuota() {
        const panel = $('invitation-team-quota');
        if (!panel) return;
        panel.hidden = isJudge || !state.team?.team?.id;
        if (panel.hidden) return;
        const quota = invitationTeamQuota();
        $('invitation-quota-count').textContent = quota ? quota.count + ' / ' + quota.limit : '暂未显示';
        $('invitation-quota-help').textContent = quota?.full ? invitationCapMessage
            : quota ? '只计本队有效的待回应来信和发信。撤回、拒绝、接受或过期后不再占用。'
            : '提交时由平台核对名额，不以个人信箱的历史行计数。';
    }
    function renderTeams() {
        const query = ($('team-search').value || '').trim().toLocaleLowerCase();
        const filtered = state.teams.filter(t => t.name.toLocaleLowerCase().includes(query));
        const myId = state.team?.team?.id, ready = ownReady().length > 0, inviteFull = invitationTeamQuota()?.full === true;
        $('lobby-teams').innerHTML = filtered.length ? filtered.map(t => {
            const own = t.id === myId;
            const canInvite = state.invitations.canPractice && ready && t.memberCount > 0 && !inviteFull;
            const action = own ? '<a href="/Team" class="btn btn-outline-primary">查看我的队伍</a>'
                : `<button class="btn btn-outline-primary" data-action="battle-create" data-id="${escapeHtml(t.id)}" aria-describedby="invitation-quota-help" ${canInvite ? '' : 'disabled'}>${t.memberCount ? '发起约战' : '对方暂无成员'}</button>`;
            return `<article class="team-card ${own ? 'own-team-card' : ''}"><div class="team-card-top"><span class="team-emblem" aria-hidden="true">${escapeHtml(t.name.slice(0,1))}</span><div><h3>${escapeHtml(t.name)}</h3><small>${own ? '我的队伍' : '队长 ' + escapeHtml(t.captainUsername || '尚未指定')}</small></div></div><div class="team-facts"><span>${t.memberCount} 名成员</span><span>${t.readySubmissions.length} 个可用版本</span></div>${action}</article>`;
        }).join('') : '<p class="empty-inline">没有找到匹配的参赛队伍。</p>';
    }
    function renderSelfTest() {
        const { canPractice, canQueuePractice, activePracticeMatchId, activePracticeMatchCount, practiceQueueLimit } = state.invitations;
        const ready = ownReady(), preferred = ownChoices([$('self-test-first').value, $('self-test-second').value]);
        const available = canQueuePractice && preferred.length >= 2;
        $('self-test-form').hidden = !available;
        $('self-test-status').hidden = available && !activePracticeMatchId;
        $('self-test-upload').hidden = !canQueuePractice || ready.length >= 2;
        $('self-test-active').hidden = !canPractice || !activePracticeMatchId;
        if (activePracticeMatchId) $('self-test-active').href = '/Results?id=' + idPath(activePracticeMatchId);
        if (!canPractice) {
            $('self-test-note').textContent = isJudge ? '加入参赛队伍的选手可发起队内自测。' : state.team?.team?.disqualified ? '本队参赛资格已取消，请联系裁判。' : '加入队伍后可以开始自测。';
        } else if (activePracticeMatchId) {
            $('self-test-note').textContent = `本队练习：${activePracticeMatchCount}/${practiceQueueLimit} 场等待评测或正在比赛。${canQueuePractice ? '还有可用名额。' : '当前名额已满。'}`;
        } else {
            $('self-test-note').textContent = ready.length >= 2 && preferred.length < 2
                ? '可见版本不足两个。可勾选「显示我隐藏的版本」后自测。'
                : `本队已编译 ${ready.length} 个版本，自测需要两个不同的版本。`;
        }
        if (!available) return;
        for (const id of ['self-test-first', 'self-test-second']) {
            setOwnOptions($(id), item => `${versionName(item)} · ${shortId(item.id)}`);
        }
    }
    let officialChallengeKey = null;
    async function renderOfficialChallenge() {
        if (!$('official-ai-card')) return;
        const status = $('official-ai-status'), form = $('official-ai-form');
        form.hidden = true;
        errorBox('official-ai-error', null);
        const ownSelect = $('official-ai-own');
        const ready = ownChoices([ownSelect.value]);
        if (!state.invitations.canPractice) { status.textContent = '加入具备参赛资格的队伍后可挑战。'; return; }
        if (!state.invitations.canQueuePractice) { status.textContent = '本队等待评测和正在比赛的练习名额已满。'; return; }
        if (!ready.length) { status.textContent = hasHiddenChoices() ? '可勾选「显示我隐藏的版本」。' : '请先上传并编译通过一个本队版本。'; return; }
        try {
            const roster = await api('/api/official-ai');
            if (!roster.length) { status.textContent = '暂无可用的官方 AI。'; return; }
            // Read current preference again after the roster request resolves.
            setOwnOptions(ownSelect);
            if (!ownChoices([ownSelect.value]).length) { status.textContent = '可勾选「显示我隐藏的版本」。'; return; }
            const opponentSelect = $('official-ai-opponent'), previous = opponentSelect.value;
            opponentSelect.innerHTML = options(roster);
            if (roster.some(x => x.id === previous)) opponentSelect.value = previous;
            status.textContent = '请选择双方版本。';
            form.hidden = false;
        } catch { status.textContent = '暂时无法读取官方 AI，可刷新大厅重试。'; }
    }
    async function submitOfficialChallenge() {
        const ownSubmissionId = $('official-ai-own').value, opponentId = $('official-ai-opponent').value;
        if (!ownSubmissionId || !opponentId) throw new Error('请选择双方版本。');
        const key = ownSubmissionId + ':' + opponentId;
        if (officialChallengeKey?.selection !== key) officialChallengeKey = { selection:key, id:requestKey() };
        const result = await api('/api/official-ai/challenges', {ownSubmissionId, opponentId, requestKey:officialChallengeKey.id});
        if (!result?.id) throw new Error('暂不能确认挑战结果，请刷新后查看。');
        location.href = '/Results?id=' + idPath(result.id);
    }
    const inboxUrl = new URL(location.href);
    const inboxPage = key => Math.min(2147483647, Math.max(1, parseInt(inboxUrl.searchParams.get(key), 10) || 1));
    let incomingPage = inboxPage('incomingPage'), playedPage = inboxPage('playedPage');
    let inboxPlayedSelected = inboxUrl.searchParams.get('inboxTab') === 'played';
    const inboxPanel = $('lobby-inbox');
    if (inboxPanel && inboxUrl.searchParams.get('inboxOpen') === '1') inboxPanel.open = true;
    function keepInboxPosition() {
        if (!inboxPanel) return;
        for (const [key, value] of Object.entries({incomingPage, playedPage,
            inboxTab: inboxPlayedSelected ? 'played' : 'received', inboxOpen: inboxPanel.open ? '1' : '0'}))
            inboxUrl.searchParams.set(key, String(value));
        history.replaceState(history.state, '', inboxUrl);
    }
    inboxPanel?.addEventListener('toggle', keepInboxPosition);
    function renderInboxPager(id, key, page, pages) {
        const el = $(id);
        el.hidden = pages <= 1;
        el.innerHTML = `<button type="button" class="btn btn-sm btn-outline-secondary" data-inbox-key="${key}" data-inbox-page="${page - 1}" ${page <= 1 ? 'disabled' : ''}>上一页</button>
            <span aria-live="polite"> 第 ${page}／${pages} 页 </span>
            <button type="button" class="btn btn-sm btn-outline-secondary" data-inbox-key="${key}" data-inbox-page="${page + 1}" ${page >= pages ? 'disabled' : ''}>下一页</button>`;
    }
    function renderLobbyInbox() {
        if (!state.invitations) return;
        const allowed = !isJudge && Boolean(state.team?.team?.id);
        const inbox = state.invitations;
        $('lobby-inbox-tabs').hidden = !allowed;
        const played = allowed && inboxPlayedSelected;
        $('inbox-invitations').hidden = played;
        $('inbox-played').hidden = !played;
        $('inbox-invitations-tab').setAttribute('aria-pressed', String(!played));
        $('inbox-played-tab').setAttribute('aria-pressed', String(played));
        const current = $('inbox-current-match');
        const activeId = inbox.activePracticeMatchId;
        current.hidden = !allowed || !activeId;
        current.innerHTML = activeId && allowed ? `本队当前对战（${inbox.activePracticeMatchCount}/${inbox.practiceQueueLimit}）：${chip(inbox.activePracticeMatchStatus)} <a class="text-link" href="/Results?id=${idPath(activeId)}">查看状态 →</a>` : '';
        renderInboxPager('inbox-incoming-pages', 'incoming', inbox.incomingPage, inbox.incomingPages);
        renderInboxPager('inbox-played-pages', 'played', inbox.playedPage, inbox.playedPages);
        if (!played) return;
        const items = inbox.played;
        $('inbox-played-list').innerHTML = items.length ? items.map(m => `<article class="invitation-item"><div class="invitation-top"><strong>${matchVersus(m)}</strong>${chip(m.status)}</div><p>${kind(m.kind)} · ${time(m.createdUtc)}</p>${matchVersionDetails(m)}<a href="/Results?id=${idPath(m.id)}" class="text-link">查看成绩和回放 →</a></article>`).join('')
            : '<p class="empty-inline">暂无归属于此账号的已结束对战。</p>';
    }
    $('inbox-invitations-tab')?.addEventListener('click', () => { inboxPlayedSelected = false; keepInboxPosition(); renderLobbyInbox(); });
    $('inbox-played-tab')?.addEventListener('click', () => { inboxPlayedSelected = true; keepInboxPosition(); renderLobbyInbox(); });

    let inboxChangingPage = false;
    inboxPanel?.addEventListener('click', async event => {
        const button = event.target.closest('button[data-inbox-page]');
        if (!button || button.disabled || inboxChangingPage) return;
        inboxChangingPage = true;
        const before = [incomingPage, playedPage];
        if (button.dataset.inboxKey === 'incoming') incomingPage = Number(button.dataset.inboxPage);
        else playedPage = Number(button.dataset.inboxPage);
        try { await loadLobby(); keepInboxPosition(); }
        catch (error) { [incomingPage, playedPage] = before; errorBox('lobby-error', error); }
        finally { inboxChangingPage = false; }
    });
    let lobbyGeneration = 0;
    async function loadLobby() {
        const generation = ++lobbyGeneration;
        const query = new URLSearchParams({incomingPage: String(incomingPage), playedPage: String(playedPage)});
        let data;
        try {
            data = await Promise.all([
                api('/api/teams'), api('/api/team'), api('/api/invitations?' + query),
                isJudge ? [] : api('/api/me/hidden-legacy-versions').catch(() => [])
            ]);
        } catch (error) {
            if (lobbyGeneration !== generation) return;
            state.invitations = { ...state.invitations, pendingInvitationCount: undefined, pendingInvitationLimit: undefined };
            renderInvitationQuota();
            renderTeams();
            throw error;
        }
        if (lobbyGeneration !== generation) return;
        const [teams, team, invitations, hidden] = data;
        hiddenLegacy = new Set(Array.isArray(hidden) ? hidden : []);
        incomingPage = invitations.incomingPage;
        playedPage = invitations.playedPage;
        Object.assign(state, { teams, team, invitations }); errorBox('lobby-error', null);
        renderLegacyControls();
        if ($('battle-dialog').open) renderBattleChoices();
        $('incoming-count').textContent = invitations.incomingPendingCount;
        $('battle-incoming').innerHTML = battleInvitations(invitations.incoming, true); $('battle-outgoing').innerHTML = battleInvitations(invitations.outgoing, false);
        $('inbox-legacy').hidden = !(invitations.legacyIncoming.length || invitations.legacyOutgoing.length);
        $('battle-legacy-incoming').innerHTML = battleInvitations(invitations.legacyIncoming, true);
        $('battle-legacy-outgoing').innerHTML = battleInvitations(invitations.legacyOutgoing, false);
        const note = $('lobby-role-note');
        note.hidden = invitations.canPractice && ownReady().length > 0;
        note.textContent = isJudge ? '裁判可在正式赛程安排比赛。' : team.team?.disqualified ? '本队参赛资格已取消，请联系裁判。'
            : team.team ? '先提交并编译一个本队版本，再发起约战。' : '加入队伍后可发起或回应约战。';
        renderSelfTest();
        renderLobbyInbox();
        renderInvitationQuota();
        renderTeams();
        await renderOfficialChallenge();
    }
    function renderBattleChoices() {
        const select = $('battle-submission'), required = state.battle?.requiredId;
        if (!required) { setOwnOptions(select); return; }
        const original = ownReady().filter(item => item.id === required);
        select.innerHTML = options(original);
        select.value = original[0]?.id || '';
    }
    function openBattle(mode, id) {
        if (mode === 'create' && invitationTeamQuota()?.full) throw new Error(invitationCapMessage);
        if (!state.invitations.canPractice) throw new Error('加入具备参赛资格的队伍后可发起或接受约战。');
        const ready = ownReady();
        if (!ready.length) throw new Error('本队尚无编译通过的 AI，请先到 AI 版本页提交并等待编译。');
        const invite = mode === 'accept'
            ? [...state.invitations.incoming, ...state.invitations.legacyIncoming].find(i => i.id === id) : null;
        const requiredId = invite?.requiredOwnSubmissionId;
        state.battle = { mode, id, requiredId };
        const target = mode === 'accept' ? invite?.fromTeamName : teamName(id);
        $('battle-mode').textContent = mode === 'accept' ? '接受约战' : '发起约战';
        $('battle-title').textContent = `与 ${target} 的练习赛`;
        $('battle-description').textContent = mode === 'accept' ? '确认本队版本后，平台将锁定双方版本并自动安排双局练习。' : '发送邀请即确认我方版本。对方成员选定版本并接受后，比赛自动排队。';
        $('battle-submission').value = '';
        renderLegacyControls();
        renderBattleChoices();
        if (requiredId) $('battle-description').textContent = '这是原版本重赛邀请，只能用指定的本队历史版本接受。';
        $('battle-submit').textContent = mode === 'accept' ? '确认版本并接受' : '发送约战邀请';
        errorBox('battle-dialog-error', null); $('battle-dialog').showModal();
    }
    function renderSchedule() {
        const mine = $('schedule-filter').value === 'mine', myId = state.team?.team?.id;
        const items = state.schedule.filter(s => !mine || s.teamAId === myId || s.teamBId === myId);
        $('schedule-list').innerHTML = items.map(s => {
            const canView = isJudge || s.teamAId === myId || s.teamBId === myId;
            return `<tr><td><strong>${time(s.scheduledUtc)}</strong><small>北京时间</small></td><td><strong>${escapeHtml(s.eventName || '正式比赛')}</strong><small>${escapeHtml(s.roundName || '未指定轮次')}</small></td><td>${escapeHtml(s.teamAName)} <span class="muted-text">vs</span> ${escapeHtml(s.teamBName)}<small class="mono muted-text">种子 ${escapeHtml(s.seed)}</small></td><td>${chip(s.status)}</td><td><div class="button-group">${canView ? `<a class="text-link" href="/Results?id=${idPath(s.id)}">查看比赛</a>` : '<span class="muted-text">赛程已公布</span>'}${s.canManage && s.status === 'queued' ? `<button class="text-button" data-action="edit-schedule" data-id="${escapeHtml(s.id)}">调整时间</button><button class="text-button" data-action="cancel-schedule" data-id="${escapeHtml(s.id)}">取消</button>` : ''}</div></td></tr>`;
        }).join('');
        $('schedule-empty').hidden = items.length > 0;
    }
    async function loadSchedule() {
        const [schedule, team, teams] = await Promise.all([api('/api/schedule'), api('/api/team'), isJudge ? api('/api/teams') : Promise.resolve([])]);
        Object.assign(state, { schedule, team }); if (isJudge) state.teams = teams; errorBox('schedule-error', null);
        renderSchedule();
        if ($('schedule-form') && !state.scheduleEdit) {
            const ready = teams.flatMap(t => t.readySubmissions.map(s => ({ ...s, teamName:t.name })));
            const html = options(ready, s => `${s.teamName} · ${versionName(s)}`);
            $('schedule-first').innerHTML = html; $('schedule-second').innerHTML = html;
        }
    }
    function resetSchedule() {
        state.scheduleEdit = null; state.scheduleRequestKey = null; $('schedule-form').reset();
        for (const id of ['schedule-first','schedule-second','schedule-seed']) $(id).disabled = false;
        $('schedule-editor-title').textContent = '安排正式比赛'; $('schedule-save').textContent = '创建正式赛程'; errorBox('schedule-form-error', null);
    }
    function editSchedule(id) {
        const item = state.schedule.find(s => s.id === id);
        if (!item?.canManage || item.status !== 'queued') throw new Error('只有未执行的正式赛程可以调整。');
        state.scheduleEdit = item;
        $('event-name').value = item.eventName || ''; $('round-name').value = item.roundName || '';
        for (const [field,value] of [['schedule-first',item.firstSubmissionId],['schedule-second',item.secondSubmissionId]]) {
            const select = $(field);
            if (![...select.options].some(o => o.value === value)) select.add(new Option(`已锁定版本 ${shortId(value)}`,value));
            select.value = value; select.disabled = true;
        }
        $('schedule-seed').value = item.seed; $('schedule-seed').disabled = true;
        const date = new Date(item.scheduledUtc), local = new Date(date.getTime() - date.getTimezoneOffset() * 60000);
        $('schedule-time').value = local.toISOString().slice(0,16);
        $('schedule-editor-title').textContent = '调整正式赛程（版本与种子已锁定）'; $('schedule-save').textContent = '保存赛程调整';
        errorBox('schedule-form-error', null); $('schedule-editor').scrollIntoView({ block:'start', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth' });
    }
    async function saveSchedule() {
        const date = new Date($('schedule-time').value);
        if (Number.isNaN(date.getTime())) throw new Error('请选择有效的开赛时间。');
        const old = state.scheduleEdit;
        const payload = { firstSubmissionId:old?.firstSubmissionId || $('schedule-first').value, secondSubmissionId:old?.secondSubmissionId || $('schedule-second').value, seed:old?.seed ?? Number($('schedule-seed').value), scheduledUtc:date.toISOString(), eventName:$('event-name').value.trim(), roundName:$('round-name').value.trim() };
        if (!old) {
            state.scheduleRequestKey ??= requestKey();
            payload.requestKey = state.scheduleRequestKey;
        }
        if (payload.firstSubmissionId === payload.secondSubmissionId) throw new Error('请选择两支不同队伍的参赛版本。');
        await api('/api/schedule' + (old ? '/' + idPath(old.id) : ''), payload);
        resetSchedule(); await loadSchedule(); notify(old ? '正式赛程已调整，双方版本与种子保持锁定。' : '正式赛程已创建。');
    }
    function renderMatches() {
        const filter = $('match-filter').value, items = state.matches.filter(m => filter === 'all' || (m.kind || 'official') === filter);
        $('matches-list').innerHTML = items.map(m => `<tr><td><strong>${matchVersus(m)}</strong>${matchVersionDetails(m)}<small class="mono muted-text">${escapeHtml(shortId(m.id))}</small></td><td>${kind(m.kind)}<small>${escapeHtml([m.eventName,m.roundName].filter(Boolean).join(' · '))}</small></td><td>${chip(m.status)}</td><td>${time(m.createdUtc)}<small>北京时间</small></td><td><a href="/Results?id=${idPath(m.id)}" class="text-link">查看比赛 →</a></td></tr>`).join('');
        $('matches-empty').hidden = items.length > 0;
    }
    async function loadMatches() {
        const [matches, teams] = await Promise.all([api('/api/matches'), api('/api/teams')]);
        Object.assign(state, { matches, teams }); errorBox('matches-error', null); renderMatches();
    }
    let rematchKey;
    async function rematchOriginal() {
        if (!confirm('用原 AI 版本再赛？跨队练习会发出新的站内约战邀请。')) return;
        const match = $('match-detail')?.dataset.matchId;
        if (!match) return;
        if (rematchKey?.match !== match) rematchKey = { match, key:requestKey() };
        const result = await api('/api/matches/' + idPath(match) + '/rematch', {requestKey:rematchKey.key});
        if (result.matchId) { location.assign('/Results?id=' + idPath(result.matchId)); return; }
        if (result.invitationId) { location.assign('/Lobby?inboxOpen=1'); return; }
        throw new Error('尚未确认原版本重赛结果。');
    }
    const matchDetail = $('match-detail');
    let matchStatus = matchDetail?.dataset.matchStatus;
    let pendingMatchRefresh, logRequest;
    const matchIsActive = () => ['queued','running'].includes(matchStatus);
    function clearMatchTimer() { clearTimeout(matchTimer); matchTimer = undefined; }
    function loadMatch() {
        if (pendingMatchRefresh) return pendingMatchRefresh;
        clearMatchTimer();
        pendingMatchRefresh = (async () => {
            const result = await api('/api/matches/' + idPath(matchDetail.dataset.matchId)), match = result.match;
            const previousStatus = matchStatus;
            matchStatus = match.status;
            errorBox('match-error', null);
            $('match-kind').textContent = kindLabel(match.kind);
            $('match-status').outerHTML = chip(match.status).replace('class="', 'id="match-status" class="');
            if ($('match-diagnostic')) $('match-diagnostic').textContent = match.diagnostic || '等待比赛产物生成。';
            if (match.status === 'completed' && previousStatus !== 'completed') location.reload();
        })().finally(() => {
            pendingMatchRefresh = undefined;
            if (!document.hidden && matchIsActive()) matchTimer = setTimeout(() => run(loadMatch, 'match-error'), 10000);
        });
        return pendingMatchRefresh;
    }
    function resetLogSelection() {
        logRequest?.abort();
        $('match-logs').textContent = '所选日志尚未读取。';
        const download = $('own-log-download');
        if (download) download.href = '/api/matches/' + idPath(matchDetail.dataset.matchId) + '/logs/' + $('log-game').value + '/download';
    }
    $('log-game')?.addEventListener('change', resetLogSelection);
    $('log-side')?.addEventListener('change', resetLogSelection);
    async function loadLogs() {
        const game = Number($('log-game').value), output = $('match-logs');
        const selfTest = matchDetail.dataset.selfTest === 'true';
        const chosenSide = $('log-side');
        const selected = !isJudge && !selfTest ? 'own' : Number(chosenSide.value);
        const side = selfTest ? sideForTeam(game, selected) : selected;
        const controller = new AbortController();
        logRequest = controller;
        output.textContent = '正在读取所选日志…';
        try {
            const response = await fetch('/api/matches/' + idPath(matchDetail.dataset.matchId) + '/logs/' + game + '/' + side,
                { credentials:'same-origin', cache:'no-store', signal:controller.signal });
            if (!response.ok) throw new Error(response.status === 403 ? '当前账号无权读取该阵营日志。' : response.status === 404 ? '本局日志尚未生成或已不可用，请联系裁判。' : '日志读取失败，请稍后重试。');
            const text = await response.text();
            if (!controller.signal.aborted) output.textContent = text || '本局未产生标准错误输出。';
        } catch (error) {
            if (controller.signal.aborted) return;
            output.textContent = '所选日志读取失败。';
            throw error;
        } finally {
            if (logRequest === controller) logRequest = undefined;
        }
    }
    function sideForTeam(game, team) {
        return game === 3 ? (team === Number($('match-detail').dataset.decisiveAttackerTeam) ? 0 : 1) : team === 0 ? game - 1 : 2 - game;
    }
    function observerState(message, error = false) { const target = $('observer-state'); if (target) { target.textContent = message; target.classList.toggle('red-text',error); } }
    async function loadObserver() {
        const frame = $('observer-frame');
        if (!frame) return;
        const response = await fetch('/observer/index.html', { method:'HEAD', credentials:'same-origin', cache:'no-store' });
        if (!response.ok) throw new Error('浏览器观战组件暂未就绪。可以先下载本场回放，使用桌面客户端打开。');
        const game = $('observer-game').value;
        for (const id of ['observer-play','observer-pause','observer-timeline']) $(id).disabled = true;
        $('observer-time').textContent = '正在加载'; observerState(`正在加载第 ${game} 局 3D 回放…`);
        $('observer-placeholder').hidden = true; frame.hidden = false;
        frame.src = `/observer/index.html?match=${idPath($('match-detail').dataset.matchId)}&game=${game}`;
    }
    function observerCommand(command, tick) {
        const frame = $('observer-frame');
        if (!frame || frame.hidden) return;
        const payload = { type:'tsr-observer-command', command };
        if (tick !== undefined) payload.tick = tick;
        frame.contentWindow.postMessage(payload, location.origin);
    }
    function replayTime(ticks) { const seconds = Math.floor(ticks / 10); return `${String(Math.floor(seconds/60)).padStart(2,'0')}:${String(seconds%60).padStart(2,'0')}`; }
    window.addEventListener('message', event => {
        const frame = $('observer-frame');
        if (!frame || event.origin !== location.origin || event.source !== frame.contentWindow || event.data?.type !== 'tsr-observer') return;
        const data = event.data;
        if (data.state === 'error') observerState(data.message || '回放加载失败，请重新加载或下载桌面回放。',true);
        else if (data.state === 'ready') observerState('3D 播放器已就绪，正在读取比赛回放…');
        else if (data.state === 'loading') observerState(data.message || '正在重演比赛指令并生成回放…');
        else if (data.state === 'loaded') {
            observerState(`第 ${$('observer-game').value} 局回放已载入，可以暂停、拖动时间轴或选择单位。`);
            for (const id of ['observer-play','observer-pause','observer-timeline']) $(id).disabled = false;
        }
        if (Number.isFinite(data.durationTicks) && data.durationTicks > 0) $('observer-timeline').max = data.durationTicks;
        if (Number.isFinite(data.tick) && !$('observer-timeline').matches(':active')) $('observer-timeline').value = Math.max(0,Math.min(Number($('observer-timeline').max),data.tick));
        if (data.state === 'loaded' || Number.isFinite(data.tick)) $('observer-time').textContent = `${replayTime(Number($('observer-timeline').value))} / ${replayTime(Number($('observer-timeline').max))}`;
    });
    function initDeskSteps() {
        const rail = $('desk-steps');
        const controls = $('desk-scroll-controls');
        const previous = $('desk-scroll-prev');
        const next = $('desk-scroll-next');
        if (!rail || !controls || !previous || !next) return;
        const steps = [...rail.children];
        const reduceMotion = matchMedia('(prefers-reduced-motion: reduce)');
        const limit = () => Math.max(0, rail.scrollWidth - rail.clientWidth);
        function sync() {
            const end = limit();
            const x = rail.scrollLeft;
            if (end <= 1 && controls.contains(document.activeElement)) steps[0]?.querySelector('a')?.focus();
            controls.hidden = end <= 1;
            previous.setAttribute('aria-disabled', String(x <= 1));
            next.setAttribute('aria-disabled', String(x >= end - 1));
        }
        function move(direction) {
            const x = rail.scrollLeft;
            const end = limit();
            const start = rail.getBoundingClientRect().left;
            const leading = Number.parseFloat(getComputedStyle(rail).scrollPaddingInlineStart) || 0;
            const points = steps.map(item =>
                Math.min(end, Math.max(0, item.getBoundingClientRect().left - start + x - leading)));
            const target = direction > 0 ? points.find(value => value > x + 2) : points.reverse().find(value => value < x - 2);
            if (target === undefined) return;
            rail.scrollTo({ left: target, behavior: reduceMotion.matches ? 'instant' : 'smooth' });
        }
        previous.addEventListener('click', () => move(-1));
        next.addEventListener('click', () => move(1));
        rail.addEventListener('scroll', sync, { passive: true });
        new ResizeObserver(sync).observe(rail);
        sync();
    }
    const mobileNav = matchMedia('(max-width: 767px)');
    const navDrawer = $('main-sidebar');
    const navToggle = document.querySelector('[data-action="toggle-nav"]');
    const navBackdrop = document.querySelector('.sidebar-backdrop');
    const navWorkspace = document.querySelector('.relay-workspace');
    const navClose = navDrawer?.querySelector('button[data-action="dismiss-nav"]');
    function setNav(open, restoreFocus = false) {
        if (!navDrawer || !navToggle || !navBackdrop || !navWorkspace || !navClose) return;
        open = open && mobileNav.matches;
        document.body.classList.toggle('nav-open', open);
        navToggle.setAttribute('aria-expanded', String(open));
        navBackdrop.hidden = !open;
        navDrawer.inert = mobileNav.matches && !open;
        navWorkspace.inert = open;
        if (open) {
            navDrawer.setAttribute('role', 'dialog');
            navDrawer.setAttribute('aria-modal', 'true');
            navDrawer.setAttribute('aria-label', '比赛工作台导航');
            navClose.focus();
        } else {
            for (const name of ['role', 'aria-modal', 'aria-label']) navDrawer.removeAttribute(name);
            if (restoreFocus && mobileNav.matches) navToggle.focus();
        }
    }
    if (navDrawer) {
        setNav(false);
        mobileNav.addEventListener('change', () => {
            const focusWasInside = navDrawer.contains(document.activeElement);
            const closeHadFocus = document.activeElement === navClose;
            setNav(false, focusWasInside);
            if (!mobileNav.matches && closeHadFocus) navDrawer.querySelector('a')?.focus();
        });
    }
    document.addEventListener('click', event => {
        const button = event.target.closest('[data-action]');
        if (!button) return;
        const action = button.dataset.action, id = button.dataset.id;
        if (action === 'toggle-nav') { setNav(true); return; }
        if (action === 'close-nav' || action === 'dismiss-nav') { setNav(false, true); return; }
        if (action === 'refresh-dashboard') { refreshDashboard(); return; }
        if (action === 'close-dialog') { button.closest('dialog').close(); return; }
        if (action === 'review-submission') { $('ReviewSubmissionId').value = id; $('ReviewSubmissionId').focus(); $('ReviewSubmissionId').scrollIntoView({block:'center'}); return; }
        const actions = {
            'refresh-versions':() => loadVersions(), 'refresh-team':() => loadTeam(), 'refresh-lobby':() => loadLobby(), 'refresh-schedule':() => loadSchedule(), 'refresh-matches':() => loadMatches(), 'refresh-match':() => loadMatch(), 'rematch-original':() => rematchOriginal(),
            'member-accept':async () => { await api(`/api/team/member-invitations/${idPath(id)}/respond`,{accept:true}); await loadTeam(); notify('已接受成员邀请。'); },
            'member-decline':async () => { await api(`/api/team/member-invitations/${idPath(id)}/respond`,{accept:false}); await loadTeam(); notify('已拒绝成员邀请。'); },
            'member-cancel':async () => { await api(`/api/team/member-invitations/${idPath(id)}/cancel`,{}); await loadTeam(); notify('成员邀请已撤回。'); },
            'remove-member':async () => { if (!confirm(`确认将 ${button.dataset.name} 从本队移除？`)) return; await api(`/api/team/members/${idPath(id)}/remove`,teamContext()); await loadTeam(); notify('队伍成员已更新。'); },
            'transfer-captain':async () => { if (!confirm(`确认将队长权限转交给 ${button.dataset.name}？`)) return; await api('/api/team/captain',{userId:id,...teamContext()}); await loadTeam(); notify('队长已变更。'); },
            'battle-create':() => openBattle('create',id), 'battle-accept':() => openBattle('accept',id),
            'battle-decline':async () => { await api(`/api/invitations/${idPath(id)}/respond`,{accept:false}); await loadLobby(); notify('已拒绝本次约战。'); },
            'battle-cancel':async () => { await api(`/api/invitations/${idPath(id)}/cancel`,{}); await loadLobby(); notify('约战邀请已撤回。'); },
            'edit-schedule':() => editSchedule(id), 'reset-schedule':() => { resetSchedule(); return loadSchedule(); },
            'cancel-schedule':async () => { if (!confirm('确认取消这场尚未执行的正式比赛？')) return; await api(`/api/schedule/${idPath(id)}/cancel`,{}); if (state.scheduleEdit?.id === id) resetSchedule(); await loadSchedule(); notify('正式赛程已取消。'); },
            'load-logs':() => loadLogs(), 'load-observer':() => loadObserver(), 'observer-play':() => observerCommand('play'), 'observer-pause':() => observerCommand('pause'),
            'observer-fullscreen':async () => { if (document.fullscreenElement) await document.exitFullscreen(); else await $('observer-stage').requestFullscreen(); }
        };
        const errorId = page === '/History' ? 'versions-error' : page === '/Team' ? 'team-error' : page === '/Lobby' ? 'lobby-error' : page === '/Schedule' ? 'schedule-error' : $('match-detail') ? 'match-error' : 'matches-error';
        if (actions[action]) perform(button,actions[action],errorId);
    });
    document.addEventListener('submit', event => {
        const form = event.target, button = event.submitter || form.querySelector('button[type="submit"]');
        if (form.id === 'official-ai-form') { event.preventDefault(); perform(button,submitOfficialChallenge,'official-ai-error'); return; }
        if (form.matches('[data-upload]')) { event.preventDefault(); perform(button,() => upload(form,button),'versions-error'); }
        else if (form.id === 'team-rename-form') { event.preventDefault(); perform(button,async () => { await api('/api/team',{name:$('team-name').value.trim(),...teamContext()}); await loadTeam(); notify('队伍名称已更新。'); },'team-error'); }
        else if (form.id === 'member-invite-form') { event.preventDefault(); perform(button,async () => { await api('/api/team/member-invitations',{username:$('invite-username').value.trim(),...teamContext()}); await loadTeam(); notify('成员邀请已发送。'); },'team-error'); }
        else if (form.id === 'battle-form') {
            event.preventDefault(); perform(button,async () => {
                const battle = state.battle, submissionId = $('battle-submission').value;
                let result;
                if (battle.mode === 'accept') {
                    result = await api(`/api/invitations/${idPath(battle.id)}/respond`,{accept:true,submissionId});
                } else {
                    if (invitationTeamQuota()?.full) throw new Error(invitationCapMessage);
                    try { result = await api('/api/invitations',{targetTeamId:battle.id,submissionId}); }
                    catch (error) {
                        // A concurrent change can make our last read stale. Reconcile on every failure,
                        // including older deployments and changed or missing error text.
                        await loadLobby().catch(() => {});
                        if (invitationTeamQuota()?.full) throw new Error(invitationCapMessage);
                        if (/待回应|待答复/.test(error.message) && /最多|已满|上限/.test(error.message))
                            throw new Error('有一方队伍的待回应邀请已满，未发送。请刷新本队名额或稍后再试。');
                        throw error;
                    }
                }
                $('battle-dialog').close();
                if (result.matchId) { location.assign('/Results?id=' + idPath(result.matchId)); return; }
                await loadLobby(); notify('约战邀请已发送，等待对方回应。');
            },'battle-dialog-error');
        } else if (form.id === 'self-test-form') {
            event.preventDefault(); perform(button,async () => {
                const first = $('self-test-first').value, second = $('self-test-second').value;
                if (first === second) throw new Error('请选择两个不同的 AI 版本。');
                if (selfTestRequest?.firstSubmissionId !== first || selfTestRequest?.secondSubmissionId !== second)
                    selfTestRequest = { firstSubmissionId:first, secondSubmissionId:second, requestKey:requestKey() };
                const match = await api('/api/self-tests',selfTestRequest);
                location.assign('/Results?id=' + idPath(match.id));
            },'self-test-error');
        } else if (form.id === 'schedule-form') { event.preventDefault(); perform(button,saveSchedule,'schedule-form-error'); }
    });
    $('team-search')?.addEventListener('input',renderTeams);
    for (const id of ['show-hidden-legacy', 'battle-show-hidden-legacy'])
        $(id)?.addEventListener('change', event => run(() => setShowHiddenLegacy(event.target.checked),'lobby-error'));
    $('schedule-filter')?.addEventListener('change',renderSchedule);
    $('match-filter')?.addEventListener('change',renderMatches);
    $('judge-team-select')?.addEventListener('change',event => { const url = new URL(location.href); url.searchParams.set('teamId',event.target.value); history.replaceState(null,'',url); run(loadTeam,'team-error'); });
    $('observer-game')?.addEventListener('change',() => { if (!$('observer-frame').hidden) run(loadObserver,'match-error'); });
    $('observer-timeline')?.addEventListener('input',event => { $('observer-time').textContent = `${replayTime(Number(event.target.value))} / ${replayTime(Number(event.target.max))}`; });
    $('observer-timeline')?.addEventListener('change',event => { observerCommand('seek',Number(event.target.value)); observerState('正在跳转到所选时间…'); });
    document.addEventListener('keydown', event => {
        if (!document.body.classList.contains('nav-open')) return;
        if (event.key === 'Escape') {
            event.preventDefault();
            setNav(false, true);
        } else if (event.key === 'Tab') {
            const links = navDrawer.querySelectorAll('button, a[href]');
            const first = links[0], last = links[links.length - 1];
            if (!navDrawer.contains(document.activeElement) ||
                (event.shiftKey ? document.activeElement === first : document.activeElement === last)) {
                event.preventDefault();
                (event.shiftKey ? last : first)?.focus();
            }
        }
    });
    document.addEventListener('visibilitychange', () => {
        if (matchDetail) {
            if (document.hidden) clearMatchTimer();
            else if (matchIsActive()) run(loadMatch, 'match-error');
        }
        if (!document.hidden && page === '/History') run(loadVersions, 'versions-error');
    });
    const starters = { '/History':[loadVersions,'versions-error'], '/Team':[loadTeam,'team-error'], '/Lobby':[loadLobby,'lobby-error'], '/Schedule':[loadSchedule,'schedule-error'] };
    if (page === '/Index') { initDeskSteps(); refreshDashboard(); }
    else if (starters[page]) run(...starters[page]);
    else if (page === '/Results') run($('match-detail') ? loadMatch : loadMatches,$('match-detail') ? 'match-error' : 'matches-error');
})();
