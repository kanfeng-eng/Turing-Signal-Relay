import { useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { Link } from '@tanstack/react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { describeBeijing } from './judge-api'
import { partyError } from './party-api'
import {
  getFinalsWorkspace,
  lockFinalsInitial,
  setFinalsHotfixRevert,
  submitFinalsHotfix,
  uploadFinalsInitial,
} from './finals-api'
import type { FinalsTeamWorkspace } from './finals-api'
import { Button, Empty, ErrorNotice, Icon, Panel, Pending, Status } from './ui'
import './finals.css'

function ReleasedGames() {
  const [rows, setRows] = useState<Array<{ key: string, red: string, blue: string }>>([])
  const [failed, setFailed] = useState(false)
  useEffect(() => {
    let active = true
    let timer = 0
    const refresh = async () => {
      try {
        if (document.hidden) return
        const response = await fetch('/api/broadcast/replays', { cache: 'no-store', signal: AbortSignal.timeout(5000) })
        if (!response.ok) throw new Error()
        const data = await response.json()
        if (active) { setRows(data); setFailed(false) }
      } catch {
        if (active) { setRows([]); setFailed(true) }
      } finally {
        if (active) timer = window.setTimeout(refresh, 6000)
      }
    }
    void refresh()
    return () => { active = false; window.clearTimeout(timer) }
  }, [])
  return <section aria-label="解说回放">
    <h2>已解说的单场回放</h2>
    <p className="fn-note">{failed ? '回放连接中断，正在重试。' : rows.length ? '按上传时间排列，红方在前。' : '等待现场裁判上传。'}</p>
    {rows.map(row => <p key={row.key}>
      <a className="button button-secondary" href={'/api/broadcast/replays/'+encodeURIComponent(row.key)} download>
        {row.key}　{row.red} 对 {row.blue}　↓ 下载
      </a>
    </p>)}
  </section>
}


function formatCountdown(targetIso: string | null | undefined, nowMs: number): string {
  if (!targetIso) return '待定'
  const diffSec = Math.max(0, Math.floor((new Date(targetIso).getTime() - nowMs) / 1000))
  const d = Math.floor(diffSec / 86400)
  const h = Math.floor((diffSec % 86400) / 3600)
  const m = Math.floor((diffSec % 3600) / 60)
  const s = diffSec % 60
  const pad = (n: number) => String(n).padStart(2, '0')
  if (d > 0) return `${d}天 ${pad(h)}:${pad(m)}:${pad(s)}`
  return `${pad(h)}:${pad(m)}:${pad(s)}`
}

function formatBytes(bytes: number): string {
  if (bytes >= 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(2)} MiB`
  if (bytes >= 1024) return `${(bytes / 1024).toFixed(1)} KiB`
  return `${bytes} B`
}

function shortHash(hash: string | null | undefined): string {
  if (!hash) return '—'
  return hash.length > 16 ? `${hash.slice(0, 16)}…` : hash
}

const SMOKE_LABELS: Record<string, string> = {
  pending_compile: '等待编译',
  queued: '烟测排队',
  running: '烟测中',
  passed: '烟测通过',
  failed: '未通过',
  skipped_no_baseline: '已就绪',
}

export function FinalsPage({ session }: { session: Session }) {
  const qc = useQueryClient()
  const key = [...scope(session), 'finals-workspace']

  const q = useQuery({
    queryKey: key,
    queryFn: ({ signal }) => getFinalsWorkspace(signal),
    refetchInterval: query => {
      const data = query.state.data
      if (!data) return 15000
      if (data.hotfixPhase === 'open' || data.hotfixPhase === 'grace') return 3000
      const hasCompiling = (data.recentSubmissions ?? []).some(
        s => s.status === 'queued' || s.status === 'compiling',
      )
      return hasCompiling ? 4000 : 20000
    },
  })

  const [nowMs, setNowMs] = useState(() => Date.now())
  useEffect(() => {
    const id = window.setInterval(() => setNowMs(Date.now()), 1000)
    return () => window.clearInterval(id)
  }, [])

  const [chosenInitialId, setChosenInitialId] = useState('')
  const [initialFile, setInitialFile] = useState<File | null>(null)
  const [initialNote, setInitialNote] = useState('')
  const [initialErr, setInitialErr] = useState('')
  const [initialToast, setInitialToast] = useState('')

  const [hotfixFile, setHotfixFile] = useState<File | null>(null)
  const [hotfixNote, setHotfixNote] = useState('')
  const [hotfixErr, setHotfixErr] = useState('')
  const [hotfixToast, setHotfixToast] = useState('')

  useEffect(() => {
    const d = q.data
    if (!d?.isFinalist) return
    if (d.initialSelection?.id) {
      setChosenInitialId(prev => prev || d.initialSelection!.id)
    } else if (d.initialFallback?.id) {
      setChosenInitialId(prev => prev || d.initialFallback!.id)
    }
  }, [q.data])

  const lockMut = useMutation({
    mutationFn: (submissionId: string) => lockFinalsInitial(submissionId),
    onSuccess: async () => {
      setInitialErr('')
      setInitialToast('已锁定决赛初始出战版本（基线 A）。')
      await qc.invalidateQueries({ queryKey: key })
    },
  })

  const initUploadMut = useMutation({
    mutationFn: (body: FormData) => uploadFinalsInitial(body),
    onSuccess: async res => {
      setInitialErr('')
      setInitialToast(res.message)
      setInitialFile(null)
      setInitialNote('')
      await qc.invalidateQueries({ queryKey: key })
    },
  })

  const hotfixUploadMut = useMutation({
    mutationFn: (body: FormData) => submitFinalsHotfix(body),
    onSuccess: async res => {
      setHotfixErr('')
      setHotfixToast(res.message)
      setHotfixFile(null)
      setHotfixNote('')
      await qc.invalidateQueries({ queryKey: key })
    },
  })

  const revertMut = useMutation({
    mutationFn: (revert: boolean) => setFinalsHotfixRevert(revert),
    onSuccess: async (_, revert) => {
      setHotfixErr('')
      setHotfixToast(revert ? '已切回上半场基线 A。' : '已恢复使用最新通过的热修版本。')
      await qc.invalidateQueries({ queryKey: key })
    },
  })

  useExpireOnUnauthorized(
    q.error ?? lockMut.error ?? initUploadMut.error ?? hotfixUploadMut.error ?? revertMut.error,
  )

  function validateUploadFile(file: File | null): string | null {
    if (!file) return '请选择 ai.cpp 或 .zip 参赛包。'
    const isZip = file.name.toLowerCase().endsWith('.zip')
    if (!isZip && file.name !== 'ai.cpp') return '单文件上传文件名必须为 ai.cpp。'
    if (file.size < 1 || file.size > 1024 * (isZip ? 544 : 512)) {
      return isZip ? 'ZIP 包不能超过 544 KiB。' : 'ai.cpp 不能超过 512 KiB。'
    }
    return null
  }

  function handleInitialUpload(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    if (initUploadMut.isPending) return
    setInitialToast('')
    const err = validateUploadFile(initialFile)
    if (err) return setInitialErr(err)
    setInitialErr('')
    const form = new FormData()
    form.set('file', initialFile!)
    if (!initialFile!.name.toLowerCase().endsWith('.zip') && initialNote.trim()) {
      form.set('note', initialNote.trim())
    }
    initUploadMut.mutate(form)
    e.currentTarget.reset()
  }

  function handleHotfixUpload(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    if (hotfixUploadMut.isPending) return
    setHotfixToast('')
    const err = validateUploadFile(hotfixFile)
    if (err) return setHotfixErr(err)
    setHotfixErr('')
    const form = new FormData()
    form.set('file', hotfixFile!)
    if (!hotfixFile!.name.toLowerCase().endsWith('.zip') && hotfixNote.trim()) {
      form.set('note', hotfixNote.trim())
    }
    hotfixUploadMut.mutate(form)
    e.currentTarget.reset()
  }

  if (q.isPending) return <Pending>正在加载总决赛专区…</Pending>
  if (q.isError || !q.data) return <ErrorNotice error={q.error} retry={() => void q.refetch()} />

  const d = q.data

  if (d.isJudge) {
    return (
      <div className="fn-page">
        <section className="fn-hero">
          <div className="fn-hero-top">
            <span className="fn-eyebrow">2026 GRAND FINALS · 裁判预览</span>
            <Link to="/judge" className="button button-primary">
              <Icon name="shield" />前往裁判工作台控制封版与热修
            </Link>
          </div>
          <h1>总决赛专区</h1>
          {d.announcementNote && <p className="fn-note">{d.announcementNote}</p>}
        </section>
        {d.finalists && d.finalists.length > 0 && (
          <Panel title="决赛八强名单">
            <div className="fn-finalists-grid">
              {d.finalists.map(f => (
                <div className="fn-seed-chip" key={f.seed}>
                  <small>#{f.seed} · {f.pool}</small>
                  <strong>{f.teamName}</strong>
                </div>
              ))}
            </div>
          </Panel>
        )}
      </div>
    )
  }

  if (!d.isFinalist) {
    return (
      <div className="fn-page">
        <Empty title="本专区仅面向晋级总决赛的八强队伍开放">
          当前账号所属队伍不在本次决赛八强名单内。
        </Empty>
        {d.finalists && d.finalists.length > 0 && (
          <Panel title="决赛八强名单">
            <div className="fn-finalists-grid">
              {d.finalists.map(f => (
                <div className="fn-seed-chip" key={f.seed}>
                  <small>#{f.seed} · {f.pool}</small>
                  <strong>{f.teamName}</strong>
                </div>
              ))}
            </div>
          </Panel>
        )}
        <div className="fn-actions">
          <Link to="/lobby" className="button button-primary">返回对战大厅</Link>
        </div>
      </div>
    )
  }

  const hotfixPhase = d.hotfixPhase ?? 'idle'
  const graceEndIso =
    d.hotfixEndUtc && d.hotfixGraceSeconds
      ? new Date(new Date(d.hotfixEndUtc).getTime() + d.hotfixGraceSeconds * 1000).toISOString()
      : d.hotfixEndUtc

  const stagePill =
    hotfixPhase === 'open'
      ? { cls: 'fn-pill-hot', text: '四强热修开放中' }
      : hotfixPhase === 'grace'
        ? { cls: 'fn-pill-warn', text: '在途烟测宽限中' }
        : hotfixPhase === 'sealed'
          ? { cls: 'fn-pill-ok', text: '二次封版已完成' }
          : d.initialEffectivelyFrozen
            ? { cls: 'fn-pill-warn', text: '初始版本已封版' }
            : { cls: 'fn-pill-ok', text: '初始交稿开放中' }

  const showHotfixFirst = Boolean(d.hotfixEligible && hotfixPhase !== 'idle')

  return (
    <div className="fn-page">
      <section className="fn-hero">
        <div className="fn-hero-top">
          <span className="fn-eyebrow">
            2026 GRAND FINALS · {d.isTest ? '测试号' : `#${d.seed} ${d.pool}`}
          </span>
          <div className="fn-actions">
            <span className={`fn-pill ${stagePill.cls}`}>{stagePill.text}</span>
            {d.hotfixEligible && <span className="fn-pill fn-pill-info">四强热修席</span>}
          </div>
        </div>
        <h1>{d.teamName} · 总决赛专区</h1>
        <ReleasedGames />
        {d.announcementNote && <p className="fn-note">{d.announcementNote}</p>}

        {hotfixPhase === 'open' && d.hotfixEligible ? (
          <div className="fn-countdown-bar fn-countdown-bar-hotfix">
            <div className="fn-countdown-label">
              <small>四强中场热修倒计时（截止前提交自动编译并烟测，失败自动保底基线 A）</small>
              <strong>热修剩余时间</strong>
            </div>
            <span className="fn-countdown-clock fn-mono">{formatCountdown(d.hotfixEndUtc, nowMs)}</span>
          </div>
        ) : hotfixPhase === 'grace' && d.hotfixEligible ? (
          <div className="fn-countdown-bar fn-countdown-bar-grace">
            <div className="fn-countdown-label">
              <small>已停收新包，等待在途编译与烟测完成</small>
              <strong>宽限倒计时</strong>
            </div>
            <span className="fn-countdown-clock fn-mono">{formatCountdown(graceEndIso, nowMs)}</span>
          </div>
        ) : (
          <div className="fn-countdown-bar">
            <div className="fn-countdown-label">
              <small>
                截稿时间：{d.initialDeadlineUtc ? describeBeijing(d.initialDeadlineUtc) : '待定'}
              </small>
              <strong>{d.initialEffectivelyFrozen ? '决赛初始版本已封版' : '距初始版本截稿剩余'}</strong>
            </div>
            <span className="fn-countdown-clock fn-mono">
              {d.initialEffectivelyFrozen ? '已封版' : formatCountdown(d.initialDeadlineUtc, nowMs)}
            </span>
          </div>
        )}
      </section>

      {showHotfixFirst && (
        <HotfixSection
          d={d}
          hotfixFile={hotfixFile}
          setHotfixFile={setHotfixFile}
          hotfixNote={hotfixNote}
          setHotfixNote={setHotfixNote}
          hotfixErr={hotfixErr}
          setHotfixErr={setHotfixErr}
          hotfixToast={hotfixToast}
          hotfixUploadMut={hotfixUploadMut}
          revertMut={revertMut}
          handleHotfixUpload={handleHotfixUpload}
        />
      )}

      <Panel
        title="阶段一 · 决赛初始版本（基线 A）"
        action={
          <span
            className={`fn-pill ${
              d.initialSelection ? 'fn-pill-ok' : d.initialFallback ? 'fn-pill-warn' : 'fn-pill-hot'
            }`}
          >
            {d.initialSelection ? '已手动锁定' : d.initialFallback ? '未锁定（将兜底最新 ready）' : '暂无可用版'}
          </span>
        }
      >
        {initialToast && <p role="status" className="notice">{initialToast}</p>}
        {Boolean(initialErr || lockMut.error || initUploadMut.error) && (
          <p role="alert" className="notice notice-error">
            {initialErr || partyError(lockMut.error ?? initUploadMut.error)}
          </p>
        )}

        <div className="fn-card fn-card-muted">
          <div className="fn-kv">
            <div className="fn-kv-row">
              <span>当前出战基线 A</span>
              <strong>{d.baseline ? d.baseline.label : '暂无可用版本'}</strong>
            </div>
            <div className="fn-kv-row">
              <span>SHA-256</span>
              <code className="fn-hash fn-mono">{d.baseline ? d.baseline.sourceHash : '—'}</code>
            </div>
          </div>
        </div>

        <div className="fn-two-col">
          <div className="fn-card">
            <h3>选择 ready 版本锁定</h3>
            <form
              className="fn-form"
              onSubmit={e => {
                e.preventDefault()
                setInitialToast('')
                setInitialErr('')
                if (chosenInitialId) lockMut.mutate(chosenInitialId)
              }}
            >
              <label>
                目标版本
                <select
                  value={chosenInitialId}
                  disabled={!d.canEditInitial || lockMut.isPending}
                  onChange={e => setChosenInitialId(e.target.value)}
                >
                  <option value="">请选择已编译通过版本</option>
                  {(d.readyVersions ?? []).map(v => (
                    <option key={v.id} value={v.id}>
                      {v.label} · {shortHash(v.sourceHash)}
                    </option>
                  ))}
                </select>
              </label>
              <div className="fn-actions">
                <Button
                  type="submit"
                  variant="primary"
                  disabled={!d.canEditInitial || !chosenInitialId || lockMut.isPending}
                >
                  {lockMut.isPending ? '锁定中…' : d.initialSelection ? '更新锁定版本' : '锁定为决赛初始版本'}
                </Button>
                <Button onClick={() => void q.refetch()}>刷新</Button>
              </div>
              {d.initialBlockedReason && <p className="fn-compact-meta">{d.initialBlockedReason}</p>}
            </form>
          </div>

          <div className="fn-card">
            <h3>上传新代码</h3>
            <form className="fn-form" onSubmit={handleInitialUpload}>
              <label>
                ai.cpp（≤512 KiB）或 .zip（≤544 KiB）
                <input
                  type="file"
                  accept=".cpp,.zip"
                  disabled={!d.canEditInitial || initUploadMut.isPending}
                  onChange={e => {
                    setInitialFile(e.target.files?.[0] ?? null)
                    setInitialErr('')
                  }}
                />
              </label>
              {!initialFile?.name.toLowerCase().endsWith('.zip') && (
                <label>
                  备注（可选）
                  <input
                    type="text"
                    maxLength={200}
                    value={initialNote}
                    disabled={!d.canEditInitial || initUploadMut.isPending}
                    onChange={e => setInitialNote(e.target.value)}
                    placeholder="如：finals-v1"
                  />
                </label>
              )}
              <div className="fn-actions">
                <Button
                  type="submit"
                  variant="primary"
                  disabled={!d.canEditInitial || !initialFile || initUploadMut.isPending}
                >
                  {initUploadMut.isPending ? '上传中…' : '上传并提交编译'}
                </Button>
              </div>
            </form>
          </div>
        </div>

        {(d.recentSubmissions ?? []).length > 0 && (
          <details>
            <summary>查看最近上传与编译状态（{(d.recentSubmissions ?? []).length} 条）</summary>
            <ul className="fn-history-list">
              {(d.recentSubmissions ?? []).slice(0, 8).map(s => (
                <li key={s.id}>
                  <Status value={s.status} /> <strong>{s.label}</strong>{' '}
                  <span className="fn-mono">{shortHash(s.sourceHash)}</span> · {describeBeijing(s.createdUtc)}
                  {s.status === 'failed' && s.diagnostic && <pre className="fn-diag">{s.diagnostic}</pre>}
                </li>
              ))}
            </ul>
          </details>
        )}
      </Panel>

      {!showHotfixFirst && (
        <HotfixSection
          d={d}
          hotfixFile={hotfixFile}
          setHotfixFile={setHotfixFile}
          hotfixNote={hotfixNote}
          setHotfixNote={setHotfixNote}
          hotfixErr={hotfixErr}
          setHotfixErr={setHotfixErr}
          hotfixToast={hotfixToast}
          hotfixUploadMut={hotfixUploadMut}
          revertMut={revertMut}
          handleHotfixUpload={handleHotfixUpload}
        />
      )}

      {(d.history ?? []).length > 0 && (
        <details className="fn-card">
          <summary>查看本队总决赛操作记录（{(d.history ?? []).length} 条）</summary>
          <ul className="fn-history-list">
            {(d.history ?? []).map((h, i) => (
              <li key={i} className="fn-mono">
                {describeBeijing(h.atUtc)} · {h.actorUsername} · {h.label}
              </li>
            ))}
          </ul>
        </details>
      )}
    </div>
  )
}

