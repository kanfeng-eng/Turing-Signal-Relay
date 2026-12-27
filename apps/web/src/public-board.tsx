import { Fragment, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Button, Empty, Icon, Pending } from './ui'
import './public-board.css'

type ZoneFilter = 'all' | 'top8' | 'live'

type PublicStandingRow = {
  rank: number
  teamName: string
  disqualified: boolean
  seriesPlayed: number
  seriesWins: number
  seriesDraws: number
  seriesLosses: number
  seriesPoints: number
  sbScore: number
  bo2Played: number
  bo2Wins: number
  bo2Draws: number
  bo2Losses: number
  bo2NetWins: number
  avgBo2ScoreDiff: number
  bracketZone: 'winner' | 'loser' | 'none'
}

type PublicRunningMatch = {
  teamAName: string
  teamBName: string
  roundName: string
  seed: number
}

type PublicRecentMatch = {
  teamAName: string
  teamBName: string
  roundName: string
  seed: number
  scoreA: number
  scoreB: number
  winnerTeam: number | null
}

type PublicBoardData = {
  schemaVersion: number
  eventTitle: string
  generatedUtc: string
  isLive: boolean
  summary: {
    teamCount: number
    plannedMatchups: number
    enqueuedMatchups: number
    decidedMatchups: number
    totalBo2: number
    completedBo2: number
    runningBo2: number
    queuedBo2: number
    failedBo2: number
  }
  runningMatches: PublicRunningMatch[]
  recentMatches: PublicRecentMatch[]
  standings: PublicStandingRow[]
}

type TeamSnap = { rank: number; seriesPoints: number }
type RowDelta = { rankDelta: number; pointsDelta: number; flashUntil: number }

const POLL_MS = 10_000
const FLASH_MS = 2_800
const THEME_KEY = 'tsr-public-board-light'

function fmtSigned(value: number, digits = 2): string {
  const v = Math.abs(value) < 1e-9 ? 0 : value
  return (v > 0 ? '+' : '') + v.toFixed(digits)
}

function fmtUtcToCst(iso: string): string {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return ''
  return new Intl.DateTimeFormat('zh-CN', {
    timeZone: 'Asia/Shanghai',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hourCycle: 'h23',
  }).format(d)
}

function copyTextSafe(text: string): Promise<boolean> {
  if (navigator.clipboard && window.isSecureContext) {
    return navigator.clipboard.writeText(text).then(() => true).catch(() => fallbackCopy(text))
  }
  return Promise.resolve(fallbackCopy(text))
}

function fallbackCopy(text: string): boolean {
  try {
    const ta = document.createElement('textarea')
    ta.value = text
    ta.setAttribute('readonly', '')
    ta.style.position = 'fixed'
    ta.style.left = '-9999px'
    document.body.appendChild(ta)
    ta.select()
    const ok = document.execCommand('copy')
    document.body.removeChild(ta)
    return ok
  } catch {
    return false
  }
}

function buildCutlineText(row: PublicStandingRow, all: PublicStandingRow[]): string {
  const r4 = all[3]
  const r5 = all[4]
  const r8 = all[7]
  const r9 = all[8]
  if (row.rank <= 4) {
    if (!r5) return '一档种子池 TOP 4 · 线下平等双败'
    const lead = row.seriesPoints - r5.seriesPoints
    return lead > 0
      ? `一档种子池 TOP 4 · 领先第 5 名 +${lead} 分`
      : '一档种子池 TOP 4 · 与第 5 名同分，凭破平领先'
  }
  if (row.rank <= 8) {
    const to4 = r4 ? Math.max(0, r4.seriesPoints - row.seriesPoints) : 0
    const lead9 = r9 ? row.seriesPoints - r9.seriesPoints : 0
    const a = to4 > 0 ? `距一档种子差 ${to4} 分` : '与第 4 名同分（拼破平）'
    const b = r9 ? (lead9 > 0 ? `领先第 9 名 +${lead9} 分` : '与第 9 名同分') : ''
    return b ? `二档挑战池 TOP 8 · ${a} · ${b}` : `二档挑战池 TOP 8 · ${a}`
  }
  const to8 = r8 ? Math.max(0, r8.seriesPoints - row.seriesPoints) : 0
  const to4 = r4 ? Math.max(0, r4.seriesPoints - row.seriesPoints) : 0
  return `距决赛晋级线（第 8 名）差 ${to8} 分 · 距一档种子差 ${to4} 分`
}

function RecordBar({ wins, draws, losses }: { wins: number; draws: number; losses: number }) {
  const total = wins + draws + losses
  if (total <= 0) return <div className="pb-wdl-bar is-empty" aria-hidden="true" />
  return (
    <div className="pb-wdl-bar" aria-hidden="true">
      {wins > 0 && <span className="seg-w" style={{ width: `${(wins / total) * 100}%` }} />}
      {draws > 0 && <span className="seg-d" style={{ width: `${(draws / total) * 100}%` }} />}
      {losses > 0 && <span className="seg-l" style={{ width: `${(losses / total) * 100}%` }} />}
    </div>
  )
}

function drawRoundedRect(ctx: CanvasRenderingContext2D, x: number, y: number, w: number, h: number, r: number) {
  ctx.beginPath()
  ctx.moveTo(x + r, y)
  ctx.arcTo(x + w, y, x + w, y + h, r)
  ctx.arcTo(x + w, y + h, x, y + h, r)
  ctx.arcTo(x, y + h, x, y, r)
  ctx.arcTo(x, y, x + w, y, r)
  ctx.closePath()
}

