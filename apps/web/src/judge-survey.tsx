import { useEffect, useState } from 'react'
import { Link } from '@tanstack/react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { describeBeijing, fromBeijingInput, toBeijingInput } from './judge-api'
import { partyError } from './party-api'
import { getJudgeSurveyOverview, saveJudgeSurveyConfig } from './survey-api'
import type { SurveyMode } from './survey-api'
import { Button, ErrorNotice, Panel, Pending } from './ui'
import './survey.css'

const MODE_LABELS: { code: SurveyMode; label: string }[] = [
  { code: 'closed', label: '关闭（仅预告页）' },
  { code: 'scheduled', label: '按北京时间定时开放' },
  { code: 'open', label: '立即开放填写' },
]

const STATE_TEXT: Record<string, string> = {
  closed: '已关闭',
  upcoming: '等待定时开启',
  open: '开放填写中',
  ended: '已过定时截止',
}

export function JudgeSurveyPanel({ session }: { session: Session }) {
  const [collapsed, setCollapsed] = useState<boolean>(() => {
    try {
      return window.localStorage.getItem('tsr-fold-judge-survey') === '0' ? false : true
    } catch {
      return true
    }
  })

  const toggle = () => {
    setCollapsed(prev => {
      const next = !prev
      try {
        window.localStorage.setItem('tsr-fold-judge-survey', next ? '1' : '0')
      } catch {}
      return next
    })
  }

  const key = [...scope(session), 'judge-survey-overview']
  const cache = useQueryClient()
  const q = useQuery({
    queryKey: key,
    queryFn: ({ signal }) => getJudgeSurveyOverview(signal),
    enabled: session.isJudge,
    refetchInterval: collapsed ? false : 30000,
  })
  useExpireOnUnauthorized(q.error)

  const [mode, setMode] = useState<SurveyMode>('closed')
  const [openInput, setOpenInput] = useState('')
  const [closeInput, setCloseInput] = useState('')
  const [teaserNote, setTeaserNote] = useState('')
  const [syncedUtc, setSyncedUtc] = useState('')
  const [notice, setNotice] = useState('')
  const [errMsg, setErrMsg] = useState('')

  useEffect(() => {
    const cfg = q.data?.config
    if (!cfg || cfg.updatedUtc === syncedUtc) return
    setSyncedUtc(cfg.updatedUtc)
    setMode(cfg.mode)
    setOpenInput(cfg.openAtUtc ? toBeijingInput(cfg.openAtUtc) : '')
    setCloseInput(cfg.closeAtUtc ? toBeijingInput(cfg.closeAtUtc) : '')
    setTeaserNote(cfg.teaserNote)
  }, [q.data, syncedUtc])

  const saveMut = useMutation({
    mutationFn: () => {
      const openIso = openInput ? fromBeijingInput(openInput) : null
      const closeIso = closeInput ? fromBeijingInput(closeInput) : null
      if (mode === 'scheduled' && !openIso) {
        return Promise.reject(new Error('定时开放模式必须填写开始时间（北京时间）。'))
      }
      if (openIso && closeIso && new Date(closeIso).getTime() <= new Date(openIso).getTime()) {
        return Promise.reject(new Error('结束时间必须晚于开始时间。'))
      }
      return saveJudgeSurveyConfig({
        mode,
        openAtUtc: openIso,
        closeAtUtc: closeIso,
        teaserNote: teaserNote.trim(),
      })
    },
    onSuccess: async res => {
      setErrMsg('')
      setNotice(`调研设置已保存，当前对外状态：${STATE_TEXT[res.effectiveState] ?? res.effectiveState}。`)
      setSyncedUtc(res.config.updatedUtc)
      await cache.invalidateQueries({ queryKey: key })
    },
    onError: err => {
      setNotice('')
      setErrMsg(err instanceof Error && !('status' in err) ? err.message : partyError(err))
    },
  })
  useExpireOnUnauthorized(saveMut.error)

  if (!session.isJudge) return null
  const d = q.data

  return (
    <div id="judge-survey-panel">
      <Panel
        title="2026 人机协作调研管理（/survey）"
        caption="控制调研开放状态与北京时间定时窗口，实时查看正式 61 队回收进度并一键导出标准 CSV / JSON。"
        action={
          <div className="r4-jt-btn-row">
            {d && (
              <span className={`sv-pill sv-pill-${d.effectiveState}`}>
                {STATE_TEXT[d.effectiveState] ?? d.effectiveState} · 正式 {d.formalSubmittedCount}/{d.formalTotal}
              </span>
            )}
            <Link to="/survey" className="button button-secondary">预览问卷页</Link>
            <Button onClick={toggle}>{collapsed ? '展开管理' : '收起'}</Button>
          </div>
        }
      >
        {!collapsed && (
          q.isPending ? <Pending>正在加载调研数据…</Pending> :
          q.isError || !d ? <ErrorNotice error={q.error} retry={() => void q.refetch()} /> :
          <div className="jsv-wrap">
            <div className="jsv-stats">
              <div className="jsv-stat">
                <span>正式 61 队已提交</span>
                <strong className="sv-mono">{d.formalSubmittedCount} / {d.formalTotal}</strong>
              </div>
              <div className="jsv-stat">
                <span>同意离线校准</span>
                <strong className="sv-mono">{d.calibrationOptInCount}</strong>
              </div>
              <div className="jsv-stat">
                <span>展演/测试号（已隔离）</span>
                <strong className="sv-mono">{d.exhibitionSubmittedCount}</strong>
              </div>
              <div className="jsv-stat">
                <span>其他注册号</span>
                <strong className="sv-mono">{d.otherSubmittedCount}</strong>
              </div>
            </div>

            {notice && <div className="sv-banner sv-banner-saved" role="status">{notice}</div>}
            {errMsg && <div className="sv-banner sv-banner-error" role="alert">{errMsg}</div>}

            <div className="jsv-controls">
              <div className="jsv-mode-row" role="radiogroup" aria-label="调研开放模式">
                {MODE_LABELS.map(item => (
                  <button
                    key={item.code}
                    type="button"
                    role="radio"
                    aria-checked={mode === item.code}
                    className={'sv-chip-btn ' + (mode === item.code ? 'sv-chip-btn-active' : '')}
                    onClick={() => setMode(item.code)}
                  >
                    {item.label}
                  </button>
                ))}
              </div>

              <div className="jsv-time-grid">
                <label className="jsv-field">
                  <span>定时开始时间（北京时间，定时模式必填）</span>
                  <input
                    type="datetime-local"
                    value={openInput}
                    onChange={e => setOpenInput(e.target.value)}
                  />
                </label>
                <label className="jsv-field">
                  <span>定时截止时间（北京时间，留空则不自动截止）</span>
                  <input
                    type="datetime-local"
                    value={closeInput}
                    onChange={e => setCloseInput(e.target.value)}
                  />
                </label>
              </div>

              <label className="jsv-field">
                <span>未开放预告页提示文案（最多 240 字）</span>
                <textarea
                  rows={2}
                  maxLength={240}
                  value={teaserNote}
                  onChange={e => setTeaserNote(e.target.value)}
                />
              </label>

              <div className="jsv-actions">
                <Button
                  variant="primary"
                  disabled={saveMut.isPending}
                  onClick={() => saveMut.mutate()}
                  data-testid="judge-survey-save"
                >
                  {saveMut.isPending ? '保存中…' : '保存开关与时间设置'}
                </Button>
                <a className="button button-secondary" href="/api/judge/survey/export.csv" download>
                  导出正式 61 队 CSV
                </a>
                <a className="button button-secondary" href="/api/judge/survey/export.json" download>
                  导出标准 JSON
                </a>
                <Button onClick={() => void q.refetch()}>刷新统计</Button>
              </div>
            </div>

            {d.formalEntries.length > 0 && (
              <div className="jsv-table-wrap">
                <table className="jsv-table">
                  <thead>
                    <tr>
                      <th>正式队伍</th>
                      <th>分段</th>
                      <th>工作流</th>
                      <th>AI 占比</th>
                      <th>改写深度</th>
                      <th>校准授权</th>
                      <th>更新时间（北京时间）</th>
                    </tr>
                  </thead>
                  <tbody>
                    {d.formalEntries.map(row => (
                      <tr key={row.teamName}>
                        <td><strong>{row.teamName}</strong></td>
                        <td className="sv-mono">{row.rankTier}</td>
                        <td className="sv-mono">{row.workflowLevel}</td>
                        <td className="sv-mono">{row.aiCodeShare}</td>
                        <td className="sv-mono">{row.rewriteDepth}</td>
                        <td>{row.calibrationOptIn ? '已同意' : '仅汇总'}</td>
                        <td className="sv-mono">{describeBeijing(row.updatedUtc)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        )}
      </Panel>
    </div>
  )
}
