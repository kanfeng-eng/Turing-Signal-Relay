import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ApiError } from './api'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { apiGet } from './r4-modules-api'
import { Button, Empty, ErrorNotice, Heading, Icon, Panel, Pending, Status, formatScore, formatTime, versionLabel } from './ui'
import './preliminary.css'

type Tab = 'standings' | 'matches' | 'matchups'

type GameScore = {
  game: number
  redSeat: number
  blueSeat: number
  redTeamSeat: string
  blueTeamSeat: string
  redScoreHalfPoints: number | null
  blueScoreHalfPoints: number | null
  teamAScoreHalfPoints: number | null
  teamBScoreHalfPoints: number | null
  forfeit: boolean
  faultSide: number | null
  winnerSide: number | null
}

type PreliminaryMatch = {
  id: string
  eventName: string
  roundName: string
  status: string
  seed: number
  seriesRulesVersion: string
  scheduledUtc: string | null
  createdUtc: string
  teamAId: string
  teamAName: string
  teamAVersionLabel: string
  teamBId: string
  teamBName: string
  teamBVersionLabel: string
  winnerTeam: number | null
  decision: string
  totalScoreHalfPoints: [number, number] | null
  frontlineCaptures: [number, number] | null
  game1: GameScore | null
  game2: GameScore | null
  decisiveGame: GameScore | null
  canSpectate: boolean
}

type PreliminaryMatchup = {
  pairKey: string
  teamAId: string
  teamAName: string
  teamBId: string
  teamBName: string
  bo2HalfPointsA: number
  bo2HalfPointsB: number
  completedBo2: number
  pendingBo2: number
  failedBo2: number
  isDecided: boolean
  earlyStop: boolean
  winnerSide: number | null
  bo2Matches: PreliminaryMatch[]
}

type StandingRow = {
  rank: number
  teamId: string
  teamName: string
  disqualified: boolean
  seriesPlayed: number
  seriesWins: number
  seriesDraws: number
  seriesLosses: number
  seriesPoints: number
  sbHalfPoints: number
  sbScore: number
  bo2Played: number
  bo2Wins: number
  bo2Draws: number
  bo2Losses: number
  bo2NetWins: number
  totalNetScoreHalfPoints: number
  avgBo2ScoreDiff: number
  bracketZone: 'winner' | 'loser' | 'none'
}

type OverviewResponse = {
  events: string[]
  rounds: string[]
  summary: {
    teamCount: number
    totalMatchups: number
    decidedMatchups: number
    totalBo2: number
    completedBo2: number
    runningBo2: number
    queuedBo2: number
    failedBo2: number
  }
  standings: StandingRow[]
  matches: { total: number; page: number; pageSize: number; items: PreliminaryMatch[] }
  matchups: { total: number; page: number; pageSize: number; items: PreliminaryMatchup[] }
}

function fmtHalf(value: number | null | undefined): string {
  return typeof value === 'number' ? formatScore(value) : '—'
}

function fmtSigned(value: number, digits = 2): string {
  const fixed = Math.abs(value) < 1e-9 ? 0 : value
  return (fixed > 0 ? '+' : '') + fixed.toFixed(digits)
}

function fmtBo2Half(half: number): string {
  return (half / 2).toFixed(1)
}

function GameScoreCell({ game, label }: { game: GameScore | null; label: string }) {
  if (!game) return null
  if (game.game === 3) {
    const winnerText = game.winnerSide === 0 ? `${game.redTeamSeat}攻胜`
      : game.winnerSide === 1 ? `${game.blueTeamSeat}守胜`
        : game.forfeit ? '故障' : '已完赛'
    return <span className="prelim-game-chip is-decisive">
      <span className="seats">{label}</span>
      <strong>{winnerText}</strong>
    </span>
  }
  return <span className="prelim-game-chip">
    <span className="seats">{label} {game.redTeamSeat}红/{game.blueTeamSeat}蓝</span>
    <strong>
      <span className={game.winnerSide === 0 ? 'prelim-score-win' : ''}>{fmtHalf(game.redScoreHalfPoints)}</span>
      {' : '}
      <span className={game.winnerSide === 1 ? 'prelim-score-win' : ''}>{fmtHalf(game.blueScoreHalfPoints)}</span>
      {game.forfeit && <small className="muted">（故障）</small>}
    </strong>
  </span>
}

