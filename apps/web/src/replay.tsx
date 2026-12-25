import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { observerConfigured, read2d } from './api'
import type { ReplayMap, Round, Session, Side } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { Button, ErrorNotice, Icon, Pending, formatScore } from './ui'

function clock(tick: number): string {
  const safe = Number.isFinite(tick) ? Math.max(0, tick) : 0
  const seconds = Math.floor(safe / 10)
  return String(Math.floor(seconds / 60)).padStart(2, '0') + ':' + String(seconds % 60).padStart(2, '0')
}

const CANVAS_SIZE = 672
const MAP_PAD = 24
const CELL_SIZE = 6.5 // 96 * 6.5 = 624; 24 * 2 + 624 = 672
const SECTORS_X = 'ABCDEFGHIJKL'
// Clean Alpine Slate Survey palette (high contrast, zero purple neon)
const TERRAIN_PALETTE = ['#15202b', '#334454', '#164e63', '#24313f', '#3b332b', '#1e2c3a']
const SCALES_2D = [0.5, 1, 2, 4, 8] as const
const SPEEDS_3D = [0.5, 1, 1.5, 2, 3] as const

const CAMERA_PRESETS = [
  { id: 'corridor', label: '双河走廊' },
  { id: 'center', label: '中央前线' },
  { id: 'west', label: '西翼前线' },
  { id: 'east', label: '东翼前线' },
  { id: 'red-hq', label: '红方主营' },
  { id: 'blue-hq', label: '蓝方主营' },
  { id: 'board', label: '全盘 1×' },
] as const

const CHAPTERS_2D = [
  { label: '开局', tick: 0 },
  { label: '首波前线', tick: 1800 },
  { label: '雷暴', tick: 3600 },
  { label: '强干扰', tick: 4800 },
  { label: '终局冲刺', tick: 8100 },
] as const

const SHOT_NAMES = ['全局巡航', '河道架桥', '电波组网', '前线争夺', '双翼推进', '报文得分', '电磁压制', '物资投送', '总枢纽冲刺', '终场定格'] as const

function sectorLabel(x: number, y: number): string {
  const col = SECTORS_X[Math.min(11, Math.max(0, Math.floor(x / 8)))] ?? 'A'
  const row = Math.min(12, Math.max(1, Math.floor(y / 8) + 1))
  return `${col}${row} (${x}, ${y})`
}

type RadarTerrain = { cells: Path2D[]; water: Path2D; ridge: Path2D }

function radarTerrain(terrain: string[]): RadarTerrain {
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
      if (code === 2 && ((x + y) % 4 === 0)) water.rect(px + 1, py + 2.4, CELL_SIZE - 2, 1.2)
      else if (code === 3 && ((x * 3 + y) % 7 === 0)) ridge.rect(px + 1, py + 1, CELL_SIZE - 2, 1.4)
    }
  }
  return { cells, water, ridge }
}

function drawRadarTerrain(ctx: CanvasRenderingContext2D, map: RadarTerrain, zoom: number) {
  map.cells.forEach((path, i) => {
    ctx.fillStyle = TERRAIN_PALETTE[i]!
    ctx.fill(path)
  })
  ctx.fillStyle = 'rgba(94, 234, 212, 0.24)'
  ctx.fill(map.water)
  ctx.fillStyle = 'rgba(203, 213, 225, 0.14)'
  ctx.fill(map.ridge)

  // Tactical frontline & central hub landmarks
  ctx.save()
  ctx.strokeStyle = 'rgba(245, 194, 107, 0.36)'
  ctx.lineWidth = Math.max(0.9, 1.2 / zoom)
  ctx.setLineDash([4 / zoom, 3 / zoom])
  for (const [zx, zy, zw, zh] of [
    [45, 45, 6, 6],
    [15, 45, 6, 6],
    [75, 45, 6, 6],
  ] as const) {
    ctx.strokeRect(MAP_PAD + zx * CELL_SIZE, MAP_PAD + zy * CELL_SIZE, zw * CELL_SIZE, zh * CELL_SIZE)
  }
  ctx.restore()

  ctx.strokeStyle = 'rgba(148, 163, 184, 0.5)'
  ctx.lineWidth = 1.4
  ctx.strokeRect(MAP_PAD, MAP_PAD, 96 * CELL_SIZE, 96 * CELL_SIZE)
  ctx.fillStyle = '#94a3b8'
  ctx.font = '700 11px Consolas, monospace'
  ctx.textAlign = 'center'
  ctx.textBaseline = 'middle'
  for (let i = 0; i < 12; i++) {
    const cx = MAP_PAD + (i * 8 + 4) * CELL_SIZE
    const cy = MAP_PAD + (i * 8 + 4) * CELL_SIZE
    ctx.fillText(SECTORS_X[i] ?? '', cx, MAP_PAD / 2)
    ctx.fillText(SECTORS_X[i] ?? '', cx, CANVAS_SIZE - MAP_PAD / 2)
    ctx.fillText(String(i + 1), MAP_PAD / 2, cy)
    ctx.fillText(String(i + 1), CANVAS_SIZE - MAP_PAD / 2, cy)
  }
}

