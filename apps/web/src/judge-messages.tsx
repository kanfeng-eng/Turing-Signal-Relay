import { useState } from 'react'
import type { FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { apiDelete, apiGet, apiPost, featureErrorMessage } from './r4-modules-api'
import { describeBeijing } from './judge-api'
import { Button, ErrorNotice, Panel, Pending } from './ui'

type JudgeMsgTeam = {
  id: string
  name: string
  lastActivityUtc: string | null
}

type JudgeMsgReply = {
  teamId: string
  teamName: string
  senderUsername: string
  content: string
  createdUtc: string
}

type JudgeMsgAck = {
  teamId: string
  teamName: string
  username: string
  ackedUtc: string
}

type JudgeMsgRow = {
  id: string
  targetTeamId: string | null
  targetTeamName: string
  senderLabel: string
  senderJudgeUsername: string
  content: string
  allowReply: boolean
  createdUtc: string
  replyCount: number
  ackCount: number
  replies: JudgeMsgReply[]
  acks: JudgeMsgAck[]
}

type JudgeMsgOverview = {
  summary: {
    totalMessages: number
    totalReplies: number
  }
  teams: JudgeMsgTeam[]
  messages: JudgeMsgRow[]
}

function formatShortTime(iso: string | null): string {
  if (!iso) return ''
  const dt = new Date(iso)
  if (Number.isNaN(dt.getTime())) return ''
  const bj = new Date(dt.getTime() + 8 * 3600_000)
  const mm = String(bj.getUTCMonth() + 1).padStart(2, '0')
  const dd = String(bj.getUTCDate()).padStart(2, '0')
  const hh = String(bj.getUTCHours()).padStart(2, '0')
  const mi = String(bj.getUTCMinutes()).padStart(2, '0')
  return `${mm}-${dd} ${hh}:${mi}`
}

export function JudgeMessagesPanel({ session }: { session: Session }) {
  const cache = useQueryClient()
  const [collapsed, setCollapsed] = useState<boolean>(() => {
    try {
      const saved = window.localStorage.getItem('tsr-fold-judge-messages')
      return saved === '1'
    } catch {
      return false
    }
  })

  const [teamFilter, setTeamFilter] = useState('')
  const [targetTeamId, setTargetTeamId] = useState('')
  const [senderLabel, setSenderLabel] = useState('裁判席')
  const [content, setContent] = useState('')
  const [allowReply, setAllowReply] = useState(true)
  const [feedback, setFeedback] = useState('')
  const [formError, setFormError] = useState('')
  const [confirmDeleteId, setConfirmDeleteId] = useState<string | null>(null)

  const toggle = () => {
    setCollapsed(prev => {
      const next = !prev
      try {
        window.localStorage.setItem('tsr-fold-judge-messages', next ? '1' : '0')
      } catch {}
      return next
    })
  }

  const queryKey = [...scope(session), 'judge-messages']
  const q = useQuery({
    queryKey,
    queryFn: ({ signal }) => apiGet<JudgeMsgOverview>('/api/judge/messages', signal),
    enabled: session.isJudge,
    refetchInterval: collapsed ? 60_000 : 15_000,
  })

  const sendMut = useMutation({
    mutationFn: (payload: { targetTeamId: string | null; senderLabel: string; content: string; allowReply: boolean }) =>
      apiPost('/api/judge/messages', payload),
    onSuccess: async () => {
      setContent('')
      setFormError('')
      setFeedback('来信已发出。目标队伍页面将在约 20 秒内自动弹出提醒（无需刷新）。')
      await cache.invalidateQueries({ queryKey })
    },
    onError: err => {
      setFeedback('')
      setFormError(featureErrorMessage(err))
    },
  })

  const delMut = useMutation({
    mutationFn: (id: string) => apiDelete(`/api/judge/messages/${encodeURIComponent(id)}`),
    onSuccess: async () => {
      setConfirmDeleteId(null)
      setFeedback('已撤回该条来信。')
      await cache.invalidateQueries({ queryKey })
    },
    onError: err => {
      setFeedback('')
      setFormError(featureErrorMessage(err))
    },
  })

  useExpireOnUnauthorized(q.error ?? sendMut.error ?? delMut.error)

  if (!session.isJudge) return null

  const d = q.data
  const teams = d?.teams ?? []
  const recentTeams = teams.filter(t => t.lastActivityUtc).slice(0, 5)
  const kw = teamFilter.trim().toLowerCase()
  const filteredTeams = kw ? teams.filter(t => t.name.toLowerCase().includes(kw) || t.id.toLowerCase().includes(kw)) : teams

  const handleSubmit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault()
    setFormError('')
    setFeedback('')
    const trimmed = content.trim()
    if (!trimmed) {
      setFormError('请填写要发送的消息内容。')
      return
    }
    if (trimmed.length > 1000) {
      setFormError('消息内容不能超过 1000 字。')
      return
    }
    sendMut.mutate({
      targetTeamId: targetTeamId === '__ALL__' ? null : (targetTeamId || null),
      senderLabel: senderLabel.trim() || '裁判席',
      content: trimmed,
      allowReply,
    })
  }

  return (
    <div id="judge-messages-panel">
      <Panel
        title="裁判来信与选手单向回信"
        caption="向指定队伍（或全体队伍）发送站内提醒；开启回信后，选手可向裁判席回传一条单向留言并在此实时查看。"
        action={
          <div className="r4-jt-btn-row">
            {d && (
              <span className={`status ${d.summary.totalReplies > 0 ? 'status-ready' : 'status-default'}`}>
                已发 {d.summary.totalMessages} · 回信 {d.summary.totalReplies}
              </span>
            )}
            {!collapsed && (
              <Button className="r4-jt-btn-sm" disabled={q.isFetching} onClick={() => void q.refetch()}>
                刷新回信
              </Button>
            )}
            <Button className="r4-jt-btn-sm" onClick={toggle}>
              {collapsed ? '展开来信面板' : '收起'}
            </Button>
          </div>
        }
      >
        {collapsed ? (
          <p className="muted" style={{ margin: 0 }}>
            裁判来信面板已收起
            {d ? `（已发 ${d.summary.totalMessages} 条 · 收到选手回信 ${d.summary.totalReplies} 条）` : ''}
            ，点击「展开来信面板」发送消息或查看回信。
          </p>
        ) : q.isPending ? (
          <Pending>正在加载裁判来信与活跃队伍…</Pending>
        ) : q.isError || !d ? (
          <ErrorNotice error={q.error ?? new Error('无法读取裁判来信数据')} retry={() => void q.refetch()} />
        ) : (
          <div className="r4-jmsg-grid">
            <form className="r4-jmsg-form" onSubmit={handleSubmit}>
              <h3 className="r4-jmsg-subhead">发送新来信</h3>

              {recentTeams.length > 0 && (
                <div className="r4-jmsg-quick">
                  <span className="muted" style={{ fontSize: '0.78rem' }}>近期活跃队伍快选：</span>
                  <div className="r4-jmsg-chips">
                    {recentTeams.map(t => (
                      <button
                        key={t.id}
                        type="button"
                        className={`r4-jmsg-chip${targetTeamId === t.id ? ' is-active' : ''}`}
                        onClick={() => {
                          setTargetTeamId(t.id)
                          setTeamFilter('')
                        }}
                      >
                        <strong>{t.name}</strong>
                        <span>{formatShortTime(t.lastActivityUtc)}</span>
                      </button>
                    ))}
                  </div>
                </div>
              )}

              <div className="r4-jmsg-row-2">
                <label>
                  筛选队伍
                  <input
                    type="search"
                    value={teamFilter}
                    placeholder="按队名搜索…"
                    onChange={e => setTeamFilter(e.target.value)}
                  />
                </label>
                <label>
                  接收对象
                  <select
                    value={targetTeamId}
                    required
                    onChange={e => setTargetTeamId(e.target.value)}
                  >
                    <option value="">请选择接收队伍…</option>
                    <option value="__ALL__">全体参赛队伍（全服广播）</option>
                    {filteredTeams.map(t => (
                      <option key={t.id} value={t.id}>
                        {t.name}{t.lastActivityUtc ? `（活跃 ${formatShortTime(t.lastActivityUtc)}）` : ''}
                      </option>
                    ))}
                  </select>
                </label>
              </div>

              <div className="r4-jmsg-row-2">
                <label>
                  落款称呼
                  <input
                    type="text"
                    maxLength={40}
                    value={senderLabel}
                    onChange={e => setSenderLabel(e.target.value)}
                    placeholder="裁判席"
                  />
                </label>
                <label className="r4-jmsg-checkbox">
                  <input
                    type="checkbox"
                    checked={allowReply}
                    onChange={e => setAllowReply(e.target.checked)}
                  />
                  <span>允许选手向裁判席单向回信（每队 1 条）</span>
                </label>
              </div>

              <label>
                来信内容（{content.trim().length} / 1000）
                <textarea
                  rows={4}
                  maxLength={1000}
                  value={content}
                  onChange={e => setContent(e.target.value)}
                  placeholder="输入要发给选手的提示或问候，发出后选手端无需刷新、约 20 秒内自动弹出…"
                />
              </label>

              {formError && <p role="alert" className="notice notice-error">{formError}</p>}
              {feedback && <p role="status" className="notice">{feedback}</p>}

              <div className="party-actions">
                <Button variant="primary" type="submit" disabled={sendMut.isPending || !targetTeamId}>
                  {sendMut.isPending ? '正在发送…' : '发送来信'}
                </Button>
              </div>
            </form>

            <div className="r4-jmsg-feed">
              <h3 className="r4-jmsg-subhead">
                已发来信与选手回信（{d.messages.length}）
              </h3>
              {d.messages.length === 0 ? (
                <p className="muted" style={{ margin: 0 }}>还没有发送过裁判来信。</p>
              ) : (
                <div className="r4-jmsg-list">
                  {d.messages.map(msg => (
                    <article key={msg.id} className="r4-jmsg-card">
                      <header className="r4-jmsg-card-head">
                        <div className="r4-jmsg-meta">
                          <span className={`status ${msg.targetTeamId ? 'status-ready' : 'status-running'}`}>
                            {msg.targetTeamId ? `致：${msg.targetTeamName}` : '全服广播'}
                          </span>
                          <span className="muted" style={{ fontSize: '0.78rem' }}>
                            落款：{msg.senderLabel} · {describeBeijing(msg.createdUtc)}
                          </span>
                        </div>
                        <div className="r4-jt-btn-row">
                          <span className="muted" style={{ fontSize: '0.76rem' }}>
                            {msg.ackCount > 0 ? `已确认 ${msg.ackCount}` : '待确认'}
                          </span>
                          {confirmDeleteId === msg.id ? (
                            <>
                              <Button
                                className="r4-jt-btn-sm"
                                variant="primary"
                                disabled={delMut.isPending}
                                onClick={() => delMut.mutate(msg.id)}
                              >
                                确认撤回
                              </Button>
                              <Button
                                className="r4-jt-btn-sm"
                                onClick={() => setConfirmDeleteId(null)}
                              >
                                取消
                              </Button>
                            </>
                          ) : (
                            <Button
                              className="r4-jt-btn-sm"
                              onClick={() => setConfirmDeleteId(msg.id)}
                            >
                              撤回
                            </Button>
                          )}
                        </div>
                      </header>

                      <p className="r4-jmsg-body">{msg.content}</p>

                      {msg.replies.length > 0 ? (
                        <div className="r4-jmsg-replies">
                          <div className="r4-jmsg-replies-title">
                            选手单向回信（{msg.replies.length}）
                          </div>
                          {msg.replies.map((r, idx) => (
                            <div key={`${r.teamId}-${idx}`} className="r4-jmsg-reply-item">
                              <div className="r4-jmsg-reply-meta">
                                <strong>{r.teamName}</strong>
                                <span className="mono">{r.senderUsername}</span>
                                <span className="muted">{describeBeijing(r.createdUtc)}</span>
                              </div>
                              <p className="r4-jmsg-reply-text">{r.content}</p>
                            </div>
                          ))}
                        </div>
                      ) : msg.allowReply ? (
                        <p className="muted r4-jmsg-wait">等待选手单向回信…</p>
                      ) : (
                        <p className="muted r4-jmsg-wait">未开启回信</p>
                      )}
                    </article>
                  ))}
                </div>
              )}
            </div>
          </div>
        )}
      </Panel>
    </div>
  )
}
