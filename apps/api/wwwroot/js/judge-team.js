(() => {
    const $ = id => document.getElementById(id);
    const selectEl = $('jt-select');
    if (!selectEl) return;

    const escapeHtml = value => String(value ?? '').replace(/[&<>"']/g, ch => ({
        '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
    }[ch]));
    const idPath = value => encodeURIComponent(String(value ?? ''));
    const shortId = id => String(id || '').slice(0, 8);

    const fmtTime = iso => {
        if (!iso) return '—';
        const d = new Date(iso);
        if (Number.isNaN(d.getTime())) return '—';
        const bj = new Date(d.getTime() + 8 * 3600 * 1000);
        const pad = n => String(n).padStart(2, '0');
        return `${pad(bj.getUTCMonth() + 1)}-${pad(bj.getUTCDate())} ${pad(bj.getUTCHours())}:${pad(bj.getUTCMinutes())}`;
    };

    const kindLabel = kind => ({
        'official': '正式赛',
        'official-ai': '官方试炼',
        'practice': '练习约战',
        'self-test': '队内自测'
    }[kind] || kind || '比赛');

    const statusLabel = status => ({
        'ready': '已就绪',
        'queued': '排队中',
        'compiling': '编译中',
        'running': '进行中',
        'completed': '已完成',
        'failed': '失败',
        'pending': '待回应',
        'accepted': '已接受',
        'declined': '已拒绝',
        'cancelled': '已取消',
        'expired': '已过期'
    }[status] || status || '—');

    const statusClass = status => {
        if (status === 'ready' || status === 'completed' || status === 'accepted' || status === 'approved') return 'status-chip status-ready';
        if (status === 'failed' || status === 'disqualified' || status === 'declined') return 'status-chip status-failed';
        return 'status-chip';
    };

    const outcomeChip = outcome => {
        if (outcome === 'win') return '<span class="status-chip status-ready">胜</span>';
        if (outcome === 'loss') return '<span class="status-chip status-failed">负</span>';
        if (outcome === 'draw') return '<span class="status-chip">平</span>';
        if (outcome === 'self') return '<span class="status-chip">自测</span>';
        if (outcome === 'failed') return '<span class="status-chip status-failed">失败</span>';
        return `<span class="status-chip">${escapeHtml(statusLabel(outcome))}</span>`;
    };

    let allTeams = [];
    let currentData = null;
    let currentTeamId = '';
    let loadGen = 0;

    async function fetchJson(url) {
        const res = await fetch(url, { credentials: 'same-origin', cache: 'no-store' });
        const text = await res.text();
        let data = null;
        try { data = text ? JSON.parse(text) : null; } catch { /* ignore */ }
        if (!res.ok) throw new Error(data?.error || `请求失败（HTTP ${res.status}）`);
        return data;
    }

    function setError(msg) {
        const box = $('jt-error');
        if (!box) return;
        if (!msg) { box.hidden = true; box.textContent = ''; }
        else { box.hidden = false; box.textContent = msg; }
    }

    function renderTeamOptions(filterText, keepValue) {
        const q = (filterText || '').trim().toLowerCase();
        const selected = keepValue ?? currentTeamId ?? selectEl.value;
        let filtered = allTeams.filter(t => !q ||
            t.name.toLowerCase().includes(q) ||
            t.id.toLowerCase().includes(q));
        if (selected && !filtered.some(t => t.id === selected)) {
            const cur = allTeams.find(t => t.id === selected);
            if (cur) filtered = [cur, ...filtered];
        }
        const opts = ['<option value="">请选择队伍（共 ' + filtered.length + ' 支）</option>'];
        for (const t of filtered) {
            const flags = [];
            if (t.isOfficial) flags.push('官方');
            if (t.disqualified) flags.push('已取消资格');
            flags.push(`${t.readyCount}可用/${t.submissionCount}提交`);
            flags.push(`${t.matchCount}场`);
            const label = `${t.name} [${flags.join(' · ')}]`;
            opts.push(`<option value="${escapeHtml(t.id)}"${t.id === selected ? ' selected' : ''}>${escapeHtml(label)}</option>`);
        }
        selectEl.innerHTML = opts.join('');
    }

    function renderSubmissions() {
        if (!currentData) return;
        const filter = $('jt-sub-filter').value;
        const rows = (currentData.submissions || []).filter(s => {
            if (filter === 'active-ready') return s.status === 'ready' && !s.archivedUtc;
            if (filter === 'failed') return s.status === 'failed';
            if (filter === 'archived') return Boolean(s.archivedUtc);
            if (filter === 'pending') return s.status === 'queued' || s.status === 'compiling';
            return true;
        });
        $('jt-subs-caption').textContent = `当前显示 ${rows.length} 条（该队累计提交 ${currentData.summary.totalSubmissions} 份，列表展示最近 200 份）。`;
        $('jt-subs-empty').hidden = rows.length > 0;
        $('jt-subs-list').innerHTML = rows.map(s => {
            const title = s.displayName || s.note || 'AI 版本';
            const verTag = s.version ? `<span class="version-tag">${escapeHtml(s.version)}</span>` : '';
            const noteLine = s.note && s.note !== title ? `<small>${escapeHtml(s.note)}</small>` : '';
            const stChip = s.archivedUtc
                ? '<span class="status-chip">已归档</span>'
                : `<span class="${statusClass(s.status)}">${escapeHtml(statusLabel(s.status))}</span>`;
            const revChip = s.latestReviewDecision
                ? ` <span class="${statusClass(s.latestReviewDecision)}">${s.latestReviewDecision === 'disqualified' ? '复核取消资格' : '复核通过'}</span>`
                : '';
            return `<tr>
                <td>
                    <div class="record-primary"><strong class="record-name">${escapeHtml(title)}</strong>${verTag}</div>
                    <small class="record-secondary"><span class="record-id mono" title="${escapeHtml(s.id)}">${escapeHtml(shortId(s.id))}</span>${s.compiler ? `<span>${escapeHtml(s.compiler)}</span>` : ''}</small>
                    ${noteLine}
                </td>
                <td>${escapeHtml(s.uploaderUsername || '—')}</td>
                <td class="cell-date">${escapeHtml(fmtTime(s.createdUtc))}</td>
                <td>${stChip}${revChip}</td>
                <td>
                    <div class="button-group">
                        <a class="text-link" href="/api/submissions/${idPath(s.id)}/source">下载源码</a>
                    </div>
                    <details class="jt-diag-details">
                        <summary>编译诊断 / Hash</summary>
                        <pre class="diagnostic-output">${escapeHtml(s.diagnostic || '尚无编译诊断。')}</pre>
                        <small class="mono muted-text">SHA256: ${escapeHtml(s.sourceHash || '—')}</small>
                    </details>
                </td>
            </tr>`;
        }).join('');
    }

    function renderMatches() {
        if (!currentData) return;
        const kind = $('jt-match-kind').value;
        const out = $('jt-match-outcome').value;
        const rows = (currentData.matches || []).filter(m => {
            if (kind !== 'all' && m.kind !== kind) return false;
            if (out !== 'all' && m.outcome !== out) return false;
            return true;
        });
        $('jt-matches-caption').textContent = `当前显示 ${rows.length} 场（该队累计参赛 ${currentData.summary.totalMatches} 场，列表展示最近 200 场）。`;
        $('jt-matches-empty').hidden = rows.length > 0;
        $('jt-matches-list').innerHTML = rows.map(m => {
            const eventExtra = [m.eventName, m.roundName].filter(Boolean).join(' · ');
            const oppHtml = m.isSelfTest
                ? '<span class="muted-text">队内自测</span>'
                : `<a class="text-link" href="/JudgeTeam?teamId=${idPath(m.opponentTeamId)}">${escapeHtml(m.opponentTeamName)}</a>`;
            const scoreLine = m.scoreText
                ? `<div class="jt-score-cell"><strong>${escapeHtml(m.scoreText)}</strong> <span class="mono ${m.netHalf > 0 ? 'jt-pos' : m.netHalf < 0 ? 'jt-neg' : 'muted-text'}">(${escapeHtml(m.netText)})</span></div>`
                : `<small class="muted-text">${escapeHtml(statusLabel(m.status))}</small>`;
            const faultBadge = m.faults > 0 ? ` <span class="status-chip status-failed">fault×${m.faults}</span>` : '';
            return `<tr>
                <td>
                    <span class="status-chip">${escapeHtml(kindLabel(m.kind))}</span>
                    ${eventExtra ? `<small class="jt-block-sub">${escapeHtml(eventExtra)}</small>` : ''}
                </td>
                <td>
                    <div>${oppHtml}</div>
                    <small class="muted-text">己方：${escapeHtml(m.ownVersionLabel)}</small>
                    <small class="muted-text jt-block-sub">对方：${escapeHtml(m.opponentVersionLabel)}</small>
                </td>
                <td>
                    <div>${outcomeChip(m.outcome)}${faultBadge}</div>
                    ${scoreLine}
                </td>
                <td class="cell-date">
                    <div>${escapeHtml(fmtTime(m.createdUtc))}</div>
                    <small class="mono muted-text">seed ${escapeHtml(m.seed)}</small>
                </td>
                <td><a class="text-link" href="/Results?id=${idPath(m.id)}">详情/回放 →</a></td>
            </tr>`;
        }).join('');
    }

    function renderActivity(activity) {
        const sumEl = $('jt-activity-summary');
        const gridEl = $('jt-activity-grid');
        if (!activity || !Array.isArray(activity.days)) {
            sumEl.textContent = '暂无提交活跃度数据。';
            gridEl.innerHTML = '';
            return;
        }
        const st = activity.stats || {};
        const fz = activity.freeze || {};
        const helpTip = fz.reason
            ? `${fz.reason}（当日 < ${fz.dailyThreshold ?? 2} 次覆霜；连续 ${fz.emptyRunThreshold ?? 3} 小时空窗覆霜；今日 ≥ ${fz.warmThawThreshold ?? 4} 次起每多 ${fz.warmThawStep ?? 2} 次融化前 ${fz.warmThawLookbackDays ?? 7} 天内 1 个冰封日）`
            : '';
        sumEl.innerHTML = `近 14 天提交 ${activity.total ?? 0} 次（通过 ${activity.ready ?? 0}），26 周累计 ${st.totalSubmissions ?? 0} 次，活跃 ${st.activeDays ?? 0} 天，最长连击 ${st.longestStreak ?? 0} 天，高峰时段 ${String(st.peakHour ?? 0).padStart(2, '0')}:00（${st.peakHourCount ?? 0} 次），深夜占比 ${st.lateNightPercent ?? 0}%` +
            (helpTip ? ` <span class="hm-help-badge" tabindex="0" title="${escapeHtml(helpTip)}" aria-label="${escapeHtml(helpTip)}">?</span>` : '');
        const hoursHead = Array.from({ length: 24 }, (_, h) => `<th scope="col">${String(h).padStart(2, '0')}</th>`).join('');
        const bodyRows = activity.days.map(day => {
            const rowFrozen = Boolean(day.frozen);
            const rowWarm = day.freezeState === 'warm-thawed';
            const rowClass = day.freezeState === 'frozen' ? 'hm-row-frozen' : day.freezeState === 'frosted' ? 'hm-row-frosted' : rowWarm ? 'hm-row-warm-thawed' : '';
            const dayBadge = '';
            const cells = (day.counts || []).map((c, h) => {
                const slotIce = Array.isArray(day.frozenHours) && day.frozenHours[h];
                if (c <= 0) {
                    const cls = slotIce ? 'jt-hm-cell hm-slot-frozen' : 'jt-hm-cell jt-hm-0';
                    const tip = `${day.date} ${String(h).padStart(2, '0')}:00 · 0 次${slotIce ? ' · 覆霜' : ''}`;
                    return `<td class="${cls}" title="${escapeHtml(tip)}"></td>`;
                }
                const lvl = c === 1 ? 1 : c <= 3 ? 2 : c <= 6 ? 3 : 4;
                const cls = `jt-hm-cell jt-hm-${lvl}${rowFrozen ? ' hm-slot-frosted-hit' : ''}`;
                const tip = `${day.date} ${String(h).padStart(2, '0')}:00 · ${c} 次${rowFrozen ? ' · 薄霜' : ''}`;
                return `<td class="${cls}" title="${escapeHtml(tip)}">${c}</td>`;
            }).join('');
            return `<tr class="${rowClass}"><th scope="row" class="mono">${escapeHtml(day.date.slice(5))}${dayBadge}</th>${cells}</tr>`;
        }).join('');
        gridEl.innerHTML = `<table class="table table-sm jt-heatmap"><thead><tr><th>日期</th>${hoursHead}</tr></thead><tbody>${bodyRows}</tbody></table>`;
    }

    function renderOverview(data) {
        currentData = data;
        const { team, members, memberInvitations, dossier, summary, officialTrials, reviews, matchInvitations, activity } = data;

        $('jt-team-name').textContent = team.name;
        const stEl = $('jt-team-status');
        stEl.className = team.disqualified ? 'status-chip status-failed' : 'status-chip status-ready';
        stEl.textContent = team.disqualified ? '已取消参赛资格' : '参赛资格正常';
        $('jt-team-official').hidden = !team.isOfficial;
        $('jt-team-meta').textContent = `队伍 ID：${team.id} · 队长：${team.captainUsername || '（未设置）'} · 成员数：${members.length}`;

        const manageLink = $('jt-manage-link');
        manageLink.href = `/Team?teamId=${idPath(team.id)}`;
        manageLink.hidden = false;

        const bk = summary.byKind || {};
        const pillSpecs = [
            ['正式赛', bk.official],
            ['官方试炼', bk.officialAi],
            ['练习约战', bk.practice],
            ['队内自测', bk.selfTest]
        ];
        $('jt-kind-pills').innerHTML = pillSpecs.map(([label, b]) => {
            if (!b) return '';
            const rec = label === '队内自测' ? `${b.completed}/${b.total} 场` : `${b.wins}W-${b.losses}L-${b.draws}D (${b.total}场)`;
            return `<span class="jt-kind-pill"><strong>${escapeHtml(label)}</strong> ${escapeHtml(rec)}</span>`;
        }).join('');

        // KPI cards
        $('jt-stat-ready').textContent = String(summary.activeReadySubmissions);
        $('jt-stat-subs').textContent = `总提交 ${summary.totalSubmissions} · 失败 ${summary.failedSubmissions} · 归档 ${summary.archivedSubmissions}`;
        const decided = summary.wins + summary.losses + summary.draws;
        const wr = decided > 0 ? Math.round((summary.wins * 1000) / decided) / 10 : 0;
        $('jt-stat-record').textContent = `${summary.wins}W / ${summary.losses}L / ${summary.draws}D`;
        $('jt-stat-matches').textContent = `已完成 ${summary.completedMatches}/${summary.totalMatches} 场（胜率 ${wr}%）· 队列 ${summary.queuedOrRunningMatches}`;

        const bossTrial = (officialTrials || []).find(t => /poeT/i.test(t.opponentName)) || (officialTrials || []).find(t => /poem/i.test(t.opponentName)) || (officialTrials || [])[0];
        if (bossTrial) {
            $('jt-stat-boss').textContent = bossTrial.bestNetText;
            $('jt-stat-boss-sub').textContent = `${bossTrial.opponentName} ${bossTrial.opponentVersion}（${bossTrial.wins}胜/${bossTrial.attempts}场）`;
        } else {
            $('jt-stat-boss').textContent = '暂无';
            $('jt-stat-boss-sub').textContent = '尚未挑战官方试炼';
        }

        $('jt-stat-members').textContent = `${members.length} 人 / ${summary.reviewCount} 条`;
        $('jt-stat-reviews').textContent = `复核通过 ${summary.approvedReviews} · 取消资格 ${summary.disqualifiedReviews}`;

        // Tab counters
        $('jt-tab-sub-count').textContent = String(summary.totalSubmissions);
        $('jt-tab-match-count').textContent = String(summary.totalMatches);
        $('jt-tab-audit-count').textContent = String((reviews || []).length + (matchInvitations || []).length);

        // Members
        $('jt-members-empty').hidden = members.length > 0;
        $('jt-members-list').innerHTML = members.map(m => `<tr>
            <td><strong>${escapeHtml(m.username)}</strong><small class="mono muted-text jt-block-sub">${escapeHtml(shortId(m.id))}</small></td>
            <td>${m.isCaptain ? '<span class="status-chip status-ready">队长</span>' : '<span class="status-chip">成员</span>'}</td>
            <td class="mono">${m.submissionCount}</td>
            <td class="mono">${m.readyCount}</td>
        </tr>`).join('');

        // Dossier
        if (!dossier || !dossier.hasRegistration) {
            $('jt-dossier-box').innerHTML = '<p class="muted-text">该队伍尚未填写赛后档案登记。</p>';
        } else {
            $('jt-dossier-box').innerHTML = `<dl class="jt-kv">
                <dt>登记状态</dt><dd>${dossier.isExpired ? '<span class="status-chip status-failed">已过期</span>' : '<span class="status-chip status-ready">有效</span>'}</dd>
                <dt>GitHub PR</dt><dd class="mono">${dossier.pr ? '#' + escapeHtml(dossier.pr) : '未填写'}</dd>
                <dt>脱敏邮箱</dt><dd class="mono">${escapeHtml(dossier.maskedEmail || '未同意收信/未填')}</dd>
                <dt>公示授权</dt><dd>${dossier.allowPublishedName ? '允许公示队名' : '不公示'} · ${dossier.allowEmailDelivery ? '允许发信' : '不发信'}</dd>
                <dt>更新 / 到期</dt><dd>${escapeHtml(fmtTime(dossier.updatedUtc))} / ${escapeHtml(fmtTime(dossier.expiresUtc))}</dd>
            </dl>`;
        }

        // Member invitations
        if (!memberInvitations || memberInvitations.length === 0) {
            $('jt-member-invs').innerHTML = '<p class="muted-text">暂无成员邀请记录。</p>';
        } else {
            $('jt-member-invs').innerHTML = memberInvitations.map(inv => `<div class="jt-mini-row">
                <span><strong>${escapeHtml(inv.username)}</strong> <small class="muted-text">由 ${escapeHtml(inv.inviterUsername)} 邀请 · ${escapeHtml(fmtTime(inv.createdUtc))}</small></span>
                <span class="${statusClass(inv.status)}">${escapeHtml(statusLabel(inv.status))}</span>
            </div>`).join('');
        }

        // Official trials
        $('jt-trials-empty').hidden = (officialTrials || []).length > 0;
        $('jt-trials-list').innerHTML = (officialTrials || []).map(t => `<tr>
            <td><strong>${escapeHtml(t.opponentName)}</strong> ${t.opponentVersion ? `<span class="version-tag">${escapeHtml(t.opponentVersion)}</span>` : ''}</td>
            <td class="mono">${t.attempts}</td>
            <td class="mono">${t.wins} / ${t.losses} / ${t.draws}</td>
            <td><strong>${escapeHtml(t.bestScoreText)}</strong> <span class="mono ${t.bestNetHalfPoints > 0 ? 'jt-pos' : t.bestNetHalfPoints < 0 ? 'jt-neg' : 'muted-text'}">(${escapeHtml(t.bestNetText)})</span></td>
            <td class="mono ${t.latestNetHalfPoints > 0 ? 'jt-pos' : t.latestNetHalfPoints < 0 ? 'jt-neg' : 'muted-text'}">${escapeHtml(t.latestNetText)}</td>
            <td>
                <a class="text-link" href="/Results?id=${idPath(t.bestMatchId)}">最佳局</a>
                ${t.latestMatchId && t.latestMatchId !== t.bestMatchId ? ` · <a class="text-link" href="/Results?id=${idPath(t.latestMatchId)}">最新局</a>` : ''}
            </td>
        </tr>`).join('');

        // Reviews
        $('jt-reviews-empty').hidden = (reviews || []).length > 0;
        $('jt-reviews-list').innerHTML = (reviews || []).map(r => `<tr>
            <td><strong>${escapeHtml(r.submissionLabel)}</strong><small class="mono muted-text jt-block-sub">${escapeHtml(shortId(r.submissionId))}</small></td>
            <td><span class="${statusClass(r.decision)}">${r.decision === 'disqualified' ? '取消资格' : '复核通过'}</span></td>
            <td>${escapeHtml(r.reason)}</td>
            <td class="cell-date"><div>${escapeHtml(r.judgeUsername)}</div><small class="muted-text">${escapeHtml(fmtTime(r.createdUtc))}</small></td>
        </tr>`).join('');

        // Match invitations
        $('jt-invs-empty').hidden = (matchInvitations || []).length > 0;
        $('jt-invs-list').innerHTML = (matchInvitations || []).map(inv => {
            const isOut = inv.direction === 'outgoing';
            const otherId = isOut ? inv.toTeamId : inv.fromTeamId;
            const otherName = isOut ? inv.toTeamName : inv.fromTeamName;
            return `<tr>
                <td><span class="status-chip">${isOut ? '发出' : '收到'}</span></td>
                <td>
                    <a class="text-link" href="/JudgeTeam?teamId=${idPath(otherId)}">${escapeHtml(otherName)}</a>
                    <small class="muted-text jt-block-sub">${escapeHtml(inv.fromVersionLabel)}${inv.toVersionLabel ? ' vs ' + escapeHtml(inv.toVersionLabel) : ''}</small>
                </td>
                <td><span class="${statusClass(inv.status)}">${escapeHtml(statusLabel(inv.status))}</span></td>
                <td class="cell-date">
                    <div>${escapeHtml(fmtTime(inv.createdUtc))}</div>
                    ${inv.matchId ? `<a class="text-link" href="/Results?id=${idPath(inv.matchId)}">查看比赛 →</a>` : ''}
                </td>
            </tr>`;
        }).join('');

        renderActivity(activity);
        renderSubmissions();
        renderMatches();
    }

    async function loadTeamOverview(teamId) {
        currentTeamId = teamId || '';
        const gen = ++loadGen;
        setError(null);
        const url = new URL(location.href);
        if (teamId) url.searchParams.set('teamId', teamId);
        else url.searchParams.delete('teamId');
        history.replaceState(null, '', url);

        if (!teamId) {
            $('jt-loading').hidden = true;
            $('jt-body').hidden = true;
            $('jt-empty').hidden = false;
            $('jt-manage-link').hidden = true;
            currentData = null;
            return;
        }
        $('jt-empty').hidden = true;
        $('jt-body').hidden = true;
        $('jt-loading').hidden = false;
        try {
            const data = await fetchJson(`/api/judge/teams/${idPath(teamId)}/overview`);
            if (gen !== loadGen) return;
            $('jt-loading').hidden = true;
            $('jt-body').hidden = false;
            renderOverview(data);
        } catch (err) {
            if (gen !== loadGen) return;
            $('jt-loading').hidden = true;
            $('jt-empty').hidden = false;
            setError(err.message || '加载队伍全景数据失败。');
        }
    }

    async function init() {
        setError(null);
        try {
            const res = await fetchJson('/api/judge/teams');
            allTeams = res.teams || [];
            const urlTeam = new URL(location.href).searchParams.get('teamId') || selectEl.dataset.initialTeam || '';
            const initial = allTeams.some(t => t.id === urlTeam) ? urlTeam : '';
            renderTeamOptions($('jt-search').value, initial);
            if (initial) {
                selectEl.value = initial;
                await loadTeamOverview(initial);
            }
        } catch (err) {
            setError(err.message || '无法加载队伍列表。');
        }
    }

    // Event wiring
    $('jt-search').addEventListener('input', () => {
        renderTeamOptions($('jt-search').value, selectEl.value);
    });
    selectEl.addEventListener('change', () => {
        void loadTeamOverview(selectEl.value);
    });
    $('jt-refresh').addEventListener('click', async () => {
        const current = currentTeamId || selectEl.value;
        await init();
        if (current && selectEl.value !== current) {
            selectEl.value = current;
            await loadTeamOverview(current);
        }
    });
    $('jt-sub-filter').addEventListener('change', renderSubmissions);
    $('jt-match-kind').addEventListener('change', renderMatches);
    $('jt-match-outcome').addEventListener('change', renderMatches);

    document.querySelectorAll('[data-jt-tab]').forEach(btn => {
        btn.addEventListener('click', () => {
            const target = btn.dataset.jtTab;
            document.querySelectorAll('[data-jt-tab]').forEach(b => b.setAttribute('aria-selected', String(b === btn)));
            document.querySelectorAll('[data-jt-panel]').forEach(p => { p.hidden = p.dataset.jtPanel !== target; });
        });
    });

    void init();
})();
