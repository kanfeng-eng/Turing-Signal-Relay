import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { observerConfigured, read2d } from './api'
import type { ReplayMap, Round, Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { Button, ErrorNotice, Icon, Pending, formatScore } from './ui'

function clock(tick: number): string {
  const seconds = Math.floor(tick / 10)
  return String(Math.floor(seconds / 60)).padStart(2, '0') + ':' + String(seconds % 60).padStart(2, '0')
}
const scales = [1, 1.5, 2, 3] as const
function FlatPlayback({ data }: { data: ReplayMap }) {
  const [index, setIndex] = useState(0)
  const [speed, setSpeed] = useState<number>(1)
  const [playing, setPlaying] = useState(false)
  const screen = useRef<HTMLCanvasElement>(null)
  const floor = useRef<HTMLCanvasElement | null>(null)
  const last = data.frames.length - 1
  const frame = data.frames[index]
  useEffect(() => {
    const img = document.createElement('canvas')
    img.width = img.height = 576
    const ctx = img.getContext('2d')
    const terrainColors = ['#DDE5DA','#C9D5C3','#A3BEA8','#719AB2','#D2BE91','#C8B99C']
    if (ctx) data.terrain.forEach((row,y) => {
      for (let x=0;x<96;x++) {
        ctx.fillStyle = terrainColors[Number(row[x])] ?? terrainColors[0]!
        ctx.fillRect(x*6,y*6,6,6)
      }
    })
    floor.current = img
    return () => { floor.current = null }
  }, [data])
  useEffect(() => {
    const ctx = screen.current?.getContext('2d'), map = floor.current
    if (!ctx || !map || !frame) return
    ctx.drawImage(map,0,0)
    for (const [side,x,y] of frame.units) {
      ctx.fillStyle = side === 0 ? '#A63227' : '#15559A'
      ctx.strokeStyle = '#ffffff'
      ctx.lineWidth = 1
      if (side === 0) {
        ctx.beginPath(); ctx.arc((x+.5)*6,(y+.5)*6,3.4,0,2*Math.PI); ctx.fill(); ctx.stroke()
      } else {
        ctx.fillRect(x*6,y*6,6,6); ctx.strokeRect(x*6,y*6,6,6)
      }
    }
  }, [data, frame])
  useEffect(() => {
    if (!playing || index >= last) return
    const timer = window.setTimeout(() => setIndex(v => Math.min(last, v+1)), 1000/speed)
    return () => clearTimeout(timer)
  }, [playing,index,last,speed])
  if (!frame) return null
  const active = playing && index < last
  return <div className="flat-replay" data-testid="replay-2d">
    <div className="flat-title"><strong>2D 简图</strong><span>红方 ● {formatScore(frame.scores[0])}　蓝方 ■ {formatScore(frame.scores[1])}</span>
      <output aria-label="回放时间">{clock(frame.tick)}</output></div>
    <canvas width="576" height="576" ref={screen} aria-label="本局回放位置简图" data-testid="replay-2d-canvas">
      当前浏览器无法显示 2D 简图。
    </canvas>
    <div className="flat-controls">
      <Button onClick={() => { if (index === last) setIndex(0); setPlaying(!active) }} disabled={!last}>{active ? '暂停' : '播放'}</Button>
      <input type="range" min="0" max={last} step="1" value={index} aria-label="2D 回放进度"
        onChange={e => { setPlaying(false); setIndex(Number(e.currentTarget.value)) }}/>
      <label className="speed-label">倍速 <select value={speed} onChange={e => setSpeed(Number(e.currentTarget.value))}>
        {scales.map(x => <option key={x} value={x}>{x}×</option>)}</select></label>
    </div>
  </div>
}

export function Viewer({ matchId, round, session }: { matchId: string; round: Round; session: Session }) {
  const [mode,setMode] = useState<'initial' | '3d' | '2d'>('initial')
  const [stage,setStage] = useState<'loading' | 'loaded' | 'failed'>('loading')
  const [attempt,setAttempt] = useState(0)
  const frame = useRef<HTMLIFrameElement>(null)
  const allowed = round.viewReplayUrl !== null
  const canTryUnity = allowed && round.ownSide !== null
  const config = useQuery({
    queryKey: [...scope(session), 'observer-config', matchId, round.game, round.ownSide, '3d'],
    enabled: allowed && canTryUnity && mode === '3d',
    queryFn: ({signal}) => observerConfigured(true,signal),
  })
  const map = useQuery({
    queryKey: [...scope(session), 'map', matchId, round.game, round.ownSide, '2d'],
    enabled: allowed && mode === '2d',
    queryFn: ({signal}) => read2d(round.viewReplayUrl!,round.ownSide,signal),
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
    window.addEventListener('message',handle)
    return () => { window.clearTimeout(timer);window.removeEventListener('message',handle) }
  }, [mode, round.game, config.data, attempt])
  if (!allowed) return <p className="notice">本局没有可查看的回放。</p>
  const failed = mode === '3d' && (stage === 'failed' || config.isError || config.data === false)
  const show3d = mode === '3d' && config.data && stage !== 'failed'
  const open3d = () => {
    if (mode === '3d' && (config.isError || config.data === false)) void config.refetch()
    setStage('loading'); setAttempt(v => v+1); setMode('3d')
  }
  return <section className="viewer" aria-label="比赛回放">
    <div className="viewer-head"><div><p className="channel">观战画面</p><h2>比赛回放</h2></div>
      <div className="inline-actions">
        {canTryUnity && <Button data-testid="open-3d" variant="primary" onClick={open3d} disabled={Boolean(show3d)}>
          <Icon name="expand"/>{failed ? '重试 3D 回放' : show3d ? (stage === 'loaded' ? '3D 回放已打开' : '正在加载 3D') : '打开 3D 回放'}
        </Button>}
        <Button data-testid="open-2d" onClick={() => setMode('2d')}>2D 简图</Button>
      </div>
    </div>
    <div className="viewer-body">
      {mode === 'initial' && <div className="standby"><Icon name="radio"/><strong>选择一种回放视图</strong><p>3D 展示双方人物；2D 仅显示位置和分数。首次打开再加载资源。</p></div>}
      {mode === '3d' && (!failed && !config.data) && <Pending>正在检查 3D 回放资源…</Pending>}
      {failed && <p className="notice notice-error" role="status" data-testid="replay-3d-unavailable">3D 回放暂不可用。可以重试，或打开「2D 简图」。</p>}
      {show3d && <div><iframe key={attempt} ref={frame} data-testid="observer-frame" title={'第 ' + round.game + ' 局 3D 回放'} allowFullScreen
        src={'/observer/index.html?' + new URLSearchParams({ view: 'own', match: matchId, game: String(round.game) }).toString()} />
        {stage === 'loading' && <Pending>正在加载双方人物和回放记录…</Pending>}</div>}
      {mode === '2d' && (map.isPending ? <Pending>正在加载 2D 简图…</Pending>
        : map.isError ? <ErrorNotice error={map.error} retry={() => void map.refetch()}/>
        : <FlatPlayback data={map.data}/>)}
    </div>
  </section>
}