export function PreliminaryPage({ session }: { session: Session }) {
  const [tab, setTab] = useState<Tab>('standings')
  const [eventName, setEventName] = useState('')
  const [roundName, setRoundName] = useState('')
  const [status, setStatus] = useState('')
  const [search, setSearch] = useState('')
  const [settled, setSettled] = useState('')
  const [page, setPage] = useState(1)
  const pageSize = 30

  useEffect(() => {
    const timer = window.setTimeout(() => {
      setSettled(search.trim())
      setPage(1)
    }, 200)
    return () => window.clearTimeout(timer)
  }, [search])

  const query = new URLSearchParams({ view: tab, page: String(page), pageSize: String(pageSize) })
  if (eventName) query.set('eventName', eventName)
  if (roundName) query.set('roundName', roundName)
  if (status) query.set('status', status)
  if (settled) query.set('team', settled)

  const overview = useQuery({
    queryKey: [...scope(session), 'preliminary-overview', eventName, roundName, status, settled, tab, page],
    queryFn: ({ signal }) => apiGet<OverviewResponse>('/api/preliminary/overview?' + query.toString(), signal),
    refetchInterval: q => {
      const s = q.state.data?.summary
      return s && (s.runningBo2 + s.queuedBo2 > 0) ? 30_000 : false
    },
  })
  useExpireOnUnauthorized(overview.error)

  const data = overview.data
  const summary = data?.summary
  const matchPages = data ? Math.max(1, Math.ceil(data.matches.total / data.matches.pageSize)) : 1
  const matchupPages = data ? Math.max(1, Math.ceil(data.matchups.total / data.matchups.pageSize)) : 1

  const filterByTeam = (teamName: string) => {
    setSearch(teamName)
    setSettled(teamName)
    setPage(1)
    setTab('matches')
  }

  return <div className="prelim-page">
    <Heading
      channel="正式赛事 · 公开观战"
      title="初赛观战与积分公示"
      detail="汇总全部正式赛对阵积分、每局比分与公开回放（2D 战术雷达 / 3D 观战），不包含他队源码与私有日志。"
      right={<Button onClick={() => void overview.refetch()} disabled={overview.isFetching}>
        {overview.isFetching ? '正在刷新…' : '刷新数据'}
      </Button>}
    />

    <details className="prelim-rules">
      <summary>初赛赛制与 4 级破平规则说明</summary>
      <div className="prelim-rules-body">
        <p>所有有效战队进行单循环全员交锋；每对战队最多进行 <strong>3 场独立随机种子双边 Bo2</strong>（小场胜 <code>1.0</code>、平 <code>0.5</code>、负 <code>0.0</code>）。若前 2 场已取得 <code>2.0 : 0.0</code> 则提前结束（早停），否则打第 3 场决定大场胜负（小场总分 &gt; 1.5 胜、= 1.5 平、&lt; 1.5 负）。</p>
        <ol>
          <li><strong>大场总积分</strong>：大场胜 <code>3</code> 分 / 平 <code>1</code> 分 / 负 <code>0</code> 分。</li>
          <li><strong>直接胜负关系 / Sonneborn-Berger（SB）强敌加权分</strong>：仅 2 队同分看直接交锋胜负；3 队及以上同分（或直接交锋平）按 SB 分（胜场对手总积分 + 0.5 × 平场对手总积分）。</li>
          <li><strong>小场 Bo2 净胜场数</strong>：<code>胜场 − 负场</code>（鼓励 <code>2:0</code> 干脆取胜）。</li>
          <li><strong>场均 Bo2 净胜分</strong>：<code>总净胜分 ÷ 实际进行的 Bo2 场次</code>（确保早停与打满 3 场公平）。</li>
        </ol>
        <p className="muted">前 <strong>4</strong> 名晋级线下决赛<strong>胜者组（两条命）</strong>，第 <strong>5–8</strong> 名进入<strong>败者组（一条命）</strong>。</p>
      </div>
    </details>

    {summary && <section className="prelim-stats" aria-label="初赛进度总览">
      <article className="prelim-stat">
        <span>参赛队伍</span>
        <strong>{summary.teamCount}</strong>
        <small>全部正式赛涉及战队</small>
      </article>
      <article className="prelim-stat">
        <span>已决大场 / 总大场</span>
        <strong>{summary.decidedMatchups} / {summary.totalMatchups}</strong>
        <small>每对交锋最多 3 颗种子 Bo2</small>
      </article>
      <article className="prelim-stat">
        <span>已完成 Bo2</span>
        <strong>{summary.completedBo2} / {summary.totalBo2}</strong>
        <small>{summary.failedBo2 > 0 ? `处理失败 ${summary.failedBo2} 场` : '含每局红蓝比分公示'}</small>
      </article>
      <article className="prelim-stat">
        <span>进行中 / 排队中</span>
        <strong>{summary.runningBo2} / {summary.queuedBo2}</strong>
        <small>{summary.runningBo2 + summary.queuedBo2 > 0 ? '每 30 秒自动刷新' : '当前无排队正式赛'}</small>
      </article>
    </section>}

    <div className="prelim-tabs" role="tablist" aria-label="初赛视图切换">
      <Button role="tab" aria-selected={tab === 'standings'} variant={tab === 'standings' ? 'primary' : 'secondary'}
        data-testid="prelim-tab-standings" onClick={() => { setTab('standings'); setPage(1) }}>
        初赛积分榜
      </Button>
      <Button role="tab" aria-selected={tab === 'matches'} variant={tab === 'matches' ? 'primary' : 'secondary'}
        data-testid="prelim-tab-matches" onClick={() => { setTab('matches'); setPage(1) }}>
        每局比分公示 & 观战
      </Button>
      <Button role="tab" aria-selected={tab === 'matchups'} variant={tab === 'matchups' ? 'primary' : 'secondary'}
        data-testid="prelim-tab-matchups" onClick={() => { setTab('matchups'); setPage(1) }}>
        大场对阵汇总
      </Button>
    </div>

    <div className="prelim-filters">
      {data && data.events.length > 0 && <label>
        赛事筛选
        <select value={eventName} onChange={e => { setEventName(e.target.value); setRoundName(''); setPage(1) }}>
          <option value="">全部正式赛事</option>
          {data.events.map(name => <option key={name} value={name}>{name}</option>)}
        </select>
      </label>}
      {tab !== 'standings' && <>
        <label>
          轮次筛选
          <select value={roundName} onChange={e => { setRoundName(e.target.value); setPage(1) }}>
            <option value="">全部轮次</option>
            {(data?.rounds ?? []).map(name => <option key={name} value={name}>{name}</option>)}
          </select>
        </label>
        <label>
          状态筛选
          <select value={status} onChange={e => { setStatus(e.target.value); setPage(1) }}>
            <option value="">全部状态</option>
            <option value="completed">已完成 / 已决</option>
            <option value="running">进行中</option>
            <option value="queued">排队中</option>
            <option value="failed">处理失败</option>
          </select>
        </label>
        <label className="prelim-search">
          搜索队伍 / 对局 ID
          <input type="search" maxLength={80} placeholder="输入队名、队伍 ID 或比赛编号"
            value={search} onChange={e => setSearch(e.target.value)} />
        </label>
      </>}
    </div>

    {overview.isPending ? <Pending>正在加载初赛积分与比分数据…</Pending>
      : overview.isError && overview.error instanceof ApiError && overview.error.status === 403 ? (
        <Empty title="初赛观战尚未开放">初赛正式开始后将开放公开观战与积分公示。</Empty>
      )
      : overview.isError || !data ? <ErrorNotice error={overview.error} retry={() => void overview.refetch()}/>
        : tab === 'standings' ? (
          <Panel title="初赛积分榜" caption="点击队伍名称可筛选该队所有正式赛每局比分与回放；前 4 名进入胜者组，第 5–8 名进入败者组。">
            {!data.standings.length ? <Empty title="暂无正式赛积分记录">裁判排期并完成正式赛后，积分榜将在此自动计算并公示。</Empty> :
              <div className="prelim-table-wrap">
                <table className="prelim-table" data-testid="prelim-standings-table">
                  <thead>
                    <tr>
                      <th>排名</th>
                      <th>队伍</th>
                      <th>大场（胜/平/负）</th>
                      <th>大场积分</th>
                      <th>SB 加权分</th>
                      <th>Bo2 战绩（净胜场）</th>
                      <th>场均 Bo2 净胜分</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.standings.map(row => {
                      const isOwn = session.teamId !== null && row.teamId === session.teamId
                      const rowCls = [
                        isOwn ? 'is-own' : '',
                        row.rank === 4 ? 'is-winner-cutoff' : '',
                        row.rank === 8 ? 'is-loser-cutoff' : '',
                      ].filter(Boolean).join(' ')
                      return <tr key={row.teamId} className={rowCls}>
                        <td><strong>#{row.rank}</strong></td>
                        <td>
                          <button type="button" className="prelim-team-btn" onClick={() => filterByTeam(row.teamName)}>
                            {row.teamName}
                          </button>
                          {isOwn && <span className="prelim-zone zone-own">本队</span>}
                          {row.bracketZone === 'winner' && <span className="prelim-zone zone-winner">胜者组</span>}
                          {row.bracketZone === 'loser' && <span className="prelim-zone zone-loser">败者组</span>}
                          {row.disqualified && <span className="muted">（已取消资格）</span>}
                        </td>
                        <td>{row.seriesPlayed}（{row.seriesWins} / {row.seriesDraws} / {row.seriesLosses}）</td>
                        <td><strong>{row.seriesPoints}</strong></td>
                        <td>{row.sbScore.toFixed(1)}</td>
                        <td>{row.bo2Wins}胜 {row.bo2Draws}平 {row.bo2Losses}负（{row.bo2NetWins > 0 ? '+' : ''}{row.bo2NetWins}）</td>
                        <td>{row.bo2Played > 0 ? `${fmtSigned(row.avgBo2ScoreDiff, 2)}（${row.bo2Played} 场）` : '—'}</td>
                      </tr>
                    })}
                  </tbody>
                </table>
              </div>}
          </Panel>
        ) : tab === 'matches' ? (
          <Panel title="每局比分公示与在线观战" caption={`共 ${data.matches.total} 场正式 Bo2；点击「在线观战」打开 2D 战术雷达或 3D 公开回放。`}>
            {!data.matches.items.length ? <Empty title="没有匹配的正式赛记录">可调整筛选条件或清空搜索关键词后重试。</Empty> : <>
              <div className="prelim-table-wrap">
                <table className="prelim-table" data-testid="prelim-matches-table">
                  <thead>
                    <tr>
                      <th>对阵与轮次</th>
                      <th>每局比分</th>
                      <th>总分</th>
                      <th>状态</th>
                      <th>观战</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.matches.items.map(m => (
                      <tr key={m.id}>
                        <td>
                          <div className="prelim-cell-stack">
                            <span>
                              <strong className={m.winnerTeam === 0 ? 'prelim-score-win' : ''}>{m.teamAName}</strong>
                              <span className="muted"> vs </span>
                              <strong className={m.winnerTeam === 1 ? 'prelim-score-win' : ''}>{m.teamBName}</strong>
                            </span>
                            <small>{m.roundName || m.eventName || '正式赛'} · 种子 <code>{m.seed}</code> · {formatTime(m.scheduledUtc || m.createdUtc)}</small>
                            <small>A：{versionLabel(m.teamAVersionLabel)} · B：{versionLabel(m.teamBVersionLabel)}</small>
                          </div>
                        </td>
                        <td>
                          {(m.game1 || m.game2 || m.decisiveGame) ? <div className="prelim-games-inline">
                            <GameScoreCell game={m.game1} label="第1局" />
                            <GameScoreCell game={m.game2} label="第2局" />
                            <GameScoreCell game={m.decisiveGame} label="决胜" />
                          </div> : <span className="muted">—</span>}
                        </td>
                        <td className="prelim-nowrap">
                          {m.totalScoreHalfPoints ? <div className="prelim-cell-stack">
                            <strong>{fmtHalf(m.totalScoreHalfPoints[0])} : {fmtHalf(m.totalScoreHalfPoints[1])}</strong>
                            <small>{m.winnerTeam === 0 ? `${m.teamAName} 胜` : m.winnerTeam === 1 ? `${m.teamBName} 胜` : '平局'}</small>
                          </div> : <span className="muted">—</span>}
                        </td>
                        <td className="prelim-nowrap"><Status value={m.status} /></td>
                        <td className="prelim-nowrap">
                          <Link
                            to="/matches/$matchId"
                            params={{ matchId: m.id }}
                            search={{ game: 1 }}
                            className={'button prelim-watch-btn ' + (m.canSpectate ? 'button-primary' : 'button-secondary')}
                          >
                            <Icon name="play" />{m.canSpectate ? '观战' : '赛况'}
                          </Link>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <div className="prelim-pager">
                <span>共 {data.matches.total} 场 · 第 {data.matches.page} / {matchPages} 页</span>
                <Button disabled={page <= 1} onClick={() => setPage(p => Math.max(1, p - 1))}>上一页</Button>
                <Button disabled={page >= matchPages} onClick={() => setPage(p => p + 1)}>下一页</Button>
              </div>
            </>}
          </Panel>
        ) : (
          <Panel title="大场对阵汇总" caption={`共 ${data.matchups.total} 组交锋；展示每对战队的小场总分（3 种子双边 Bo2，2:0 早停）与逐场比分。`}>
            {!data.matchups.items.length ? <Empty title="没有匹配的对阵汇总">可调整筛选条件后重试。</Empty> : <>
              <ul className="prelim-matchup-list" data-testid="prelim-matchup-list">
                {data.matchups.items.map(mu => (
                  <li key={mu.pairKey} className="prelim-matchup-card">
                    <div className="prelim-matchup-head">
                      <div className="prelim-matchup-title">
                        <strong className={mu.winnerSide === 0 ? 'prelim-score-win' : ''}>{mu.teamAName}</strong>
                        <span className="prelim-matchup-score">{fmtBo2Half(mu.bo2HalfPointsA)} : {fmtBo2Half(mu.bo2HalfPointsB)}</span>
                        <strong className={mu.winnerSide === 1 ? 'prelim-score-win' : ''}>{mu.teamBName}</strong>
                        {mu.earlyStop && <span className="prelim-zone zone-early">2:0 早停</span>}
                      </div>
                      <div className="inline-actions">
                        <span className="muted">已完成 {mu.completedBo2} 场{mu.pendingBo2 > 0 ? ` · 待完成 ${mu.pendingBo2}` : ''}</span>
                        <Status value={mu.isDecided ? 'completed' : mu.pendingBo2 > 0 ? 'running' : 'queued'} />
                      </div>
                    </div>
                    <div className="prelim-bo2-grid">
                      {mu.bo2Matches.map((m, idx) => (
                        <div key={m.id} className="prelim-bo2-row">
                          <div>
                            <strong>Bo2 #{idx + 1}</strong> · 种子 <code>{m.seed}</code>
                            <span className="muted">（{m.teamAName} vs {m.teamBName}）</span>
                          </div>
                          <div className="prelim-bo2-scores">
                            {m.game1 && <span>第1局 {fmtHalf(m.game1.redScoreHalfPoints)}:{fmtHalf(m.game1.blueScoreHalfPoints)}</span>}
                            {m.game2 && <span>第2局 {fmtHalf(m.game2.redScoreHalfPoints)}:{fmtHalf(m.game2.blueScoreHalfPoints)}</span>}
                            {m.decisiveGame && <span>决胜 {m.decisiveGame.winnerSide === 0 ? m.decisiveGame.redTeamSeat : m.decisiveGame.blueTeamSeat}胜</span>}
                            {m.totalScoreHalfPoints && <strong>总 {fmtHalf(m.totalScoreHalfPoints[0])}:{fmtHalf(m.totalScoreHalfPoints[1])}</strong>}
                            <Status value={m.status} />
                            <Link to="/matches/$matchId" params={{ matchId: m.id }} search={{ game: 1 }} className="plain-link">
                              <Icon name="play" />{m.canSpectate ? '观战' : '赛况'}
                            </Link>
                          </div>
                        </div>
                      ))}
                    </div>
                  </li>
                ))}
              </ul>
              <div className="prelim-pager">
                <span>共 {data.matchups.total} 组 · 第 {data.matchups.page} / {matchupPages} 页</span>
                <Button disabled={page <= 1} onClick={() => setPage(p => Math.max(1, p - 1))}>上一页</Button>
                <Button disabled={page >= matchupPages} onClick={() => setPage(p => p + 1)}>下一页</Button>
              </div>
            </>}
          </Panel>
        )}
  </div>
}