type SelectedUnit = { idx: number; side: Side; x: number; y: number }

function FlatPlayback({ data }: { data: ReplayMap }) {
  const [index, setIndex] = useState(0)
  const [speed, setSpeed] = useState<number>(2)
  const [playing, setPlaying] = useState(false)
  const [zoom, setZoom] = useState(1)
  const [pan, setPan] = useState({ x: 0, y: 0 })
  const [showGrid, setShowGrid] = useState(true)
  const [showTrails, setShowTrails] = useState(true)
  const [selectedIdx, setSelectedIdx] = useState<number | null>(null)
  const screen = useRef<HTMLCanvasElement>(null)
  const floor = useMemo(() => radarTerrain(data.terrain), [data.terrain])
  const panel = useRef<HTMLDivElement>(null)
  const toggle = useRef<HTMLButtonElement>(null)
  const [viewSize, setViewSize] = useState(CANVAS_SIZE)
  const [display, setDisplay] = useState<'off' | 'native' | 'focus'>('off')
  const expansionPending = useRef(false)
  const returnFocus = useRef<HTMLElement | null>(null)
  const dragRef = useRef<{ active: boolean; moved: boolean; startX: number; startY: number; origX: number; origY: number }>({
    active: false, moved: false, startX: 0, startY: 0, origX: 0, origY: 0,
  })
  const last = Math.max(0, data.frames.length - 1)
  const frame = data.frames[index]

  useEffect(() => {
    setIndex(0)
    setPlaying(false)
    setZoom(1)
    setPan({ x: 0, y: 0 })
    setSelectedIdx(null)
  }, [data])

  useEffect(() => {
    const canvas = screen.current
    if (!canvas) return
    let raf = 0
    let media: MediaQueryList | undefined
    const measure = () => {
      if (raf) return
      raf = requestAnimationFrame(() => {
        raf = 0
        const css = canvas.getBoundingClientRect().width
        if (css > 0) setViewSize(Math.max(1, Math.floor(Math.min(css * Math.min(3, devicePixelRatio || 1), 2048))))
      })
    }
    const watch = () => {
      media?.removeEventListener('change', watch)
      media = matchMedia('(resolution: ' + (devicePixelRatio || 1) + 'dppx)')
      media.addEventListener('change', watch, { once: true })
      measure()
    }
    const observer = typeof ResizeObserver !== 'undefined' ? new ResizeObserver(measure) : undefined
    observer?.observe(canvas)
    window.addEventListener('resize', measure)
    watch()
    return () => { observer?.disconnect(); cancelAnimationFrame(raf); media?.removeEventListener('change', watch); window.removeEventListener('resize', measure) }
  }, [])

  useEffect(() => {
    const changed = () => {
      if (document.fullscreenElement === panel.current) setDisplay('native')
      else setDisplay(old => old === 'native' ? 'off' : old)
    }
    document.addEventListener('fullscreenchange', changed)
    return () => document.removeEventListener('fullscreenchange', changed)
  }, [])

  useEffect(() => {
    if (display === 'off') {
      if (returnFocus.current?.isConnected) returnFocus.current.focus({ preventScroll: true })
      returnFocus.current = null
      return
    }
    toggle.current?.focus({ preventScroll: true })
    const key = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return
      if (display === 'focus') { e.preventDefault(); setDisplay('off') }
      else if (document.fullscreenElement === panel.current) void document.exitFullscreen().catch(() => undefined)
    }
    window.addEventListener('keydown', key)
    return () => window.removeEventListener('keydown', key)
  }, [display])

  const expand = async () => {
    if (!panel.current || expansionPending.current) return
    if (display === 'focus') { setDisplay('off'); return }
    expansionPending.current = true
    try {
      if (display === 'native') { await document.exitFullscreen(); return }
      returnFocus.current = document.activeElement instanceof HTMLElement ? document.activeElement : toggle.current
      if (typeof panel.current.requestFullscreen !== 'function' || document.fullscreenEnabled === false) {
        setDisplay('focus'); return
      }
      try { await panel.current.requestFullscreen(); setDisplay('native') }
      catch { setDisplay('focus') }
    } finally { expansionPending.current = false }
  }

  const clampPan = (nx: number, ny: number, z: number) => {
    const maxOffset = (CANVAS_SIZE * (z - 1)) / 2
    return {
      x: Math.max(-maxOffset, Math.min(maxOffset, nx)),
      y: Math.max(-maxOffset, Math.min(maxOffset, ny)),
    }
  }

  const updateZoom = (nextZoom: number) => {
    const clamped = Math.max(1, Math.min(4, Number(nextZoom.toFixed(2))))
    setZoom(clamped)
    setPan(prev => clampPan(prev.x, prev.y, clamped))
  }

  useEffect(() => {
    const canvas = screen.current
    const ctx = canvas?.getContext('2d')
    if (!canvas || !ctx || !frame) return

    ctx.save()
    ctx.setTransform(canvas.width / CANVAS_SIZE, 0, 0, canvas.height / CANVAS_SIZE, 0, 0)
    ctx.fillStyle = '#0e1620'
    ctx.fillRect(0, 0, CANVAS_SIZE, CANVAS_SIZE)

    ctx.translate(CANVAS_SIZE / 2 + pan.x, CANVAS_SIZE / 2 + pan.y)
    ctx.scale(zoom, zoom)
    ctx.translate(-CANVAS_SIZE / 2, -CANVAS_SIZE / 2)

    drawRadarTerrain(ctx, floor, zoom)

    if (showGrid) {
      ctx.strokeStyle = 'rgba(148, 163, 184, 0.14)'
      ctx.lineWidth = 1 / zoom
      ctx.beginPath()
      for (let s = 1; s < 12; s++) {
        const pos = MAP_PAD + s * 8 * CELL_SIZE
        ctx.moveTo(pos, MAP_PAD)
        ctx.lineTo(pos, MAP_PAD + 96 * CELL_SIZE)
        ctx.moveTo(MAP_PAD, pos)
        ctx.lineTo(MAP_PAD + 96 * CELL_SIZE, pos)
      }
      ctx.stroke()
    }

    if (showTrails && index > 0) {
      const trailStart = Math.max(0, index - 10)
      for (let i = 0; i < frame.units.length; i++) {
        const unit = frame.units[i]
        if (!unit) continue
        ctx.strokeStyle = unit[0] === 0 ? 'rgba(232, 93, 74, 0.72)' : 'rgba(56, 189, 248, 0.72)'
        ctx.lineWidth = Math.max(1.4, 2.2 / zoom)
        ctx.beginPath()
        let started = false
        for (let f = trailStart; f <= index; f++) {
          const hist = data.frames[f]?.units[i]
          if (!hist || hist[0] !== unit[0]) continue
          const px = MAP_PAD + (hist[1] + 0.5) * CELL_SIZE
          const py = MAP_PAD + (hist[2] + 0.5) * CELL_SIZE
          if (!started) { ctx.moveTo(px, py); started = true }
          else ctx.lineTo(px, py)
        }
        ctx.stroke()
      }
    }

    for (let i = 0; i < frame.units.length; i++) {
      const entry = frame.units[i]
      if (!entry) continue
      const [side, x, y] = entry
      const cx = MAP_PAD + (x + 0.5) * CELL_SIZE
      const cy = MAP_PAD + (y + 0.5) * CELL_SIZE
      const isSelected = selectedIdx === i
      const r = isSelected ? 5.5 : 4.3

      ctx.fillStyle = side === 0 ? 'rgba(232, 93, 74, 0.26)' : 'rgba(56, 189, 248, 0.26)'
      ctx.beginPath()
      ctx.arc(cx, cy, r + 3.2, 0, Math.PI * 2)
      ctx.fill()

      if (isSelected) {
        ctx.strokeStyle = '#fde68a'
        ctx.lineWidth = Math.max(1.5, 2.2 / zoom)
        ctx.beginPath()
        ctx.arc(cx, cy, r + 4.4, 0, Math.PI * 2)
        ctx.stroke()
      }

      ctx.fillStyle = side === 0 ? '#e85d4a' : '#38bdf8'
      ctx.strokeStyle = '#ffffff'
      ctx.lineWidth = Math.max(1, 1.4 / zoom)
      if (side === 0) {
        ctx.beginPath()
        ctx.arc(cx, cy, r, 0, Math.PI * 2)
        ctx.fill()
        ctx.stroke()
      } else {
        const s = r * 1.8
        ctx.fillRect(cx - s / 2, cy - s / 2, s, s)
        ctx.strokeRect(cx - s / 2, cy - s / 2, s, s)
      }
    }
    ctx.restore()
  }, [data, floor, frame, index, pan, showGrid, showTrails, selectedIdx, viewSize, zoom])

  useEffect(() => {
    if (!playing || index >= last) return
    const timer = window.setTimeout(() => setIndex(v => Math.min(last, v + 1)), Math.max(25, 1000 / speed))
    return () => clearTimeout(timer)
  }, [playing, index, last, speed])

  const inspected = useMemo<SelectedUnit | null>(() => {
    if (!frame || selectedIdx === null) return null
    const u = frame.units[selectedIdx]
    return u ? { idx: selectedIdx, side: u[0], x: u[1], y: u[2] } : null
  }, [frame, selectedIdx])

  useEffect(() => {
    const canvas = screen.current
    if (!canvas) return
    const wheel = (e: WheelEvent) => {
      if (e.ctrlKey || e.metaKey) return
      e.preventDefault()
      updateZoom(zoom + (e.deltaY < 0 ? 0.35 : -0.35))
    }
    canvas.addEventListener('wheel', wheel, { passive: false })
    return () => canvas.removeEventListener('wheel', wheel)
  }, [zoom])

  if (!frame) return null
  const active = playing && index < last

  const jumpToTick2d = (targetTick: number) => {
    let best = 0
    let bestDiff = Infinity
    data.frames.forEach((f, idx) => {
      const diff = Math.abs(f.tick - targetTick)
      if (diff < bestDiff) {
        bestDiff = diff
        best = idx
      }
    })
    setPlaying(false)
    setIndex(best)
  }

  const handleCanvasClick = (clientX: number, clientY: number) => {
    const canvas = screen.current
    if (!canvas || !frame) return
    const rect = canvas.getBoundingClientRect()
    const sx = ((clientX - rect.left) / rect.width) * CANVAS_SIZE
    const sy = ((clientY - rect.top) / rect.height) * CANVAS_SIZE
    const wx = (sx - CANVAS_SIZE / 2 - pan.x) / zoom + CANVAS_SIZE / 2
    const wy = (sy - CANVAS_SIZE / 2 - pan.y) / zoom + CANVAS_SIZE / 2
    const gx = (wx - MAP_PAD) / CELL_SIZE - 0.5
    const gy = (wy - MAP_PAD) / CELL_SIZE - 0.5

    let bestIdx: number | null = null
    let bestDist = 4.5
    frame.units.forEach(([_, ux, uy], i) => {
      const d = Math.hypot(ux - gx, uy - gy)
      if (d < bestDist) { bestDist = d; bestIdx = i }
    })
    setSelectedIdx(bestIdx)
  }

  return <div ref={panel} className="flat-replay" data-testid="replay-2d" data-fullscreen={display}>
    <div className="flat-title">
      <strong>2D 战术雷达</strong>
      <span className="flat-live-scores">
        <em className="flat-score-red">红方 ● {formatScore(frame.scores[0])}</em>
        <em className="flat-score-blue">蓝方 ■ {formatScore(frame.scores[1])}</em>
      </span>
      <span className="flat-fps-pill">{zoom.toFixed(1)}× · 帧 {index + 1}/{last + 1}</span>
      <output aria-label="回放时间">{clock(frame.tick)} / {clock(data.frames[last]?.tick ?? 9000)}</output>
      <button ref={toggle} type="button" className="monitor-expand" aria-pressed={display !== 'off'} onClick={() => void expand()}>
        {display === 'off' ? '全屏' : display === 'native' ? '退出全屏' : '退出放大'}
      </button>
    </div>
    <div className="flat-canvas-wrap">
      <canvas
        width={viewSize}
        height={viewSize}
        ref={screen}
        aria-label="本局回放位置简图"
        data-testid="replay-2d-canvas"
        onPointerDown={e => {
          dragRef.current = { active: true, moved: false, startX: e.clientX, startY: e.clientY, origX: pan.x, origY: pan.y }
          e.currentTarget.setPointerCapture(e.pointerId)
        }}
        onPointerMove={e => {
          if (!dragRef.current.active) return
          const dx = e.clientX - dragRef.current.startX
          const dy = e.clientY - dragRef.current.startY
          if (Math.hypot(dx, dy) > 4) dragRef.current.moved = true
          if (dragRef.current.moved && zoom > 1) {
            const rect = e.currentTarget.getBoundingClientRect()
            const scale = CANVAS_SIZE / Math.max(1, rect.width)
            setPan(clampPan(dragRef.current.origX + dx * scale, dragRef.current.origY + dy * scale, zoom))
          }
        }}
        onPointerUp={e => {
          const wasMoved = dragRef.current.moved
          dragRef.current.active = false
          if (e.currentTarget.hasPointerCapture(e.pointerId)) e.currentTarget.releasePointerCapture(e.pointerId)
          if (!wasMoved) handleCanvasClick(e.clientX, e.clientY)
        }}
        onPointerCancel={() => { dragRef.current.active = false }}
      >
        当前浏览器无法显示 2D 简图。
      </canvas>
    </div>
    <div className="flat-inspector-bar">
      <span>{inspected
        ? `已选中 · ${inspected.side === 0 ? '红方单位 ●' : '蓝方单位 ■'} #${inspected.idx + 1} · 扇区 ${sectorLabel(inspected.x, inspected.y)}`
        : '96×96 测绘网格 · 虚线框为三处前线争夺区 · 滚轮缩放 / 拖拽平移 / 点击单位查看坐标'}</span>
      <span className="flat-legend">
        <span className="flat-swatch flat-swatch-plain"><i />平地</span>
        <span className="flat-swatch flat-swatch-road"><i />道路/桥梁</span>
        <span className="flat-swatch flat-swatch-river"><i />双河</span>
        <span className="flat-swatch flat-swatch-zone"><i />争夺区</span>
      </span>
    </div>
    <div className="flat-controls">
      <div className="flat-tool-group">
        <Button onClick={() => { setPlaying(false); setIndex(v => Math.max(0, v - 1)) }} disabled={index <= 0} aria-label="上一帧">‹</Button>
        <Button variant="primary" onClick={() => { if (index === last) setIndex(0); setPlaying(!active) }} disabled={!last}>{active ? '暂停' : '播放'}</Button>
        <Button onClick={() => { setPlaying(false); setIndex(v => Math.min(last, v + 1)) }} disabled={index >= last} aria-label="下一帧">›</Button>
      </div>
      <input type="range" min="0" max={last} step="1" value={index} aria-label="2D 回放进度"
        onChange={e => { setPlaying(false); setIndex(Number(e.currentTarget.value)) }} />
      <label className="speed-label">倍速
        <select value={speed} onChange={e => setSpeed(Number(e.currentTarget.value))}>
          {SCALES_2D.map(x => <option key={x} value={x}>{x}×</option>)}
        </select>
      </label>
      <div className="flat-tool-group">
        <Button onClick={() => updateZoom(zoom + 0.5)} disabled={zoom >= 4} aria-label="放大地图">+</Button>
        <Button onClick={() => updateZoom(zoom - 0.5)} disabled={zoom <= 1} aria-label="缩小地图">−</Button>
        <Button onClick={() => { setZoom(1); setPan({ x: 0, y: 0 }) }} disabled={zoom === 1 && pan.x === 0 && pan.y === 0} aria-label="重置视角">1:1</Button>
        <Button className={showGrid ? 'is-active' : ''} aria-pressed={showGrid} onClick={() => setShowGrid(v => !v)}>网格</Button>
        <Button className={showTrails ? 'is-active' : ''} aria-pressed={showTrails} onClick={() => setShowTrails(v => !v)}>轨迹</Button>
      </div>
      <div className="flat-chapter-row" role="group" aria-label="关键节点跳转">
        {CHAPTERS_2D.map(ch => (
          <button key={ch.label} type="button" className="viewer-chip-btn" onClick={() => jumpToTick2d(ch.tick)}>
            {ch.label}
          </button>
        ))}
      </div>
    </div>
  </div>
}

