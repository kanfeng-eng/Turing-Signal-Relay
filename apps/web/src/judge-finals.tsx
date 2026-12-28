import { useEffect, useState } from 'react'
import { Link } from '@tanstack/react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { describeBeijing, fromBeijingInput, toBeijingInput } from './judge-api'
import { partyError } from './party-api'
import {
  bindJudgeFinalsReplayPack,
  controlJudgeFinalsHotfix,
  getJudgeDeskMode,
  getJudgeFinalsOverview,
  getJudgePracticeAccess,
  proxyUploadJudgeFinalsHotfix,
  saveJudgeFinalsConfig,
  setJudgeDeskMode,
  setJudgePracticeAccess,
  updateJudgeFinalsTeam,
  uploadJudgeFinalsReplayPack,
} from './finals-api'
import type { JudgePracticeAccessMode } from './finals-api'
import { Button, ErrorNotice, Icon, Panel, Pending } from './ui'
import './finals.css'

const PHASE_TEXT: Record<string, string> = {
  idle: '未开启热修',
  open: '热修开放中',
  grace: '在途宽限期',
  sealed: '二次封版已落锁',
}

export function JudgeFinalsPanel({ session }: { session: Session }) {
  const [collapsed, setCollapsed] = useState<boolean>(() => {
    try {
      return window.localStorage.getItem('tsr-fold-judge-finals') === '1'
    } catch {
      return false
    }
  })

  const toggleCollapsed = () => {
    setCollapsed(prev => {
      const next = !prev
      try {
        window.localStorage.setItem('tsr-fold-judge-finals', next ? '1' : '0')
      } catch {}
      return next
    })
  }

  const qc = useQueryClient()
  const key = [...scope(session), 'judge-finals-overview']
  const q = useQuery({
    queryKey: key,
    queryFn: ({ signal }) => getJudgeFinalsOverview(signal),
    enabled: session.isJudge,
    refetchInterval: collapsed ? false : 10000,
  })
  const deskModeKey = ['judge-finals-desk-mode'] as const
  const deskModeQ = useQuery({
    queryKey: deskModeKey,
    queryFn: ({ signal }) => getJudgeDeskMode(signal),
    enabled: session.isJudge,
    refetchInterval: collapsed ? false : 10000,
  })
  const deskModeMut = useMutation({
    mutationFn: (mode: 'live' | 'rehearsal') => setJudgeDeskMode(mode),
    onSuccess: async res => {
      setErrMsg('')
      setToast(res.mode === 'rehearsal' ? '导播台已切入【彩排模式】（完全隔离正式库，可放心演练）。' : '导播台已切回【正式模式】（直连八强封版与正式评测）。')
      await qc.invalidateQueries({ queryKey: deskModeKey })
    },
    onError: e => {
      setToast('')
      setErrMsg(partyError(e))
    },
  })
  const practiceAccessKey = ['judge-finals-practice-access'] as const
  const practiceAccessQ = useQuery({
    queryKey: practiceAccessKey,
    queryFn: ({ signal }) => getJudgePracticeAccess(signal),
    enabled: session.isJudge,
    refetchInterval: collapsed ? false : 10000,
  })
  const practiceAccessMut = useMutation({
    mutationFn: (mode: JudgePracticeAccessMode) => setJudgePracticeAccess(mode),
    onSuccess: async res => {
      setErrMsg('')
      setToast(
        res.mode === 'finalists_only'
          ? '已切为【仅八强可对战】：非八强选手全部禁止对局，决赛八强可随时自测/对战官方AI。'
          : res.mode === 'lock_all'
            ? '已切为【全员暂停练习】：100% 算力仅用于正式决赛局与四强热修烟测。'
            : '已切为【全站恢复开放】：所有选手已恢复自由练习与代码提交。',
      )
      await qc.invalidateQueries({ queryKey: practiceAccessKey })
    },
    onError: e => {
      setToast('')
      setErrMsg(partyError(e))
    },
  })

  const [deadlineLocal, setDeadlineLocal] = useState('')
  const [initialFrozen, setInitialFrozen] = useState(false)
  const [captainOnly, setCaptainOnly] = useState(false)
  const [note, setNote] = useState('')
  const [hotfixMins, setHotfixMins] = useState(25)
  const [graceSecs, setGraceSecs] = useState(60)
  const [smokeOppId, setSmokeOppId] = useState('')
  const [replayFileName, setReplayFileName] = useState('')
  const [replayNote, setReplayNote] = useState('')
  const [replayUploadFile, setReplayUploadFile] = useState<File | null>(null)
  const [proxyTeamId, setProxyTeamId] = useState<string | null>(null)
  const [proxyFile, setProxyFile] = useState<File | null>(null)
  const [synced, setSynced] = useState(false)
  const [toast, setToast] = useState('')
  const [errMsg, setErrMsg] = useState('')

  useEffect(() => {
    const d = q.data
    if (!d || synced) return
    setDeadlineLocal(d.initialDeadlineUtc ? toBeijingInput(d.initialDeadlineUtc) : '')
    setInitialFrozen(d.initialFrozen)
    setCaptainOnly(d.captainOnly)
    setNote(d.announcementNote ?? '')
    setHotfixMins(d.hotfixDurationMinutes ?? 25)
    setGraceSecs(d.hotfixGraceSeconds ?? 60)
    setSmokeOppId(d.smokeOpponentSubmissionId ?? '')
    setReplayFileName(d.replayPack?.fileName ?? d.availableReplayFiles[0]?.fileName ?? '')
    setReplayNote(d.replayPack?.note ?? '')
    setSynced(true)
  }, [q.data, synced])

  const saveCfgMut = useMutation({
    mutationFn: (overrideFrozen?: boolean) => {
      const parsedUtc = deadlineLocal.trim() ? fromBeijingInput(deadlineLocal.trim()) : null
      if (deadlineLocal.trim() && !parsedUtc) {
        return Promise.reject(new Error('截稿北京时间格式无效，请重新选择。'))
      }
      return saveJudgeFinalsConfig({
        initialDeadlineUtc: parsedUtc,
        initialFrozen: overrideFrozen ?? initialFrozen,
        captainOnly,
        announcementNote: note.trim(),
        hotfixDurationMinutes: hotfixMins,
        hotfixGraceSeconds: graceSecs,
        smokeOpponentSubmissionId: smokeOppId,
      })
    },
    onSuccess: async res => {
      setErrMsg('')
      setInitialFrozen(res.initialFrozen)
      setToast('总决赛交稿与热修配置已保存生效。')
      await qc.invalidateQueries({ queryKey: key })
    },
    onError: e => {
      setToast('')
      setErrMsg(e instanceof Error && !('status' in e) ? e.message : partyError(e))
    },
  })

  const teamMut = useMutation({
    mutationFn: ({
      teamId,
      payload,
    }: {
      teamId: string
      payload: Parameters<typeof updateJudgeFinalsTeam>[1]
    }) => updateJudgeFinalsTeam(teamId, payload),
    onSuccess: async () => {
      setErrMsg('')
      setToast('已更新该队决赛状态。')
      await qc.invalidateQueries({ queryKey: key })
    },
    onError: e => {
      setToast('')
      setErrMsg(partyError(e))
    },
  })

  const hotfixCtrlMut = useMutation({
    mutationFn: (payload: Parameters<typeof controlJudgeFinalsHotfix>[0]) =>
      controlJudgeFinalsHotfix(payload),
    onSuccess: async res => {
      setErrMsg('')
      setToast(`热修状态已更新为：${PHASE_TEXT[res.hotfixPhase] ?? res.hotfixPhase}。`)
      await qc.invalidateQueries({ queryKey: key })
    },
    onError: e => {
      setToast('')
      setErrMsg(partyError(e))
    },
  })

  const bindReplayMut = useMutation({
    mutationFn: () => bindJudgeFinalsReplayPack(replayFileName, replayNote),
    onSuccess: async () => {
      setErrMsg('')
      setToast('已绑定上半场公开回放包并完成 SHA-256 校验。')
      await qc.invalidateQueries({ queryKey: key })
    },
    onError: e => {
      setToast('')
      setErrMsg(partyError(e))
    },
  })

  const uploadReplayMut = useMutation({
    mutationFn: (body: FormData) => uploadJudgeFinalsReplayPack(body),
    onSuccess: async () => {
      setErrMsg('')
      setReplayUploadFile(null)
      setToast('已上传并绑定回放包。')
      await qc.invalidateQueries({ queryKey: key })
    },
    onError: e => {
      setToast('')
      setErrMsg(partyError(e))
    },
  })

  const proxyMut = useMutation({
    mutationFn: ({ teamId, body }: { teamId: string; body: FormData }) =>
      proxyUploadJudgeFinalsHotfix(teamId, body),
    onSuccess: async () => {
      setErrMsg('')
      setProxyTeamId(null)
      setProxyFile(null)
      setToast('裁判应急代传成功，已入编译与 30s 基线烟测队列。')
      await qc.invalidateQueries({ queryKey: key })
    },
    onError: e => {
      setToast('')
      setErrMsg(partyError(e))
    },
  })

  useExpireOnUnauthorized(
    q.error ??
      saveCfgMut.error ??
      teamMut.error ??
      hotfixCtrlMut.error ??
      bindReplayMut.error ??
      uploadReplayMut.error ??
      proxyMut.error,
  )

  if (!session.isJudge) return null
  const d = q.data

  return (
    <div id="judge-finals-panel">
      <Panel
        title="线下八强总决赛 · 独立交稿封版与四强热修控制台（/finals）"
        caption="完全隔离初赛封版档案。管理八强初始截稿时间、一键导出 SHA-256 指纹、圈定四强并开启 25 分钟中场热修与回放包下发。"
        action={
          <div className="fn-actions">
            {d && (
              <>
                <span className={`fn-pill ${d.initialEffectivelyFrozen ? 'fn-pill-hot' : 'fn-pill-ok'}`}>
                  {d.initialEffectivelyFrozen ? '初始已封版' : '初始交稿中'}
                </span>
                <span className={`fn-pill ${d.hotfixPhase === 'open' ? 'fn-pill-warn' : 'fn-pill-info'}`}>
                  {PHASE_TEXT[d.hotfixPhase] ?? d.hotfixPhase}
                </span>
              </>
            )}
            <a href="/desk/" className="button button-primary">导播台</a>
            <Link to="/finals" className="button button-secondary">预览专区</Link>
            <Button onClick={toggleCollapsed}>{collapsed ? '展开管理' : '收起'}</Button>
          </div>
        }
      >
        {collapsed ? (
          <p className="fn-collapsed-note">
            总决赛封版与四强热修控制台已收起
            {d
              ? `（八强已手动锁 ${d.summary.initialLockedCount}/${d.summary.totalFinalists}，可出战 ${d.summary.initialReadyCount}/${d.summary.totalFinalists}，四强热修席 ${d.summary.hotfixEligibleCount}）`
              : ''}
            ，点击「展开管理」操作。
          </p>
        ) : q.isPending ? (
          <Pending>正在读取八强总决赛状态…</Pending>
        ) : q.isError || !d ? (
          <ErrorNotice error={q.error} retry={() => void q.refetch()} />
        ) : (
          <>
            {toast && <p role="status" className="notice">{toast}</p>}
            {errMsg && <p role="alert" className="notice notice-error">{errMsg}</p>}

            {deskModeQ.data && (
              <div className="fn-judge-section">
                <h3>零、导播台模式切换（正式模式 / 彩排模式）</h3>
                <div className="fn-actions">
                  <span className={`fn-pill ${deskModeQ.data.mode === 'live' ? 'fn-pill-hot' : 'fn-pill-warn'}`}>
                    当前：{deskModeQ.data.mode === 'live' ? '正式模式（finals-20261228 · 真实八强）' : '彩排模式（rehearsal-1228 · 隔离演练）'}
                  </span>
                  <a href="/desk/" className="button button-primary">打开导播台 (/desk/)</a>
                  <a href="/desk/screen" target="_blank" rel="noreferrer" className="button button-secondary">独立大屏 (/desk/screen)</a>
                  {deskModeQ.data.rehearsalAvailable && (
                    <Button
                      disabled={deskModeMut.isPending}
                      onClick={() => deskModeMut.mutate(deskModeQ.data!.mode === 'live' ? 'rehearsal' : 'live')}
                    >
                      {deskModeMut.isPending
                        ? '切换中…'
                        : deskModeQ.data.mode === 'live'
                          ? '切入彩排模式（隔离演练）'
                          : '切回正式模式（正式比赛）'}
                    </Button>
                  )}
                </div>
              </div>
            )}

            {practiceAccessQ.data && (
              <div className="fn-judge-section">
                <h3>全站练习与对局算力权限（随时一键切换）</h3>
                <p className="fn-compact-meta">
                  正式决赛局（Kind=finals）、四强热修编译与 30s 烟测永远自动插队最前；此开关控制常规练习/自测/官方AI/游乐场对局权限。
                </p>
                <div className="fn-actions">
                  <span
                    className={`fn-pill ${
                      practiceAccessQ.data.mode === 'finalists_only'
                        ? 'fn-pill-ok'
                        : practiceAccessQ.data.mode === 'lock_all'
                          ? 'fn-pill-hot'
                          : 'fn-pill-info'
                    }`}
                  >
                    当前：
                    {practiceAccessQ.data.mode === 'finalists_only'
                      ? '仅八强可对战（非八强已拦截）'
                      : practiceAccessQ.data.mode === 'lock_all'
                        ? '全员暂停练习（仅正式赛与烟测）'
                        : '全站自由开放'}
                  </span>
                  <Button
                    variant={practiceAccessQ.data.mode === 'finalists_only' ? 'primary' : 'secondary'}
                    disabled={practiceAccessMut.isPending || practiceAccessQ.data.mode === 'finalists_only'}
                    onClick={() => practiceAccessMut.mutate('finalists_only')}
                  >
                    仅八强可对战（推荐）
                  </Button>
                  <Button
                    variant={practiceAccessQ.data.mode === 'lock_all' ? 'primary' : 'secondary'}
                    disabled={practiceAccessMut.isPending || practiceAccessQ.data.mode === 'lock_all'}
                    onClick={() => practiceAccessMut.mutate('lock_all')}
                  >
                    全员暂停练习
                  </Button>
                  <Button
                    variant={practiceAccessQ.data.mode === 'open_all' ? 'primary' : 'secondary'}
                    disabled={practiceAccessMut.isPending || practiceAccessQ.data.mode === 'open_all'}
                    onClick={() => practiceAccessMut.mutate('open_all')}
                  >
                    全站恢复开放
                  </Button>
                </div>
              </div>
            )}

            <div className="fn-judge-kpis">
              <div className="fn-judge-kpi">
                <small>决赛识别席位</small>
                <strong className="fn-mono">{d.summary.totalFinalists}</strong>
              </div>
              <div className="fn-judge-kpi">
                <small>已手动锁定基线 A</small>
                <strong className="fn-mono">{d.summary.initialLockedCount}</strong>
              </div>
              <div className="fn-judge-kpi">
                <small>具备可出战基线</small>
                <strong className="fn-mono">{d.summary.initialReadyCount}</strong>
              </div>
              <div className="fn-judge-kpi">
                <small>四强热修资格席</small>
                <strong className="fn-mono">{d.summary.hotfixEligibleCount}</strong>
              </div>
              <div className="fn-judge-kpi">
                <small>四强热修验证升级</small>
                <strong className="fn-mono">{d.summary.hotfixUpgradedCount}</strong>
              </div>
            </div>

            {/* Phase 1 Config */}
            <div className="fn-judge-section">
              <h3>一、阶段一初始封版与基础参数</h3>
              <div className="fn-form">
                <div className="fn-judge-form-grid">
                  <label>
                    初始版本截稿时间（北京时间）
                    <input
                      type="datetime-local"
                      value={deadlineLocal}
                      onChange={e => setDeadlineLocal(e.target.value)}
                    />
                  </label>
                  <label>
                    中场热修时长（分钟）
                    <input
                      type="number"
                      min={5}
                      max={60}
                      value={hotfixMins}
                      onChange={e => setHotfixMins(Number(e.target.value) || 25)}
                    />
                  </label>
                  <label>
                    截止后在途编译宽限（秒）
                    <input
                      type="number"
                      min={0}
                      max={300}
                      value={graceSecs}
                      onChange={e => setGraceSecs(Number(e.target.value) || 60)}
                    />
                  </label>
                </div>

                <div className="fn-judge-form-grid">
                  <label>
                    30s 基线烟测对手 AI（当前：{d.smokeBaselineLabel}）
                    <select value={smokeOppId} onChange={e => setSmokeOppId(e.target.value)}>
                      <option value="">自动选取轻量官方基线（NPC/乐色优先）</option>
                      {d.officialBaselines.map(b => (
                        <option key={b.id} value={b.id}>{b.label}</option>
                      ))}
                    </select>
                  </label>
                  <label className="fn-check-inline">
                    <input
                      type="checkbox"
                      checked={captainOnly}
                      onChange={e => setCaptainOnly(e.target.checked)}
                    />
                    仅允许队长锁定（关闭则队内正式成员均可锁定）
                  </label>
                  <label className="fn-check-inline">
                    <input
                      type="checkbox"
                      checked={initialFrozen}
                      onChange={e => setInitialFrozen(e.target.checked)}
                    />
                    手动强制封板（忽略截稿时间立刻锁定）
                  </label>
                </div>

                <label>
                  决赛专区顶部公告提示语（≤360 字）
                  <textarea value={note} maxLength={360} onChange={e => setNote(e.target.value)} />
                </label>

                <div className="fn-actions">
                  <Button
                    variant="primary"
                    disabled={saveCfgMut.isPending}
                    onClick={() => saveCfgMut.mutate(undefined)}
                  >
                    {saveCfgMut.isPending ? '保存中…' : '保存配置'}
                  </Button>
                  <Button
                    disabled={saveCfgMut.isPending}
                    onClick={() => saveCfgMut.mutate(!d.initialFrozen)}
                  >
                    {d.initialFrozen ? '解除手动初始封板' : '一键手动初始封版'}
                  </Button>
                  <a className="button button-secondary" href="/api/judge/finals/export.csv" download="finals-2026-roster.csv">
                    <Icon name="download" />导出八强封版 CSV
                  </a>
                  <a className="button button-secondary" href="/api/judge/finals/export.json" target="_blank" rel="noreferrer">
                    <Icon name="external" />查看 JSON 指纹
                  </a>
                </div>
              </div>
            </div>

            {/* Phase 2 Hotfix Control & Replay Pack */}
            <div className="fn-judge-section">
              <h3>二、阶段二四强中场热修控制与上半场回放包下发</h3>
              <div className="fn-two-col">
                <div className="fn-card fn-card-muted">
                  <h3>热修窗口一键播控</h3>
                  <p className="fn-compact-meta">
                    先在下方名单勾选晋级四强的 4 支队伍，确认回放包已就绪后再点击开启。
                    {d.hotfixEndUtc && (
                      <> 当前热修截止：<strong className="fn-mono">{describeBeijing(d.hotfixEndUtc)}</strong></>
                    )}
                  </p>
                  <div className="fn-actions">
                    <Button
                      variant="primary"
                      disabled={hotfixCtrlMut.isPending}
                      onClick={() =>
                        hotfixCtrlMut.mutate({ action: 'open', durationMinutes: hotfixMins })
                      }
                    >
                      开启四强热修（{hotfixMins} 分钟）
                    </Button>
                    <Button
                      disabled={hotfixCtrlMut.isPending || d.hotfixPhase !== 'open'}
                      onClick={() => hotfixCtrlMut.mutate({ action: 'extend', extraMinutes: 5 })}
                    >
                      顺延 +5 分钟
                    </Button>
                    <Button
                      disabled={hotfixCtrlMut.isPending || d.hotfixPhase === 'idle'}
                      onClick={() => hotfixCtrlMut.mutate({ action: 'seal' })}
                    >
                      立即二次封版
                    </Button>
                    <Button
                      disabled={hotfixCtrlMut.isPending || d.hotfixPhase === 'idle'}
                      onClick={() => hotfixCtrlMut.mutate({ action: 'reset' })}
                    >
                      重置热修状态
                    </Button>
                  </div>
                </div>

                <div className="fn-card fn-card-muted">
                  <h3>上半场 1–10 轮回放包绑定</h3>
                  {d.replayPack ? (
                    <p className="fn-compact-meta fn-mono">
                      已绑定：{d.replayPack.fileName}（SHA-256: {d.replayPack.sha256.slice(0, 16)}…）
                    </p>
                  ) : (
                    <p className="fn-compact-meta">尚未绑定回放包（大文件请放至服务器 finals-portal/replays/ 后下拉绑定）。</p>
                  )}
                  <div className="fn-form">
                    <div className="fn-actions">
                      <select
                        value={replayFileName}
                        onChange={e => setReplayFileName(e.target.value)}
                      >
                        <option value="">选择服务器 replays 目录已有文件</option>
                        {d.availableReplayFiles.map(f => (
                          <option key={f.fileName} value={f.fileName}>
                            {f.fileName} ({Math.max(1, Math.round(f.bytes / 1024))} KiB)
                          </option>
                        ))}
                      </select>
                      <Button
                        disabled={!replayFileName || bindReplayMut.isPending}
                        onClick={() => bindReplayMut.mutate()}
                      >
                        绑定并校验 SHA-256
                      </Button>
                    </div>
                    <div className="fn-actions">
                      <input
                        type="file"
                        accept=".zip,.gz"
                        onChange={e => setReplayUploadFile(e.target.files?.[0] ?? null)}
                      />
                      <Button
                        disabled={!replayUploadFile || uploadReplayMut.isPending}
                        onClick={() => {
                          if (!replayUploadFile) return
                          const fd = new FormData()
                          fd.set('file', replayUploadFile)
                          fd.set('note', replayNote)
                          uploadReplayMut.mutate(fd)
                        }}
                      >
                        上传小测试包（≤512KiB）
                      </Button>
                    </div>
                  </div>
                </div>
              </div>
            </div>

            {/* Eight-Team Live Table */}
            <div className="fn-judge-section">
              <h3>三、八强实时交稿、四强热修资格与离线代传</h3>
              <div className="fn-judge-table-wrap">
                <table className="fn-judge-table">
                  <thead>
                    <tr>
                      <th>种子与队伍</th>
                      <th>初始封版（基线 A）</th>
                      <th>当前生效出战版</th>
                      <th>四强热修与操作</th>
                    </tr>
                  </thead>
                  <tbody>
                    {d.teams.map(t => (
                      <tr key={t.teamId}>
                        <td>
                          <strong>{t.isTest ? '[测试]' : `#${t.seed}`} {t.teamName}</strong>
                          <p className="fn-compact-meta">{t.pool} · 可用版本 {t.readyCount}</p>
                        </td>
                        <td>
                          <div>
                            <span
                              className={`fn-pill ${
                                t.initialStatus === 'locked'
                                  ? 'fn-pill-ok'
                                  : t.initialStatus === 'fallback'
                                    ? 'fn-pill-warn'
                                    : 'fn-pill-hot'
                              }`}
                            >
                              {t.initialStatus === 'locked'
                                ? '已手动锁定'
                                : t.initialStatus === 'fallback'
                                  ? '兜底最新 ready'
                                  : '缺失可用版'}
                            </span>
                          </div>
                          <p className="fn-compact-meta">
                            {t.baseline ? t.baseline.label : '—'}
                          </p>
                          {t.baseline && (
                            <code className="fn-hash fn-mono">{t.baseline.sourceHash.slice(0, 14)}…</code>
                          )}
                        </td>
                        <td>
                          <strong>{t.effective ? t.effective.label : '—'}</strong>
                          <p className="fn-compact-meta">
                            {t.effectiveMode === 'hotfix_verified'
                              ? '热修已通过验证升级'
                              : t.effectiveMode === 'reverted_to_baseline'
                                ? '选手主动退回基线 A'
                                : '沿用基线 A'}
                            {t.hotfixAttempts.length > 0 ? ` · 热修提交 ${t.hotfixAttempts.length} 次` : ''}
                          </p>
                        </td>
                        <td>
                          <div className="fn-actions">
                            <label className="fn-check-inline">
                              <input
                                type="checkbox"
                                checked={t.hotfixEligible}
                                disabled={teamMut.isPending}
                                onChange={e =>
                                  teamMut.mutate({
                                    teamId: t.teamId,
                                    payload: { hotfixEligible: e.target.checked },
                                  })
                                }
                              />
                              晋级四强热修
                            </label>
                            <Button
                              disabled={teamMut.isPending}
                              onClick={() =>
                                teamMut.mutate({
                                  teamId: t.teamId,
                                  payload: { initialOverrideOpen: !t.initialOverrideOpen },
                                })
                              }
                            >
                              {t.initialOverrideOpen ? '关闭迟交补锁' : '开放迟交补锁'}
                            </Button>
                            <Button
                              onClick={() =>
                                setProxyTeamId(prev => (prev === t.teamId ? null : t.teamId))
                              }
                            >
                              离线代传
                            </Button>
                          </div>
                          {proxyTeamId === t.teamId && (
                            <div className="fn-proxy-box">
                              <small>裁判应急代传（自动入热修编译烟测）：</small>
                              <input
                                type="file"
                                accept=".cpp,.zip"
                                onChange={e => setProxyFile(e.target.files?.[0] ?? null)}
                              />
                              <div className="fn-actions">
                                <Button
                                  variant="primary"
                                  disabled={!proxyFile || proxyMut.isPending}
                                  onClick={() => {
                                    if (!proxyFile) return
                                    const fd = new FormData()
                                    fd.set('file', proxyFile)
                                    proxyMut.mutate({ teamId: t.teamId, body: fd })
                                  }}
                                >
                                  确认代传
                                </Button>
                                <Button onClick={() => setProxyTeamId(null)}>取消</Button>
                              </div>
                            </div>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          </>
        )}
      </Panel>
    </div>
  )
}
