import { useEffect, useMemo, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { observerConfigured, read2d } from './api'
import type { ReplayMap, Round, Session, Side } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { Button, ErrorNotice, Icon, Pending, formatScore } from './ui'

function clock(tick: number): string {
  const seconds = Math.floor(tick / 10)
  return String(Math.floor(seconds / 60)).padStart(2, '0') + ':' + String(seconds % 60).padStart(2, '0')
}

const CANVAS_SIZE = 672
const MAP_PAD = 24
const CELL_SIZE = 6.5 // 96 * 6.5 = 624; 24 * 2 + 624 = 672
const SECTORS_X = 'ABCDEFGHIJKL'
// Twilight Mist Radar palette (#B9D8FF / #D8C5FF / #272C47 harmony)
const TERRAIN_PALETTE = ['#1b2036', '#2c3556', '#215482', '#313254', '#3c3648', '#272f4a']
const scales = [1, 1.5, 2, 3] as const

function sectorLabel(x: number, y: number): string {
  const col = SECTORS_X[Math.min(11, Math.max(0, Math.floor(x / 8)))] ?? 'A'
  const row = Math.min(12, Math.max(1, Math.floor(y / 8) + 1))
  return `${col}${row} (${x}, ${y})`
}

// Cache vector paths, not pixels. The labels and terrain are drawn in the
// measured physical buffer after applying the live camera transform.
type RadarTerrain = { cells: Path2D[]; water: Path2D; ridge: Path2D }

function radarTerrain(terrain: string[]): RadarTerrain {
  const cells = TERRAIN_PALETTE.map(() => new Path2D())
  const water = new Path2D(), ridge = new Path2D()
  for (let y = 0; y < 96; y++) {
    const row = terrain[y] ?? ''
    for (let x = 0; x < 96; x++) {
      const code = Number(row[x] ?? '0')
      const px = MAP_PAD + x * CELL_SIZE, py = MAP_PAD + y * CELL_SIZE
      ;(cells[code] ?? cells[0]!).rect(px, py, CELL_SIZE + 0.08, CELL_SIZE + 0.08)
      if (code === 2 && ((x + y) % 5 === 0)) water.rect(px + 1, py + 2.4, CELL_SIZE - 2, 1.2)
      else if (code === 3 && ((x * 3 + y) % 7 === 0)) ridge.rect(px + 1, py + 1, CELL_SIZE - 2, 1.4)
    }
  }
  return { cells, water, ridge }
}

function drawRadarTerrain(ctx: CanvasRenderingContext2D, map: RadarTerrain) {
  map.cells.forEach((path, i) => { ctx.fillStyle = TERRAIN_PALETTE[i]!; ctx.fill(path) })
  ctx.fillStyle = 'rgba(185, 216, 255, 0.28)'; ctx.fill(map.water)
  ctx.fillStyle = 'rgba(216, 197, 255, 0.16)'; ctx.fill(map.ridge)
  ctx.strokeStyle = 'rgba(185, 216, 255, 0.55)'
  ctx.lineWidth = 1.5
  ctx.strokeRect(MAP_PAD, MAP_PAD, 96 * CELL_SIZE, 96 * CELL_SIZE)
  ctx.fillStyle = '#bac9e6'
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
  const [speed, setSpeed] = useState<number>(1)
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
    ctx.fillStyle = '#15192b'
    ctx.fillRect(0, 0, CANVAS_SIZE, CANVAS_SIZE)

    ctx.translate(CANVAS_SIZE / 2 + pan.x, CANVAS_SIZE / 2 + pan.y)
    ctx.scale(zoom, zoom)
    ctx.translate(-CANVAS_SIZE / 2, -CANVAS_SIZE / 2)

    drawRadarTerrain(ctx, floor)

    if (showGrid) {
      ctx.strokeStyle = 'rgba(185, 216, 255, 0.14)'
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
        ctx.strokeStyle = unit[0] === 0 ? 'rgba(251, 113, 133, 0.68)' : 'rgba(125, 211, 252, 0.68)'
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
      const r = isSelected ? 5.4 : 4.2

      // Soft ambient unit halo on twilight radar
      ctx.fillStyle = side === 0 ? 'rgba(251, 113, 133, 0.28)' : 'rgba(185, 216, 255, 0.28)'
      ctx.beginPath()
      ctx.arc(cx, cy, r + 3.2, 0, Math.PI * 2)
      ctx.fill()

      if (isSelected) {
        ctx.strokeStyle = '#d8f8e7'
        ctx.lineWidth = Math.max(1.5, 2.2 / zoom)
        ctx.beginPath()
        ctx.arc(cx, cy, r + 4.4, 0, Math.PI * 2)
        ctx.stroke()
      }

      ctx.fillStyle = side === 0 ? '#fb7185' : '#7dd3fc'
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
    const timer = window.setTimeout(() => setIndex(v => Math.min(last, v + 1)), 1000 / speed)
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
      // Preserve browser's normal Ctrl+wheel zoom.
      if (e.ctrlKey || e.metaKey) return
      e.preventDefault()
      updateZoom(zoom + (e.deltaY < 0 ? 0.35 : -0.35))
    }
    canvas.addEventListener('wheel', wheel, { passive: false })
    return () => canvas.removeEventListener('wheel', wheel)
  }, [zoom])

  if (!frame) return null
  const active = playing && index < last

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
      <span>红方 ● {formatScore(frame.scores[0])}　蓝方 ■ {formatScore(frame.scores[1])}</span>
      <span className="flat-fps-pill">{zoom.toFixed(1)}× · 帧 {index + 1}/{last + 1}</span>
      <output aria-label="回放时间">{clock(frame.tick)}</output>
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
        : '96×96 离屏雷达地形 · 滚轮缩放 / 拖拽平移 / 点击单位查看坐标'}</span>
      <span className="flat-legend">
        <span className="flat-swatch flat-swatch-plain"><i />平地</span>
        <span className="flat-swatch flat-swatch-road"><i />道路</span>
        <span className="flat-swatch flat-swatch-river"><i />河流</span>
        <span className="flat-swatch flat-swatch-hill"><i />高地</span>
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
          {scales.map(x => <option key={x} value={x}>{x}×</option>)}
        </select>
      </label>
      <div className="flat-tool-group">
        <Button onClick={() => updateZoom(zoom + 0.5)} disabled={zoom >= 4} aria-label="放大地图">+</Button>
        <Button onClick={() => updateZoom(zoom - 0.5)} disabled={zoom <= 1} aria-label="缩小地图">−</Button>
        <Button onClick={() => { setZoom(1); setPan({ x: 0, y: 0 }) }} disabled={zoom === 1 && pan.x === 0 && pan.y === 0} aria-label="重置视角">1:1</Button>
        <Button className={showGrid ? 'is-active' : ''} aria-pressed={showGrid} onClick={() => setShowGrid(v => !v)}>网格</Button>
        <Button className={showTrails ? 'is-active' : ''} aria-pressed={showTrails} onClick={() => setShowTrails(v => !v)}>轨迹</Button>
      </div>
    </div>
  </div>
}