function renderFlexCard(
  canvas: HTMLCanvasElement,
  row: PublicStandingRow,
  all: PublicStandingRow[],
  data: PublicBoardData,
) {
  const W = 1080
  const H = 1350
  canvas.width = W
  canvas.height = H
  const ctx = canvas.getContext('2d')
  if (!ctx) return

  const tierAccent = row.rank === 1 ? '#facc15'
    : row.rank === 2 ? '#cbd5e1'
      : row.rank === 3 ? '#f59e0b'
        : row.rank <= 4 ? '#34d399'
          : row.rank <= 8 ? '#60a5fa'
            : '#818cf8'

  const tierBadge = row.rank === 1 ? '初赛榜首 · TOP 1'
    : row.rank <= 4 ? '决赛一档种子 · TOP 4（线下平等双败）'
      : row.rank <= 8 ? '决赛八强晋级 · TOP 8（二档挑战池）'
        : data.isLive
          ? `${data.summary.teamCount} 强全员单循环激战中`
          : `2026 图灵杯初赛 · ${data.summary.teamCount} 强正式完赛`

  const bg = ctx.createLinearGradient(0, 0, W, H)
  bg.addColorStop(0, '#090f1d')
  bg.addColorStop(0.55, '#0f172a')
  bg.addColorStop(1, '#131d35')
  ctx.fillStyle = bg
  ctx.fillRect(0, 0, W, H)

  const glow1 = ctx.createRadialGradient(220, 260, 10, 220, 260, 440)
  glow1.addColorStop(0, tierAccent + '33')
  glow1.addColorStop(1, 'rgba(0,0,0,0)')
  ctx.fillStyle = glow1
  ctx.fillRect(0, 0, W, H)

  const glow2 = ctx.createRadialGradient(880, 1060, 10, 880, 1060, 460)
  glow2.addColorStop(0, 'rgba(56, 189, 248, 0.16)')
  glow2.addColorStop(1, 'rgba(0,0,0,0)')
  ctx.fillStyle = glow2
  ctx.fillRect(0, 0, W, H)

  ctx.save()
  ctx.strokeStyle = tierAccent + '30'
  ctx.lineWidth = 3
  ctx.beginPath()
  ctx.moveTo(64, 212)
  ctx.lineTo(290, 212)
  ctx.lineTo(324, 176)
  ctx.lineTo(356, 236)
  ctx.lineTo(396, 144)
  ctx.lineTo(432, 260)
  ctx.lineTo(472, 182)
  ctx.lineTo(504, 212)
  ctx.lineTo(1016, 212)
  ctx.stroke()
  ctx.restore()

  drawRoundedRect(ctx, 44, 44, W - 88, H - 88, 32)
  ctx.strokeStyle = 'rgba(148, 163, 184, 0.24)'
  ctx.lineWidth = 2
  ctx.stroke()

  drawRoundedRect(ctx, 44, 44, W - 88, 12, 6)
  ctx.fillStyle = tierAccent
  ctx.fill()

  ctx.fillStyle = '#94a3b8'
  ctx.font = '700 26px "Microsoft YaHei UI", "PingFang SC", sans-serif'
  ctx.textAlign = 'left'
  ctx.fillText(data.isLive ? 'TURING CUP 2026 · 电波接力初赛实时战报' : 'TURING CUP 2026 · 电波接力初赛正式战报', 88, 124)

  const pct = data.summary.plannedMatchups > 0
    ? ((data.summary.decidedMatchups / data.summary.plannedMatchups) * 100).toFixed(1)
    : '0.0'
  const progLabel = data.isLive
    ? `● LIVE  ${data.summary.decidedMatchups}/${data.summary.plannedMatchups} (${pct}%)`
    : `✓ 已完赛  ${data.summary.decidedMatchups}/${data.summary.plannedMatchups}`

  ctx.font = '700 22px Consolas, "Cascadia Mono", monospace'
  const pillW = ctx.measureText(progLabel).width + 44
  drawRoundedRect(ctx, W - 88 - pillW, 92, pillW, 46, 23)
  ctx.fillStyle = data.isLive ? 'rgba(239, 68, 68, 0.2)' : 'rgba(16, 185, 129, 0.2)'
  ctx.fill()
  ctx.strokeStyle = data.isLive ? 'rgba(248, 113, 113, 0.6)' : 'rgba(52, 211, 153, 0.6)'
  ctx.lineWidth = 1.5
  ctx.stroke()
  ctx.fillStyle = data.isLive ? '#fca5a5' : '#6ee7b7'
  ctx.textAlign = 'center'
  ctx.fillText(progLabel, W - 88 - pillW / 2, 123)

  ctx.textAlign = 'center'
  ctx.fillStyle = '#94a3b8'
  ctx.font = '600 28px "Microsoft YaHei UI", "PingFang SC", sans-serif'
  ctx.fillText(data.isLive ? 'CURRENT LIVE RANK' : 'OFFICIAL FINAL RANK', W / 2, 310)

  ctx.fillStyle = tierAccent
  ctx.font = '800 184px Consolas, "Cascadia Mono", system-ui, sans-serif'
  ctx.fillText(`#${row.rank}`, W / 2, 486)

  let nameSize = 68
  ctx.font = `800 ${nameSize}px "Microsoft YaHei UI", "PingFang SC", sans-serif`
  while (nameSize > 34 && ctx.measureText(row.teamName).width > W - 180) {
    nameSize -= 4
    ctx.font = `800 ${nameSize}px "Microsoft YaHei UI", "PingFang SC", sans-serif`
  }
  ctx.fillStyle = '#f8fafc'
  ctx.fillText(row.teamName, W / 2, 588)

  ctx.font = '700 28px "Microsoft YaHei UI", "PingFang SC", sans-serif'
  const stampW = Math.min(W - 160, ctx.measureText(tierBadge).width + 64)
  drawRoundedRect(ctx, (W - stampW) / 2, 626, stampW, 56, 28)
  ctx.fillStyle = tierAccent + '26'
  ctx.fill()
  ctx.strokeStyle = tierAccent + 'aa'
  ctx.lineWidth = 2
  ctx.stroke()
  ctx.fillStyle = tierAccent
  ctx.fillText(tierBadge, W / 2, 664)

  const cards = [
    { label: '大场总积分', value: String(row.seriesPoints), sub: `已决 ${row.seriesPlayed} 场大循环` },
    { label: '大场胜 / 平 / 负', value: `${row.seriesWins}-${row.seriesDraws}-${row.seriesLosses}`, sub: `胜率 ${row.seriesPlayed > 0 ? ((row.seriesWins / row.seriesPlayed) * 100).toFixed(1) : '0.0'}%` },
    { label: 'SB 强敌加权分', value: row.sbScore.toFixed(1), sub: 'Sonneborn-Berger 破平' },
    { label: 'Bo2 净胜场', value: row.bo2NetWins > 0 ? `+${row.bo2NetWins}` : String(row.bo2NetWins), sub: `场均净胜分 ${fmtSigned(row.avgBo2ScoreDiff, 2)}` },
  ]
  const cardW = 436
  const cardH = 166
  const gapX = 32
  const gapY = 26
  const startX = (W - cardW * 2 - gapX) / 2
  const startY = 730

  cards.forEach((c, idx) => {
    const col = idx % 2
    const rIdx = Math.floor(idx / 2)
    const x = startX + col * (cardW + gapX)
    const y = startY + rIdx * (cardH + gapY)
    drawRoundedRect(ctx, x, y, cardW, cardH, 20)
    ctx.fillStyle = 'rgba(30, 41, 59, 0.72)'
    ctx.fill()
    ctx.strokeStyle = 'rgba(148, 163, 184, 0.2)'
    ctx.lineWidth = 1.5
    ctx.stroke()

    ctx.textAlign = 'left'
    ctx.fillStyle = '#94a3b8'
    ctx.font = '600 24px "Microsoft YaHei UI", "PingFang SC", sans-serif'
    ctx.fillText(c.label, x + 28, y + 46)

    ctx.fillStyle = '#f8fafc'
    ctx.font = '800 54px Consolas, "Cascadia Mono", sans-serif'
    ctx.fillText(c.value, x + 28, y + 112)

    ctx.fillStyle = '#94a3b8'
    ctx.font = '500 20px "Microsoft YaHei UI", "PingFang SC", sans-serif'
    ctx.fillText(c.sub, x + 28, y + 146)
  })

  ctx.textAlign = 'center'
  ctx.fillStyle = '#cbd5e1'
  ctx.font = '600 25px "Microsoft YaHei UI", "PingFang SC", sans-serif'
  ctx.fillText(buildCutlineText(row, all), W / 2, 1124)

  const barX = 96
  const barY = 1152
  const barW = W - 192
  const barH = 14
  drawRoundedRect(ctx, barX, barY, barW, barH, 7)
  ctx.fillStyle = 'rgba(148, 163, 184, 0.2)'
  ctx.fill()
  const tot = row.seriesWins + row.seriesDraws + row.seriesLosses
  if (tot > 0) {
    ctx.save()
    drawRoundedRect(ctx, barX, barY, barW, barH, 7)
    ctx.clip()
    const wW = (row.seriesWins / tot) * barW
    const dW = (row.seriesDraws / tot) * barW
    const lW = (row.seriesLosses / tot) * barW
    ctx.fillStyle = '#10b981'
    ctx.fillRect(barX, barY, wW, barH)
    ctx.fillStyle = '#94a3b8'
    ctx.fillRect(barX + wW, barY, dW, barH)
    ctx.fillStyle = '#f43f5e'
    ctx.fillRect(barX + wW + dW, barY, lW, barH)
    ctx.restore()
  }

  ctx.strokeStyle = 'rgba(148, 163, 184, 0.18)'
  ctx.lineWidth = 1.5
  ctx.beginPath()
  ctx.moveTo(88, 1212)
  ctx.lineTo(W - 88, 1212)
  ctx.stroke()

  ctx.textAlign = 'left'
  ctx.fillStyle = '#94a3b8'
  ctx.font = '600 22px Consolas, "Cascadia Mono", sans-serif'
  ctx.fillText(`快照时间 ${fmtUtcToCst(data.generatedUtc)} CST`, 88, 1262)

  ctx.textAlign = 'right'
  ctx.fillStyle = '#38bdf8'
  ctx.font = '700 22px Consolas, "Cascadia Mono", sans-serif'
  const hostDisplay = typeof window !== 'undefined' ? `${window.location.host}/board` : '8.133.239.90:8080/board'
  ctx.fillText(`免登录围观：${hostDisplay}`, W - 88, 1262)
}

