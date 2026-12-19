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

function bakeTerrainCanvas(terrain: string[]): HTMLCanvasElement {
  const buffer = document.createElement('canvas')
  buffer.width = CANVAS_SIZE
  buffer.height = CANVAS_SIZE
  const ctx = buffer.getContext('2d')
  if (!ctx) return buffer

  ctx.fillStyle = '#15192b'
  ctx.fillRect(0, 0, CANVAS_SIZE, CANVAS_SIZE)

  // Baked 96x96 dark tactical radar biome cells
  for (let y = 0; y < 96; y++) {
    const row = terrain[y] ?? ''
    const py = MAP_PAD + y * CELL_SIZE
    for (let x = 0; x < 96; x++) {
      const code = Number(row[x] ?? '0')
      const px = MAP_PAD + x * CELL_SIZE
      ctx.fillStyle = TERRAIN_PALETTE[code] ?? TERRAIN_PALETTE[0]!
      ctx.fillRect(px, py, CELL_SIZE + 0.35, CELL_SIZE + 0.35)
      if (code === 2 && ((x + y) % 5 === 0)) {
        ctx.fillStyle = 'rgba(185, 216, 255, 0.28)'
        ctx.fillRect(px + 1, py + 2.4, CELL_SIZE - 2, 1.2)
      } else if (code === 3 && ((x * 3 + y) % 7 === 0)) {
        ctx.fillStyle = 'rgba(216, 197, 255, 0.16)'
        ctx.fillRect(px + 1, py + 1, CELL_SIZE - 2, 1.4)
      }
    }
  }

  // Outer radar frame + A-L / 1-12 tactical sector labels
  ctx.strokeStyle = 'rgba(185, 216, 255, 0.55)'
  ctx.lineWidth = 1.5
  ctx.strokeRect(MAP_PAD, MAP_PAD, 96 * CELL_SIZE, 96 * CELL_SIZE)

  ctx.fillStyle = '#a7b6d8'
  ctx.font = '600 10px Consolas, monospace'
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

  return buffer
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
  const floor = useRef<HTMLCanvasElement | null>(null)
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
    floor.current = bakeTerrainCanvas(data.terrain)
    return () => { floor.current = null }
  }, [data])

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
    const map = floor.current
    if (!canvas || !ctx || !map || !frame) return

    ctx.save()
    ctx.fillStyle = '#15192b'
    ctx.fillRect(0, 0, CANVAS_SIZE, CANVAS_SIZE)

    ctx.translate(CANVAS_SIZE / 2 + pan.x, CANVAS_SIZE / 2 + pan.y)
    ctx.scale(zoom, zoom)
    ctx.translate(-CANVAS_SIZE / 2, -CANVAS_SIZE / 2)

    ctx.drawImage(map, 0, 0)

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
  }, [data, frame, index, pan, showGrid, showTrails, selectedIdx, zoom])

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

  return <div className="flat-replay" data-testid="replay-2d">
    <div className="flat-title">
      <strong>2D 战术雷达</strong>
      <span>红方 ● {formatScore(frame.scores[0])}　蓝方 ■ {formatScore(frame.scores[1])}</span>
      <span className="flat-fps-pill">{zoom.toFixed(1)}× · 帧 {index + 1}/{last + 1}</span>
      <output aria-label="回放时间">{clock(frame.tick)}</output>
    </div>
    <div className="flat-canvas-wrap">
      <canvas
        width={CANVAS_SIZE}
        height={CANVAS_SIZE}
        ref={screen}
        aria-label="本局回放位置简图"
        data-testid="replay-2d-canvas"
        onWheel={e => {
          e.preventDefault()
          updateZoom(zoom + (e.deltaY < 0 ? 0.35 : -0.35))
        }}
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
      const m = event.data as { type?: unknown; game?: unknown; state?: unknown }
      if (m.type !== 'tsr-observer' || m.game !== round.game) return
      if (m.state === 'error') setStage('failed')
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
    setStage('loading'); setAttempt(v => v + 1); setMode('3d')
  }
  return <section className="viewer" aria-label="比赛回放">
    <div className="viewer-head"><div><p className="channel">观战画面</p><h2>比赛回放</h2></div>
      <div className="inline-actions">
        {canTryUnity && <Button data-testid="open-3d" variant="primary" onClick={open3d} disabled={Boolean(show3d)}>
          <Icon name="expand" />{failed ? '重试 3D 回放' : show3d ? (stage === 'loaded' ? '3D 回放已打开' : '正在加载 3D') : '打开 3D 回放'}
        </Button>}
        <Button data-testid="open-2d" onClick={() => setMode('2d')}>2D 简图</Button>
      </div>
    </div>
    <div className="viewer-body">
      {mode === 'initial' && <div className="standby"><Icon name="radio" /><strong>选择一种回放视图</strong><p>3D 展示双方人物；2D 提供 96×96 暗色战术雷达、坐标网格、运动轨迹与单位坐标检视。首次打开再加载资源。</p></div>}
      {mode === '3d' && (!failed && !config.data) && <Pending>正在检查 3D 回放资源…</Pending>}
      {failed && <p className="notice notice-error" role="status" data-testid="replay-3d-unavailable">3D 回放暂不可用。可以重试，或打开「2D 简图」。</p>}
      {show3d && <div><iframe key={attempt} ref={frame} data-testid="observer-frame" title={'第 ' + round.game + ' 局 3D 回放'} allowFullScreen
        src={'/observer/index.html?' + new URLSearchParams({ view: observerView, match: matchId, game: String(round.game) }).toString()} />
        {stage === 'loading' && <Pending>正在加载双方人物和回放记录…</Pending>}</div>}
      {mode === '2d' && (map.isPending ? <Pending>正在加载 2D 简图…</Pending>
        : map.isError ? <ErrorNotice error={map.error} retry={() => void map.refetch()} />
        : <FlatPlayback data={map.data} />)}
    </div>
  </section>
}