type Telemetry3D = {
  tick: number
  durationTicks: number
  playing: boolean
  redHalf: number | null
  blueHalf: number | null
  zoom: number
  pitch: number
  shot: number
  director: boolean
  finals: boolean
  pureStage: boolean
  speed: number
}

export function Viewer({
  matchId,
  round,
  session,
  canFull3d = false,
  canPublic3d = false,
}: {
  matchId: string
  round: Round
  session: Session
  canFull3d?: boolean
  canPublic3d?: boolean
}) {
  const [mode, setMode] = useState<'initial' | '3d' | '2d'>('initial')
  const [stage, setStage] = useState<'loading' | 'loaded' | 'failed'>('loading')
  const [attempt, setAttempt] = useState(0)
  const frame = useRef<HTMLIFrameElement>(null)
  const [focus3d, setFocus3d] = useState(false)
  const [pureStage, setPureStage] = useState(true)
  const [finalsQuality, setFinalsQuality] = useState(true)
  const [autoDirector, setAutoDirector] = useState(true)
  const [speed3d, setSpeed3d] = useState<number>(1)
  const [activePreset, setActivePreset] = useState<string>('corridor')
  const [telemetry, setTelemetry] = useState<Telemetry3D>({
    tick: 0,
    durationTicks: 9000,
    playing: false,
    redHalf: null,
    blueHalf: null,
    zoom: 2.05,
    pitch: 47,
    shot: 0,
    director: true,
    finals: true,
    pureStage: true,
    speed: 1,
  })

  const sendCommand = useCallback((payload: Record<string, unknown>) => {
    frame.current?.contentWindow?.postMessage({ type: 'tsr-observer-command', ...payload }, window.location.origin)
  }, [])

  const exit3d = useCallback(() => {
    sendCommand({ command: 'exit-focus' })
    setFocus3d(false)
  }, [sendCommand])

  useEffect(() => {
    if (!focus3d) return
    const escape = (e: KeyboardEvent) => { if (e.key === 'Escape') { e.preventDefault(); exit3d() } }
    window.addEventListener('keydown', escape)
    return () => window.removeEventListener('keydown', escape)
  }, [focus3d, exit3d])

  const allowed = round.viewReplayUrl !== null || canFull3d
  const canTryUnity = allowed && (canFull3d || round.ownSide !== null || canPublic3d)
  const observerView: 'full' | 'own' | 'public' = canFull3d ? 'full' : round.ownSide !== null ? 'own' : 'public'
  const supportsDirector = observerView === 'full'

  const perspectiveBadge = canFull3d
    ? (session.isJudge ? '裁判全视角 · AI 导播' : '自测全视角 · AI 导播')
    : round.ownSide === 0
      ? '红方本队视角'
      : round.ownSide === 1
        ? '蓝方本队视角'
        : '公开实况视角'

  const config = useQuery({
    queryKey: [...scope(session), 'observer-config', matchId, round.game, round.ownSide, observerView, '3d'],
    enabled: allowed && canTryUnity && mode === '3d',
    queryFn: ({ signal }) => observerConfigured(true, signal),
  })
  const map = useQuery({
    queryKey: [...scope(session), 'map', matchId, round.game, round.ownSide, '2d'],
    enabled: allowed && mode === '2d',
    queryFn: ({ signal }) => read2d(round.viewReplayUrl!, round.ownSide, signal),
  })
  useExpireOnUnauthorized(map.error)

  useEffect(() => {
    if (mode !== '3d' || !config.data) return
    const handle = (event: MessageEvent<unknown>) => {
      if (event.origin !== window.location.origin || event.source !== frame.current?.contentWindow ||
        event.data === null || typeof event.data !== 'object') return
      const m = event.data as {
        type?: unknown
        game?: unknown
        state?: unknown
        expanded?: unknown
        tick?: unknown
        durationTicks?: unknown
        playing?: unknown
        info?: unknown
      }
      if (m.game !== round.game) return
      if (m.type === 'tsr-observer-focus' && typeof m.expanded === 'boolean') { setFocus3d(m.expanded); return }
      if (m.type === 'tsr-observer-radar' && Array.isArray(m.info) && m.info.length >= 11) {
        const info = m.info as number[]
        setTelemetry(prev => ({
          ...prev,
          tick: typeof m.tick === 'number' ? m.tick : prev.tick,
          durationTicks: typeof m.durationTicks === 'number' && m.durationTicks > 0 ? m.durationTicks : prev.durationTicks,
          redHalf: Number.isFinite(info[2]) ? info[2]! : prev.redHalf,
          blueHalf: Number.isFinite(info[3]) ? info[3]! : prev.blueHalf,
          finals: info[8] === 1,
          director: info[10] === 1,
          zoom: info.length >= 18 && Number.isFinite(info[11]) ? info[11]! / 100 : prev.zoom,
          pitch: info.length >= 18 && Number.isFinite(info[14]) ? Math.round(info[14]! / 10) : prev.pitch,
          shot: info.length >= 18 && Number.isFinite(info[15]) ? info[15]! : prev.shot,
          pureStage: info.length >= 18 ? info[16] === 1 : prev.pureStage,
          speed: info.length >= 18 && Number.isFinite(info[17]) && info[17]! > 0 ? info[17]! / 100 : prev.speed,
        }))
        return
      }
      if (m.type !== 'tsr-observer') return
      if (m.state === 'error') { setStage('failed'); setFocus3d(false); return }
      if (m.state === 'loaded' || m.state === 'playback') {
        setStage('loaded')
        setTelemetry(prev => ({
          ...prev,
          tick: typeof m.tick === 'number' ? m.tick : prev.tick,
          durationTicks: typeof m.durationTicks === 'number' && m.durationTicks > 0 ? m.durationTicks : prev.durationTicks,
          playing: typeof m.playing === 'boolean' ? m.playing : prev.playing,
        }))
        if (m.state === 'loaded' && !supportsDirector) {
          sendCommand({ command: 'camera', preset: 'corridor' })
        }
      }
    }
    const timer = window.setTimeout(() => setStage(old => old === 'loading' ? 'failed' : old), 45000)
    window.addEventListener('message', handle)
    return () => { window.clearTimeout(timer); window.removeEventListener('message', handle) }
  }, [mode, round.game, config.data, attempt, supportsDirector, sendCommand])

  if (!allowed) return <p className="notice">本局没有可查看的回放。</p>
  const failed = mode === '3d' && (stage === 'failed' || config.isError || config.data === false)
  const show3d = mode === '3d' && Boolean(config.data) && stage !== 'failed'

  const open3d = () => {
    if (mode === '3d' && !failed) return
    if (mode === '3d' && (config.isError || config.data === false)) void config.refetch()
    setStage('loading')
    setFocus3d(false)
    setPureStage(true)
    setFinalsQuality(true)
    setAutoDirector(supportsDirector)
    setSpeed3d(1)
    setActivePreset('corridor')
    setAttempt(v => v + 1)
    setMode('3d')
  }

  const standaloneParams = new URLSearchParams({
    view: observerView,
    match: matchId,
    game: String(round.game),
    quality: 'finals',
    ...(supportsDirector ? { director: '1' } : {}),
  })
  const iframeParams = new URLSearchParams({
    view: observerView,
    match: matchId,
    game: String(round.game),
    stage: '1',
    quality: 'finals',
    ...(supportsDirector ? { director: '1' } : {}),
  })

  const togglePlay3d = () => {
    const nextPlaying = !telemetry.playing
    if (nextPlaying && telemetry.durationTicks > 0 && telemetry.tick >= telemetry.durationTicks) {
      sendCommand({ command: 'seek-play', tick: 0 })
    } else {
      sendCommand({ command: nextPlaying ? 'play' : 'pause' })
    }
    setTelemetry(prev => ({ ...prev, playing: nextPlaying }))
  }

  const selectSpeed3d = (val: number) => {
    setSpeed3d(val)
    sendCommand({ command: 'speed', value: val })
  }

  const togglePureStage3d = () => {
    const next = !pureStage
    setPureStage(next)
    sendCommand({ command: 'stage', enabled: next })
  }

  const toggleQuality3d = () => {
    const next = !finalsQuality
    setFinalsQuality(next)
    sendCommand({ command: 'quality', finals: next })
  }

  const toggleDirector3d = () => {
    if (!supportsDirector) return
    const next = !autoDirector
    setAutoDirector(next)
    sendCommand({ command: 'director', enabled: next })
  }

  const pickPreset3d = (presetId: string) => {
    setActivePreset(presetId)
    if (supportsDirector && autoDirector) {
      setAutoDirector(false)
      sendCommand({ command: 'director', enabled: false })
    }
    sendCommand({ command: 'camera', preset: presetId })
  }

  const shotText = supportsDirector && telemetry.director
    ? `AI 导播：${SHOT_NAMES[telemetry.shot] ?? '战术巡航'}`
    : '手动机位'

  return <section className={focus3d ? 'viewer viewer-focus-3d' : 'viewer'} aria-label="比赛回放">
    <div className="viewer-head">
      <div className="viewer-title-group">
        <p className="channel">电波接力 · {perspectiveBadge}</p>
        <h2>战术观战监控台</h2>
      </div>
      <div className="inline-actions">
        {canTryUnity && (
          <Button
            data-testid="open-3d"
            variant={mode === '3d' ? 'primary' : 'secondary'}
            aria-pressed={mode === '3d'}
            onClick={open3d}
          >
            <Icon name="expand" />
            {failed ? '重试 3D 沙盘' : show3d ? (stage === 'loaded' ? '3D 微缩沙盘' : '正在加载 3D…') : '3D 微缩沙盘'}
          </Button>
        )}
        {round.viewReplayUrl !== null && (
          <Button
            data-testid="open-2d"
            variant={mode === '2d' ? 'primary' : 'secondary'}
            aria-pressed={mode === '2d'}
            onClick={() => { setFocus3d(false); setMode('2d') }}
          >
            2D 战术雷达
          </Button>
        )}
        {canTryUnity && (
          <a
            className="button button-secondary viewer-ext-btn"
            href={'/observer/index.html?' + standaloneParams.toString()}
            target="_blank"
            rel="noopener noreferrer"
            title="在独立浏览器标签页中全窗口打开 3D 监控台"
          >
            <Icon name="external" />独立大屏
          </a>
        )}
      </div>
    </div>
    <div className="viewer-body">
      {mode === 'initial' && (
        <div className="viewer-launchpad">
          {canTryUnity && (
            <button type="button" className="launchpad-card is-primary" onClick={open3d}>
              <span className="launchpad-tag">{supportsDirector ? '4K 超采 · 全视角自动导播' : '4K 超采 · 1:35 微缩沙盘'}</span>
              <strong>开启 3D 电波微缩沙盘</strong>
              <p>胡桃木黄铜 1:35 战术沙盘、53°→33° 动态低俯角电影机位、前线界桩蓄力与雷暴电波视觉。</p>
            </button>
          )}
          {round.viewReplayUrl !== null && (
            <button type="button" className="launchpad-card" onClick={() => setMode('2d')}>
              <span className="launchpad-tag">秒开轻量 · 坐标复盘</span>
              <strong>开启 2D 战术测绘雷达</strong>
              <p>96×96 扇区坐标网格、三处前线争夺区框线、移动轨迹追踪与逐帧精细步进。</p>
            </button>
          )}
        </div>
      )}
      {mode === '3d' && (!failed && !config.data) && <Pending>正在检查 3D 回放资源…</Pending>}
      {failed && <p className="notice notice-error" role="status" data-testid="replay-3d-unavailable">3D 回放暂不可用。可以点击上方重试，或切换到「2D 战术雷达」。</p>}
      {show3d && (
        <div className="viewer-stage-shell">
          <div className={'viewer-monitor' + (pureStage ? ' is-pure-stage' : '')}>
            {focus3d && (
              <div className="viewer-focus-banner">
                <strong>3D 电波微缩沙盘 · 沉浸全幅视图</strong>
                <div className="inline-actions">
                  <span className="viewer-lens-pill">
                    {telemetry.redHalf !== null && telemetry.blueHalf !== null
                      ? `红 ${formatScore(telemetry.redHalf)} : ${formatScore(telemetry.blueHalf)} 蓝 · `
                      : ''}
                    {clock(telemetry.tick)} / {clock(telemetry.durationTicks)}
                  </span>
                  <button type="button" className="monitor-expand" onClick={exit3d}>退出全幅 (Esc)</button>
                </div>
              </div>
            )}
            <iframe
              key={attempt}
              ref={frame}
              data-testid="observer-frame"
              title={'第 ' + round.game + ' 局 3D 回放'}
              allow="fullscreen 'self'"
              allowFullScreen
              src={'/observer/index.html?' + iframeParams.toString()}
            />
            {stage === 'loading' && !focus3d && (
              <div className="viewer-loading-strip">
                <Pending>正在加载 1:35 微缩沙盘与第 {round.game} 局回放数据…</Pending>
              </div>
            )}
          </div>

          <div className="viewer-deck" aria-label="3D 沙盘播控台">
            <div className="viewer-deck-row">
              <Button variant="primary" onClick={togglePlay3d} disabled={stage !== 'loaded'}>
                <Icon name="play" />{telemetry.playing ? '暂停' : '播放'}
              </Button>
              <input
                type="range"
                className="viewer-scrubber"
                min={0}
                max={Math.max(10, telemetry.durationTicks)}
                step={10}
                value={Math.min(telemetry.tick, Math.max(10, telemetry.durationTicks))}
                disabled={stage !== 'loaded'}
                aria-label="3D 回放时间轴"
                onChange={e => {
                  const nextTick = Number(e.currentTarget.value)
                  setTelemetry(prev => ({ ...prev, tick: nextTick }))
                  sendCommand({ command: 'seek', tick: nextTick, play: telemetry.playing })
                }}
              />
              <output className="viewer-clock-readout" aria-label="3D 回放时间">
                {clock(telemetry.tick)} / {clock(telemetry.durationTicks)}
              </output>
              <div className="viewer-pill-group" role="group" aria-label="播放倍速">
                {SPEEDS_3D.map(sp => (
                  <button
                    key={sp}
                    type="button"
                    className={'viewer-chip-btn' + (Math.abs(speed3d - sp) < 0.05 ? ' is-active' : '')}
                    disabled={stage !== 'loaded'}
                    onClick={() => selectSpeed3d(sp)}
                  >
                    {sp}×
                  </button>
                ))}
              </div>
            </div>

            <div className="viewer-deck-row viewer-deck-secondary">
              <div className="viewer-pill-group" role="group" aria-label="战术机位预设">
                {CAMERA_PRESETS.map(p => (
                  <button
                    key={p.id}
                    type="button"
                    className={'viewer-chip-btn' + (!telemetry.director && activePreset === p.id ? ' is-active' : '')}
                    disabled={stage !== 'loaded'}
                    onClick={() => pickPreset3d(p.id)}
                  >
                    {p.label}
                  </button>
                ))}
              </div>

              <div className="viewer-mode-toggles">
                {telemetry.redHalf !== null && telemetry.blueHalf !== null && (
                  <span className="viewer-live-score-pill">
                    <em className="is-red">红 {formatScore(telemetry.redHalf)}</em>
                    <span>:</span>
                    <em className="is-blue">{formatScore(telemetry.blueHalf)} 蓝</em>
                  </span>
                )}
                <span className="viewer-lens-pill">
                  {shotText} · {telemetry.zoom.toFixed(2)}× · {telemetry.pitch}°
                </span>
                {supportsDirector && (
                  <button
                    type="button"
                    className={'viewer-chip-btn' + (autoDirector ? ' is-active' : '')}
                    disabled={stage !== 'loaded'}
                    aria-pressed={autoDirector}
                    onClick={toggleDirector3d}
                  >
                    {autoDirector ? 'AI 导播 · 开' : 'AI 导播 · 关'}
                  </button>
                )}
                <button
                  type="button"
                  className={'viewer-chip-btn' + (finalsQuality ? ' is-active' : '')}
                  disabled={stage !== 'loaded'}
                  aria-pressed={finalsQuality}
                  onClick={toggleQuality3d}
                >
                  {finalsQuality ? '4K 超采' : '标准画质'}
                </button>
                <button
                  type="button"
                  className={'viewer-chip-btn' + (!pureStage ? ' is-active' : '')}
                  disabled={stage !== 'loaded'}
                  aria-pressed={!pureStage}
                  onClick={togglePureStage3d}
                  title="切换纯净无边框沙盘与内置单位任务分账面板"
                >
                  {pureStage ? '详单面板' : '返回纯净沙盘'}
                </button>
                <button
                  type="button"
                  className="viewer-chip-btn is-accent"
                  onClick={() => setFocus3d(v => !v)}
                >
                  {focus3d ? '退出全幅' : '全幅放大'}
                </button>
              </div>
            </div>
          </div>
        </div>
      )}
      {mode === '2d' && (map.isPending ? <Pending>正在加载 2D 简图…</Pending>
        : map.isError ? <ErrorNotice error={map.error} retry={() => void map.refetch()} />
        : <FlatPlayback data={map.data} />)}
    </div>
  </section>
}