function FlexCardModal({
  row,
  all,
  data,
  onClose,
}: {
  row: PublicStandingRow
  all: PublicStandingRow[]
  data: PublicBoardData
  onClose: () => void
}) {
  const canvasRef = useRef<HTMLCanvasElement>(null)
  const [toast, setToast] = useState('')

  useEffect(() => {
    if (canvasRef.current) renderFlexCard(canvasRef.current, row, all, data)
  }, [row, all, data])

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  const shareUrl = typeof window !== 'undefined'
    ? `${window.location.origin}/board?${new URLSearchParams({ team: row.teamName }).toString()}`
    : ''

  const notify = (msg: string) => {
    setToast(msg)
    window.setTimeout(() => setToast(curr => (curr === msg ? '' : curr)), 2600)
  }

  const downloadPng = () => {
    const canvas = canvasRef.current
    if (!canvas) return
    canvas.toBlob(blob => {
      if (!blob) { notify('图片生成失败，请长按或右键保存画布'); return }
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      const safeName = row.teamName.replace(/[\\/:*?"<>|]/g, '_')
      a.download = `图灵杯初赛-第${row.rank}名-${safeName}.png`
      document.body.appendChild(a)
      a.click()
      document.body.removeChild(a)
      window.setTimeout(() => URL.revokeObjectURL(url), 1500)
      notify('高清 PNG 战报卡已开始下载')
    }, 'image/png')
  }

  const copyPng = () => {
    const canvas = canvasRef.current
    if (!canvas) return
    if (!navigator.clipboard || typeof ClipboardItem === 'undefined' || !window.isSecureContext) {
      notify('当前 HTTP 环境不支持直拷图片，请点「下载高清 PNG」')
      return
    }
    canvas.toBlob(async blob => {
      if (!blob) { notify('复制失败，请改为下载 PNG'); return }
      try {
        await navigator.clipboard.write([new ClipboardItem({ 'image/png': blob })])
        notify('已复制战报图片，可直接粘贴到群聊')
      } catch {
        notify('浏览器拦截了图片剪贴板，请点「下载高清 PNG」')
      }
    }, 'image/png')
  }

  const copyLink = async () => {
    const ok = await copyTextSafe(shareUrl)
    notify(ok ? '已复制免登录炫耀链接，发群里点开即看' : '复制失败，请手动复制下方链接')
  }

  return (
    <div className="pb-modal-backdrop" role="dialog" aria-modal="true" aria-label="生成炫耀战报卡" onClick={e => { if (e.target === e.currentTarget) onClose() }}>
      <div className="pb-modal">
        <div className="pb-modal-head">
          <div>
            <strong>炫耀战报卡 · #{row.rank} {row.teamName}</strong>
            <small>1080×1350 竖版高清 PNG · 纯浏览器本地生成</small>
          </div>
          <Button variant="secondary" onClick={onClose}><Icon name="close" />关闭</Button>
        </div>

        <div className="pb-modal-body">
          <div className="pb-card-stage">
            <canvas ref={canvasRef} className="pb-card-canvas" aria-label="战队实时排名炫耀战报卡" />
          </div>
          <div className="pb-modal-side">
            <div className="pb-share-actions">
              <Button variant="primary" onClick={downloadPng}><Icon name="download" />下载高清 PNG 战报卡</Button>
              <Button variant="secondary" onClick={() => void copyLink()}>复制免登围观链接</Button>
              <Button variant="secondary" onClick={copyPng}>复制图片到剪贴板</Button>
            </div>
            {toast && <p className="pb-toast" role="status">{toast}</p>}
            <label className="pb-url-box">
              <span>免登录直达链接（发群/朋友圈，对方无需账号）</span>
              <input type="text" readOnly value={shareUrl} onFocus={e => e.currentTarget.select()} />
            </label>
            <p className="pb-tip">
              手机端也可以直接下载高清 PNG，或长按画布保存转发。
            </p>
          </div>
        </div>
      </div>
    </div>
  )
}

export function PublicBoardPage({ focusTeam }: { focusTeam?: string | undefined }) {
  const [search, setSearch] = useState('')
  const [zone, setZone] = useState<ZoneFilter>('all')
  const [autoRefresh, setAutoRefresh] = useState(true)
  const [lightMode, setLightMode] = useState<boolean>(() => {
    try { return localStorage.getItem(THEME_KEY) === '1' } catch { return false }
  })
  const [fullscreen, setFullscreen] = useState(false)
  const [expandedTeam, setExpandedTeam] = useState<string | null>(null)
  const [shareRow, setShareRow] = useState<PublicStandingRow | null>(null)
  const [copiedBanner, setCopiedBanner] = useState('')
  const [pingTeam, setPingTeam] = useState<string | null>(null)
  const [nowMs, setNowMs] = useState(() => Date.now())
  const [deltas, setDeltas] = useState<Record<string, RowDelta>>({})

  const prevSnapRef = useRef<Map<string, TeamSnap>>(new Map())
  const prevTopRef = useRef<Map<string, number>>(new Map())
  const rowRefs = useRef<Map<string, HTMLTableRowElement>>(new Map())
  const lastUpdatedRef = useRef<number>(0)

  useEffect(() => {
    try { localStorage.setItem(THEME_KEY, lightMode ? '1' : '0') } catch { /* ignore */ }
  }, [lightMode])

  useEffect(() => {
    if (!fullscreen) return
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') setFullscreen(false) }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [fullscreen])

  const board = useQuery({
    queryKey: ['public-static-board'],
    queryFn: async ({ signal }) => {
      const res = await fetch('/public-board.json', { cache: 'no-cache', signal })
      if (!res.ok) throw new Error(`公开榜单暂未就绪（HTTP ${res.status}）`)
      return (await res.json()) as PublicBoardData
    },
    refetchInterval: q => {
      if (!autoRefresh) return false
      return q.state.data?.isLive === false ? 30_000 : POLL_MS
    },
    refetchIntervalInBackground: false,
  })

  const data = board.data
  const isLive = Boolean(data?.isLive)

  useEffect(() => {
    const hasFlash = Object.values(deltas).some(d => d.flashUntil > Date.now())
    if (!(isLive && autoRefresh) && !hasFlash) return
    const id = window.setInterval(() => setNowMs(Date.now()), 1000)
    return () => window.clearInterval(id)
  }, [isLive, autoRefresh, deltas])

  useEffect(() => {
    if (!data?.standings?.length || board.dataUpdatedAt === lastUpdatedRef.current) return
    lastUpdatedRef.current = board.dataUpdatedAt
    const prev = prevSnapRef.current
    const now = Date.now()
    if (prev.size > 0) {
      const next: Record<string, RowDelta> = {}
      let changed = false
      for (const row of data.standings) {
        const old = prev.get(row.teamName)
        if (!old) continue
        const rankDelta = old.rank - row.rank
        const pointsDelta = row.seriesPoints - old.seriesPoints
        if (rankDelta !== 0 || pointsDelta !== 0) {
          changed = true
          next[row.teamName] = { rankDelta, pointsDelta, flashUntil: now + FLASH_MS }
        }
      }
      if (changed) {
        setDeltas(next)
        setNowMs(now)
      }
    }
    const updated = new Map<string, TeamSnap>()
    for (const r of data.standings) updated.set(r.teamName, { rank: r.rank, seriesPoints: r.seriesPoints })
    prevSnapRef.current = updated
  }, [data?.standings, board.dataUpdatedAt])

  const liveTeamNames = useMemo(() => {
    const s = new Set<string>()
    for (const m of data?.runningMatches ?? []) {
      s.add(m.teamAName)
      s.add(m.teamBName)
    }
    return s
  }, [data?.runningMatches])

  const spotlightRow = useMemo(() => {
    if (!focusTeam || !data?.standings?.length) return null
    const target = focusTeam.trim().toLowerCase()
    return data.standings.find(r => r.teamName.toLowerCase() === target)
      ?? data.standings.find(r => r.teamName.toLowerCase().includes(target))
      ?? null
  }, [focusTeam, data?.standings])

  const filteredStandings = useMemo(() => {
    const rows = data?.standings ?? []
    const needle = search.trim().toLowerCase()
    return rows.filter(row => {
      if (zone === 'top8' && row.rank > 8) return false
      if (zone === 'live' && !liveTeamNames.has(row.teamName)) return false
      if (needle && !row.teamName.toLowerCase().includes(needle)) return false
      return true
    })
  }, [data?.standings, search, zone, liveTeamNames])

  const showCutlines = !search.trim() && zone !== 'live'

  useLayoutEffect(() => {
    const reduced = typeof window !== 'undefined' && window.matchMedia?.('(prefers-reduced-motion: reduce)').matches
    const nextTops = new Map<string, number>()
    for (const [name, tr] of rowRefs.current.entries()) {
      const rect = tr.getBoundingClientRect()
      nextTops.set(name, rect.top)
      if (reduced) continue
      const prevTop = prevTopRef.current.get(name)
      if (prevTop === undefined) continue
      const dy = prevTop - rect.top
      if (Math.abs(dy) >= 2 && Math.abs(dy) <= 1600) {
        tr.style.transition = 'none'
        tr.style.transform = `translate3d(0, ${dy}px, 0)`
        tr.style.willChange = 'transform'
        void tr.getBoundingClientRect()
        tr.style.transition = 'transform 520ms cubic-bezier(0.22, 1, 0.36, 1)'
        tr.style.transform = 'translate3d(0, 0, 0)'
        window.setTimeout(() => {
          tr.style.transition = ''
          tr.style.transform = ''
          tr.style.willChange = ''
        }, 560)
      }
    }
    prevTopRef.current = nextTops
  }, [filteredStandings])

  const summary = data?.summary
  const progressPct = summary && summary.plannedMatchups > 0
    ? Math.min(100, (summary.decidedMatchups / summary.plannedMatchups) * 100)
    : 0
  const countdownSec = isLive && autoRefresh && board.dataUpdatedAt > 0
    ? Math.max(0, Math.ceil((board.dataUpdatedAt + POLL_MS - nowMs) / 1000))
    : null

  const jumpToTeam = (teamName: string) => {
    setSearch('')
    setZone('all')
    setPingTeam(teamName)
    window.setTimeout(() => {
      rowRefs.current.get(teamName)?.scrollIntoView({ behavior: 'smooth', block: 'center' })
    }, 50)
    window.setTimeout(() => setPingTeam(c => (c === teamName ? null : c)), 2200)
  }

  const copyPublicUrl = async (team?: string) => {
    const url = team
      ? `${window.location.origin}/board?${new URLSearchParams({ team }).toString()}`
      : `${window.location.origin}/board`
    const ok = await copyTextSafe(url)
    setCopiedBanner(ok ? (team ? `已复制「${team}」免登炫耀链接` : '已复制公开榜单链接') : '复制失败，请从地址栏复制')
    window.setTimeout(() => setCopiedBanner(''), 2500)
  }

  const recentFour = (data?.recentMatches ?? []).slice(0, 4)

  return (
    <div className={'pb-root' + (lightMode ? ' is-light' : '') + (fullscreen ? ' is-full' : '')}>
      <div className="pb-container">
        <header className="pb-header">
          <div className="pb-brand">
            <img alt="" src="/relay-mark.svg" width={36} height={36} />
            <div className="pb-brand-text">
              <div className="pb-brand-top">
                <span className="pb-channel">TURING CUP 2026</span>
                <span className="pb-guest-pill">免登录公开榜</span>
              </div>
              <h1>{isLive ? '电波接力 · 初赛实时榜' : '电波接力 · 初赛正式榜单'}</h1>
            </div>
          </div>

          <div className="pb-header-actions">
            <Button variant="secondary" onClick={() => void copyPublicUrl()}>分享链接</Button>
            <Button variant="secondary" onClick={() => setLightMode(v => !v)}>
              {lightMode ? '暗夜' : '浅色'}
            </Button>
            <Button variant="secondary" className="pb-desktop-only" onClick={() => setFullscreen(v => !v)}>
              <Icon name={fullscreen ? 'close' : 'expand'} />{fullscreen ? '退出全屏' : '全屏'}
            </Button>
            <Link to="/preliminary" className="button button-primary">
              <Icon name="play" /><span>观战</span>
            </Link>
          </div>
        </header>

        {copiedBanner && <p className="pb-global-toast" role="status">{copiedBanner}</p>}

        {board.isPending ? (
          <div className="pb-center"><Pending>正在连接公开实时榜单…</Pending></div>
        ) : board.isError || !data || !summary ? (
          <div className="pb-center">
            <Empty title="公开实时榜单暂不可用">初赛正在后台稳定运行，请稍后重试。</Empty>
            <Button variant="primary" onClick={() => void board.refetch()}>重新加载</Button>
          </div>
        ) : (
          <>
            {/* Compact Progress + 2x2 / 4-col KPI */}
            <section className="pb-hero" aria-label="初赛实时进度">
              <div className="pb-progress-card">
                <div className="pb-progress-top">
                  <div className="pb-live-badge">
                    <span className={'pb-dot ' + (isLive ? 'is-live' : 'is-done')} aria-hidden="true" />
                    <strong>{isLive ? '实时滚榜进行中' : '初赛正式成绩已公示'}</strong>
                    <span className="pb-pct mono">{progressPct.toFixed(1)}%</span>
                  </div>
                  <div className="pb-poll-right">
                    <span className="pb-time mono">{fmtUtcToCst(data.generatedUtc)}</span>
                    {isLive && (
                      <button
                        type="button"
                        className={'pb-auto-pill ' + (autoRefresh ? 'is-on' : '')}
                        onClick={() => setAutoRefresh(v => !v)}
                      >
                        {autoRefresh ? `${countdownSec ?? 10}s 后刷新` : '已暂停'}
                      </button>
                    )}
                    <button type="button" className="pb-refresh-btn" onClick={() => void board.refetch()} disabled={board.isFetching}>
                      {board.isFetching ? '…' : '刷新'}
                    </button>
                  </div>
                </div>

                <div className="pb-meter" role="progressbar" aria-valuenow={Math.round(progressPct)} aria-valuemin={0} aria-valuemax={100}>
                  <div className="pb-meter-fill" style={{ width: `${progressPct}%` }} />
                </div>

                <div className="pb-kpi-grid">
                  <div className="pb-kpi">
                    <span>参赛战队</span>
                    <strong className="mono">{summary.teamCount}</strong>
                  </div>
                  <div className="pb-kpi">
                    <span>已决 / 总大场</span>
                    <strong className="mono">{summary.decidedMatchups} <small>/ {summary.plannedMatchups}</small></strong>
                  </div>
                  <div className="pb-kpi">
                    <span>已完成 Bo2</span>
                    <strong className="mono">{summary.completedBo2.toLocaleString()}</strong>
                  </div>
                  <div className="pb-kpi">
                    <span>激战 / 排队</span>
                    <strong className="mono">{summary.runningBo2} / {summary.queuedBo2}</strong>
                  </div>
                </div>
              </div>

              {/* Zero-Horizontal-Scroll Dual Match Feed Cards */}
              {(data.runningMatches.length > 0 || recentFour.length > 0) && (
                <div className="pb-feed-grid" aria-label="赛场实时动态">
                  {data.runningMatches.length > 0 && (
                    <section className="pb-feed-box is-live-box">
                      <header className="pb-feed-head">
                        <span className="pb-feed-title">
                          <span className="pb-dot is-live" aria-hidden="true" />
                          正在激战
                        </span>
                        <span className="pb-feed-sub mono">{data.runningMatches.length} 场并行</span>
                      </header>
                      <ul className="pb-live-list">
                        {data.runningMatches.map((m, i) => (
                          <li key={`run-${i}-${m.seed}`} className="pb-live-item">
                            <span className="pb-live-team is-left">{m.teamAName}</span>
                            <span className="pb-live-vs mono">VS</span>
                            <span className="pb-live-team is-right">{m.teamBName}</span>
                          </li>
                        ))}
                      </ul>
                    </section>
                  )}

                  {recentFour.length > 0 && (
                    <section className="pb-feed-box">
                      <header className="pb-feed-head">
                        <span className="pb-feed-title">刚刚完赛</span>
                        <span className="pb-feed-sub">最新双边 Bo2 赛果</span>
                      </header>
                      <ul className="pb-recent-grid">
                        {recentFour.map((m, i) => (
                          <li key={`rec-${i}-${m.seed}`} className="pb-recent-item">
                            <span className={'pb-rec-team is-left' + (m.winnerTeam === 0 ? ' is-win' : '')}>{m.teamAName}</span>
                            <strong className="pb-rec-score mono">{m.scoreA} : {m.scoreB}</strong>
                            <span className={'pb-rec-team is-right' + (m.winnerTeam === 1 ? ' is-win' : '')}>{m.teamBName}</span>
                          </li>
                        ))}
                      </ul>
                    </section>
                  )}
                </div>
              )}
            </section>

            {/* Viral Deep-Link Team Spotlight (?team=xxx) */}
            {spotlightRow && (
              <section className="pb-spotlight" aria-label="聚焦战队实时战报">
                <div className="pb-spot-top">
                  <div className="pb-spot-rank mono">
                    <span>聚焦战队</span>
                    <strong>#{spotlightRow.rank}</strong>
                  </div>
                  <div className="pb-spot-info">
                    <div className="pb-spot-title">
                      <strong>{spotlightRow.teamName}</strong>
                      {liveTeamNames.has(spotlightRow.teamName) && <span className="pb-live-pill">LIVE</span>}
                    </div>
                    <p>{buildCutlineText(spotlightRow, data.standings)}</p>
                  </div>
                </div>
                <div className="pb-spot-bottom">
                  <div className="pb-spot-stats mono">
                    <div><span>大场积分</span><strong>{spotlightRow.seriesPoints}</strong></div>
                    <div><span>胜-平-负</span><strong>{spotlightRow.seriesWins}-{spotlightRow.seriesDraws}-{spotlightRow.seriesLosses}</strong></div>
                    <div><span>SB 加权</span><strong>{spotlightRow.sbScore.toFixed(1)}</strong></div>
                  </div>
                  <div className="pb-spot-btns">
                    <Button variant="primary" onClick={() => setShareRow(spotlightRow)}>生成炫耀卡</Button>
                    <Button variant="secondary" onClick={() => void copyPublicUrl(spotlightRow.teamName)}>复制链接</Button>
                    <Button variant="secondary" onClick={() => jumpToTeam(spotlightRow.teamName)}>定位</Button>
                  </div>
                </div>
              </section>
            )}

            {/* Filter & Search Bar */}
            <div className="pb-controls">
              <div className="pb-pills" role="group" aria-label="分区筛选">
                <button type="button" className={zone === 'all' ? 'is-active' : ''} onClick={() => setZone('all')}>
                  全部 {data.standings.length}
                </button>
                <button type="button" className={zone === 'top8' ? 'is-active' : ''} onClick={() => setZone('top8')}>
                  晋级区 Top 8
                </button>
                {liveTeamNames.size > 0 && (
                  <button type="button" className={zone === 'live' ? 'is-active' : ''} onClick={() => setZone('live')}>
                    激战中 {liveTeamNames.size}
                  </button>
                )}
              </div>
              <label className="pb-search">
                <span className="sr-only">搜索战队</span>
                <input
                  type="search"
                  maxLength={60}
                  placeholder="检索战队名…"
                  value={search}
                  onChange={e => setSearch(e.target.value)}
                />
              </label>
            </div>

            {/* Zero-Horizontal-Scroll Responsive Standings Board */}
            <section className="pb-board-card" aria-label="初赛实时积分滚榜">
              <div className="pb-legend-strip">
                <span className="pb-leg"><i className="leg-w" />前 4 一档种子池</span>
                <span className="pb-leg"><i className="leg-l" />5–8 二档挑战池（八强均两条命）</span>
                <span className="pb-leg pb-mobile-hint">轻点任意行展开详细破平数据</span>
              </div>
              <table className="pb-table">
                <thead>
                  <tr>
                    <th className="col-rank">#</th>
                    <th className="col-team">战队</th>
                    <th className="col-record pb-hide-sm">大场战绩（胜/平/负）</th>
                    <th className="col-pts">积分</th>
                    <th className="col-sb pb-hide-sm">SB 分</th>
                    <th className="col-bo2 pb-hide-md">Bo2 净胜</th>
                    <th className="col-diff pb-hide-md">场均净胜分</th>
                    <th className="col-share">战报</th>
                  </tr>
                </thead>
                <tbody>
                  {filteredStandings.map((row, idx) => {
                    const d = deltas[row.teamName]
                    const flashing = Boolean(d && d.flashUntil > nowMs)
                    const flashCls = flashing && d
                      ? (d.rankDelta > 0 ? 'is-climb' : d.rankDelta < 0 ? 'is-drop' : d.pointsDelta > 0 ? 'is-bump' : '')
                      : ''
                    const tierCls = row.rank === 1 ? 'tier-gold'
                      : row.rank === 2 ? 'tier-silver'
                        : row.rank === 3 ? 'tier-bronze'
                          : row.rank <= 4 ? 'tier-winner'
                            : row.rank <= 8 ? 'tier-loser'
                              : ''
                    const isSpot = spotlightRow?.teamName === row.teamName
                    const isPlaying = liveTeamNames.has(row.teamName)
                    const isExpanded = expandedTeam === row.teamName
                    const rowCls = [
                      'pb-row',
                      tierCls,
                      isSpot ? 'is-spot' : '',
                      pingTeam === row.teamName ? 'is-ping' : '',
                      isExpanded ? 'is-expanded' : '',
                      flashCls,
                    ].filter(Boolean).join(' ')

                    const nextRow = filteredStandings[idx + 1]
                    const afterTop4 = showCutlines && row.rank === 4 && nextRow && nextRow.rank > 4
                    const afterTop8 = showCutlines && row.rank === 8 && nextRow && nextRow.rank > 8

                    return (
                      <Fragment key={row.teamName}>
                        <tr
                          className={rowCls}
                          ref={el => {
                            if (el) rowRefs.current.set(row.teamName, el)
                            else rowRefs.current.delete(row.teamName)
                          }}
                          onClick={() => setExpandedTeam(curr => (curr === row.teamName ? null : row.teamName))}
                        >
                          <td className="col-rank">
                            <div className="pb-rank-cell mono">
                              <span className={'pb-rank-pill ' + tierCls}>{row.rank}</span>
                              {d && d.rankDelta !== 0 && (
                                <span className={'pb-delta ' + (d.rankDelta > 0 ? 'is-up' : 'is-down')}>
                                  {d.rankDelta > 0 ? `▲${d.rankDelta}` : `▼${Math.abs(d.rankDelta)}`}
                                </span>
                              )}
                            </div>
                          </td>
                          <td className="col-team">
                            <div className="pb-team-wrap">
                              <div className="pb-team-top">
                                <strong className="pb-team-name">{row.teamName}</strong>
                                {isPlaying && <span className="pb-live-pill">LIVE</span>}
                              </div>
                              <div className="pb-team-mobile-sub mono">
                                <span>{row.seriesWins}胜{row.seriesDraws}平{row.seriesLosses}负 · SB {row.sbScore.toFixed(1)}</span>
                                <RecordBar wins={row.seriesWins} draws={row.seriesDraws} losses={row.seriesLosses} />
                              </div>
                            </div>
                          </td>
                          <td className="col-record pb-hide-sm">
                            <div className="pb-record mono">
                              <span>
                                <strong>{row.seriesPlayed}</strong>
                                <small> 场 · </small>
                                <em className="w">{row.seriesWins}</em>/<em className="d">{row.seriesDraws}</em>/<em className="l">{row.seriesLosses}</em>
                              </span>
                              <RecordBar wins={row.seriesWins} draws={row.seriesDraws} losses={row.seriesLosses} />
                            </div>
                          </td>
                          <td className="col-pts mono">
                            <div className="pb-pts">
                              <strong>{row.seriesPoints}</strong>
                              {flashing && d && d.pointsDelta > 0 && <span className="pb-pts-pop">+{d.pointsDelta}</span>}
                            </div>
                          </td>
                          <td className="col-sb pb-hide-sm mono">{row.sbScore.toFixed(1)}</td>
                          <td className="col-bo2 pb-hide-md mono">
                            <span className={'pb-net ' + (row.bo2NetWins > 0 ? 'is-pos' : row.bo2NetWins < 0 ? 'is-neg' : '')}>
                              {row.bo2NetWins > 0 ? `+${row.bo2NetWins}` : row.bo2NetWins}
                            </span>
                            <small className="pb-sub"> ({row.bo2Wins}胜{row.bo2Losses}负)</small>
                          </td>
                          <td className="col-diff pb-hide-md mono">
                            <span className={row.avgBo2ScoreDiff > 0 ? 'is-pos-txt' : row.avgBo2ScoreDiff < 0 ? 'is-neg-txt' : ''}>
                              {row.bo2Played > 0 ? fmtSigned(row.avgBo2ScoreDiff, 2) : '—'}
                            </span>
                          </td>
                          <td className="col-share">
                            <button
                              type="button"
                              className="pb-flex-btn"
                              onClick={e => {
                                e.stopPropagation()
                                setShareRow(row)
                              }}
                              title={`生成「${row.teamName}」炫耀战报卡`}
                            >
                              炫耀
                            </button>
                          </td>
                        </tr>

                        {/* Progressive Disclosure Detail Drawer on tap (mobile/tablet friendly) */}
                        {isExpanded && (
                          <tr className="pb-expand-row">
                            <td colSpan={8}>
                              <div className="pb-expand-inner">
                                <div className="pb-expand-stats mono">
                                  <div><span>大场</span><strong>{row.seriesPlayed} 场（{row.seriesWins}胜 {row.seriesDraws}平 {row.seriesLosses}负）</strong></div>
                                  <div><span>SB 加权分</span><strong>{row.sbScore.toFixed(1)}</strong></div>
                                  <div><span>Bo2 净胜</span><strong>{row.bo2NetWins > 0 ? `+${row.bo2NetWins}` : row.bo2NetWins}（{row.bo2Wins}胜{row.bo2Draws}平{row.bo2Losses}负）</strong></div>
                                  <div><span>场均净胜分</span><strong>{row.bo2Played > 0 ? fmtSigned(row.avgBo2ScoreDiff, 2) : '—'}</strong></div>
                                </div>
                                <div className="pb-expand-foot">
                                  <span className="pb-expand-cut">{buildCutlineText(row, data.standings)}</span>
                                  <div className="pb-expand-actions">
                                    <button type="button" className="pb-flex-btn" onClick={() => setShareRow(row)}>生成炫耀战报卡</button>
                                    <button type="button" className="pb-link-btn" onClick={() => void copyPublicUrl(row.teamName)}>复制直达链接</button>
                                  </div>
                                </div>
                              </div>
                            </td>
                          </tr>
                        )}

                        {afterTop4 && (
                          <tr className="pb-cutline cut-w">
                            <td colSpan={8}><div><span>▲ 一档种子池 · TOP 4（分档保护抽签）</span></div></td>
                          </tr>
                        )}
                        {afterTop8 && (
                          <tr className="pb-cutline cut-l">
                            <td colSpan={8}><div><span>▲ 决赛晋级线 · TOP 8（线下八强平等双败）</span></div></td>
                          </tr>
                        )}
                      </Fragment>
                    )
                  })}
                </tbody>
              </table>
            </section>

            <footer className="pb-footer">
              <span>2026 图灵杯 · 公开实时静态快照（零隐私 · 防刷缓存）</span>
              <span>破平序：大场积分 → 直接胜负 / SB 强敌加权 → Bo2 净胜场 → 场均净胜分</span>
            </footer>
          </>
        )}
      </div>

      {shareRow && data && (
        <FlexCardModal row={shareRow} all={data.standings} data={data} onClose={() => setShareRow(null)} />
      )}
    </div>
  )
}
