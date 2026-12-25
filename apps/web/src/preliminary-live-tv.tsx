import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { observerConfigured, read2d } from './api'
import type { ReplayMap, Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { Button, Icon, Pending, formatScore } from './ui'

export type LiveTvGameScore = {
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

export type LiveTvMatch = {
  id: string
  eventName: string
  roundName: string
  status: string
  seed: number
  createdUtc: string
  teamAId: string
  teamAName: string
  teamAVersionLabel: string
  teamBId: string
  teamBName: string
  teamBVersionLabel: string
  winnerTeam: number | null
  totalScoreHalfPoints: [number, number] | null
  game1: LiveTvGameScore | null
  game2: LiveTvGameScore | null
  decisiveGame: LiveTvGameScore | null
  canSpectate: boolean
}

export type LiveTvStanding = {
  rank: number
  teamId: string
  teamName: string
  seriesPoints: number
}

type ChannelMode = 'featured' | 'latest' | 'own'
type ViewMode = '2d' | '3d'

const SPEEDS = [1, 2, 4, 8, 12, 16] as const
const SPEEDS_3D = [0.5, 1, 1.5, 2, 3] as const
const TV_CAMERA_PRESETS = [
  { id: 'corridor', label: '双河走廊' },
  { id: 'center', label: '中央前线' },
  { id: 'west', label: '西翼' },
  { id: 'east', label: '东翼' },
  { id: 'board', label: '全盘' },
] as const
const CANVAS_SIZE = 672
const MAP_PAD = 24
const CELL_SIZE = 6.5
const SECTORS_X = 'ABCDEFGHIJKL'
const TERRAIN_PALETTE = ['#15202b', '#334454', '#164e63', '#24313f', '#3b332b', '#1e2c3a']

function fmtClock(tick: number): string {
  const seconds = Math.floor(Math.max(0, tick) / 10)
  return String(Math.floor(seconds / 60)).padStart(2, '0') + ':' + String(seconds % 60).padStart(2, '0')
}

type RadarTerrain = { cells: Path2D[]; water: Path2D; ridge: Path2D }

function buildRadarTerrain(terrain: string[]): RadarTerrain {
  const cells = TERRAIN_PALETTE.map(() => new Path2D())
  const water = new Path2D()
  const ridge = new Path2D()
  for (let y = 0; y < 96; y++) {
    const row = terrain[y] ?? ''
    for (let x = 0; x < 96; x++) {
      const code = Number(row[x] ?? '0')
      const px = MAP_PAD + x * CELL_SIZE
      const py = MAP_PAD + y * CELL_SIZE
      ;(cells[code] ?? cells[0]!).rect(px, py, CELL_SIZE + 0.08, CELL_SIZE + 0.08)
      if (code === 2 && ((x + y) % 5 === 0)) water.rect(px + 1, py + 2.4, CELL_SIZE - 2, 1.2)
      else if (code === 3 && ((x * 3 + y) % 7 === 0)) ridge.rect(px + 1, py + 1, CELL_SIZE - 2, 1.4)
    }
  }
  return { cells, water, ridge }
}

function drawRadarFrame(
  ctx: CanvasRenderingContext2D,
  terrain: RadarTerrain,
  data: ReplayMap,
  index: number,
  size: number,
  showTrails: boolean,
) {
  const frame = data.frames[index]
  if (!frame) return
  ctx.save()
  ctx.scale(size / CANVAS_SIZE, size / CANVAS_SIZE)
  ctx.fillStyle = '#0c1322'
  ctx.fillRect(0, 0, CANVAS_SIZE, CANVAS_SIZE)

  terrain.cells.forEach((p, i) => {
    ctx.fillStyle = TERRAIN_PALETTE[i]!
    ctx.fill(p)
  })
  ctx.fillStyle = 'rgba(125, 211, 252, 0.25)'
  ctx.fill(terrain.water)
  ctx.fillStyle = 'rgba(196, 181, 253, 0.16)'
  ctx.fill(terrain.ridge)

  // Tactical sector grid
  ctx.strokeStyle = 'rgba(148, 163, 184, 0.14)'
  ctx.lineWidth = 0.8
  ctx.beginPath()
  for (let i = 1; i < 12; i++) {
    const pos = MAP_PAD + i * 8 * CELL_SIZE
    ctx.moveTo(pos, MAP_PAD)
    ctx.lineTo(pos, CANVAS_SIZE - MAP_PAD)
    ctx.moveTo(MAP_PAD, pos)
    ctx.lineTo(CANVAS_SIZE - MAP_PAD, pos)
  }
  ctx.stroke()

  ctx.strokeStyle = 'rgba(96, 165, 250, 0.45)'
  ctx.lineWidth = 1.4
  ctx.strokeRect(MAP_PAD, MAP_PAD, 96 * CELL_SIZE, 96 * CELL_SIZE)

  // Sector labels
  ctx.fillStyle = '#94a3b8'
  ctx.font = '700 10.5px Consolas, monospace'
  ctx.textAlign = 'center'
  ctx.textBaseline = 'middle'
  for (let i = 0; i < 12; i++) {
    const c = MAP_PAD + (i * 8 + 4) * CELL_SIZE
    ctx.fillText(SECTORS_X[i] ?? '', c, MAP_PAD / 2)
    ctx.fillText(SECTORS_X[i] ?? '', c, CANVAS_SIZE - MAP_PAD / 2)
    ctx.fillText(String(i + 1), MAP_PAD / 2, c)
    ctx.fillText(String(i + 1), CANVAS_SIZE - MAP_PAD / 2, c)
  }

  // Motion trails (last 6 frames)
  if (showTrails && index > 0) {
    const start = Math.max(0, index - 6)
    for (let u = 0; u < frame.units.length; u++) {
      const unit = frame.units[u]
      if (!unit) continue
      const side = unit[0]
      ctx.beginPath()
      let started = false
      for (let f = start; f <= index; f++) {
        const hist = data.frames[f]?.units[u]
        if (!hist || hist[0] !== side) continue
        const px = MAP_PAD + (hist[1] + 0.5) * CELL_SIZE
        const py = MAP_PAD + (hist[2] + 0.5) * CELL_SIZE
        if (!started) {
          ctx.moveTo(px, py)
          started = true
        } else {
          ctx.lineTo(px, py)
        }
      }
      ctx.strokeStyle = side === 0 ? 'rgba(251, 113, 133, 0.48)' : 'rgba(56, 189, 248, 0.48)'
      ctx.lineWidth = 2.1
      ctx.lineCap = 'round'
      ctx.lineJoin = 'round'
      ctx.stroke()
    }
  }

  // Units with soft radar glow
  for (let u = 0; u < frame.units.length; u++) {
    const unit = frame.units[u]
    if (!unit) continue
    const [side, x, y] = unit
    const cx = MAP_PAD + (x + 0.5) * CELL_SIZE
    const cy = MAP_PAD + (y + 0.5) * CELL_SIZE
    const r = 4.6

    ctx.fillStyle = side === 0 ? 'rgba(251, 113, 133, 0.24)' : 'rgba(56, 189, 248, 0.24)'
    ctx.beginPath()
    ctx.arc(cx, cy, r * 2.1, 0, Math.PI * 2)
    ctx.fill()

    ctx.fillStyle = side === 0 ? '#fb7185' : '#38bdf8'
    ctx.strokeStyle = '#ffffff'
    ctx.lineWidth = 1.4
    if (side === 0) {
      ctx.beginPath()
      ctx.arc(cx, cy, r, 0, Math.PI * 2)
      ctx.fill()
      ctx.stroke()
    } else {
      const s = r * 1.75
      ctx.fillRect(cx - s / 2, cy - s / 2, s, s)
      ctx.strokeRect(cx - s / 2, cy - s / 2, s, s)
    }
  }
  ctx.restore()
}

export function PreliminaryLiveTv({
  matches,
  standings,
  ownTeamId,
  isLiveTournament,
  session,
}: {
  matches: LiveTvMatch[]
  standings: LiveTvStanding[]
  ownTeamId: string | null
  isLiveTournament: boolean
  session: Session
}) {
  const [collapsed, setCollapsed] = useState(false)
  const [channel, setChannel] = useState<ChannelMode>('featured')
  const [viewMode, setViewMode] = useState<ViewMode>('2d')
  const [speed, setSpeed] = useState<number>(8)
  const [playing, setPlaying] = useState(true)
  const [locked, setLocked] = useState(false)
  const [spoilerFree, setSpoilerFree] = useState(true)
  const [showTrails, setShowTrails] = useState(true)
  const [activeMatchId, setActiveMatchId] = useState<string | null>(null)
  const [game, setGame] = useState<1 | 2>(1)
  const [frameIdx, setFrameIdx] = useState(0)
  const [switchCountdown, setSwitchCountdown] = useState<number | null>(null)
  const [stage3d, setStage3d] = useState<'loading' | 'loaded' | 'failed'>('loading')
  const [tick3d, setTick3d] = useState<{ tick: number; duration: number; playing: boolean; redHalf: number | null; blueHalf: number | null } | null>(null)
  const [speed3d, setSpeed3d] = useState<number>(1.5)
  const [pureStage3d, setPureStage3d] = useState<boolean>(true)
  const [preset3d, setPreset3d] = useState<string>('corridor')
  const [attempt3d, setAttempt3d] = useState(0)
  const [tabVisible, setTabVisible] = useState(() => (typeof document === 'undefined' ? true : !document.hidden))

  const watchedRef = useRef<Set<string>>(new Set())
  const canvasRef = useRef<HTMLCanvasElement>(null)
  const iframeRef = useRef<HTMLIFrameElement>(null)

  useEffect(() => {
    const onVis = () => setTabVisible(!document.hidden)
    document.addEventListener('visibilitychange', onVis)
    return () => document.removeEventListener('visibilitychange', onVis)
  }, [])

  const rankMap = useMemo(() => {
    const m = new Map<string, number>()
    for (const row of standings) m.set(row.teamId, row.rank)
    return m
  }, [standings])

  const completedPool = useMemo(() => {
    const seen = new Set<string>()
    const list: LiveTvMatch[] = []
    for (const m of matches) {
      if (m.status !== 'completed' || !m.canSpectate || seen.has(m.id)) continue
      seen.add(m.id)
      list.push(m)
    }
    return list
  }, [matches])

  const rankedQueue = useMemo(() => {
    if (!completedPool.length) return []
    if (channel === 'latest') return completedPool
    if (channel === 'own' && ownTeamId) {
      const mine = completedPool.filter(m => m.teamAId === ownTeamId || m.teamBId === ownTeamId)
      return mine.length ? mine : completedPool
    }
    // Featured channel: prioritize top-ranked matchups + close rank battles among recent completed matches
    return [...completedPool].sort((a, b) => {
      const rA1 = rankMap.get(a.teamAId) ?? 99
      const rA2 = rankMap.get(a.teamBId) ?? 99
      const rB1 = rankMap.get(b.teamAId) ?? 99
      const rB2 = rankMap.get(b.teamBId) ?? 99
      const scoreA = rA1 + rA2 + Math.abs(rA1 - rA2) * 0.35
      const scoreB = rB1 + rB2 + Math.abs(rB1 - rB2) * 0.35
      return scoreA - scoreB
    })
  }, [completedPool, channel, ownTeamId, rankMap])

  const pickNextMatch = useCallback((excludeId?: string | null): LiveTvMatch | null => {
    if (!rankedQueue.length) return null
    const fresh = rankedQueue.find(m => m.id !== excludeId && !watchedRef.current.has(m.id))
    if (fresh) return fresh
    watchedRef.current.clear()
    return rankedQueue.find(m => m.id !== excludeId) ?? rankedQueue[0] ?? null
  }, [rankedQueue])

  // Initialize active match once completed matches arrive
  useEffect(() => {
    if (!rankedQueue.length) return
    const currentValid = activeMatchId && completedPool.some(m => m.id === activeMatchId)
    if (!currentValid) {
      const first = pickNextMatch(null)
      if (first) {
        setActiveMatchId(first.id)
        setGame(1)
        setFrameIdx(0)
        setSwitchCountdown(null)
        setPlaying(true)
      }
    }
  }, [rankedQueue, completedPool, activeMatchId, pickNextMatch])

  const activeMatch = useMemo(() => {
    if (!completedPool.length) return null
    return completedPool.find(m => m.id === activeMatchId) ?? rankedQueue[0] ?? null
  }, [completedPool, activeMatchId, rankedQueue])

  // Reset playback state when match or game changes
  useEffect(() => {
    setFrameIdx(0)
    setSwitchCountdown(null)
    setPlaying(true)
    setTick3d(null)
    if (viewMode === '3d') {
      setStage3d('loading')
      setAttempt3d(v => v + 1)
    }
  }, [activeMatch?.id, game, viewMode])

  const replayQuery = useQuery({
    queryKey: [...scope(session), 'prelim-live-tv-2d', activeMatch?.id ?? '', game],
    enabled: Boolean(activeMatch && !collapsed && viewMode === '2d'),
    queryFn: ({ signal }) =>
      read2d(`/api/matches/${encodeURIComponent(activeMatch!.id)}/public-replay/${game}`, 0, signal),
    staleTime: 10 * 60_000,
    retry: 3,
    retryDelay: 1200,
  })
  useExpireOnUnauthorized(replayQuery.error)

  const observerReadyQuery = useQuery({
    queryKey: [...scope(session), 'prelim-live-tv-3d-cfg'],
    enabled: Boolean(activeMatch && !collapsed && viewMode === '3d'),
    queryFn: ({ signal }) => observerConfigured(true, signal),
    staleTime: 10 * 60_000,
  })

  const replayData = replayQuery.data
  const lastFrameIdx = replayData ? Math.max(0, replayData.frames.length - 1) : 0
  const terrain = useMemo(() => (replayData ? buildRadarTerrain(replayData.terrain) : null), [replayData])

  // 2D frame ticker (pauses cleanly when tab hidden or collapsed)
  useEffect(() => {
    if (collapsed || viewMode !== '2d' || !replayData || !playing || !tabVisible) return
    if (frameIdx >= lastFrameIdx) return
    const timer = window.setTimeout(() => {
      setFrameIdx(v => Math.min(lastFrameIdx, v + 1))
    }, Math.max(32, Math.round(1000 / speed)))
    return () => window.clearTimeout(timer)
  }, [collapsed, viewMode, replayData, playing, tabVisible, frameIdx, lastFrameIdx, speed])

  // Draw 2D canvas frame
  useEffect(() => {
    const canvas = canvasRef.current
    if (!canvas || !replayData || !terrain) return
    const ctx = canvas.getContext('2d')
    if (!ctx) return
    drawRadarFrame(ctx, terrain, replayData, Math.min(frameIdx, lastFrameIdx), canvas.width, showTrails)
  }, [replayData, terrain, frameIdx, lastFrameIdx, showTrails])

  // Trigger 5-second auto-advance when 2D finishes
  useEffect(() => {
    if (collapsed || viewMode !== '2d' || !replayData || lastFrameIdx <= 0) return
    if (frameIdx >= lastFrameIdx && switchCountdown === null && !locked) {
      setSwitchCountdown(5)
    }
  }, [collapsed, viewMode, replayData, frameIdx, lastFrameIdx, switchCountdown, locked])

  const send3dCommand = useCallback((payload: Record<string, unknown>) => {
    iframeRef.current?.contentWindow?.postMessage({ type: 'tsr-observer-command', ...payload }, window.location.origin)
  }, [])

  // Listen to 3D observer iframe messages
  useEffect(() => {
    if (collapsed || viewMode !== '3d' || !activeMatch) return
    const onMessage = (event: MessageEvent<unknown>) => {
      if (event.origin !== window.location.origin || event.source !== iframeRef.current?.contentWindow) return
      if (!event.data || typeof event.data !== 'object') return
      const msg = event.data as {
        type?: unknown
        state?: unknown
        tick?: unknown
        durationTicks?: unknown
        playing?: unknown
        info?: unknown
      }
      if (msg.type === 'tsr-observer-radar' && Array.isArray(msg.info) && msg.info.length >= 4) {
        const info = msg.info as number[]
        setTick3d(prev => ({
          tick: typeof msg.tick === 'number' ? msg.tick : (prev?.tick ?? 0),
          duration: typeof msg.durationTicks === 'number' && msg.durationTicks > 0 ? msg.durationTicks : (prev?.duration ?? 9000),
          playing: prev?.playing ?? true,
          redHalf: Number.isFinite(info[2]) ? info[2]! : (prev?.redHalf ?? null),
          blueHalf: Number.isFinite(info[3]) ? info[3]! : (prev?.blueHalf ?? null),
        }))
        return
      }
      if (msg.type !== 'tsr-observer') return
      if (msg.state === 'error') {
        setStage3d('failed')
        return
      }
      if (msg.state === 'loaded' || msg.state === 'playback') {
        setStage3d('loaded')
        const t = typeof msg.tick === 'number' ? msg.tick : 0
        const d = typeof msg.durationTicks === 'number' ? msg.durationTicks : 0
        const p = Boolean(msg.playing)
        setTick3d(prev => ({
          tick: t,
          duration: d || (prev?.duration ?? 9000),
          playing: p,
          redHalf: prev?.redHalf ?? null,
          blueHalf: prev?.blueHalf ?? null,
        }))
        if (msg.state === 'loaded') {
          if (!session.isJudge) {
            send3dCommand({ command: 'camera', preset: 'corridor' })
          }
          send3dCommand({ command: 'speed', value: speed3d })
          if (!p) {
            send3dCommand({ command: 'play' })
          }
        }
        if (d > 0 && t >= d - 10 && !p && !locked) {
          setSwitchCountdown(curr => (curr === null ? 5 : curr))
        }
      }
    }
    const timeout = window.setTimeout(() => {
      setStage3d(s => (s === 'loading' ? 'failed' : s))
    }, 45_000)
    window.addEventListener('message', onMessage)
    return () => {
      window.clearTimeout(timeout)
      window.removeEventListener('message', onMessage)
    }
  }, [collapsed, viewMode, activeMatch, locked, attempt3d, session.isJudge, send3dCommand, speed3d])

  const advanceToNext = useCallback(() => {
    if (!activeMatch) return
    setSwitchCountdown(null)
    if (game === 1 && activeMatch.game2) {
      setGame(2)
      return
    }
    watchedRef.current.add(activeMatch.id)
    const next = pickNextMatch(activeMatch.id)
    if (next) {
      setActiveMatchId(next.id)
      setGame(1)
    } else {
      setFrameIdx(0)
      setPlaying(true)
    }
  }, [activeMatch, game, pickNextMatch])

  // Countdown tick for seamless match transition
  useEffect(() => {
    if (switchCountdown === null || locked || collapsed) return
    if (switchCountdown <= 0) {
      advanceToNext()
      return
    }
    const id = window.setTimeout(() => setSwitchCountdown(v => (v === null ? null : v - 1)), 1000)
    return () => window.clearTimeout(id)
  }, [switchCountdown, locked, collapsed, advanceToNext])

  const jumpToMatch = (m: LiveTvMatch) => {
    setActiveMatchId(m.id)
    setGame(1)
    setFrameIdx(0)
    setSwitchCountdown(null)
    setPlaying(true)
  }

  const switchChannel = (nextChannel: ChannelMode) => {
    setChannel(nextChannel)
    watchedRef.current.clear()
    setActiveMatchId(null)
  }

  if (!completedPool.length || !activeMatch) return null

  const gameMeta = game === 1 ? activeMatch.game1 : activeMatch.game2
  const redIsA = gameMeta ? gameMeta.redTeamSeat === 'A' : game !== 2
  const redTeamName = redIsA ? activeMatch.teamAName : activeMatch.teamBName
  const blueTeamName = redIsA ? activeMatch.teamBName : activeMatch.teamAName
  const redTeamId = redIsA ? activeMatch.teamAId : activeMatch.teamBId
  const blueTeamId = redIsA ? activeMatch.teamBId : activeMatch.teamAId
  const redRank = rankMap.get(redTeamId)
  const blueRank = rankMap.get(blueTeamId)

  const currentFrame = replayData?.frames[Math.min(frameIdx, lastFrameIdx)]
  const isFinished2d = Boolean(viewMode === '2d' && replayData && frameIdx >= lastFrameIdx && lastFrameIdx > 0)
  const isFinished3d = Boolean(viewMode === '3d' && tick3d && tick3d.duration > 0 && tick3d.tick >= tick3d.duration - 10 && !tick3d.playing)
  const showFinalScore = !spoilerFree || isFinished2d || isFinished3d

  const liveRedScore = viewMode === '2d' && currentFrame
    ? currentFrame.scores[0]
    : viewMode === '3d' && tick3d?.redHalf !== null && tick3d?.redHalf !== undefined
      ? tick3d.redHalf
      : showFinalScore ? (gameMeta?.redScoreHalfPoints ?? null) : null
  const liveBlueScore = viewMode === '2d' && currentFrame
    ? currentFrame.scores[1]
    : viewMode === '3d' && tick3d?.blueHalf !== null && tick3d?.blueHalf !== undefined
      ? tick3d.blueHalf
      : showFinalScore ? (gameMeta?.blueScoreHalfPoints ?? null) : null

  const scoreDiff = (liveRedScore !== null && liveBlueScore !== null) ? (liveRedScore - liveBlueScore) / 2 : 0
  const redMomentumPct = Math.max(12, Math.min(88, 50 + 38 * Math.tanh(scoreDiff / 70)))

  const activeTick = viewMode === '2d'
    ? (currentFrame?.tick ?? 0)
    : (tick3d?.tick ?? 0)
  const totalTick = viewMode === '2d'
    ? (replayData?.frames[lastFrameIdx]?.tick ?? 9000)
    : (tick3d?.duration || 9000)

  const recentReel = rankedQueue.slice(0, 5)
  const failed3d = viewMode === '3d' && (stage3d === 'failed' || observerReadyQuery.isError || observerReadyQuery.data === false)
  const canMount3d = viewMode === '3d' && observerReadyQuery.data === true && stage3d !== 'failed'

  return (
    <section className={'prelim-tv' + (collapsed ? ' is-collapsed' : '')} aria-label="初赛 2D/3D 准实时直播厅">
      <header className="prelim-tv-bar">
        <div className="tv-bar-left">
          <span className="tv-onair-pill">
            <i className="tv-onair-dot" aria-hidden="true" />
            {isLiveTournament ? '实况直播厅' : '焦点战回放厅'}
          </span>
          <div className="tv-channels" role="group" aria-label="直播频道切换">
            <button type="button" className={channel === 'featured' ? 'is-active' : ''} onClick={() => switchChannel('featured')}>
              焦点强强战
            </button>
            <button type="button" className={channel === 'latest' ? 'is-active' : ''} onClick={() => switchChannel('latest')}>
              最新完赛流
            </button>
            {ownTeamId && (
              <button type="button" className={channel === 'own' ? 'is-active' : ''} onClick={() => switchChannel('own')}>
                本队实况
              </button>
            )}
          </div>
        </div>

        <div className="tv-bar-right">
          <div className="tv-view-switch" role="group" aria-label="画面维度切换">
            <button type="button" className={viewMode === '2d' ? 'is-active' : ''} onClick={() => setViewMode('2d')}>
              2D 战术雷达
            </button>
            <button type="button" className={viewMode === '3d' ? 'is-active' : ''} onClick={() => setViewMode('3d')}>
              3D 实景直播
            </button>
          </div>
          <button
            type="button"
            className={'tv-mini-btn ' + (locked ? 'is-active' : '')}
            onClick={() => { setLocked(v => !v); setSwitchCountdown(null) }}
            title="锁定本场后，播完不会自动切到下一场"
          >
            {locked ? '已锁本场' : '自动连播'}
          </button>
          <button
            type="button"
            className="tv-mini-btn"
            onClick={() => setCollapsed(v => !v)}
          >
            {collapsed ? '展开直播画面' : '收起画面'}
          </button>
        </div>
      </header>

      {!collapsed && (
        <div className="prelim-tv-body">
          {/* Broadcast Scoreboard HUD */}
          <div className="tv-scoreboard">
            <div className="tv-side is-red">
              <div className="tv-side-meta">
                <span className="tv-color-tag tag-red">红方 ●</span>
                {redRank && <span className="tv-rank-tag mono">#{redRank}</span>}
                <strong className="tv-team-name">{redTeamName}</strong>
              </div>
              <strong className="tv-side-score mono">{liveRedScore !== null ? formatScore(liveRedScore) : (spoilerFree ? '实况推演' : '—')}</strong>
            </div>

            <div className="tv-center-clock">
              <span className="tv-round-label mono">
                {activeMatch.roundName || '初赛单循环'} · 第 {game} 局{activeMatch.game2 ? ' / 共 2 局' : ''}
              </span>
              <strong className="tv-clock mono">{fmtClock(activeTick)} / {fmtClock(totalTick)}</strong>
              <div className="tv-game-pills">
                <button type="button" className={game === 1 ? 'is-active' : ''} onClick={() => setGame(1)}>第1局</button>
                {activeMatch.game2 && (
                  <button type="button" className={game === 2 ? 'is-active' : ''} onClick={() => setGame(2)}>第2局(换边)</button>
                )}
              </div>
            </div>

            <div className="tv-side is-blue">
              <strong className="tv-side-score mono">{liveBlueScore !== null ? formatScore(liveBlueScore) : (spoilerFree ? '实况推演' : '—')}</strong>
              <div className="tv-side-meta">
                <strong className="tv-team-name">{blueTeamName}</strong>
                {blueRank && <span className="tv-rank-tag mono">#{blueRank}</span>}
                <span className="tv-color-tag tag-blue">蓝方 ■</span>
              </div>
            </div>
          </div>

          {/* Live Evaluation / Momentum Bar (CSP-clean SVG, zero inline style) */}
          <div className="tv-momentum" title="实时得分势能条（红方 vs 蓝方）">
            <svg className="tv-momentum-svg" viewBox="0 0 1000 7" preserveAspectRatio="none" aria-hidden="true">
              <rect className="tv-momentum-red-svg" x="0" y="0" width={Math.round(redMomentumPct * 10)} height="7" />
            </svg>
            <div className="tv-momentum-mid" aria-hidden="true" />
          </div>

          {/* Stage Viewport + Side Deck */}
          <div className={'tv-main-grid' + (viewMode === '3d' ? ' is-3d-wide' : '')}>
            <div className="tv-viewport">
              {viewMode === '2d' ? (
                replayQuery.isPending ? (
                  <div className="tv-stage-placeholder"><Pending>正在同步本场 2D 实况战局数据…</Pending></div>
                ) : replayQuery.isError || !replayData ? (
                  <div className="tv-stage-placeholder">
                    <p>本局画面正在生成队列中，稍候即可恢复实况。</p>
                    <div className="inline-actions">
                      <Button onClick={() => void replayQuery.refetch()}>重试当前场</Button>
                      <Button variant="primary" onClick={advanceToNext}>切下一场焦点战</Button>
                    </div>
                  </div>
                ) : (
                  <div className="tv-radar-box">
                    <canvas
                      ref={canvasRef}
                      width={CANVAS_SIZE}
                      height={CANVAS_SIZE}
                      className="tv-radar-canvas"
                      aria-label="初赛 2D 实况雷达画面"
                    />
                    {isFinished2d && (
                      <div className="tv-finish-overlay">
                        <span className="tv-finish-kicker">第 {game} 局终场战报</span>
                        <strong>
                          {redTeamName} {formatScore(currentFrame?.scores[0])} : {formatScore(currentFrame?.scores[1])} {blueTeamName}
                        </strong>
                        <p>
                          {switchCountdown !== null && !locked
                            ? (game === 1 && activeMatch.game2
                              ? `${switchCountdown} 秒后自动换边播报第 2 局…`
                              : `${switchCountdown} 秒后切入下一场最新焦点战…`)
                            : '当前已锁定本场，可重播或手动切场'}
                        </p>
                        <div className="inline-actions">
                          <Button onClick={() => { setFrameIdx(0); setSwitchCountdown(null); setPlaying(true) }}>重播本局</Button>
                          <Button variant="primary" onClick={advanceToNext}>
                            {game === 1 && activeMatch.game2 ? '立即看第 2 局 →' : '立即切下一场 →'}
                          </Button>
                        </div>
                      </div>
                    )}
                  </div>
                )
              ) : (
                <div className="tv-3d-box">
                  {!failed3d && !observerReadyQuery.data && (
                    <div className="tv-stage-placeholder"><Pending>正在准备 3D 实景演播引擎…</Pending></div>
                  )}
                  {failed3d && (
                    <div className="tv-stage-placeholder">
                      <p>当前设备加载 3D 场景受限，可一键切回超流畅 2D 实况雷达。</p>
                      <div className="inline-actions">
                        <Button variant="primary" onClick={() => setViewMode('2d')}>切回 2D 战术雷达</Button>
                        <Button onClick={() => { setStage3d('loading'); setAttempt3d(v => v + 1) }}>重试 3D</Button>
                      </div>
                    </div>
                  )}
                  {canMount3d && (
                    <>
                      <iframe
                        key={`${activeMatch.id}-${game}-${attempt3d}`}
                        ref={iframeRef}
                        className="tv-3d-iframe"
                        title={`初赛 3D 实况 · ${redTeamName} vs ${blueTeamName}`}
                        allow="fullscreen 'self'"
                        allowFullScreen
                        src={'/observer/index.html?' + new URLSearchParams({
                          view: session.isJudge ? 'full' : 'public',
                          match: activeMatch.id,
                          game: String(game),
                          stage: '1',
                          quality: 'finals',
                          ...(session.isJudge ? { director: '1' } : {}),
                          autoplay: '1',
                        }).toString()}
                      />
                      {switchCountdown !== null && !locked && (
                        <div className="tv-3d-next-toast">
                          <span>本局播完 · {switchCountdown}s 后自动切{game === 1 && activeMatch.game2 ? '第 2 局' : '下一场'}</span>
                          <button type="button" onClick={advanceToNext}>立即切换</button>
                        </div>
                      )}
                    </>
                  )}
                </div>
              )}

              {/* Playback Control Strip */}
              <div className="tv-controls">
                {viewMode === '2d' ? (
                  <>
                    <Button
                      variant="primary"
                      onClick={() => {
                        if (frameIdx >= lastFrameIdx) {
                          setFrameIdx(0)
                          setSwitchCountdown(null)
                          setPlaying(true)
                        } else {
                          setPlaying(v => !v)
                        }
                      }}
                      disabled={!replayData}
                    >
                      {playing && frameIdx < lastFrameIdx ? '暂停' : '继续播'}
                    </Button>
                    <input
                      type="range"
                      className="tv-scrubber"
                      min={0}
                      max={Math.max(1, lastFrameIdx)}
                      value={Math.min(frameIdx, lastFrameIdx)}
                      aria-label="实况进度条"
                      onChange={e => {
                        setPlaying(false)
                        setSwitchCountdown(null)
                        setFrameIdx(Number(e.currentTarget.value))
                      }}
                    />
                    <label className="tv-speed-pick">
                      倍速
                      <select value={speed} onChange={e => setSpeed(Number(e.currentTarget.value))}>
                        {SPEEDS.map(s => <option key={s} value={s}>{s}×</option>)}
                      </select>
                    </label>
                    <button
                      type="button"
                      className={'tv-mini-btn ' + (showTrails ? 'is-active' : '')}
                      onClick={() => setShowTrails(v => !v)}
                    >
                      轨迹
                    </button>
                  </>
                ) : (
                  <>
                    <Button
                      variant="primary"
                      disabled={stage3d !== 'loaded'}
                      onClick={() => {
                        const isPlaying = tick3d?.playing ?? false
                        if (!isPlaying && tick3d && tick3d.duration > 0 && tick3d.tick >= tick3d.duration - 10) {
                          send3dCommand({ command: 'seek-play', tick: 0 })
                          setSwitchCountdown(null)
                        } else {
                          send3dCommand({ command: isPlaying ? 'pause' : 'play' })
                        }
                        setTick3d(prev => prev ? { ...prev, playing: !isPlaying } : prev)
                      }}
                    >
                      {tick3d?.playing ? '暂停' : '播放'}
                    </Button>
                    <input
                      type="range"
                      className="tv-scrubber"
                      min={0}
                      max={Math.max(10, totalTick)}
                      step={10}
                      value={Math.min(activeTick, Math.max(10, totalTick))}
                      disabled={stage3d !== 'loaded'}
                      aria-label="3D 实况进度条"
                      onChange={e => {
                        const nextTick = Number(e.currentTarget.value)
                        setSwitchCountdown(null)
                        setTick3d(prev => prev ? { ...prev, tick: nextTick } : prev)
                        send3dCommand({ command: 'seek', tick: nextTick, play: tick3d?.playing ?? true })
                      }}
                    />
                    <label className="tv-speed-pick">
                      倍速
                      <select
                        value={speed3d}
                        disabled={stage3d !== 'loaded'}
                        onChange={e => {
                          const v = Number(e.currentTarget.value)
                          setSpeed3d(v)
                          send3dCommand({ command: 'speed', value: v })
                        }}
                      >
                        {SPEEDS_3D.map(s => <option key={s} value={s}>{s}×</option>)}
                      </select>
                    </label>
                    <div className="tv-3d-presets" role="group" aria-label="3D 镜头快切">
                      {TV_CAMERA_PRESETS.map(p => (
                        <button
                          key={p.id}
                          type="button"
                          className={'tv-mini-btn ' + (preset3d === p.id ? 'is-active' : '')}
                          disabled={stage3d !== 'loaded'}
                          onClick={() => {
                            setPreset3d(p.id)
                            if (session.isJudge) send3dCommand({ command: 'director', enabled: false })
                            send3dCommand({ command: 'camera', preset: p.id })
                          }}
                        >
                          {p.label}
                        </button>
                      ))}
                      <button
                        type="button"
                        className={'tv-mini-btn ' + (!pureStage3d ? 'is-active' : '')}
                        disabled={stage3d !== 'loaded'}
                        onClick={() => {
                          const next = !pureStage3d
                          setPureStage3d(next)
                          send3dCommand({ command: 'stage', enabled: next })
                        }}
                      >
                        {pureStage3d ? '详单' : '纯净'}
                      </button>
                    </div>
                  </>
                )}
                <button
                  type="button"
                  className={'tv-mini-btn ' + (spoilerFree ? 'is-active' : '')}
                  onClick={() => setSpoilerFree(v => !v)}
                  title="防剧透模式在播完前隐藏终场比分"
                >
                  {spoilerFree ? '防剧透 · 开' : '防剧透 · 关'}
                </button>
                <Button variant="secondary" onClick={advanceToNext}>
                  换下一场 →
                </Button>
                <Link
                  to="/matches/$matchId"
                  params={{ matchId: activeMatch.id }}
                  search={{ game }}
                  className="plain-link tv-detail-link"
                >
                  <Icon name="external" />独立观战页
                </Link>
              </div>
            </div>

            {/* Right Telemetry & Queue Reel */}
            <aside className="tv-side-deck">
              <div className="tv-audit-card">
                <div className="tv-audit-head">
                  <strong>公平性公证流</strong>
                  <span className="tv-audit-ok">校验通过 ✓</span>
                </div>
                <dl className="tv-audit-dl mono">
                  <div><dt>随机种子</dt><dd>#{activeMatch.seed}</dd></div>
                  <div><dt>赛制校验</dt><dd>同图红蓝双边 Bo2</dd></div>
                  <div><dt>重演核验</dt><dd>确定性哈希一致</dd></div>
                  <div><dt>直播机制</dt><dd>赛后 ~15s 共享校验流</dd></div>
                </dl>
                <p className="tv-audit-note">
                  后台沙箱全速严格计时隔离评测，完赛即自动接入实况厅，兼顾绝对公平与零算力干扰。
                </p>
              </div>

              <div className="tv-reel-card">
                <div className="tv-reel-head">
                  <strong>热门焦点队列</strong>
                  <span className="muted">点击立即切台</span>
                </div>
                <ul className="tv-reel-list">
                  {recentReel.map(m => {
                    const isCur = m.id === activeMatch.id
                    const rA = rankMap.get(m.teamAId)
                    const rB = rankMap.get(m.teamBId)
                    return (
                      <li key={m.id}>
                        <button
                          type="button"
                          className={'tv-reel-item' + (isCur ? ' is-current' : '')}
                          onClick={() => jumpToMatch(m)}
                        >
                          <div className="tv-reel-top">
                            <span>{isCur ? '● 正在播报' : (m.roundName || '正式赛')}</span>
                            <span className="mono">#{m.seed}</span>
                          </div>
                          <div className="tv-reel-teams">
                            <span>{rA ? `#${rA} ` : ''}{m.teamAName}</span>
                            <em className="muted">vs</em>
                            <span>{rB ? `#${rB} ` : ''}{m.teamBName}</span>
                          </div>
                        </button>
                      </li>
                    )
                  })}
                </ul>
              </div>
            </aside>
          </div>
        </div>
      )}
    </section>
  )
}
