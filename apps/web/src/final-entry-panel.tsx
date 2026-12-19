import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { partyError, partyGet, partyPost } from './party-api'
import { describeBeijing } from './judge-api'
import { Button, ErrorNotice, Icon, Panel, Pending } from './ui'

type FinalEntryTeamData = {
  isJudge: boolean
  hasTeam: boolean
  disqualified?: boolean
  teamId?: string
  teamName?: string
  isCaptain?: boolean
  overrideOpen?: boolean
  canEdit?: boolean
  editBlockedReason?: string | null
  deadlineUtc: string | null
  isFrozen: boolean
  effectivelyFrozen: boolean
  captainOnly: boolean
  note: string
  selection?: {
    submissionId: string
    displayName: string
    version: string
    label: string
    selectedByUsername: string | null
    selectedUtc: string | null
  } | null
  fallback?: {
    submissionId: string
    displayName: string
    version: string
    label: string
    createdUtc: string
  } | null
  readyVersions?: Array<{
    id: string
    displayName: string
    version: string
    label: string
    note: string
    createdUtc: string
  }>
  history?: Array<{
    submissionId: string
    label: string
    actorUsername: string
    atUtc: string
    action: string
  }>
}

export function FinalEntryPanel({ session, compact = false }: { session: Session; compact?: boolean }) {
  const qc = useQueryClient()
  const enabled = !session.isJudge && session.teamId !== null
  const q = useQuery({
    queryKey: [...scope(session), 'final-entry'],
    queryFn: ({ signal }) => partyGet<FinalEntryTeamData>('/api/final-entry', signal),
    enabled,
    refetchInterval: 30000,
  })
  const [chosenId, setChosenId] = useState('')
  const [notice, setNotice] = useState('')

  useEffect(() => {
    const d = q.data
    if (!d?.hasTeam) return
    if (d.selection?.submissionId) {
      setChosenId(prev => prev || d.selection!.submissionId)
    } else if (d.fallback?.submissionId) {
      setChosenId(prev => prev || d.fallback!.submissionId)
    }
  }, [q.data])

  const save = useMutation({
    mutationFn: (submissionId: string) => partyPost('/api/final-entry', { submissionId }),
    onSuccess: async () => {
      setNotice('已锁定最终参赛版本。')
      await qc.invalidateQueries({ queryKey: [...scope(session), 'final-entry'] })
    },
  })

  useExpireOnUnauthorized(q.error ?? save.error)

  if (!enabled) return null
  if (q.isPending) return <Panel title="最终参赛版本锁定"><Pending>正在读取最终参赛版本状态…</Pending></Panel>
  if (q.isError || !q.data) return <Panel title="最终参赛版本锁定"><ErrorNotice error={q.error} retry={() => void q.refetch()} /></Panel>

  const d = q.data
  if (!d.hasTeam) return null

  const deadlineText = d.deadlineUtc ? describeBeijing(d.deadlineUtc) + '（北京时间）' : '待裁判设定（当前开放提交）'
  const statusChip = d.effectivelyFrozen && !d.overrideOpen
    ? <span className="status status-failed">已封板锁定</span>
    : d.selection
      ? <span className="status status-ready">已手动锁定</span>
      : d.fallback
        ? <span className="status status-queued">未手动锁定（兜底最新可用版）</span>
        : <span className="status status-failed">暂无可用版本</span>

  if (compact) {
    return (
      <Panel
        title="最终参赛版本"
        caption={`截止时间：${deadlineText}`}
        action={statusChip}
      >
        {d.selection ? (
          <p>
            当前已锁定：<strong>{d.selection.label}</strong>
            {d.selection.selectedUtc && <><br /><small className="muted">锁定人：{d.selection.selectedByUsername} · {describeBeijing(d.selection.selectedUtc)}</small></>}
          </p>
        ) : d.fallback ? (
          <p className="muted">
            本队尚未手动锁定最终版本；若截止前未指定，系统将默认采用最新可用版 <strong>{d.fallback.label}</strong>。
          </p>
        ) : (
          <p className="muted">本队尚无已编译通过（ready）的 AI 版本，请尽快上传。</p>
        )}
        <Link to="/versions" className="plain-link">前往锁定 / 更改最终参赛版本 <Icon name="arrow" /></Link>
      </Panel>
    )
  }

  return (
    <Panel
      title="正式赛 · 最终参赛版本提交入口"
      caption={`截止时间：${deadlineText} · ${d.captainOnly ? '仅队长可修改' : '队内成员均可修改'} · 截止前可随时更换`}
      action={statusChip}
    >
      {d.note && <p className="notice">{d.note}</p>}
      {notice && <p role="status" className="notice">{notice}</p>}
      {save.error && <p role="alert" className="notice notice-error">{partyError(save.error)}</p>}

      <div className="r4-final-grid">
        <div className="r4-final-summary">
          <div className="r4-final-row">
            <span className="muted">当前最终参赛版本：</span>
            {d.selection ? (
              <strong>{d.selection.label}</strong>
            ) : d.fallback ? (
              <span>未手动锁定（截止后默认采用最新可用版：<strong>{d.fallback.label}</strong>）</span>
            ) : (
              <strong>尚无已编译通过的版本</strong>
            )}
          </div>
          {d.selection?.selectedUtc && (
            <div className="r4-final-row muted">
              <small>最近锁定：{d.selection.selectedByUsername} · {describeBeijing(d.selection.selectedUtc)}（已锁定的版本受保护不可误归档）</small>
            </div>
          )}
          {d.overrideOpen && d.effectivelyFrozen && (
            <div className="r4-final-row">
              <span className="status status-ready">裁判已为本队临时开放补交窗口</span>
            </div>
          )}
        </div>

        <form
          className="r4-final-form"
          onSubmit={e => {
            e.preventDefault()
            setNotice('')
            if (chosenId) save.mutate(chosenId)
          }}
        >
          <label>
            选择已编译通过（ready）的版本作为最终参赛 AI
            <select
              value={chosenId}
              disabled={!d.canEdit || save.isPending}
              onChange={e => setChosenId(e.target.value)}
            >
              <option value="">请选择可用版本</option>
              {(d.readyVersions ?? []).map(v => (
                <option key={v.id} value={v.id}>
                  {v.label}{v.note ? ` · ${v.note.slice(0, 28)}` : ''}
                </option>
              ))}
            </select>
          </label>
          <div className="party-actions">
            <Button
              type="submit"
              variant="primary"
              disabled={!d.canEdit || !chosenId || save.isPending}
            >
              {save.isPending ? '保存中…' : d.selection ? '更新最终参赛版本' : '锁定为最终参赛版本'}
            </Button>
            <Button type="button" onClick={() => void q.refetch()}>刷新状态</Button>
          </div>
          {d.editBlockedReason && <p className="muted"><small>{d.editBlockedReason}</small></p>}
        </form>
      </div>

      {d.history && d.history.length > 0 && (
        <details className="r4-final-history">
          <summary>查看本队最终版本锁定记录（最近 {d.history.length} 条）</summary>
          <ul>
            {d.history.map((h, i) => (
              <li key={i} className="mono">
                {describeBeijing(h.atUtc)} · {h.actorUsername} → {h.label}
              </li>
            ))}
          </ul>
        </details>
      )}
    </Panel>
  )
}
