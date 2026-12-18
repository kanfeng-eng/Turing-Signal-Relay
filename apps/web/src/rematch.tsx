import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import type { MatchRow, Session } from './api'
import { lobby } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { apiPost, featureErrorMessage, newRequestKey } from './r4-modules-api'
import type { RematchResponse } from './r4-modules-api'
import { Button, Icon, kindName, versionLabel } from './ui'
import './r4-modules.css'

export function RematchDialog({
  session,
  match,
  onClose,
}: {
  session: Session
  match: MatchRow | null
  onClose: () => void
}) {
  const dialogRef = useRef<HTMLDialogElement>(null)
  const nav = useNavigate()
  const client = useQueryClient()
  const keyCache = useRef<Map<string, string>>(new Map())

  const atA = match ? match.teamAId === session.teamId : true
  const originalOwnId = match ? (atA ? match.teamASubmissionId : match.teamBSubmissionId) : ''
  const originalOtherId = match ? (atA ? match.teamBSubmissionId : match.teamASubmissionId) : ''
  const originalOwnLabel = match ? (atA ? match.teamAVersionLabel : match.teamBVersionLabel) : ''
  const originalOtherLabel = match ? (atA ? match.teamBVersionLabel : match.teamAVersionLabel) : ''
  const opponentTitle = match
    ? match.kind === 'official-ai'
      ? match.roundName || match.teamBName || '官方 AI'
      : atA
        ? match.teamBName || '队伍 B'
        : match.teamAName || '队伍 A'
    : ''

  const [ownId, setOwnId] = useState('')
  const [secondId, setSecondId] = useState('')
  const [reuseSeed, setReuseSeed] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const versionsQuery = useQuery({
    queryKey: [...scope(session), 'rematch-own-versions'],
    queryFn: ({ signal }) => lobby('', false, 1, signal),
    enabled: Boolean(match && session.teamId && !session.isJudge),
  })
  useExpireOnUnauthorized(versionsQuery.error)

  const readyVersions = (versionsQuery.data?.versions ?? []).filter(v => v.canSelect)

  useEffect(() => {
    const dlg = dialogRef.current
    if (!dlg) return
    if (match) {
      setOwnId(originalOwnId)
      setSecondId(originalOtherId)
      setReuseSeed(false)
      setError('')
      if (!dlg.open) dlg.showModal()
    } else if (dlg.open) {
      dlg.close()
    }
  }, [match, originalOwnId, originalOtherId])

  useEffect(() => {
    if (!match || !readyVersions.length) return
    if (!readyVersions.some(v => v.id === ownId)) setOwnId(readyVersions[0]!.id)
    if (match.kind === 'self-test' && !readyVersions.some(v => v.id === secondId)) {
      const alt = readyVersions.find(v => v.id !== ownId) ?? readyVersions[0]!
      setSecondId(alt.id)
    }
  }, [match, readyVersions, ownId, secondId])

  const canReuseSeed = match
    ? (match.kind === 'self-test' || match.kind === 'official-ai' || match.kind === 'practice') && match.seed !== null
    : false
  const changedOwn = Boolean(ownId && ownId !== originalOwnId)

  const modeHint = !match
    ? ''
    : match.kind === 'practice'
      ? changedOwn
        ? `你已切换为本队新版本：将向对方发送新的普通约战邀请，对方接受时可自由选择版本；${reuseSeed ? `并在邀请中明示锁定原场种子 ${match.seed}，经对方同意后按同种子复测。` : '接受后由平台生成新的随机种子。'}`
        : `保持原场版本：将向对方发送原版本重赛邀请，对方仅可用原场版本接受；${reuseSeed ? `并在邀请中明示锁定原场种子 ${match.seed}，经对方同意后按同种子复测。` : '接受后由平台生成新的随机种子。'}`
      : match.kind === 'official-ai'
        ? `${changedOwn ? '已切换本队新版本' : '保持原场本队版本'}挑战同一官方对手；${reuseSeed ? `将复用原场种子 ${match.seed} 进行控制变量对照。` : '将抽取新的随机种子。'}`
        : reuseSeed
          ? `将使用所选两个版本与原场种子 ${match.seed} 进行控制变量复测。`
          : '将使用所选两个版本与新的随机种子开始队内自测。'

  const submitLabel = !match
    ? '发起再赛'
    : match.kind === 'practice'
      ? reuseSeed
        ? '发送同种子重赛邀请'
        : '发送重赛邀请'
      : reuseSeed
        ? '同种子复测'
        : '发起再赛'

  const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!match || busy) return
    if (!ownId) { setError('请选择本队已编译通过的 AI 版本。'); return }
    if (match.kind === 'self-test' && ownId === secondId) {
      setError('队内自测需要选择两个不同的 AI 版本。')
      return
    }
    setBusy(true); setError('')
    const sig = `${match.id}:${ownId}:${match.kind === 'self-test' ? secondId : ''}:${reuseSeed}`
    let reqKey = keyCache.current.get(sig)
    if (!reqKey) { reqKey = newRequestKey(); keyCache.current.set(sig, reqKey) }
    try {
      const result = await apiPost<RematchResponse>(`/api/matches/${encodeURIComponent(match.id)}/rematch`, {
        requestKey: reqKey,
        ownSubmissionId: ownId,
        secondSubmissionId: match.kind === 'self-test' ? secondId : null,
        reuseSeed: canReuseSeed && reuseSeed,
      })
      keyCache.current.delete(sig)
      await client.invalidateQueries({ queryKey: scope(session) })
      onClose()
      if (result.matchId) {
        void nav({ to: '/matches/$matchId', params: { matchId: result.matchId }, search: { game: 1 } })
      } else if (result.invitationId) {
        void nav({ to: '/challenges' })
      }
    } catch (err) {
      setError(featureErrorMessage(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <dialog
      ref={dialogRef}
      className="r4-dialog"
      data-testid="rematch-dialog"
      onCancel={e => { e.preventDefault(); onClose() }}
    >
      {match && (
        <form className="r4-dialog-form" onSubmit={e => void handleSubmit(e)}>
          <div className="r4-dialog-head">
            <div>
              <p className="channel">{kindName(match.kind)} · 再次对战</p>
              <h2>{match.kind === 'self-test' ? '配置队内自测再赛' : `与 ${opponentTitle} 再次对战`}</h2>
            </div>
            <Button variant="ghost" aria-label="关闭弹窗" onClick={onClose}><Icon name="close" /></Button>
          </div>

          <div className="r4-dialog-context">
            原场记录：<strong>{versionLabel(originalOwnLabel)}</strong> vs{' '}
            <strong>{match.kind === 'self-test' ? versionLabel(originalOtherLabel) : opponentTitle}</strong>
            {match.seed !== null && <> · 原场种子 <span className="mono">{match.seed}</span></>}
          </div>

          <div className="r4-field">
            <label htmlFor="r4-rematch-own">{match.kind === 'self-test' ? '版本 A（本队）' : '我方出战版本'}</label>
            <select id="r4-rematch-own" value={ownId} onChange={e => setOwnId(e.target.value)} required>
              {!readyVersions.length && <option value="">本队暂无可用已编译版本</option>}
              {readyVersions.map(v => (
                <option key={v.id} value={v.id}>
                  {(v.name || 'AI 版本')}{v.version ? ` · ${v.version}` : ''}{v.id === originalOwnId ? '（原场版本）' : ''} · {v.id.slice(0, 8)}
                </option>
              ))}
            </select>
          </div>

          {match.kind === 'self-test' && (
            <div className="r4-field">
              <label htmlFor="r4-rematch-second">版本 B（队内自测对手）</label>
              <select id="r4-rematch-second" value={secondId} onChange={e => setSecondId(e.target.value)} required>
                {readyVersions.map(v => (
                  <option key={v.id} value={v.id}>
                    {(v.name || 'AI 版本')}{v.version ? ` · ${v.version}` : ''}{v.id === originalOtherId ? '（原场版本）' : ''} · {v.id.slice(0, 8)}
                  </option>
                ))}
              </select>
            </div>
          )}

          <div className="r4-seed-box">
            <label className="r4-check-row">
              <input
                type="checkbox"
                data-testid="rematch-reuse-seed"
                checked={reuseSeed}
                disabled={!canReuseSeed}
                onChange={e => setReuseSeed(e.target.checked)}
              />
              <span>复用本场种子复测（<code className="mono">{match.seed ?? '无'}</code>）</span>
            </label>
            <small className="muted">
              {canReuseSeed
                ? match.kind === 'practice'
                  ? '勾选后将在约战邀请中向对方明示锁定原场种子，对方确认接受后按同一随机种子复测（AI 进程仍仅接收脱敏种子）。'
                  : '勾选后将保持完全相同的平报、密报与广播刷新点，便于控制变量排查分数差异。'
                : '当前记录暂无可复用的原场种子，将由平台生成新的随机种子。'}
            </small>
          </div>

          <p className="muted"><small>{modeHint}</small></p>
          {error && <p role="alert" className="notice notice-error">{error}</p>}

          <div className="r4-dialog-actions">
            <Button onClick={onClose} disabled={busy}>取消</Button>
            <Button type="submit" variant="primary" disabled={busy || !readyVersions.length} data-testid="rematch-submit">
              {busy ? '正在提交…' : submitLabel}
            </Button>
          </div>
        </form>
      )}
    </dialog>
  )
}