export function Viewer({ matchId, round, session, canPublic3d = false }: { matchId: string; round: Round; session: Session; canPublic3d?: boolean }) {
  const [mode, setMode] = useState<'initial' | '3d' | '2d'>('initial')
  const [stage, setStage] = useState<'loading' | 'loaded' | 'failed'>('loading')
  const [attempt, setAttempt] = useState(0)
  const frame = useRef<HTMLIFrameElement>(null)
  const [focus3d, setFocus3d] = useState(false)
  const exit3d = () => {
    frame.current?.contentWindow?.postMessage({ type: 'tsr-observer-command', command: 'exit-focus' }, location.origin)
    setFocus3d(false)
  }
  useEffect(() => {
    if (!focus3d) return
    const escape = (e: KeyboardEvent) => { if (e.key === 'Escape') { e.preventDefault(); exit3d() } }
    window.addEventListener('keydown', escape)
    return () => window.removeEventListener('keydown', escape)
  }, [focus3d])
  const allowed = round.viewReplayUrl !== null
  const canTryUnity = allowed && (round.ownSide !== null || canPublic3d)
  const observerView = round.ownSide !== null ? 'own' : 'public'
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
      const m = event.data as { type?: unknown; game?: unknown; state?: unknown; expanded?: unknown }
      if (m.game !== round.game) return
      if (m.type === 'tsr-observer-focus' && typeof m.expanded === 'boolean') { setFocus3d(m.expanded); return }
      if (m.type !== 'tsr-observer') return
      if (m.state === 'error') { setStage('failed'); setFocus3d(false) }
      if (m.state === 'loaded' || m.state === 'playback') setStage('loaded')
    }
    const timer = window.setTimeout(() => setStage(old => old === 'loading' ? 'failed' : old), 40000)
    window.addEventListener('message', handle)
    return () => { window.clearTimeout(timer); window.removeEventListener('message', handle) }
  }, [mode, round.game, config.data, attempt])
  if (!allowed) return <p className="notice">本局没有可查看的回放。</p>
  const failed = mode === '3d' && (stage === 'failed' || config.isError || config.data === false)
  const show3d = mode === '3d' && config.data && stage !== 'failed'
  const open3d = () => {
    if (mode === '3d' && (config.isError || config.data === false)) void config.refetch()
    setStage('loading'); setFocus3d(false); setAttempt(v => v + 1); setMode('3d')
  }
  return <section className={focus3d ? "viewer viewer-focus-3d" : "viewer"} aria-label="比赛回放">
    <div className="viewer-head"><div><p className="channel">电波接力</p><h2>回放监控台</h2></div>
      <div className="inline-actions">
        {canTryUnity && <Button data-testid="open-3d" variant="primary" onClick={open3d} disabled={Boolean(show3d)}>
          <Icon name="expand" />{failed ? '重试 3D 回放' : show3d ? (stage === 'loaded' ? '3D 回放已打开' : '正在加载 3D') : '打开 3D 回放'}
        </Button>}
        <Button data-testid="open-2d" onClick={() => { setFocus3d(false); setMode('2d') }}>2D 简图</Button>
      </div>
    </div>
    <div className="viewer-body">
      {mode === 'initial' && <div className="standby"><Icon name="radio" /><strong>选择回放画面</strong><p>3D 战场可查看人物、事件和小地图；2D 战术雷达可缩放、拖动并查看单位坐标。首次打开时加载。</p></div>}
      {mode === '3d' && (!failed && !config.data) && <Pending>正在检查 3D 回放资源…</Pending>}
      {failed && <p className="notice notice-error" role="status" data-testid="replay-3d-unavailable">3D 回放暂不可用。可以重试，或打开「2D 简图」。</p>}
      {show3d && <div className="viewer-monitor">
        {focus3d && <div className="viewer-focus-banner"><strong>3D 回放 · 放大画面</strong><button type="button" className="monitor-expand" onClick={exit3d}>返回比赛页</button></div>}
        <iframe key={attempt} ref={frame} data-testid="observer-frame" title={'第 ' + round.game + ' 局 3D 回放'} allow="fullscreen 'self'" allowFullScreen
          src={'/observer/index.html?' + new URLSearchParams({ view: observerView, match: matchId, game: String(round.game) }).toString()} />
        {stage === 'loading' && !focus3d && <Pending>正在加载双方人物和回放记录…</Pending>}
      </div>}
      {mode === '2d' && (map.isPending ? <Pending>正在加载 2D 简图…</Pending>
        : map.isError ? <ErrorNotice error={map.error} retry={() => void map.refetch()} />
        : <FlatPlayback data={map.data} />)}
    </div>
  </section>
}
