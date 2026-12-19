import { useState } from 'react'
import type { FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { Session } from './api'
import { scope } from './auth'
import { apiGet, apiPost, featureErrorMessage } from './r4-modules-api'
import { Button, formatTime } from './ui'
import './r4-modules.css'

type InboxReply = {
  senderUsername: string
  content: string
  createdUtc: string
}

type InboxMessage = {
  id: string
  isBroadcast: boolean
  senderLabel: string
  content: string
  allowReply: boolean
  createdUtc: string
  acked: boolean
  myReply: InboxReply | null
}

type InboxResponse = {
  messages: InboxMessage[]
}

const DISMISS_KEY = 'tsr-dismissed-judge-msgs-v1'

function loadDismissed(): Set<string> {
  try {
    const raw = window.localStorage.getItem(DISMISS_KEY)
    if (!raw) return new Set()
    const arr = JSON.parse(raw)
    return Array.isArray(arr) ? new Set(arr.filter((x): x is string => typeof x === 'string')) : new Set()
  } catch {
    return new Set()
  }
}

function saveDismissed(ids: Set<string>) {
  try {
    window.localStorage.setItem(DISMISS_KEY, JSON.stringify(Array.from(ids).slice(-100)))
  } catch {}
}

export function ContestantMessagesBanner({ session }: { session: Session }) {
  const cache = useQueryClient()
  const [dismissed, setDismissed] = useState<Set<string>>(() => loadDismissed())
  const [freshlyReplied, setFreshlyReplied] = useState<Set<string>>(() => new Set())
  const [drafts, setDrafts] = useState<Record<string, string>>({})
  const [errors, setErrors] = useState<Record<string, string>>({})

  const queryKey = [...scope(session), 'contestant-inbox']
  const q = useQuery({
    queryKey,
    queryFn: ({ signal }) => apiGet<InboxResponse>('/api/messages/inbox', signal),
    enabled: !session.isJudge,
    refetchInterval: 20_000,
    refetchOnWindowFocus: true,
    retry: false,
  })

  const replyMut = useMutation({
    mutationFn: ({ id, content }: { id: string; content: string }) =>
      apiPost<InboxReply>(`/api/messages/${encodeURIComponent(id)}/reply`, { content }),
    onSuccess: async (_data, vars) => {
      setFreshlyReplied(prev => new Set(prev).add(vars.id))
      setDrafts(prev => ({ ...prev, [vars.id]: '' }))
      setErrors(prev => ({ ...prev, [vars.id]: '' }))
      await cache.invalidateQueries({ queryKey })
    },
    onError: (err, vars) => {
      setErrors(prev => ({ ...prev, [vars.id]: featureErrorMessage(err) }))
    },
  })

  const ackMut = useMutation({
    mutationFn: (id: string) => apiPost<void>(`/api/messages/${encodeURIComponent(id)}/ack`, {}),
    onSettled: async () => {
      await cache.invalidateQueries({ queryKey })
    },
  })

  if (session.isJudge) return null
  const all = q.data?.messages ?? []
  const visible = all.filter(m => {
    if (dismissed.has(m.id)) return false
    if (m.acked && !freshlyReplied.has(m.id)) return false
    return true
  })

  if (visible.length === 0) return null

  const dismissOne = (m: InboxMessage) => {
    const next = new Set(dismissed)
    next.add(m.id)
    setDismissed(next)
    saveDismissed(next)
    if (!m.acked) {
      ackMut.mutate(m.id)
    }
  }

  const submitReply = (e: FormEvent, m: InboxMessage) => {
    e.preventDefault()
    const text = (drafts[m.id] ?? '').trim()
    if (!text) {
      setErrors(prev => ({ ...prev, [m.id]: '请先输入想回复给裁判席的话。' }))
      return
    }
    if (text.length > 500) {
      setErrors(prev => ({ ...prev, [m.id]: '回信不能超过 500 字。' }))
      return
    }
    setErrors(prev => ({ ...prev, [m.id]: '' }))
    replyMut.mutate({ id: m.id, content: text })
  }

  return (
    <section className="r4-cmsg-stack" aria-label="裁判席来信">
      {visible.map(m => {
        const draft = drafts[m.id] ?? ''
        const err = errors[m.id] ?? ''
        return (
          <div key={m.id} className="r4-cmsg-card" role="status">
            <div className="r4-cmsg-head">
              <div className="r4-cmsg-title">
                <span className="r4-cmsg-badge">
                  {m.isBroadcast ? `来自${m.senderLabel} · 全服提醒` : `来自${m.senderLabel}的来信`}
                </span>
                <span className="r4-cmsg-time">{formatTime(m.createdUtc)}</span>
              </div>
              <Button className="r4-jt-btn-sm" onClick={() => dismissOne(m)}>
                {m.myReply ? '收起' : '收到，收起'}
              </Button>
            </div>

            <p className="r4-cmsg-body">{m.content}</p>

            {m.myReply ? (
              <div className="r4-cmsg-replied">
                <span className="r4-cmsg-replied-tag">✓ 已向裁判席回信（单向）</span>
                <p className="r4-cmsg-replied-text">{m.myReply.content}</p>
              </div>
            ) : m.allowReply ? (
              <form className="r4-cmsg-reply-form" onSubmit={e => submitReply(e, m)}>
                <input
                  type="text"
                  maxLength={500}
                  value={draft}
                  onChange={e => setDrafts(prev => ({ ...prev, [m.id]: e.target.value }))}
                  placeholder="想对裁判席说点什么？可发送一条单向回信（选填）…"
                  disabled={replyMut.isPending}
                />
                <Button
                  type="submit"
                  variant="primary"
                  className="r4-jt-btn-sm"
                  disabled={replyMut.isPending || !draft.trim()}
                >
                  {replyMut.isPending ? '发送中…' : '回信给裁判'}
                </Button>
              </form>
            ) : null}

            {err && <p role="alert" className="notice notice-error" style={{ margin: '8px 0 0' }}>{err}</p>}
          </div>
        )
      })}
    </section>
  )
}
