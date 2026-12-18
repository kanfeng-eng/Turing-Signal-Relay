import { useMemo, useState } from 'react'
import { Link } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { validId } from './api'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { apiGet } from './r4-modules-api'
import type { JudgeTeamListItem, JudgeTeamOverview } from './r4-modules-api'
import { ActivityHeatmap } from './heatmap'
import { Button, Empty, ErrorNotice, Heading, Icon, Panel, Pending, Status, formatTime, kindName } from './ui'
import './r4-modules.css'

type TabKey = 'overview' | 'submissions' | 'matches' | 'audit'

const INV_STATUS: Record<string, string> = {
  pending: '待回应',
  accepted: '已接受',
  declined: '已拒绝',
  cancelled: '已取消',
  expired: '已过期',
}

function outcomeTag(outcome: string) {
  if (outcome === 'win') return <span className="status status-ready">胜</span>
  if (outcome === 'loss') return <span className="status status-failed">负</span>
  if (outcome === 'draw') return <span className="status status-default">平</span>
  if (outcome === 'self') return <span className="status status-default">自测</span>
  if (outcome === 'failed') return <span className="status status-failed">失败</span>
  return <Status value={outcome} />
}

export function JudgeTeamPage({
  session,
  teamId,
  onSelectTeam,
}: {
  session: Session
  teamId?: string | undefined
  onSelectTeam: (id: string) => void
}) {
  const [search, setSearch] = useState('')
  const [tab, setTab] = useState<TabKey>('overview')
  const [subFilter, setSubFilter] = useState('all')
  const [matchKind, setMatchKind] = useState('all')
  const [matchOutcome, setMatchOutcome] = useState('all')

  const teamsQuery = useQuery({
    queryKey: [...scope(session), 'judge-team-list'],
    queryFn: ({ signal }) => apiGet<{ teams: JudgeTeamListItem[] }>('/api/judge/teams', signal),
    enabled: session.isJudge,
  })

  const teams = teamsQuery.data?.teams ?? []
  const filteredTeams = useMemo(() => {
    const q = search.trim().toLowerCase()
    if (!q) return teams
    return teams.filter(t => t.name.toLowerCase().includes(q) || t.id.toLowerCase().includes(q))
  }, [teams, search])

  const activeTeamId = teamId && teams.some(t => t.id === teamId) ? teamId : ''
  const selectOptions = useMemo(() => {
    if (!activeTeamId || filteredTeams.some(t => t.id === activeTeamId)) return filteredTeams
    const current = teams.find(t => t.id === activeTeamId)
    return current ? [current, ...filteredTeams] : filteredTeams
  }, [activeTeamId, filteredTeams, teams])

  const overviewQuery = useQuery({
    queryKey: [...scope(session), 'judge-team-overview', activeTeamId],
    queryFn: ({ signal }) =>
      apiGet<JudgeTeamOverview>('/api/judge/teams/' + encodeURIComponent(activeTeamId) + '/overview', signal),
    enabled: session.isJudge && Boolean(activeTeamId),
  })

  useExpireOnUnauthorized(teamsQuery.error ?? overviewQuery.error)

  const data = overviewQuery.data
  const filteredSubs = useMemo(() => {
    if (!data) return []
    return data.submissions.filter(s => {
      if (subFilter === 'active-ready') return s.status === 'ready' && !s.archivedUtc
      if (subFilter === 'failed') return s.status === 'failed'
      if (subFilter === 'archived') return Boolean(s.archivedUtc)
      if (subFilter === 'pending') return s.status === 'queued' || s.status === 'compiling'
      return true
    })
  }, [data, subFilter])

  const filteredMatches = useMemo(() => {
    if (!data) return []
    return data.matches.filter(m => {
      if (matchKind !== 'all' && m.kind !== matchKind) return false
      if (matchOutcome !== 'all' && m.outcome !== matchOutcome) return false
      return true
    })
  }, [data, matchKind, matchOutcome])

  if (!session.isJudge) {
    return (
      <Empty title="无裁判权限">
        <Link to="/lobby">返回对战大厅</Link>
      </Empty>
    )
  }

  const bossTrial = data
    ? data.officialTrials.find(t => /poem|poeT/i.test(t.opponentName)) ?? data.officialTrials[0]
    : undefined
  const decided = data ? data.summary.wins + data.summary.losses + data.summary.draws : 0
  const winRate = decided > 0 && data ? Math.round((data.summary.wins * 1000) / decided) / 10 : 0

  return (
    <>
      <Heading
        channel="裁判席"
        title="队伍档案"
        detail="按队伍查看成员、版本、对局、试炼与提交记录。"
        right={
          <div className="r4-jt-head-actions">
            <Link to="/judge" className="button button-secondary">返回裁判工作台</Link>
            <Button
              onClick={() => {
                void teamsQuery.refetch()
                if (activeTeamId) void overviewQuery.refetch()
              }}
              disabled={teamsQuery.isFetching || overviewQuery.isFetching}
            >
              刷新
            </Button>
          </div>
        }
      />

      <Panel title="队伍筛选" caption={`共 ${teams.length} 支`}>
        {teamsQuery.isError && <ErrorNotice error={teamsQuery.error} retry={() => void teamsQuery.refetch()} />}
        <div className="r4-jt-picker-grid">
          <label className="r4-field">
            <span>快速搜索队伍（队名或 ID）</span>
            <input
              type="search"
              value={search}
              maxLength={80}
              placeholder="输入队名关键词过滤…"
              onChange={e => setSearch(e.target.value)}
            />
          </label>
          <label className="r4-field">
            <span>目标队伍</span>
            <select
              aria-label="选择要查看的队伍"
              data-testid="judge-team-picker"
              value={activeTeamId}
              onChange={e => {
                setTab('overview')
                onSelectTeam(e.target.value)
              }}
            >
              <option value="">
                {teamsQuery.isPending ? '正在加载队伍列表…' : `请选择队伍（匹配 ${filteredTeams.length} 支）`}
              </option>
              {selectOptions.map(t => {
                const tags: string[] = []
                if (t.isOfficial) tags.push('官方')
                if (t.disqualified) tags.push('已取消资格')
                tags.push(`${t.readyCount}可用/${t.submissionCount}提交`)
                tags.push(`${t.matchCount}场`)
                return (
                  <option key={t.id} value={t.id}>
                    {t.name} [{tags.join(' · ')}]
                  </option>
                )
              })}
            </select>
          </label>
        </div>
      </Panel>

      {teamsQuery.isPending && teamId ? (
        <Pending>正在加载队伍列表…</Pending>
      ) : !activeTeamId ? (
        <Empty title="请选择一支队伍">
          从上方列表选择队伍以查看详情。
        </Empty>
      ) : overviewQuery.isPending ? (
        <Pending>正在汇总该队伍的全部情况…</Pending>
      ) : overviewQuery.isError || !data ? (
        <ErrorNotice error={overviewQuery.error ?? new Error('加载失败')} retry={() => void overviewQuery.refetch()} />
      ) : (
        <>
          <section className="r4-jt-banner" data-testid="judge-team-banner">
            <div>
              <div className="r4-jt-banner-title">
                <h2>{data.team.name}</h2>
                <span className={`status ${data.team.disqualified ? 'status-failed' : 'status-ready'}`}>
                  {data.team.disqualified ? '已取消资格' : '资格正常'}
                </span>
                {data.team.isOfficial && <span className="status status-default">官方陪练队</span>}
              </div>
              <p className="muted">
                ID: <code>{data.team.id}</code> · 队长：{data.team.captainUsername || '（未设置）'} · 成员 {data.members.length} 人
              </p>
            </div>
            <div className="r4-jt-kind-pills">
              {(
                [
                  ['正式赛', data.summary.byKind.official, false],
                  ['官方试炼', data.summary.byKind.officialAi, false],
                  ['练习约战', data.summary.byKind.practice, false],
                  ['队内自测', data.summary.byKind.selfTest, true],
                ] as const
              ).map(([label, bucket, isSelf]) => (
                <span key={label} className="r4-jt-kind-pill">
                  <strong>{label}</strong>{' '}
                  {isSelf
                    ? `${bucket.completed}/${bucket.total} 场`
                    : `${bucket.wins}W-${bucket.losses}L-${bucket.draws}D (${bucket.total})`}
                </span>
              ))}
            </div>
          </section>

          <div className="r4-hm-kpis" data-testid="judge-team-kpis">
            <div className="r4-hm-kpi">
              <span>可用 AI 版本</span>
              <strong>{data.summary.activeReadySubmissions}</strong>
              <small>
                总提交 {data.summary.totalSubmissions} · 失败 {data.summary.failedSubmissions} · 归档 {data.summary.archivedSubmissions}
              </small>
            </div>
            <div className="r4-hm-kpi">
              <span>总战绩（胜 / 负 / 平）</span>
              <strong>{data.summary.wins}W / {data.summary.losses}L / {data.summary.draws}D</strong>
              <small>
                已完成 {data.summary.completedMatches}/{data.summary.totalMatches} 场（胜率 {winRate}%）· 队列 {data.summary.queuedOrRunningMatches}
              </small>
            </div>
            <div className="r4-hm-kpi">
              <span>官方关主最佳净分</span>
              <strong>{bossTrial ? bossTrial.bestNetText : '暂无'}</strong>
              <small>
                {bossTrial
                  ? `${bossTrial.opponentName} ${bossTrial.opponentVersion}（${bossTrial.wins}胜/${bossTrial.attempts}场）`
                  : '暂未挑战官方试炼'}
              </small>
            </div>
            <div className="r4-hm-kpi">
              <span>成员与人工复核</span>
              <strong>{data.members.length} 人 / {data.summary.reviewCount} 条</strong>
              <small>通过 {data.summary.approvedReviews} · 取消资格 {data.summary.disqualifiedReviews}</small>
            </div>
          </div>

          <div className="r4-segmented r4-jt-tabs" role="tablist" aria-label="队伍全景分区">
            {(
              [
                ['overview', '总览与官方试炼'],
                ['submissions', `AI 版本 (${data.summary.totalSubmissions})`],
                ['matches', `全部比赛 (${data.summary.totalMatches})`],
                ['audit', `约战与复核 (${data.reviews.length + data.matchInvitations.length})`],
              ] as const
            ).map(([key, label]) => (
              <button
                key={key}
                type="button"
                role="tab"
                className="r4-seg-btn"
                aria-selected={tab === key}
                aria-pressed={tab === key}
                data-testid={`judge-team-tab-${key}`}
                onClick={() => setTab(key)}
              >
                {label}
              </button>
            ))}
          </div>

          {tab === 'overview' && (
            <div className="r4-jt-stack">
              <div className="r4-jt-two-col">
                <Panel title="队伍成员">
                  {data.members.length === 0 ? (
                    <p className="muted">暂无成员。</p>
                  ) : (
                    <div className="r4-table-wrap">
                      <table className="r4-table">
                        <thead>
                          <tr>
                            <th>账号</th>
                            <th>身份</th>
                            <th>累计提交</th>
                            <th>可用版本</th>
                          </tr>
                        </thead>
                        <tbody>
                          {data.members.map(m => (
                            <tr key={m.id}>
                              <td>
                                <strong>{m.username}</strong>
                                <div className="muted"><code>{m.id.slice(0, 8)}</code></div>
                              </td>
                              <td>
                                <span className={`status ${m.isCaptain ? 'status-ready' : 'status-default'}`}>
                                  {m.isCaptain ? '队长' : '成员'}
                                </span>
                              </td>
                              <td className="r4-num">{m.submissionCount}</td>
                              <td className="r4-num">{m.readyCount}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
                </Panel>

                <Panel title="结赛登记与成员邀请" caption="邮箱仅展示脱敏摘要">
                  {!data.dossier.hasRegistration ? (
                    <p className="muted">该队伍尚未填写结赛档案登记。</p>
                  ) : (
                    <dl className="r4-jt-kv">
                      <dt>登记状态</dt>
                      <dd>
                        <span className={`status ${data.dossier.isExpired ? 'status-failed' : 'status-ready'}`}>
                          {data.dossier.isExpired ? '已过期' : '有效'}
                        </span>
                      </dd>
                      <dt>GitHub PR</dt>
                      <dd><code>{data.dossier.pr ? `#${data.dossier.pr}` : '未填写'}</code></dd>
                      <dt>脱敏邮箱</dt>
                      <dd><code>{data.dossier.maskedEmail || '未同意发信 / 未填写'}</code></dd>
                      <dt>授权选项</dt>
                      <dd>
                        {data.dossier.allowPublishedName ? '允许公示队名' : '不公示队名'} ·{' '}
                        {data.dossier.allowEmailDelivery ? '允许发信' : '不发信'}
                      </dd>
                      <dt>更新 / 到期</dt>
                      <dd>
                        {data.dossier.updatedUtc ? formatTime(data.dossier.updatedUtc) : '—'} /{' '}
                        {data.dossier.expiresUtc ? formatTime(data.dossier.expiresUtc) : '—'}
                      </dd>
                    </dl>
                  )}
                  <div className="r4-jt-subblock">
                    <h3>成员邀请记录</h3>
                    {data.memberInvitations.length === 0 ? (
                      <p className="muted">暂无成员邀请记录。</p>
                    ) : (
                      <ul className="r4-jt-mini-list">
                        {data.memberInvitations.map(inv => (
                          <li key={inv.id}>
                            <span>
                              <strong>{inv.username}</strong>{' '}
                              <small className="muted">由 {inv.inviterUsername} 邀请 · {formatTime(inv.createdUtc)}</small>
                            </span>
                            <span className="status status-default">{INV_STATUS[inv.status] ?? inv.status}</span>
                          </li>
                        ))}
                      </ul>
                    )}
                  </div>
                </Panel>
              </div>

              <Panel title="官方试炼成绩">
                {data.officialTrials.length === 0 ? (
                  <p className="muted">该队伍暂未完成任何官方试炼对局。</p>
                ) : (
                  <div className="r4-table-wrap">
                    <table className="r4-table">
                      <thead>
                        <tr>
                          <th>官方对手</th>
                          <th>场次</th>
                          <th>胜 / 负 / 平</th>
                          <th>最佳比分（净分）</th>
                          <th>最新净分</th>
                          <th>跳转</th>
                        </tr>
                      </thead>
                      <tbody>
                        {data.officialTrials.map(t => (
                          <tr key={`${t.opponentName}-${t.opponentVersion}-${t.opponentSubmissionId}`}>
                            <td>
                              <strong>{t.opponentName}</strong>{' '}
                              {t.opponentVersion && <code>{t.opponentVersion}</code>}
                            </td>
                            <td className="r4-num">{t.attempts}</td>
                            <td className="r4-num">{t.wins} / {t.losses} / {t.draws}</td>
                            <td className="r4-num">
                              <strong>{t.bestScoreText}</strong>{' '}
                              <span className={t.bestNetHalfPoints > 0 ? 'r4-pos' : t.bestNetHalfPoints < 0 ? 'r4-neg' : 'muted'}>
                                ({t.bestNetText})
                              </span>
                            </td>
                            <td className={`r4-num ${t.latestNetHalfPoints > 0 ? 'r4-pos' : t.latestNetHalfPoints < 0 ? 'r4-neg' : 'muted'}`}>
                              {t.latestNetText}
                            </td>
                            <td>
                              <Link className="plain-link" to="/matches/$matchId" params={{ matchId: t.bestMatchId }} search={{ game: 1 }}>
                                最佳局
                              </Link>
                              {t.latestMatchId && t.latestMatchId !== t.bestMatchId && (
                                <>
                                  {' · '}
                                  <Link className="plain-link" to="/matches/$matchId" params={{ matchId: t.latestMatchId }} search={{ game: 1 }}>
                                    最新局
                                  </Link>
                                </>
                              )}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </Panel>

              <ActivityHeatmap session={session} forcedTeamId={data.team.id} />
            </div>
          )}

          {tab === 'submissions' && (
            <Panel
              title="全部 AI 提交版本"
              caption={`显示 ${filteredSubs.length} 份（累计 ${data.summary.totalSubmissions} 份，最多加载最近 200 份）。`}
              action={
                <select aria-label="筛选提交状态" value={subFilter} onChange={e => setSubFilter(e.target.value)}>
                  <option value="all">全部状态</option>
                  <option value="active-ready">可用（未归档）</option>
                  <option value="failed">编译失败</option>
                  <option value="archived">已归档</option>
                  <option value="pending">排队/编译中</option>
                </select>
              }
            >
              {filteredSubs.length === 0 ? (
                <p className="muted">没有符合筛选条件的提交版本。</p>
              ) : (
                <div className="r4-table-wrap">
                  <table className="r4-table">
                    <thead>
                      <tr>
                        <th>AI 名称 / 版本</th>
                        <th>上传者</th>
                        <th>提交时间</th>
                        <th>状态 / 复核</th>
                        <th>源码与诊断</th>
                      </tr>
                    </thead>
                    <tbody>
                      {filteredSubs.map(s => (
                        <tr key={s.id}>
                          <td>
                            <strong>{s.displayName || s.note || '未命名版本'}</strong>{' '}
                            {s.version && <code>{s.version}</code>}
                            <div className="muted">
                              <code>{s.id.slice(0, 8)}</code>
                              {s.compiler ? ` · ${s.compiler}` : ''}
                            </div>
                            {s.note && s.note !== s.displayName && <div className="muted">{s.note}</div>}
                          </td>
                          <td>{s.uploaderUsername}</td>
                          <td className="r4-num">{formatTime(s.createdUtc)}</td>
                          <td>
                            <div className="r4-jt-badge-col">
                              {s.archivedUtc ? <Status value="archived" /> : <Status value={s.status} />}
                              {s.latestReviewDecision && (
                                <span className={`status ${s.latestReviewDecision === 'disqualified' ? 'status-failed' : 'status-ready'}`}>
                                  {s.latestReviewDecision === 'disqualified' ? '复核取消资格' : '复核通过'}
                                </span>
                              )}
                            </div>
                          </td>
                          <td>
                            <div className="r4-jt-sub-actions">
                              {validId(s.id) && (
                                <a className="plain-link" href={'/api/submissions/' + encodeURIComponent(s.id) + '/source'} download="ai.cpp">
                                  <Icon name="download" />下载源码
                                </a>
                              )}
                            </div>
                            <details className="r4-jt-details">
                              <summary>编译诊断 / SHA256</summary>
                              <pre className="r4-jt-pre">{s.diagnostic || '尚无编译诊断。'}</pre>
                              <small className="muted"><code>{s.sourceHash || '—'}</code></small>
                            </details>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </Panel>
          )}

          {tab === 'matches' && (
            <Panel
              title="全部比赛记录"
              caption={`显示 ${filteredMatches.length} 场（累计 ${data.summary.totalMatches} 场，最多加载最近 200 场）。`}
              action={
                <div className="r4-hm-actions">
                  <select aria-label="按比赛类型筛选" value={matchKind} onChange={e => setMatchKind(e.target.value)}>
                    <option value="all">全部类型</option>
                    <option value="official">正式赛</option>
                    <option value="official-ai">官方试炼</option>
                    <option value="practice">练习约战</option>
                    <option value="self-test">队内自测</option>
                  </select>
                  <select aria-label="按胜负筛选" value={matchOutcome} onChange={e => setMatchOutcome(e.target.value)}>
                    <option value="all">全部结果</option>
                    <option value="win">仅胜场</option>
                    <option value="loss">仅负场</option>
                    <option value="draw">仅平局</option>
                    <option value="pending">排队/进行中</option>
                    <option value="failed">失败</option>
                  </select>
                </div>
              }
            >
              {filteredMatches.length === 0 ? (
                <p className="muted">没有符合筛选条件的比赛。</p>
              ) : (
                <div className="r4-table-wrap">
                  <table className="r4-table">
                    <thead>
                      <tr>
                        <th>类型 / 赛事</th>
                        <th>对手与版本</th>
                        <th>结果 / 比分</th>
                        <th>时间 / 种子</th>
                        <th>操作</th>
                      </tr>
                    </thead>
                    <tbody>
                      {filteredMatches.map(m => (
                        <tr key={m.id}>
                          <td>
                            <span className="status status-default">{kindName(m.kind)}</span>
                            {(m.eventName || m.roundName) && (
                              <div className="muted">{[m.eventName, m.roundName].filter(Boolean).join(' · ')}</div>
                            )}
                          </td>
                          <td>
                            <div>
                              {m.isSelfTest ? (
                                <span className="muted">队内自测</span>
                              ) : (
                                <button
                                  type="button"
                                  className="r4-jt-link-btn"
                                  onClick={() => {
                                    setTab('overview')
                                    onSelectTeam(m.opponentTeamId)
                                  }}
                                >
                                  {m.opponentTeamName}
                                </button>
                              )}
                            </div>
                            <div className="muted">己方：{m.ownVersionLabel}</div>
                            <div className="muted">对方：{m.opponentVersionLabel}</div>
                          </td>
                          <td>
                            <div className="r4-jt-badge-col">
                              {outcomeTag(m.outcome)}
                              {m.faults !== null && m.faults > 0 && (
                                <span className="status status-failed">fault×{m.faults}</span>
                              )}
                            </div>
                            {m.scoreText && (
                              <div className="r4-num">
                                <strong>{m.scoreText}</strong>{' '}
                                <span className={(m.netHalf ?? 0) > 0 ? 'r4-pos' : (m.netHalf ?? 0) < 0 ? 'r4-neg' : 'muted'}>
                                  ({m.netText})
                                </span>
                              </div>
                            )}
                          </td>
                          <td className="r4-num">
                            <div>{formatTime(m.createdUtc)}</div>
                            <div className="muted"><code>seed {m.seed}</code></div>
                          </td>
                          <td>
                            <Link className="plain-link" to="/matches/$matchId" params={{ matchId: m.id }} search={{ game: 1 }}>
                              详情 / 回放 →
                            </Link>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </Panel>
          )}

          {tab === 'audit' && (
            <div className="r4-jt-two-col">
              <Panel title="源码人工复核记录" caption="该队伍所有提交的历史复核结论。">
                {data.reviews.length === 0 ? (
                  <p className="muted">暂无人工复核记录。</p>
                ) : (
                  <div className="r4-table-wrap">
                    <table className="r4-table">
                      <thead>
                        <tr>
                          <th>提交版本</th>
                          <th>结论</th>
                          <th>理由</th>
                          <th>裁判 / 时间</th>
                        </tr>
                      </thead>
                      <tbody>
                        {data.reviews.map(r => (
                          <tr key={r.id}>
                            <td>
                              <strong>{r.submissionLabel}</strong>
                              <div className="muted"><code>{r.submissionId.slice(0, 8)}</code></div>
                            </td>
                            <td>
                              <span className={`status ${r.decision === 'disqualified' ? 'status-failed' : 'status-ready'}`}>
                                {r.decision === 'disqualified' ? '取消资格' : '复核通过'}
                              </span>
                            </td>
                            <td>{r.reason}</td>
                            <td className="r4-num">
                              <div>{r.judgeUsername}</div>
                              <div className="muted">{formatTime(r.createdUtc)}</div>
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </Panel>

              <Panel title="约战邀请记录" caption="最近 50 条发出与收到的跨队约战邀请。">
                {data.matchInvitations.length === 0 ? (
                  <p className="muted">暂无约战邀请记录。</p>
                ) : (
                  <div className="r4-table-wrap">
                    <table className="r4-table">
                      <thead>
                        <tr>
                          <th>方向</th>
                          <th>对方队伍</th>
                          <th>状态</th>
                          <th>时间 / 比赛</th>
                        </tr>
                      </thead>
                      <tbody>
                        {data.matchInvitations.map(inv => {
                          const isOut = inv.direction === 'outgoing'
                          const otherId = isOut ? inv.toTeamId : inv.fromTeamId
                          const otherName = isOut ? inv.toTeamName : inv.fromTeamName
                          return (
                            <tr key={inv.id}>
                              <td><span className="status status-default">{isOut ? '发出' : '收到'}</span></td>
                              <td>
                                <button
                                  type="button"
                                  className="r4-jt-link-btn"
                                  onClick={() => {
                                    setTab('overview')
                                    onSelectTeam(otherId)
                                  }}
                                >
                                  {otherName}
                                </button>
                                <div className="muted">
                                  {inv.fromVersionLabel}
                                  {inv.toVersionLabel ? ` vs ${inv.toVersionLabel}` : ''}
                                </div>
                              </td>
                              <td><span className="status status-default">{INV_STATUS[inv.status] ?? inv.status}</span></td>
                              <td className="r4-num">
                                <div>{formatTime(inv.createdUtc)}</div>
                                {inv.matchId && (
                                  <Link className="plain-link" to="/matches/$matchId" params={{ matchId: inv.matchId }} search={{ game: 1 }}>
                                    查看比赛 →
                                  </Link>
                                )}
                              </td>
                            </tr>
                          )
                        })}
                      </tbody>
                    </table>
                  </div>
                )}
              </Panel>
            </div>
          )}
        </>
      )}
    </>
  )
}
