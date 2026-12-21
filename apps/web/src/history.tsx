import { useEffect, useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { flexRender, getCoreRowModel, useReactTable } from '@tanstack/react-table'
import type { ColumnDef } from '@tanstack/react-table'
import { Link } from '@tanstack/react-router'
import { matches } from './api'
import type { MatchRow, Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { apiGet } from './r4-modules-api'
import type { FeatureEligibility } from './r4-modules-api'
import { RematchDialog } from './rematch'
import { Button, Empty, ErrorNotice, Heading, Icon, Panel, Pending, Status, formatScore, formatTime, kindName, versionLabel } from './ui'

export const kinds = ['self-test', 'official-ai', 'practice', 'open-challenge', 'player-npc', 'mystery-box', 'official'] as const
export type Kind = typeof kinds[number]
export function asKind(value: unknown): Kind | undefined { return kinds.find(k => k === value) }
export function teamFor(m: MatchRow, side: 'A' | 'B', user: Session) {
  const id = side === 'A' ? m.teamAId : m.teamBId
  const name = side === 'A' ? m.teamAName : m.teamBName
  if (m.kind === 'self-test') return (name || (id && id === user.teamId ? user.teamName : '') || '本队') + ' · 版本 ' + side
  if (m.kind === 'official-ai' && side === 'B') return name || '官方 AI'
  if (name) return name
  if (id && id === user.teamId) return user.teamName || '本队'
  return '队伍 ' + side
}
function matchOutcome(m: MatchRow, session: Session): { label: string; tone: 'win' | 'loss' | 'draw' | 'neutral' } | null {
  if (m.status !== 'completed') return null
  if (m.totals === null && m.kind !== 'mystery-box') return null
  if (m.kind === 'mystery-box') {
    if (m.winnerTeam === 0) return { label: '胜', tone: 'win' }
    if (m.winnerTeam === 1) return { label: '负', tone: 'loss' }
    return { label: '平', tone: 'draw' }
  }
  const isSelfTest = m.kind === 'self-test' || (m.teamAId.length > 0 && m.teamAId === m.teamBId)
  const ownSeat: 0 | 1 | null = !session.isJudge && !isSelfTest && session.teamId
    ? (m.teamAId === session.teamId ? 0 : m.teamBId === session.teamId ? 1 : null)
    : null
  if (ownSeat !== null) {
    if (m.winnerTeam === null) return { label: '平', tone: 'draw' }
    return m.winnerTeam === ownSeat ? { label: '胜', tone: 'win' } : { label: '负', tone: 'loss' }
  }
  if (m.winnerTeam === 0) return { label: 'A 胜', tone: 'neutral' }
  if (m.winnerTeam === 1) return { label: 'B 胜', tone: 'neutral' }
  return { label: '平', tone: 'draw' }
}
export function MatchList({ session, kind, setKind }: { session: Session; kind: Kind | undefined; setKind: (k: Kind | undefined) => void }) {
  const [rematchTarget, setRematchTarget] = useState<MatchRow | null>(null)
  const scrollKey = 'tsr:matches-scroll:' + JSON.stringify(scope(session)) + ':' + (kind ?? '')
  const query = useQuery({ queryKey: [...scope(session), 'matches'], queryFn: ({signal}) => matches(signal), gcTime: 5 * 60_000 })
  const eligibility = useQuery({
    queryKey: [...scope(session), 'practice-eligibility'],
    queryFn: ({ signal }) => apiGet<FeatureEligibility>('/api/lobby/eligibility', signal),
    enabled: !session.isJudge && session.teamId !== null,
  })
  useExpireOnUnauthorized(query.error)
  const rematchEnabled = Boolean(eligibility.data?.rematchEnabled)
  const officialAiEnabled = Boolean(eligibility.data?.officialAiEnabled)
  const canRematch = (m: MatchRow) =>
    rematchEnabled && !session.isJudge && session.teamId !== null && m.status === 'completed' &&
    (m.teamAId === session.teamId || m.teamBId === session.teamId) &&
    (m.kind === 'self-test' || m.kind === 'practice' || (m.kind === 'official-ai' && officialAiEnabled))
  const data = useMemo(() => (query.data ?? []).filter(m => !kind || m.kind === kind), [query.data, kind])
  useEffect(() => {
    if (query.isPending || data.length === 0) return
    let targetY: number | null = null
    try {
      const raw = sessionStorage.getItem(scrollKey)
      if (!raw) return
      const parsed = JSON.parse(raw) as { y?: unknown; restore?: unknown }
      if (parsed && parsed.restore === true && typeof parsed.y === 'number' && Number.isFinite(parsed.y) && parsed.y >= 0) {
        targetY = parsed.y
      }
      sessionStorage.removeItem(scrollKey)
    } catch {
      return
    }
    if (targetY === null) return
    const y = targetY
    let inner = 0
    const outer = requestAnimationFrame(() => {
      inner = requestAnimationFrame(() => {
        window.scrollTo({ top: y, behavior: 'auto' })
      })
    })
    return () => {
      cancelAnimationFrame(outer)
      cancelAnimationFrame(inner)
    }
  }, [scrollKey, query.isPending, data.length])
  const rememberScroll = () => {
    try { sessionStorage.setItem(scrollKey, JSON.stringify({ y: window.scrollY, restore: true })) } catch {}
  }
  const columns = useMemo<ColumnDef<MatchRow>[]>(() => [
    { id: 'versions', header: '对战双方 / 当时版本', cell: ({row}) => {
      const m = row.original
      return <div className="fixture-row">
        <div><span className="seat-token">A</span><strong>{teamFor(m, 'A', session)}</strong><span title={m.teamAVersionLabel}>{versionLabel(m.teamAVersionLabel)}</span></div>
        <div><span className="seat-token">B</span><strong>{teamFor(m, 'B', session)}</strong><span title={m.teamBVersionLabel}>{versionLabel(m.teamBVersionLabel)}</span></div>
        {m.seed !== null && <span className="r4-seed-note">种子 {m.seed}</span>}
      </div>
    }},
    { id: 'result', header: '赛果 / 比分 (A:B)', cell: ({row}) => {
      const m = row.original
      const outcome = matchOutcome(m, session)
      if (!outcome || !m.totals) return <span className="muted">—</span>
      return <div className="outcome-cell">
        <span className={'outcome-badge outcome-' + outcome.tone} data-testid="match-outcome">{outcome.label}</span>
        <span className="outcome-score" data-testid="match-score" aria-label={`A 方 ${formatScore(m.totals[0])} 比 B 方 ${formatScore(m.totals[1])}`}>
          <span className={m.winnerTeam === 0 ? 'score-win' : undefined}>{formatScore(m.totals[0])}</span>
          <span className="score-sep">:</span>
          <span className={m.winnerTeam === 1 ? 'score-win' : undefined}>{formatScore(m.totals[1])}</span>
        </span>
      </div>
    }},
    { id: 'kind', header: '比赛类型 / 状态', cell: ({row}) => <div className="kind-cell">
      <span>{row.original.eventName === 'evo-hunt' ? '关主主动巡猎 · 不计榜' : kindName(row.original.kind)}</span>
      <Status value={row.original.status}/>
    </div> },
    { id: 'date', header: '创建时间（北京）', cell: ({row}) => <time dateTime={row.original.createdUtc}>{formatTime(row.original.createdUtc)}</time> },
    { id: 'open', header: '操作', cell: ({row}) => <div className="r4-row-actions">
      {canRematch(row.original) && (
        <Button data-testid="row-rematch-btn" onClick={() => setRematchTarget(row.original)}>再赛</Button>
      )}
      <Link to="/matches/$matchId" params={{ matchId: row.original.id }} search={kind ? { game: 1, from: kind } : { game: 1 }}
        className="plain-link match-link" data-testid="open-match" onClick={rememberScroll}>查看比赛 <Icon name="arrow"/></Link>
    </div> },
  ], [session, kind, rematchEnabled, officialAiEnabled, scrollKey])
  const table = useReactTable({ data, columns, getCoreRowModel: getCoreRowModel(), getRowId: m => m.id })
  return <>
    <Heading channel="比赛记录" title="我的比赛" detail="从最近有权查看的 100 场比赛中，找回每局对应的 AI 版本和日志。" />
    <Panel title="比赛列表" action={<Button onClick={() => void query.refetch()} disabled={query.isFetching}>刷新</Button>}>
      <label className="match-filter" htmlFor="match-kind"><span>比赛类型</span><select id="match-kind" value={kind ?? ''}
        onChange={e => setKind(asKind(e.currentTarget.value))}>
          <option value="">全部类型</option>{kinds.map(k => <option value={k} key={k}>{kindName(k)}</option>)}
        </select>
      </label>
      {query.isPending ? <Pending>正在读取比赛记录…</Pending> : query.isError
        ? <ErrorNotice error={query.error} retry={() => void query.refetch()}/>
        : !data.length ? <Empty title="没有比赛记录">{kind ? '当前筛选没有结果，可以查看全部类型。' : '此账号暂无可查看的对局。'}</Empty>
        : <div className="table-wrap"><table className="match-table">
          <caption className="sr-only">已授权的比赛与历史版本</caption>
          <thead>{table.getHeaderGroups().map(group => <tr key={group.id}>{group.headers.map(h =>
            <th scope="col" key={h.id}>{flexRender(h.column.columnDef.header, h.getContext())}</th>
          )}</tr>)}</thead>
          <tbody>{table.getRowModel().rows.map(row =>
            <tr key={row.id} data-testid="match-row" data-match-id={row.id}>
              {row.getVisibleCells().map(c => <td key={c.id} data-column={c.column.id}>{flexRender(c.column.columnDef.cell, c.getContext())}</td>)}
            </tr>
          )}</tbody>
        </table></div>}
    </Panel>
    <RematchDialog session={session} match={rematchTarget} onClose={() => setRematchTarget(null)} />
  </>
}
