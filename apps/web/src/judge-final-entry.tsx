import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { partyError, partyGet, partyPost } from './party-api'
import { describeBeijing, fromBeijingInput, toBeijingInput } from './judge-api'
import { Button, ErrorNotice, Panel, Pending } from './ui'

type JudgeFinalOverview = {
  deadlineUtc: string | null
  isFrozen: boolean
  effectivelyFrozen: boolean
  captainOnly: boolean
  note: string
  summary: {
    totalActiveTeams: number
    lockedCount: number
    fallbackCount: number
    missingCount: number
    readyForTournamentCount: number
  }
  teams: Array<{
    teamId: string
    teamName: string
    captainUsername: string | null
    status: 'locked' | 'fallback' | 'missing'
    readyCount: number
    overrideOpen: boolean
    lockedSubmissionId: string | null
    lockedLabel: string | null
    lockedBy: string | null
    lockedUtc: string | null
    fallbackSubmissionId: string | null
    fallbackLabel: string | null
    effectiveSubmissionId: string | null
    effectiveLabel: string | null
  }>
}

export function JudgeFinalEntryPanel({ session }: { session: Session }) {
  const qc = useQueryClient()
  const q = useQuery({
    queryKey: [...scope(session), 'judge-final-entry'],
    queryFn: ({ signal }) => partyGet<JudgeFinalOverview>('/api/judge/final-entry/overview', signal),
    enabled: session.isJudge,
    refetchInterval: 20000,
  })

  const [deadlineLocal, setDeadlineLocal] = useState('')
  const [isFrozen, setIsFrozen] = useState(false)
  const [captainOnly, setCaptainOnly] = useState(true)
  const [note, setNote] = useState('')
  const [filter, setFilter] = useState<'all' | 'locked' | 'fallback' | 'missing'>('all')
  const [search, setSearch] = useState('')
  const [toast, setToast] = useState('')
  const [initialized, setInitialized] = useState(false)
  const [collapsed, setCollapsed] = useState<boolean>(() => {
    try {
      return window.localStorage.getItem('tsr-fold-judge-final-entry') === '1'
    } catch {
      return false
    }
  })
  const toggleCollapsed = () => {
    setCollapsed(prev => {
      const next = !prev
      try {
        window.localStorage.setItem('tsr-fold-judge-final-entry', next ? '1' : '0')
      } catch {}
      return next
    })
  }

  useEffect(() => {
    if (q.data && !initialized) {
      setDeadlineLocal(q.data.deadlineUtc ? toBeijingInput(q.data.deadlineUtc) : '')
      setIsFrozen(q.data.isFrozen)
      setCaptainOnly(q.data.captainOnly)
      setNote(q.data.note ?? '')
      setInitialized(true)
    }
  }, [q.data, initialized])

  const saveCfg = useMutation({
    mutationFn: (payload: { deadlineUtc: string | null; isFrozen: boolean; captainOnly: boolean; note: string }) =>
      partyPost('/api/judge/final-entry/config', payload),
    onSuccess: async () => {
      setToast('最终参赛版本提交设置已保存生效。')
      await qc.invalidateQueries({ queryKey: [...scope(session), 'judge-final-entry'] })
    },
  })

  const toggleOverride = useMutation({
    mutationFn: ({ teamId, overrideOpen }: { teamId: string; overrideOpen: boolean }) =>
      partyPost(`/api/judge/final-entry/teams/${encodeURIComponent(teamId)}/override`, { overrideOpen }),
    onSuccess: async () => {
      setToast('已更新该队补交权限。')
      await qc.invalidateQueries({ queryKey: [...scope(session), 'judge-final-entry'] })
    },
  })

  useExpireOnUnauthorized(q.error ?? saveCfg.error ?? toggleOverride.error)

  if (!session.isJudge) return null

  const d = q.data
  const qLower = search.trim().toLowerCase()
  const filteredTeams = (d?.teams ?? []).filter(t => {
    if (filter !== 'all' && t.status !== filter) return false
    if (!qLower) return true
    return t.teamName.toLowerCase().includes(qLower) || (t.captainUsername ?? '').toLowerCase().includes(qLower)
  })

  function submitConfig(nextFrozen = isFrozen) {
    setToast('')
    const parsedUtc = deadlineLocal.trim() ? fromBeijingInput(deadlineLocal.trim()) : null
    if (deadlineLocal.trim() && !parsedUtc) {
      setToast('北京时间格式无效，请重新选择截止时间。')
      return
    }
    saveCfg.mutate({ deadlineUtc: parsedUtc, isFrozen: nextFrozen, captainOnly, note: note.trim() })
  }

  return (
    <Panel
      title="正式赛最终参赛版本管理（截止时间 & 封板导出）"
      caption="可随时设置或修改提交截止时间（北京时间），支持一键全局封板、单队临时补交与正式赛全循环名单导出。"
      action={
        <div className="r4-jt-btn-row">
          {d && (
            <span className={`status ${d.effectivelyFrozen ? 'status-failed' : 'status-ready'}`}>
              {d.effectivelyFrozen ? (d.isFrozen ? '已手动封板' : '已过截止时间') : '开放锁定中'}
            </span>
          )}
          <Button className="r4-jt-btn-sm" onClick={toggleCollapsed}>
            {collapsed ? '展开管理' : '收起'}
          </Button>
        </div>
      }
    >
      {collapsed ? (
        <p className="muted" style={{ margin: 0 }}>
          最终参赛版本管理面板已收起
          {d ? `（当前已手动锁定 ${d.summary.lockedCount} / ${d.summary.totalActiveTeams} 队，可参战 ${d.summary.readyForTournamentCount} 队）` : ''}
          ，点击「展开管理」调整截止时间或查看名单。
        </p>
      ) : q.isPending ? <Pending>正在读取全队最终版本状态…</Pending> : q.isError || !d ? <ErrorNotice error={q.error} retry={() => void q.refetch()} /> : (
        <>
          {toast && <p role="status" className="notice">{toast}</p>}
          {(saveCfg.error || toggleOverride.error) && (
            <p role="alert" className="notice notice-error">{partyError(saveCfg.error ?? toggleOverride.error)}</p>
          )}

          <div className="r4-final-kpis">
            <div><small className="muted">有效参赛队</small><strong>{d.summary.totalActiveTeams}</strong></div>
            <div><small className="muted">已手动锁定</small><strong className="r4-kpi-ok">{d.summary.lockedCount}</strong></div>
            <div><small className="muted">仅兜底最新 ready</small><strong className="r4-kpi-warn">{d.summary.fallbackCount}</strong></div>
            <div><small className="muted">无可用版本（预警）</small><strong className="r4-kpi-bad">{d.summary.missingCount}</strong></div>
            <div><small className="muted">可参战总队数</small><strong>{d.summary.readyForTournamentCount}</strong></div>
          </div>

          <form
            className="r4-final-cfg"
            onSubmit={e => {
              e.preventDefault()
              submitConfig(isFrozen)
            }}
          >
            <label>
              提交截止时间（北京时间 UTC+8，留空表示暂不限时）
              <input
                type="datetime-local"
                value={deadlineLocal}
                onChange={e => setDeadlineLocal(e.target.value)}
              />
            </label>
            <label>
              入口提示语（展示在选手最终版本提交框顶部，可选）
              <input
                type="text"
                maxLength={240}
                placeholder="例如：请于明晚 20:00 前锁定最终版本，未锁定将默认取最新 ready 版本。"
                value={note}
                onChange={e => setNote(e.target.value)}
              />
            </label>
            <div className="r4-final-checks">
              <label className="r4-check-row">
                <input type="checkbox" checked={captainOnly} onChange={e => setCaptainOnly(e.target.checked)} />
                <span>仅限队长可锁定/更换最终版本</span>
              </label>
              <label className="r4-check-row">
                <input type="checkbox" checked={isFrozen} onChange={e => setIsFrozen(e.target.checked)} />
                <span>手动立即封板（封板后禁止选手修改）</span>
              </label>
            </div>
            <div className="party-actions">
              <Button type="submit" variant="primary" disabled={saveCfg.isPending}>
                {saveCfg.isPending ? '保存中…' : '保存截止时间与权限'}
              </Button>
              {deadlineLocal && (
                <Button type="button" disabled={saveCfg.isPending} onClick={() => { setDeadlineLocal(''); saveCfg.mutate({ deadlineUtc: null, isFrozen, captainOnly, note: note.trim() }) }}>
                  清除截止时间
                </Button>
              )}
              <Button
                type="button"
                disabled={saveCfg.isPending}
                onClick={() => { const next = !isFrozen; setIsFrozen(next); submitConfig(next) }}
              >
                {isFrozen ? '一键解除封板' : '一键立即封板'}
              </Button>
              <a className="button button-secondary" href="/api/judge/final-entry/export.csv" download="final-contest-roster.csv">
                导出最终名单 CSV
              </a>
              <a className="button button-secondary" href="/api/judge/final-entry/export.json" download="final-contest-roster.json">
                导出赛表 JSON
              </a>
            </div>
          </form>

          <div className="party-toolbar">
            <label>筛选队名/队长<input type="search" value={search} onChange={e => setSearch(e.target.value)} placeholder="输入队名或队长账号" /></label>
            <label>
              状态筛选
              <select value={filter} onChange={e => setFilter(e.target.value as 'all' | 'locked' | 'fallback' | 'missing')}>
                <option value="all">全部队伍（{d.teams.length}）</option>
                <option value="locked">已手动锁定（{d.summary.lockedCount}）</option>
                <option value="fallback">仅兜底未锁定（{d.summary.fallbackCount}）</option>
                <option value="missing">无可用版本（{d.summary.missingCount}）</option>
              </select>
            </label>
            <Button type="button" onClick={() => void q.refetch()}>刷新名单</Button>
          </div>

          <div className="table-wrap">
            <table className="match-table">
              <thead>
                <tr>
                  <th>队伍 / 队长</th>
                  <th>锁定状态</th>
                  <th>最终生效参战版本</th>
                  <th>锁定记录</th>
                  <th>操作</th>
                </tr>
              </thead>
              <tbody>
                {filteredTeams.map(t => (
                  <tr key={t.teamId}>
                    <td>
                      <strong>{t.teamName}</strong>
                      <br /><small className="muted">{t.captainUsername ?? '无队长'} · {t.readyCount} 个可用版</small>
                    </td>
                    <td>
                      {t.status === 'locked'
                        ? <span className="status status-ready">已手动锁定</span>
                        : t.status === 'fallback'
                          ? <span className="status status-queued">未锁定（兜底最新）</span>
                          : <span className="status status-failed">无可用版本</span>}
                      {t.overrideOpen && <><br /><small className="muted">已开补交</small></>}
                    </td>
                    <td>
                      {t.effectiveLabel ? (
                        <>
                          <strong>{t.effectiveLabel}</strong>
                          <br /><code className="muted">{t.effectiveSubmissionId}</code>
                        </>
                      ) : <span className="muted">—</span>}
                    </td>
                    <td>
                      {t.lockedUtc ? (
                        <small>{t.lockedBy}<br />{describeBeijing(t.lockedUtc)}</small>
                      ) : <span className="muted">—</span>}
                    </td>
                    <td>
                      <Button
                        type="button"
                        disabled={toggleOverride.isPending}
                        onClick={() => toggleOverride.mutate({ teamId: t.teamId, overrideOpen: !t.overrideOpen })}
                      >
                        {t.overrideOpen ? '关闭补交' : '单队开放补交'}
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
    </Panel>
  )
}
