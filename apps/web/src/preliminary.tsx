import { Fragment, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ApiError } from './api'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { apiGet } from './r4-modules-api'
import { Button, Empty, ErrorNotice, Heading, Icon, Panel, Pending, Status, formatScore, formatTime, versionLabel } from './ui'
import { PreliminaryLiveTv } from './preliminary-live-tv'
import './preliminary.css'

type Tab = 'standings' | 'matches' | 'matchups'
type ZoneFilter = 'all' | 'top8' | 'live'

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

type TeamSnapshot = {
  rank: number
  seriesPoints: number
  seriesPlayed: number
  sbScore: number
}

type RowDelta = {
  rankDelta: number
  pointsDelta: number
  flashUntil: number
}

const POLL_INTERVAL_MS = 15_000
const FLASH_DURATION_MS = 2_800
const STAGE_STORAGE_KEY = 'tsr-prelim-stage-mode'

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

function fmtClock(ts: number): string {
  const d = new Date(ts)
  const hh = String(d.getHours()).padStart(2, '0')
  const mm = String(d.getMinutes()).padStart(2, '0')
  const ss = String(d.getSeconds()).padStart(2, '0')
  return `${hh}:${mm}:${ss}`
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

function RecordBar({ wins, draws, losses }: { wins: number; draws: number; losses: number }) {
  const total = wins + draws + losses
  if (total <= 0) return <div className="prelim-wdl-bar is-empty" aria-hidden="true" />
  const wPct = (wins / total) * 100
  const dPct = (draws / total) * 100
  const lPct = (losses / total) * 100
  return (
    <div className="prelim-wdl-bar" aria-hidden="true" title={`${wins}胜 ${draws}平 ${losses}负`}>
      {wPct > 0 && <span className="seg-w" style={{ width: `${wPct}%` }} />}
      {dPct > 0 && <span className="seg-d" style={{ width: `${dPct}%` }} />}
      {lPct > 0 && <span className="seg-l" style={{ width: `${lPct}%` }} />}
    </div>
  )
}

function buildCutlineSummary(own: StandingRow, all: StandingRow[]): string {
  const r4 = all[3]
  const r5 = all[4]
  const r8 = all[7]
  const r9 = all[8]
  if (own.rank <= 4) {
    if (!r5) return '当前位列一档种子池（Top 4 · 线下平等双败）'
    const lead = own.seriesPoints - r5.seriesPoints
    return lead > 0
      ? `一档种子池（Top 4）· 领先第 5 名 +${lead} 分`
      : '一档种子池（Top 4）· 与第 5 名同分，凭破平领先'
  }
  if (own.rank <= 8) {
    const to4 = r4 ? Math.max(0, r4.seriesPoints - own.seriesPoints) : 0
    const lead9 = r9 ? own.seriesPoints - r9.seriesPoints : 0
    const gap4Text = to4 > 0 ? `距一档种子差 ${to4} 分` : '与第 4 名同分（看破平）'
    const lead9Text = r9 ? (lead9 > 0 ? `领先第 9 名 +${lead9} 分` : '与第 9 名同分') : ''
    return lead9Text ? `二档挑战池（Top 8）· ${gap4Text} · ${lead9Text}` : `二档挑战池（Top 8）· ${gap4Text}`
  }
  const to8 = r8 ? Math.max(0, r8.seriesPoints - own.seriesPoints) : 0
  const to4 = r4 ? Math.max(0, r4.seriesPoints - own.seriesPoints) : 0
  return `距决赛晋级线（第 8 名）差 ${to8} 分 · 距一档种子（第 4 名）差 ${to4} 分`
}

export function PreliminaryPage({ session }: { session: Session }) {
  const [tab, setTab] = useState<Tab>('standings')
  const [eventName, setEventName] = useState('')
  const [roundName, setRoundName] = useState('')
  const [status, setStatus] = useState('')
  const [search, setSearch] = useState('')
  const [settled, setSettled] = useState('')
  const [standingsQuery, setStandingsQuery] = useState('')
  const [zoneFilter, setZoneFilter] = useState<ZoneFilter>('all')
  const [page, setPage] = useState(1)
  const [autoRefresh, setAutoRefresh] = useState(true)
  const [stageMode, setStageMode] = useState<boolean>(() => {
    try {
      return localStorage.getItem(STAGE_STORAGE_KEY) === '1'
    } catch {
      return false
    }
  })
  const [theaterFullscreen, setTheaterFullscreen] = useState(false)
  const [nowMs, setNowMs] = useState(() => Date.now())
  const [highlightedTeamId, setHighlightedTeamId] = useState<string | null>(null)
  const [deltas, setDeltas] = useState<Record<string, RowDelta>>({})

  const pageSize = 30
  const prevSnapshotRef = useRef<Map<string, TeamSnapshot>>(new Map())
  const prevTopRef = useRef<Map<string, number>>(new Map())
  const rowRefs = useRef<Map<string, HTMLTableRowElement>>(new Map())
  const lastUpdatedAtRef = useRef<number>(0)

  useEffect(() => {
    try {
      localStorage.setItem(STAGE_STORAGE_KEY, stageMode ? '1' : '0')
    } catch { /* Storage is optional. */ }
  }, [stageMode])

  useEffect(() => {
    if (!theaterFullscreen) return
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setTheaterFullscreen(false)
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [theaterFullscreen])

  useEffect(() => {
    const timer = window.setTimeout(() => {
      setSettled(search.trim())
      setPage(1)
    }, 200)
    return () => window.clearTimeout(timer)
  }, [search])

  const query = new URLSearchParams({ view: tab, page: String(page), pageSize: String(pageSize) })
  if (eventName) query.set('eventName', eventName)
  if (tab !== 'standings') {
    if (roundName) query.set('roundName', roundName)
    if (status) query.set('status', status)
    if (settled) query.set('team', settled)
  }

  const overview = useQuery({
    queryKey: [...scope(session), 'preliminary-overview', eventName, tab === 'standings' ? '' : roundName, tab === 'standings' ? '' : status, tab === 'standings' ? '' : settled, tab, tab === 'standings' ? 1 : page],
    queryFn: ({ signal }) => apiGet<OverviewResponse>('/api/preliminary/overview?' + query.toString(), signal),
    refetchInterval: q => {
      if (!autoRefresh) return false
      const s = q.state.data?.summary
      return s && (s.runningBo2 + s.queuedBo2 > 0) ? POLL_INTERVAL_MS : false
    },
    refetchIntervalInBackground: false,
  })
  useExpireOnUnauthorized(overview.error)

  const data = overview.data
  const summary = data?.summary
  const isLive = Boolean(summary && (summary.runningBo2 + summary.queuedBo2 > 0))

  // 1-second lightweight tick only for countdown & flash expiration
  useEffect(() => {
    const hasActiveFlash = Object.values(deltas).some(d => d.flashUntil > Date.now())
    if (!(isLive && autoRefresh) && !hasActiveFlash) return
    const id = window.setInterval(() => setNowMs(Date.now()), 1000)
    return () => window.clearInterval(id)
  }, [isLive, autoRefresh, deltas])

  // Compute rank & score deltas across polls
  useEffect(() => {
    if (!data?.standings?.length || overview.dataUpdatedAt === lastUpdatedAtRef.current) return
    lastUpdatedAtRef.current = overview.dataUpdatedAt
    const prev = prevSnapshotRef.current
    const now = Date.now()

    if (prev.size > 0) {
      const nextDeltas: Record<string, RowDelta> = {}
      let anyChange = false
      for (const row of data.standings) {
        const old = prev.get(row.teamId)
        if (!old) continue
        const rankDelta = old.rank - row.rank
        const pointsDelta = row.seriesPoints - old.seriesPoints
        if (rankDelta !== 0 || pointsDelta !== 0) {
          anyChange = true
          nextDeltas[row.teamId] = {
            rankDelta,
            pointsDelta,
            flashUntil: now + FLASH_DURATION_MS,
          }
        }
      }
      if (anyChange) {
        setDeltas(nextDeltas)
        setNowMs(now)
      }
    }

    const updated = new Map<string, TeamSnapshot>()
    for (const row of data.standings) {
      updated.set(row.teamId, {
        rank: row.rank,
        seriesPoints: row.seriesPoints,
        seriesPlayed: row.seriesPlayed,
        sbScore: row.sbScore,
      })
    }
    prevSnapshotRef.current = updated
  }, [data?.standings, overview.dataUpdatedAt])

  const liveMatches = useMemo(() => {
    const items = data?.matches?.items ?? []
    return items.filter(m => m.status === 'running')
  }, [data?.matches?.items])

  const recentCompleted = useMemo(() => {
    const items = data?.matches?.items ?? []
    return items.filter(m => m.status === 'completed').slice(0, 6)
  }, [data?.matches?.items])

  const liveTeamIds = useMemo(() => {
    const set = new Set<string>()
    for (const m of liveMatches) {
      set.add(m.teamAId)
      set.add(m.teamBId)
    }
    return set
  }, [liveMatches])

  const filteredStandings = useMemo(() => {
    const rows = data?.standings ?? []
    const needle = standingsQuery.trim().toLowerCase()
    return rows.filter(row => {
      if (zoneFilter === 'top8' && row.rank > 8) return false
      if (zoneFilter === 'live' && !liveTeamIds.has(row.teamId)) return false
      if (needle && !row.teamName.toLowerCase().includes(needle) && !row.teamId.toLowerCase().includes(needle)) {
        return false
      }
      return true
    })
  }, [data?.standings, standingsQuery, zoneFilter, liveTeamIds])

  const showCutlines = !standingsQuery.trim() && zoneFilter !== 'live'

  // Zero-dependency GPU FLIP animation for smooth standings overtaking
  useLayoutEffect(() => {
    if (tab !== 'standings') {
      prevTopRef.current.clear()
      return
    }
    const reduced = typeof window !== 'undefined' && window.matchMedia?.('(prefers-reduced-motion: reduce)').matches
    const nextTops = new Map<string, number>()

    for (const [teamId, tr] of rowRefs.current.entries()) {
      const rect = tr.getBoundingClientRect()
      nextTops.set(teamId, rect.top)
      if (reduced) continue
      const prevTop = prevTopRef.current.get(teamId)
      if (prevTop === undefined) continue
      const dy = prevTop - rect.top
      if (Math.abs(dy) >= 2 && Math.abs(dy) <= 1600) {
        tr.style.transition = 'none'
        tr.style.transform = `translate3d(0, ${dy}px, 0)`
        tr.style.willChange = 'transform'
        // Force style flush once per moving row
        void tr.getBoundingClientRect()
        tr.style.transition = 'transform 520ms cubic-bezier(0.22, 1, 0.36, 1)'
        tr.style.transform = 'translate3d(0, 0, 0)'
        const cleanup = () => {
          tr.style.transition = ''
          tr.style.transform = ''
          tr.style.willChange = ''
        }
        window.setTimeout(cleanup, 560)
      }
    }
    prevTopRef.current = nextTops
  }, [filteredStandings, tab])

  const plannedMatchups = summary && summary.teamCount >= 2
    ? (summary.teamCount * (summary.teamCount - 1)) / 2
    : (summary?.totalMatchups ?? 0)
  const effectiveTotalMatchups = summary ? Math.max(summary.totalMatchups, plannedMatchups) : 0
  const progressPct = summary && effectiveTotalMatchups > 0
    ? Math.min(100, (summary.decidedMatchups / effectiveTotalMatchups) * 100)
    : 0
  const isRollingWindow = Boolean(summary && plannedMatchups > summary.totalMatchups)

  const countdownSec = isLive && autoRefresh && overview.dataUpdatedAt > 0
    ? Math.max(0, Math.ceil((overview.dataUpdatedAt + POLL_INTERVAL_MS - nowMs) / 1000))
    : null

  const ownRow = useMemo(() => {
    if (!session.teamId || !data?.standings?.length) return null
    return data.standings.find(r => r.teamId === session.teamId) ?? null
  }, [session.teamId, data?.standings])

  const matchPages = data ? Math.max(1, Math.ceil(data.matches.total / data.matches.pageSize)) : 1
  const matchupPages = data ? Math.max(1, Math.ceil(data.matchups.total / data.matchups.pageSize)) : 1

  const filterByTeam = (teamName: string) => {
    setSearch(teamName)
    setSettled(teamName)
    setPage(1)
    setTab('matches')
  }

  const jumpToOwnTeam = () => {
    if (!ownRow) return
    setStandingsQuery('')
    setZoneFilter('all')
    setHighlightedTeamId(ownRow.teamId)
    window.setTimeout(() => {
      const el = rowRefs.current.get(ownRow.teamId)
      el?.scrollIntoView({ behavior: 'smooth', block: 'center' })
    }, 40)
    window.setTimeout(() => setHighlightedTeamId(curr => curr === ownRow.teamId ? null : curr), 2200)
  }

  const pageCls = [
    'prelim-page',
    stageMode ? 'is-stage' : '',
    theaterFullscreen ? 'is-theater' : '',
  ].filter(Boolean).join(' ')

  return <div className={pageCls}>
    <div className="prelim-shell">
      <Heading
        channel={isLive ? '正式赛事 · 实时滚榜直播' : '正式赛事 · 初赛正式成绩公示'}
        title={isLive ? '初赛动态滚榜与观战' : '初赛正式榜单与公开观战'}
        detail={`${summary?.teamCount ?? 61} 支正式参赛战队全员单循环（3 种子双边 Bo2 · 2:0 早停），已按 4 级破平规则结算正式成绩并开放 2D/3D 公开回放。`}
        right={<div className="prelim-head-actions">
          <Link
            to="/board"
            search={ownRow ? { team: ownRow.teamName } : {}}
            className="button button-secondary"
            title="打开免登录公开滚榜并生成炫耀战报卡"
          >
            <Icon name="trophy" />免登分享榜 / 炫耀卡
          </Link>
          <Button
            variant={stageMode ? 'primary' : 'secondary'}
            onClick={() => setStageMode(v => !v)}
            title="切换雪山默认画风与暗夜转播大屏画风"
          >
            <Icon name="radio" />{stageMode ? '暗夜大屏 · 开' : '暗夜大屏模式'}
          </Button>
          <Button
            variant="secondary"
            onClick={() => {
              if (!theaterFullscreen) setStageMode(true)
              setTheaterFullscreen(v => !v)
            }}
            title={theaterFullscreen ? '退出全屏观战 (Esc)' : '全屏大屏投屏模式'}
          >
            <Icon name={theaterFullscreen ? 'close' : 'expand'} />{theaterFullscreen ? '退出全屏' : '全屏大屏'}
          </Button>
          <Button onClick={() => void overview.refetch()} disabled={overview.isFetching}>
            {overview.isFetching ? '同步中…' : '立即刷新'}
          </Button>
        </div>}
      />

      {summary && <section className="prelim-hero-board" aria-label="初赛实时进度总览">
        <div className="prelim-progress-bar-card">
          <div className="prelim-progress-top">
            <div className="prelim-live-status">
              <span className={'prelim-live-dot ' + (isLive ? 'is-live' : 'is-done')} aria-hidden="true" />
              <strong>{isLive ? '初赛实时滚榜进行中' : `初赛正式成绩已公示（${summary.teamCount} 支正式参赛战队）`}</strong>
              <span className="prelim-progress-pct mono">{progressPct.toFixed(1)}%</span>
            </div>
            <div className="prelim-poll-controls">
              {overview.dataUpdatedAt > 0 && (
                <span className="prelim-updated-at mono">更新于 {fmtClock(overview.dataUpdatedAt)}</span>
              )}
              {isLive && (
                <button
                  type="button"
                  className={'prelim-auto-btn ' + (autoRefresh ? 'is-on' : 'is-off')}
                  onClick={() => setAutoRefresh(v => !v)}
                >
                  {autoRefresh
                    ? `自动滚榜 · ${countdownSec !== null ? `${countdownSec}s` : '15s'}`
                    : '自动滚榜已暂停'}
                </button>
              )}
            </div>
          </div>
          <div className="prelim-meter" role="progressbar" aria-valuenow={Math.round(progressPct)} aria-valuemin={0} aria-valuemax={100}>
            <div className="prelim-meter-fill" style={{ width: `${progressPct}%` }} />
          </div>
          <div className="prelim-stats-strip">
            <article className="prelim-stat">
              <span>参赛战队</span>
              <strong className="mono">{summary.teamCount}</strong>
              <small>全员单循环共 {effectiveTotalMatchups.toLocaleString()} 组</small>
            </article>
            <article className="prelim-stat">
              <span>已决大场 / 全赛程</span>
              <strong className="mono">{summary.decidedMatchups.toLocaleString()} / {effectiveTotalMatchups.toLocaleString()}</strong>
              <small>{isRollingWindow ? `滚动窗口已排入 ${summary.totalMatchups} 组` : '全部对阵已排入赛程'}</small>
            </article>
            <article className="prelim-stat">
              <span>已完成 Bo2</span>
              <strong className="mono">{summary.completedBo2.toLocaleString()}</strong>
              <small>{summary.failedBo2 > 0 ? `处理失败 ${summary.failedBo2} 场` : '含双边红蓝比分与公开回放'}</small>
            </article>
            <article className="prelim-stat">
              <span>激战中 / 排队中</span>
              <strong className="mono">{summary.runningBo2} / {summary.queuedBo2}</strong>
              <small>{isLive ? '双并发引擎全速推进中' : '当前无排队正式赛'}</small>
            </article>
          </div>
        </div>

        {(liveMatches.length > 0 || recentCompleted.length > 0) && (
          <div className="prelim-feed-grid" aria-label="实时战况播报">
            {liveMatches.length > 0 && (
              <section className="prelim-feed-box is-live-box">
                <header className="prelim-feed-head">
                  <span className="prelim-ticker-label">
                    <span className="prelim-live-dot is-live" aria-hidden="true" />
                    正在激战（{liveMatches.length} 场并行）
                  </span>
                  <button type="button" className="prelim-ticker-more" onClick={() => setTab('matches')}>
                    全部赛况 →
                  </button>
                </header>
                <div className="prelim-feed-list">
                  {liveMatches.map(m => (
                    <Link
                      key={m.id}
                      to="/matches/$matchId"
                      params={{ matchId: m.id }}
                      search={{ game: 1 }}
                      className="prelim-feed-row is-running"
                    >
                      <span className="feed-team is-left">{m.teamAName}</span>
                      <span className="feed-vs mono">LIVE</span>
                      <span className="feed-team is-right">{m.teamBName}</span>
                    </Link>
                  ))}
                </div>
              </section>
            )}

            {recentCompleted.length > 0 && (
              <section className="prelim-feed-box">
                <header className="prelim-feed-head">
                  <span className="prelim-ticker-label">刚刚完赛 · 点击观战</span>
                  <button type="button" className="prelim-ticker-more" onClick={() => setTab('matches')}>
                    全部赛果 →
                  </button>
                </header>
                <div className="prelim-feed-recent-grid">
                  {recentCompleted.slice(0, 4).map(m => (
                    <Link
                      key={m.id}
                      to="/matches/$matchId"
                      params={{ matchId: m.id }}
                      search={{ game: 1 }}
                      className="prelim-feed-row"
                    >
                      <span className={'feed-team is-left' + (m.winnerTeam === 0 ? ' is-win' : '')}>{m.teamAName}</span>
                      <strong className="feed-score mono">
                        {m.totalScoreHalfPoints ? `${fmtHalf(m.totalScoreHalfPoints[0])}:${fmtHalf(m.totalScoreHalfPoints[1])}` : '—'}
                      </strong>
                      <span className={'feed-team is-right' + (m.winnerTeam === 1 ? ' is-win' : '')}>{m.teamBName}</span>
                    </Link>
                  ))}
                </div>
              </section>
            )}
          </div>
        )}
      </section>}

      {data && data.matches.items.length > 0 && (
        <PreliminaryLiveTv
          matches={data.matches.items}
          standings={data.standings}
          ownTeamId={session.teamId}
          isLiveTournament={isLive}
          session={session}
        />
      )}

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
          <p className="muted">前 <strong>8</strong> 名晋级线下八强平等双败决赛（全员从胜者组两条命起跑）：前 <strong>4</strong> 名为一档种子池，第 <strong>5–8</strong> 名为二档挑战池，首轮分档保护抽签对阵。</p>
        </div>
      </details>

      <div className="prelim-toolbar">
        <div className="prelim-tabs" role="tablist" aria-label="初赛视图切换">
          <Button role="tab" aria-selected={tab === 'standings'} variant={tab === 'standings' ? 'primary' : 'secondary'}
            data-testid="prelim-tab-standings" onClick={() => { setTab('standings'); setPage(1) }}>
            <Icon name="trophy" />实时滚榜
          </Button>
          <Button role="tab" aria-selected={tab === 'matches'} variant={tab === 'matches' ? 'primary' : 'secondary'}
            data-testid="prelim-tab-matches" onClick={() => { setTab('matches'); setPage(1) }}>
            <Icon name="play" />每局比分 &amp; 观战
          </Button>
          <Button role="tab" aria-selected={tab === 'matchups'} variant={tab === 'matchups' ? 'primary' : 'secondary'}
            data-testid="prelim-tab-matchups" onClick={() => { setTab('matchups'); setPage(1) }}>
            <Icon name="grid" />大场对阵汇总
          </Button>
        </div>

        <div className="prelim-filters">
          {data && data.events.length > 1 && <label>
            赛事筛选
            <select value={eventName} onChange={e => { setEventName(e.target.value); setRoundName(''); setPage(1) }}>
              <option value="">全部正式赛事</option>
              {data.events.map(name => <option key={name} value={name}>{name}</option>)}
            </select>
          </label>}
          {tab === 'standings' ? <>
            <div className="prelim-zone-pills" role="group" aria-label="榜单分区筛选">
              <button type="button" className={zoneFilter === 'all' ? 'is-active' : ''} onClick={() => setZoneFilter('all')}>
                全部 ({data?.standings.length ?? 0})
              </button>
              <button type="button" className={zoneFilter === 'top8' ? 'is-active' : ''} onClick={() => setZoneFilter('top8')}>
                晋级区 Top 8
              </button>
              {liveTeamIds.size > 0 && (
                <button type="button" className={zoneFilter === 'live' ? 'is-active' : ''} onClick={() => setZoneFilter('live')}>
                  激战中 ({liveTeamIds.size})
                </button>
              )}
            </div>
            <label className="prelim-search prelim-search-inline">
              <span className="sr-only">搜索榜单队伍</span>
              <input type="search" maxLength={60} placeholder="快速检索战队名称…"
                value={standingsQuery} onChange={e => setStandingsQuery(e.target.value)} />
            </label>
          </> : <>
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
      </div>

      {overview.isPending ? <Pending>正在连接初赛实时滚榜数据…</Pending>
        : overview.isError && overview.error instanceof ApiError && overview.error.status === 403 ? (
          <Empty title="初赛观战尚未开放">初赛正式开始后将开放公开观战与积分公示。</Empty>
        )
        : overview.isError || !data ? <ErrorNotice error={overview.error} retry={() => void overview.refetch()} />
          : tab === 'standings' ? (
            <>
              {ownRow && (() => {
                const ownDelta = deltas[ownRow.teamId]
                return <section className="prelim-own-spotlight" aria-label="本队实时排位卡片">
                  <div className="own-spot-rank">
                    <span className="own-spot-label">本队当前排位</span>
                    <div className="own-spot-num mono">
                      <strong>#{ownRow.rank}</strong>
                      {ownDelta && ownDelta.rankDelta !== 0 ? (
                        <span className={'prelim-delta ' + (ownDelta.rankDelta > 0 ? 'is-up' : 'is-down')}>
                          {ownDelta.rankDelta > 0 ? `▲${ownDelta.rankDelta}` : `▼${Math.abs(ownDelta.rankDelta)}`}
                        </span>
                      ) : null}
                    </div>
                  </div>
                  <div className="own-spot-main">
                    <div className="own-spot-title">
                      <strong>{ownRow.teamName}</strong>
                      {liveTeamIds.has(ownRow.teamId) && <span className="prelim-live-pill">LIVE</span>}
                      {ownRow.bracketZone === 'winner' && <span className="prelim-zone zone-winner">一档种子</span>}
                      {ownRow.bracketZone === 'loser' && <span className="prelim-zone zone-loser">二档挑战</span>}
                    </div>
                    <p className="own-spot-gap">{buildCutlineSummary(ownRow, data.standings)}</p>
                  </div>
                  <div className="own-spot-metrics mono">
                    <div><span>大场积分</span><strong>{ownRow.seriesPoints}</strong></div>
                    <div><span>大场战绩</span><strong>{ownRow.seriesWins}-{ownRow.seriesDraws}-{ownRow.seriesLosses}</strong></div>
                    <div><span>SB 加权</span><strong>{ownRow.sbScore.toFixed(1)}</strong></div>
                    <div><span>Bo2 净胜</span><strong>{ownRow.bo2NetWins > 0 ? `+${ownRow.bo2NetWins}` : ownRow.bo2NetWins}</strong></div>
                  </div>
                  <div className="own-spot-actions">
                    <Link to="/board" search={{ team: ownRow.teamName }} className="button button-secondary">炫耀战报卡</Link>
                    <Button variant="secondary" onClick={jumpToOwnTeam}>定位到本队</Button>
                    <Button variant="primary" onClick={() => filterByTeam(ownRow.teamName)}>本队赛果</Button>
                  </div>
                </section>
              })()}

              <Panel
                title={isLive ? '初赛实时积分滚榜' : '初赛正式积分榜单'}
                caption={isLive
                  ? '名次变动自动平滑超车并标注升降；点击任意战队查看该队全部双边 Bo2 比分与 2D/3D 公开回放。'
                  : '依据 4 级破平规则最终结算（前 8 晋级线下平等双败决赛：1–4 名一档种子、5–8 名二档挑战）；点击任意战队查看全部双边 Bo2 比分与 2D/3D 公开回放。'}
              >
                {!filteredStandings.length ? (
                  <Empty title={data.standings.length ? '未找到匹配战队' : '暂无正式赛积分记录'}>
                    {data.standings.length ? '可清空检索关键词或切回「全部」查看完整榜单。' : '裁判排期并完成正式赛后，积分榜将在此实时滚动公示。'}
                  </Empty>
                ) : (
                  <div className="prelim-table-wrap">
                    <table className="prelim-table prelim-standings-table" data-testid="prelim-standings-table">
                      <thead>
                        <tr>
                          <th className="col-rank">排名</th>
                          <th className="col-team">战队</th>
                          <th className="col-record prelim-hide-sm">大场战绩（胜 / 平 / 负）</th>
                          <th className="col-pts">积分</th>
                          <th className="col-sb prelim-hide-sm">SB 分</th>
                          <th className="col-bo2 prelim-hide-md">Bo2 战绩（净胜场）</th>
                          <th className="col-diff prelim-hide-md">场均净胜分</th>
                        </tr>
                      </thead>
                      <tbody>
                        {filteredStandings.map((row, idx) => {
                          const isOwn = session.teamId !== null && row.teamId === session.teamId
                          const isPlaying = liveTeamIds.has(row.teamId)
                          const d = deltas[row.teamId]
                          const isFlashing = Boolean(d && d.flashUntil > nowMs)
                          const flashCls = isFlashing && d
                            ? (d.rankDelta > 0 ? 'is-climb' : d.rankDelta < 0 ? 'is-drop' : d.pointsDelta > 0 ? 'is-score-bump' : '')
                            : ''
                          const tierCls = row.rank === 1 ? 'tier-gold'
                            : row.rank === 2 ? 'tier-silver'
                              : row.rank === 3 ? 'tier-bronze'
                                : row.rank <= 4 ? 'tier-winner'
                                  : row.rank <= 8 ? 'tier-loser'
                                    : ''
                          const rowCls = [
                            'prelim-standing-row',
                            tierCls,
                            isOwn ? 'is-own' : '',
                            isPlaying ? 'is-playing' : '',
                            highlightedTeamId === row.teamId ? 'is-spotlight-ping' : '',
                            flashCls,
                          ].filter(Boolean).join(' ')

                          const nextRow = filteredStandings[idx + 1]
                          const afterWinnerCut = showCutlines && row.rank === 4 && nextRow && nextRow.rank > 4
                          const afterLoserCut = showCutlines && row.rank === 8 && nextRow && nextRow.rank > 8

                          return <Fragment key={row.teamId}>
                            <tr
                              className={rowCls}
                              ref={el => {
                                if (el) rowRefs.current.set(row.teamId, el)
                                else rowRefs.current.delete(row.teamId)
                              }}
                            >
                              <td className="col-rank">
                                <div className="prelim-rank-cell mono">
                                  <span className={'prelim-rank-pill ' + tierCls}>{row.rank}</span>
                                  {d && d.rankDelta !== 0 && (
                                    <span className={'prelim-delta ' + (d.rankDelta > 0 ? 'is-up' : 'is-down')} title={d.rankDelta > 0 ? `上升 ${d.rankDelta} 名` : `下降 ${Math.abs(d.rankDelta)} 名`}>
                                      {d.rankDelta > 0 ? `▲${d.rankDelta}` : `▼${Math.abs(d.rankDelta)}`}
                                    </span>
                                  )}
                                </div>
                              </td>
                              <td className="col-team">
                                <div className="prelim-team-wrap">
                                  <div className="prelim-team-cell">
                                    <button type="button" className="prelim-team-btn" onClick={() => filterByTeam(row.teamName)}>
                                      {row.teamName}
                                    </button>
                                    {isPlaying && <span className="prelim-live-pill" title="当前正在进行正式赛">LIVE</span>}
                                    {isOwn && <span className="prelim-zone zone-own">本队</span>}
                                    {row.bracketZone === 'winner' && <span className="prelim-zone zone-winner prelim-hide-sm">一档种子</span>}
                                    {row.bracketZone === 'loser' && <span className="prelim-zone zone-loser prelim-hide-sm">二档挑战</span>}
                                    {row.disqualified && <span className="muted">（已取消资格）</span>}
                                  </div>
                                  <div className="prelim-mobile-sub mono">
                                    <span>{row.seriesWins}胜{row.seriesDraws}平{row.seriesLosses}负 · SB {row.sbScore.toFixed(1)}</span>
                                    <RecordBar wins={row.seriesWins} draws={row.seriesDraws} losses={row.seriesLosses} />
                                  </div>
                                </div>
                              </td>
                              <td className="col-record prelim-hide-sm">
                                <div className="prelim-record-cell mono">
                                  <span>
                                    <strong>{row.seriesPlayed}</strong>
                                    <small className="muted"> 场 · </small>
                                    <em className="wdl-w">{row.seriesWins}</em>/<em className="wdl-d">{row.seriesDraws}</em>/<em className="wdl-l">{row.seriesLosses}</em>
                                  </span>
                                  <RecordBar wins={row.seriesWins} draws={row.seriesDraws} losses={row.seriesLosses} />
                                </div>
                              </td>
                              <td className="col-pts mono">
                                <div className="prelim-pts-cell">
                                  <strong>{row.seriesPoints}</strong>
                                  {isFlashing && d && d.pointsDelta > 0 && (
                                    <span className="prelim-pts-pop">+{d.pointsDelta}</span>
                                  )}
                                </div>
                              </td>
                              <td className="col-sb prelim-hide-sm mono">{row.sbScore.toFixed(1)}</td>
                              <td className="col-bo2 prelim-hide-md mono">
                                <span>{row.bo2Wins}胜 {row.bo2Draws}平 {row.bo2Losses}负</span>
                                <span className={'prelim-net-tag ' + (row.bo2NetWins > 0 ? 'is-pos' : row.bo2NetWins < 0 ? 'is-neg' : '')}>
                                  {row.bo2NetWins > 0 ? `+${row.bo2NetWins}` : row.bo2NetWins}
                                </span>
                              </td>
                              <td className="col-diff prelim-hide-md mono">
                                {row.bo2Played > 0 ? (
                                  <span className={row.avgBo2ScoreDiff > 0 ? 'prelim-score-win' : row.avgBo2ScoreDiff < 0 ? 'prelim-score-loss' : ''}>
                                    {fmtSigned(row.avgBo2ScoreDiff, 2)}
                                    <small className="muted"> ({row.bo2Played})</small>
                                  </span>
                                ) : '—'}
                              </td>
                            </tr>
                            {afterWinnerCut && (
                              <tr className="prelim-cutline-row cut-winner" aria-label="一档种子池分界线">
                                <td colSpan={7}>
                                  <div className="prelim-cutline-inner">
                                    <span>▲ 一档种子池 · TOP 4（分档保护抽签种子）</span>
                                  </div>
                                </td>
                              </tr>
                            )}
                            {afterLoserCut && (
                              <tr className="prelim-cutline-row cut-loser" aria-label="决赛晋级线">
                                <td colSpan={7}>
                                  <div className="prelim-cutline-inner">
                                    <span>▲ 决赛晋级线 · TOP 8（线下八强平等双败 · 均两条命）</span>
                                  </div>
                                </td>
                              </tr>
                            )}
                          </Fragment>
                        })}
                      </tbody>
                    </table>
                  </div>
                )}
              </Panel>
            </>
          ) : tab === 'matches' ? (
            <Panel title="每局比分公示与在线观战" caption={`共 ${data.matches.total} 场正式 Bo2；点击「观战」打开 2D 战术雷达或 3D 公开回放。`}>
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
                              <strong className="mono">{fmtHalf(m.totalScoreHalfPoints[0])} : {fmtHalf(m.totalScoreHalfPoints[1])}</strong>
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
            <Panel title="大场对阵汇总" caption={`共 ${data.matchups.total} 组已排入交锋；展示每对战队的小场总分（3 种子双边 Bo2，2:0 早停）与逐场比分。`}>
              {!data.matchups.items.length ? <Empty title="没有匹配的对阵汇总">可调整筛选条件后重试。</Empty> : <>
                <ul className="prelim-matchup-list" data-testid="prelim-matchup-list">
                  {data.matchups.items.map(mu => (
                    <li key={mu.pairKey} className="prelim-matchup-card">
                      <div className="prelim-matchup-head">
                        <div className="prelim-matchup-title">
                          <strong className={mu.winnerSide === 0 ? 'prelim-score-win' : ''}>{mu.teamAName}</strong>
                          <span className="prelim-matchup-score mono">{fmtBo2Half(mu.bo2HalfPointsA)} : {fmtBo2Half(mu.bo2HalfPointsB)}</span>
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
                            <div className="prelim-bo2-scores mono">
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
  </div>
}