function HotfixSection({
  d,
  hotfixFile,
  setHotfixFile,
  hotfixNote,
  setHotfixNote,
  hotfixErr,
  setHotfixErr,
  hotfixToast,
  hotfixUploadMut,
  revertMut,
  handleHotfixUpload,
}: {
  d: FinalsTeamWorkspace
  hotfixFile: File | null
  setHotfixFile: (f: File | null) => void
  hotfixNote: string
  setHotfixNote: (s: string) => void
  hotfixErr: string
  setHotfixErr: (s: string) => void
  hotfixToast: string
  hotfixUploadMut: { isPending: boolean; error: unknown }
  revertMut: { isPending: boolean; error: unknown; mutate: (v: boolean) => void }
  handleHotfixUpload: (e: FormEvent<HTMLFormElement>) => void
}) {
  const hotfixPhase = d.hotfixPhase ?? 'idle'
  const isUpgraded = d.effectiveMode === 'hotfix_verified'
  const phaseBadge =
    hotfixPhase === 'open'
      ? { cls: 'fn-pill-hot', text: '开放中' }
      : hotfixPhase === 'grace'
        ? { cls: 'fn-pill-warn', text: '宽限核验中' }
        : hotfixPhase === 'sealed'
          ? { cls: 'fn-pill-ok', text: '已封版' }
          : { cls: '', text: '未开启' }

  // Ultra-clean 1-line compact state before Final-4 hotfix opens
  if (!d.hotfixEligible || hotfixPhase === 'idle') {
    return (
      <Panel
        title="阶段二 · 四强中场热修"
        action={<span className={`fn-pill ${phaseBadge.cls}`}>{phaseBadge.text}</span>}
      >
        <p className="fn-collapsed-note">
          {hotfixPhase === 'idle'
            ? '第 10 轮结束产生四强后，由裁判统一开启（25 分钟）。开启后本区将自动显示回放下载与热修上传入口。'
            : '本队当前未处于四强热修席位。'}
        </p>
      </Panel>
    )
  }

  return (
    <Panel
      title="阶段二 · 四强中场热修"
      action={<span className={`fn-pill ${phaseBadge.cls}`}>{phaseBadge.text}</span>}
    >
      {hotfixToast && <p role="status" className="notice">{hotfixToast}</p>}
      {Boolean(hotfixErr || hotfixUploadMut.error || revertMut.error) && (
        <p role="alert" className="notice notice-error">
          {hotfixErr || partyError(hotfixUploadMut.error ?? revertMut.error)}
        </p>
      )}

      <div className="fn-two-col">
        <div className="fn-card fn-card-muted">
          <h3>保底基线 A</h3>
          <strong>{d.baseline ? d.baseline.label : '未就绪'}</strong>
          <code className="fn-hash fn-mono">{shortHash(d.baseline?.sourceHash)}</code>
        </div>

        <div className={`fn-card ${isUpgraded ? 'fn-card-active' : 'fn-card-warn'}`}>
          <h3>当前生效出战版</h3>
          <strong>{d.effective ? d.effective.label : '未就绪'}</strong>
          <span className="fn-compact-meta">
            {isUpgraded
              ? '热修已通过编译与烟测（后续提交若失败将保底此版）'
              : d.revertToBaseline
                ? '已手动退回基线 A'
                : '当前沿用基线 A（新提交通过后自动切换）'}
          </span>
          {d.canToggleRevert && (
            <div className="fn-actions">
              {d.revertToBaseline ? (
                <Button variant="primary" disabled={revertMut.isPending} onClick={() => revertMut.mutate(false)}>
                  恢复使用最新通过热修版
                </Button>
              ) : (
                <Button disabled={revertMut.isPending} onClick={() => revertMut.mutate(true)}>
                  退回基线 A
                </Button>
              )}
            </div>
          )}
        </div>
      </div>

      {d.replayPack && d.replayPack.canDownload && (
        <div className="fn-replay-box">
          <div className="fn-replay-meta">
            <strong>上半场公开回放包：{d.replayPack.fileName}</strong>
            <small className="fn-mono">
              {formatBytes(d.replayPack.bytes)} · SHA-256: {shortHash(d.replayPack.sha256)}
            </small>
          </div>
          <a className="button button-primary" href="/api/finals/replay-pack" download={d.replayPack.fileName}>
            <Icon name="download" />下载回放包
          </a>
        </div>
      )}

      <div className="fn-card">
        <h3>上传热修代码</h3>
        <form className="fn-form" onSubmit={handleHotfixUpload}>
          <label>
            ai.cpp（≤512 KiB）或 .zip（≤544 KiB）
            <input
              type="file"
              accept=".cpp,.zip"
              disabled={!d.canSubmitHotfix || hotfixUploadMut.isPending}
              onChange={e => {
                setHotfixFile(e.target.files?.[0] ?? null)
                setHotfixErr('')
              }}
            />
          </label>
          {!hotfixFile?.name.toLowerCase().endsWith('.zip') && (
            <label>
              备注（可选）
              <input
                type="text"
                maxLength={200}
                value={hotfixNote}
                disabled={!d.canSubmitHotfix || hotfixUploadMut.isPending}
                onChange={e => setHotfixNote(e.target.value)}
                placeholder="如：hotfix-1"
              />
            </label>
          )}
          <div className="fn-actions">
            <Button
              type="submit"
              variant="primary"
              disabled={!d.canSubmitHotfix || !hotfixFile || hotfixUploadMut.isPending}
            >
              {hotfixUploadMut.isPending ? '提交中…' : '上传并自动编译烟测'}
            </Button>
          </div>
          {d.hotfixBlockedReason && <p className="fn-compact-meta">{d.hotfixBlockedReason}</p>}
        </form>
      </div>

      {(d.hotfixAttempts ?? []).length > 0 && (
        <ul className="fn-attempt-list">
          {(d.hotfixAttempts ?? []).map(a => (
            <li
              key={a.submissionId}
              className={`fn-attempt-item ${
                a.verified
                  ? 'fn-attempt-item-ok'
                  : a.compileStatus === 'failed' || a.smokeStatus === 'failed'
                    ? 'fn-attempt-item-fail'
                    : ''
              }`}
            >
              <div className="fn-attempt-head">
                <strong>
                  {a.label} {a.judgeProxy ? '（裁判代传）' : ''}
                </strong>
                <div className="fn-actions">
                  <Status value={a.compileStatus} />
                  <span
                    className={`fn-pill ${
                      a.verified ? 'fn-pill-ok' : a.smokeStatus === 'failed' ? 'fn-pill-hot' : 'fn-pill-warn'
                    }`}
                  >
                    {SMOKE_LABELS[a.smokeStatus] ?? a.smokeStatus}
                  </span>
                </div>
              </div>
              <div className="fn-compact-meta fn-mono">
                {a.uploadedBy} · {describeBeijing(a.uploadedUtc)} · {shortHash(a.sourceHash)}
              </div>
              <div className="fn-compact-meta">{a.smokeSummary}</div>
              {a.compileStatus === 'failed' && a.compileDiagnostic && (
                <pre className="fn-diag">{a.compileDiagnostic}</pre>
              )}
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}
