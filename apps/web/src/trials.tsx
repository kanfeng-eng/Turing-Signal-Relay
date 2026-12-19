import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { ApiError } from './api'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { OwnVersion } from './challenges'
import { apiGet, apiPost, featureErrorMessage, newRequestKey } from './r4-modules-api'
import type { FeatureEligibility, TrialsOverviewData } from './r4-modules-api'
import { Button, Empty, ErrorNotice, Heading, Icon, Panel, Pending } from './ui'
import { describeBeijing } from './judge-api'
import './r4-modules.css'

function NetScore({ text, halfPoints }: { text: string | null; halfPoints: number | null }) {
  if (text === null || halfPoints === null) return <span className="muted">未挑战</span>
  const cls = halfPoints > 0 ? 'r4-score-pos' : halfPoints < 0 ? 'r4-score-neg' : 'r4-score-zero'
  return <span className={cls}>{text}</span>
}

function usePersistedFold(storageKey: string, defaultFolded: boolean): [boolean, () => void] {
  const [folded, setFolded] = useState<boolean>(() => {
    try {
      const saved = window.localStorage.getItem(storageKey)
      if (saved === '1') return true
      if (saved === '0') return false
    } catch {}
    return defaultFolded
  })
  const toggle = () => {
    setFolded(prev => {
      const next = !prev
      try {
        window.localStorage.setItem(storageKey, next ? '1' : '0')
      } catch {}
      return next
    })
  }
  return [folded, toggle]
}

export function TrialsPage({ session }: { session: Session }) {
  const nav = useNavigate()
  const client = useQueryClient()
  const challengeKeys = useRef<Map<string, string>>(new Map())

  const [ownVersion, setOwnVersion] = useState('')
  const [busyTarget, setBusyTarget] = useState<string | null>(null)
  const [actionError, setActionError] = useState('')
  const [selectedBoardKey, setSelectedBoardKey] = useState<string>('')

  const [showName, setShowName] = useState(false)
  const [showVersion, setShowVersion] = useState(false)
  const [listingMode, setListingMode] = useState<'default' | 'always' | 'hidden'>('default')
  const [privacyBusy, setPrivacyBusy] = useState(false)
  const [privacyNotice, setPrivacyNotice] = useState('')
  const [privacyError, setPrivacyError] = useState('')

  const [foldHunts, toggleFoldHunts] = usePersistedFold(
    session.isJudge ? 'tsr-fold-judge-hunts' : 'tsr-fold-team-hunts',
    false,
  )
  const [foldResets, toggleFoldResets] = usePersistedFold(
    session.isJudge ? 'tsr-fold-judge-resets' : 'tsr-fold-team-resets',
    session.isJudge,
  )
  const [foldAuditTip, toggleFoldAuditTip] = usePersistedFold('tsr-fold-judge-audit-tip', true)
  const [foldDims, toggleFoldDims] = usePersistedFold('tsr-fold-trials-dims', false)

  const overview = useQuery({
    queryKey: [...scope(session), 'trials-overview'],
    queryFn: ({ signal }) => apiGet<TrialsOverviewData>('/api/trials/overview', signal),
    retry: false,
  })
  const eligibility = useQuery({
    queryKey: [...scope(session), 'practice-eligibility'],
    queryFn: ({ signal }) => apiGet<FeatureEligibility>('/api/lobby/eligibility', signal),
    enabled: !session.isJudge && session.teamId !== null,
  })
  useExpireOnUnauthorized(overview.error ?? eligibility.error)

  useEffect(() => {
    const prefs = overview.data?.leaderboard.own?.preferences
    if (!prefs) return
    setShowName(prefs.showTeamName)
    setShowVersion(prefs.showVersion)
    setListingMode(prefs.optInLeaderboard === true ? 'always' : prefs.optInLeaderboard === false ? 'hidden' : 'default')
  }, [overview.data])

  const disabled = overview.error instanceof ApiError && overview.error.status === 404
  const canLaunch = !session.isJudge && Boolean(eligibility.data?.eligible) && (eligibility.data?.available ?? 0) > 0 && Boolean(ownVersion)

  const handleChallenge = async (opponentId: string) => {
    if (!ownVersion) {
      setActionError('请先在页面顶部选择一个已编译通过的本队 AI 版本。')
      return
    }
    if (busyTarget) return
    setBusyTarget(opponentId); setActionError('')
    const sig = `${ownVersion}:${opponentId}`
    let reqKey = challengeKeys.current.get(sig)
    if (!reqKey) { reqKey = newRequestKey(); challengeKeys.current.set(sig, reqKey) }
    try {
      const res = await apiPost<{ id?: string; matchId?: string }>('/api/official-ai/challenges', {
        ownSubmissionId: ownVersion,
        opponentId,
        requestKey: reqKey,
      })
      challengeKeys.current.delete(sig)
      const matchId = res.id ?? res.matchId
      await client.invalidateQueries({ queryKey: scope(session) })
      if (matchId) {
        void nav({ to: '/matches/$matchId', params: { matchId }, search: { game: 1 } })
      }
    } catch (err) {
      setActionError(featureErrorMessage(err))
    } finally {
      setBusyTarget(null)
    }
  }

  const handleSavePrivacy = async (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault()
    if (privacyBusy) return
    setPrivacyBusy(true); setPrivacyNotice(''); setPrivacyError('')
    try {
      await apiPost('/api/trials/privacy', {
        showTeamName: showName,
        showVersion,
        optInLeaderboard: listingMode === 'always' ? true : listingMode === 'hidden' ? false : null,
      })
      setPrivacyNotice('排行榜隐私与上榜偏好已更新。')
      await overview.refetch()
    } catch (err) {
      setPrivacyError(featureErrorMessage(err))
    } finally {
      setPrivacyBusy(false)
    }
  }

  const data = overview.data
  const bosses = data?.classicAndBoss.bosses?.length
    ? data.classicAndBoss.bosses
    : data?.classicAndBoss.boss ? [data.classicAndBoss.boss] : []
  const leaderboards = data?.leaderboards?.length
    ? data.leaderboards
    : data?.leaderboard ? [data.leaderboard] : []
  const activeBoard = leaderboards.find(b => (b.bossKey ?? b.bossLabel) === selectedBoardKey) ?? leaderboards[0]
  const totalAvailable = (data?.dimensions ?? []).reduce((a, d) => a + d.availableCount, 0)
  const totalCleared = (data?.dimensions ?? []).reduce((a, d) => a + d.clearedCount, 0)

  return (
    <>
      <Heading
        channel="官方试炼"
        title="官方 AI 试炼场"
        detail="六大战术维度三阶正交考官、常规梯度与反套路彩蛋对手，以及活体自主进化总关主 poeT-Evo 与静止关主 poeT 1.0.0 / poeM 5.0.0 / 4.0.0 动态破关榜。"
        right={
          <div className="inline-actions">
            <Link to="/practice" className="button button-secondary">常规练习页</Link>
            <Button onClick={() => void overview.refetch()} disabled={overview.isFetching}>刷新试炼场</Button>
          </div>
        }
      />

      {actionError && <p role="alert" className="notice notice-error">{actionError}</p>}

      {overview.isPending ? (
        <Pending>正在读取官方 AI 试炼目录与关主榜…</Pending>
      ) : disabled ? (
        <Empty title="当前环境未开启官方 AI 试炼场">官方 AI 开关关闭时不开放试炼与挑战队列。</Empty>
      ) : overview.isError || !data ? (
        <ErrorNotice error={overview.error} retry={() => void overview.refetch()} />
      ) : (
        <>
          {data.evoCutover && (
            <div role="status" className="r4-evo-cutover-banner" data-testid="evo-cutover-banner">
              <strong>⚡ 活体关主进化倒计时：poeT-Evo {data.evoCutover.nextVersion}（第 {data.evoCutover.generation} 代）已通过验收</strong>
              <span>
                将于 <strong>{describeBeijing(data.evoCutover.scheduledCutoverUtc)}</strong> 换代上线并清零本期 `poeT-Evo` 破关榜（换代前已开打的对局仍计入本代荣誉殿堂，请抓紧完成 3 场冲刺！）。
                {data.evoCutover.behavioralBadge && <> 风格微调：<span className="quiet-tag">{data.evoCutover.behavioralBadge}</span></>}
              </span>
            </div>
          )}

          {data.recentHunts && data.recentHunts.length > 0 && (
            <div role="status" className="notice r4-fold-notice" data-testid="evo-recent-hunts">
              <div className="r4-fold-head">
                <strong>
                  {session.isJudge
                    ? `🎯 活体关主主动巡猎动态（最近 ${data.recentHunts.length} 场 · 仅空闲时段发起，不占练习名额、不计入排行榜）`
                    : '🎯 活体关主点名切磋：poeT-Evo 在评测空闲时段主动向本队已公开试炼版本发起了巡猎切磋（不占练习名额、不影响破关榜成绩）'}
                </strong>
                <button
                  type="button"
                  className="r4-fold-btn"
                  aria-expanded={!foldHunts}
                  onClick={toggleFoldHunts}
                >
                  {foldHunts ? `展开动态（${data.recentHunts.length} 场）` : '收起'}
                </button>
              </div>
              {!foldHunts && (
                <ul className="r4-reset-list">
                  {data.recentHunts.map(h => (
                    <li key={h.matchId}>
                      {session.isJudge && h.teamName ? <><strong>{h.teamName}</strong> · </> : null}
                      <span className="mono">{h.ownVersionLabel}</span> vs <span className="mono">{h.bossVersionLabel}</span>
                      {' · '}{describeBeijing(h.createdUtc)}{' · '}
                      {h.status === 'completed' && h.netScoreText !== null && h.netHalfPoints !== null
                        ? <>本队净分 <NetScore text={h.netScoreText} halfPoints={h.netHalfPoints} /></>
                        : h.status === 'failed'
                          ? <span className="status status-failed">处理失败</span>
                          : h.status === 'queued'
                            ? <span className="muted">排队让路中（待队列空闲）</span>
                            : <span className="muted">对局进行中</span>}
                      {' · '}
                      <Link to="/matches/$matchId" params={{ matchId: h.matchId }} search={{ game: 1 }} className="plain-link">
                        查看战报与回放 →
                      </Link>
                    </li>
                  ))}
                </ul>
              )}
            </div>
          )}

          {data.boardResetNotices && data.boardResetNotices.length > 0 && (
            <div role="alert" className="notice notice-error r4-fold-notice" data-testid="boss-reset-notices">
              <div className="r4-fold-head">
                <strong>
                  {session.isJudge
                    ? `裁判提示：已执行重复种子刷榜成绩清零（共 ${data.boardResetNotices.length} 条记录）`
                    : `【总关主榜合规提醒】本队部分总关主排行榜成绩已被系统清零（共 ${data.boardResetNotices.length} 条）`}
                </strong>
                <button
                  type="button"
                  className="r4-fold-btn"
                  aria-expanded={!foldResets}
                  onClick={toggleFoldResets}
                >
                  {foldResets ? `展开详情（${data.boardResetNotices.length} 条）` : '收起'}
                </button>
              </div>
              {!foldResets && (
                session.isJudge ? (
                  <ul className="r4-reset-list">
                    {data.boardResetNotices.map((n, i) => (
                      <li key={i}><strong>{n.teamName}</strong>（{n.bossLabel}）：{n.reason}</li>
                    ))}
                  </ul>
                ) : (
                  <ul className="r4-reset-list">
                    {data.boardResetNotices.map((n, i) => (
                      <li key={i}>
                        <strong>{n.bossLabel}</strong>：{n.reason}（历史对局与回放完整保留；请使用系统随机种子重新完成至少 3 场不同种子有效双局以恢复上榜资格，复测同一种子仅限调试、不再计入任何关主榜。）
                      </li>
                    ))}
                  </ul>
                )
              )}
            </div>
          )}

          {session.isJudge ? (
            <div role="status" className="notice r4-fold-notice">
              <div className="r4-fold-head">
                <strong>裁判审计视角</strong>
                <button
                  type="button"
                  className="r4-fold-btn"
                  aria-expanded={!foldAuditTip}
                  onClick={toggleFoldAuditTip}
                >
                  {foldAuditTip ? '展开说明' : '收起'}
                </button>
              </div>
              {!foldAuditTip && (
                <span>
                  可核查 7 张卡片的官方 AI 绑定状态，并分别查看 poeT-Evo、poeT 1.0.0 与 poeM 5.0.0 / 4.0.0 独立排行榜中全部队伍的真实队名、版本与隐私设置（含负分与未公开条目）。
                </span>
              )}
            </div>
          ) : (
            <Panel title="本队出战配置" caption="统一选定一个已编译通过的本队版本，点击下方任意维度档位或关主即可直接进入练习队列。">
              <div className="r4-trials-toolbar">
                <OwnVersion session={session} label="本队出战 AI 版本（7 卡共用）" value={ownVersion} onChange={setOwnVersion} />
                <div className="r4-trials-queue">
                  <span className="muted"><small>本队练习名额</small></span>
                  <strong className="mono">
                    {eligibility.data?.eligible
                      ? `${eligibility.data.active} / ${eligibility.data.limit} 场进行中`
                      : '未加入有效队伍'}
                  </strong>
                  <small className="muted">
                    {!eligibility.data?.eligible
                      ? '加入具备参赛资格的队伍后可发起试炼。'
                      : eligibility.data.available > 0
                        ? `当前还可排队 ${eligibility.data.available} 场；试炼与自测、跨队约战共用名额。`
                        : '练习名额已满，请等待当前对局完成后再发起。'}
                  </small>
                </div>
              </div>
            </Panel>
          )}

          <div className="r4-board-head">
            <div>
              <h2>六维三阶官方考官（卡片 1 – 6）</h2>
              <p className="muted"><small>六个正交战术维度，每维设一阶·砥砺、二阶·精锐、三阶·宗师三档，用于精准定位短板。</small></p>
            </div>
            <div className="r4-jt-btn-row">
              <span className="mono muted">
                {session.isJudge ? `已绑定 ${totalAvailable} / 18 考官` : `已破关 ${totalCleared} / ${totalAvailable || 18} 档位`}
              </span>
              <button
                type="button"
                className="r4-fold-btn"
                aria-expanded={!foldDims}
                onClick={toggleFoldDims}
              >
                {foldDims ? '展开六维考官' : '收起'}
              </button>
            </div>
          </div>

          {!foldDims && (
          <section className="r4-trials-grid" aria-label="六个官方试炼维度" data-testid="trials-dimensions">
            {data.dimensions.map(dim => (
              <article key={dim.code} className="r4-dim-card" data-testid={`dim-card-${dim.code}`}>
                <div className="r4-dim-head">
                  <div>
                    <span className="r4-code-chip">{dim.code}</span>
                    <h3>{dim.name}<span className="r4-dim-tagline">{dim.tagline}</span></h3>
                  </div>
                  <span className={`status ${dim.clearedCount === 3 ? 'status-completed' : 'status-default'}`}>
                    {session.isJudge ? `${dim.availableCount}/3 就绪` : `${dim.clearedCount}/3 破关`}
                  </span>
                </div>
                <p className="r4-dim-summary">{dim.summary}</p>
                <div className="r4-tier-list">
                  {dim.tiers.map(tier => (
                    <div key={tier.tier} className={`r4-tier-row ${tier.ownCleared ? 'is-cleared' : ''}`}>
                      <div className="r4-tier-info">
                        <strong>{tier.rankTag} · {tier.label}</strong>
                        <small>
                          {tier.available
                            ? session.isJudge
                              ? <span className="mono">{tier.version || '已绑定'}</span>
                              : <>最佳净分：<NetScore text={tier.ownBestNetText} halfPoints={tier.ownBestNetHalfPoints} /></>
                            : '待导入'}
                        </small>
                      </div>
                      {session.isJudge ? (
                        <span className={`status ${tier.available ? 'status-ready' : 'status-queued'}`}>
                          {tier.available ? '已就绪' : '未绑定'}
                        </span>
                      ) : tier.available && tier.submissionId ? (
                        <Button
                          disabled={!canLaunch || busyTarget !== null}
                          onClick={() => void handleChallenge(tier.submissionId!)}
                        >
                          {busyTarget === tier.submissionId ? '排队中…' : '挑战'}
                        </Button>
                      ) : (
                        <span className="muted"><small>未开放</small></span>
                      )}
                    </div>
                  ))}
                </div>
              </article>
            ))}
          </section>
          )}

          <Panel
            title="卡片 7 · 常规基准、彩蛋 AI 与赛季总关主"
            caption="左侧为常规三档官方梯度与反套路干扰彩蛋对手，右侧为活体自主进化总关主 poeT-Evo（换代自动清零本期榜并归档历代荣誉殿堂）与静止关主 poeT 1.0.0 / poeM 5.0.0 / 4.0.0。"
            action={<span className="r4-code-chip">CARD 07</span>}
          >
            <div className="r4-card7-split">
              <div>
                <h3>常规梯度 &amp; 反套路彩蛋 AI</h3>
                <p className="muted"><small>包含经典阶梯基准与特殊干扰压测对手，适合新版本冒烟、基线对照与抗干扰极限测试。</small></p>
                <div className="r4-tier-list" data-testid="trials-classics">
                  {data.classicAndBoss.classics.length === 0 ? (
                    <p className="muted">暂未导入常规梯度官方对手。</p>
                  ) : (
                    data.classicAndBoss.classics.map(bot => (
                      <div key={bot.submissionId} className={`r4-tier-row ${bot.ownCleared ? 'is-cleared' : ''}`}>
                        <div className="r4-tier-info">
                          <strong>{bot.displayName} {bot.version && <span className="quiet-tag mono">{bot.version}</span>}</strong>
                          <small>
                            {session.isJudge
                              ? (bot.description || '已就绪')
                              : <>最佳净分：<NetScore text={bot.ownBestNetText} halfPoints={bot.ownBestNetHalfPoints} />{bot.description ? ` · ${bot.description}` : ''}</>}
                          </small>
                        </div>
                        {session.isJudge ? (
                          <span className="status status-ready">已就绪</span>
                        ) : (
                          <Button
                            disabled={!canLaunch || busyTarget !== null}
                            onClick={() => void handleChallenge(bot.submissionId)}
                          >
                            {busyTarget === bot.submissionId ? '排队中…' : '挑战'}
                          </Button>
                        )}
                      </div>
                    ))
                  )}
                </div>
              </div>

              <div className="r4-boss-stack" data-testid="trials-boss-panel">
                {bosses.map((bossItem, idx) => {
                  const bossKey = bossItem.key ?? `${bossItem.displayName}-${bossItem.version}`
                  const isCurrentBoard = (activeBoard?.bossKey ?? activeBoard?.bossLabel) === bossKey
                  return (
                    <div key={bossKey} className={`r4-boss-box ${idx > 0 ? 'is-legacy' : ''}`} data-testid={`boss-card-${bossKey}`}>
                      <div>
                        <div className="r4-boss-top">
                          <span className="r4-boss-badge">{bossItem.badge ?? (idx === 0 ? 'NEXT-GEN BOSS' : 'LEGACY BOSS')}</span>
                          {leaderboards.length > 1 && (
                            <button
                              type="button"
                              className={`r4-boss-board-link ${isCurrentBoard ? 'is-active' : ''}`}
                              onClick={() => setSelectedBoardKey(bossKey)}
                            >
                              {isCurrentBoard ? `当前榜单（${bossItem.totalListed ?? 0} 队）` : `切到该榜（${bossItem.totalListed ?? 0} 队）`}
                            </button>
                          )}
                        </div>
                        <h3>{bossItem.displayName} {bossItem.version} · {bossItem.tagline}</h3>
                        <p>{bossItem.summary}</p>
                      </div>
                      <div className="r4-boss-foot">
                        <small>
                          {session.isJudge
                            ? `独立榜公开在榜 ${bossItem.totalListed ?? 0} 支队伍`
                            : <>近 {bossItem.ownSampleCount || 3} 场动态均分：<NetScore text={bossItem.ownBestNetText} halfPoints={bossItem.ownBestNetHalfPoints} />
                              {bossItem.ownSampleCount ? `（最新 ${bossItem.ownLatestNetText}）` : ''}</>}
                        </small>
                        {session.isJudge ? (
                          <span className="status status-ready">{bossItem.available ? '关主已就绪' : '尚未导入'}</span>
                        ) : bossItem.available && bossItem.submissionId ? (
                          <Button
                            variant={idx === 0 ? 'primary' : 'secondary'}
                            disabled={!canLaunch || busyTarget !== null}
                            data-testid={idx === 0 ? 'challenge-boss-btn' : `challenge-boss-${bossKey}`}
                            onClick={() => void handleChallenge(bossItem.submissionId!)}
                          >
                            {busyTarget === bossItem.submissionId
                              ? '正在排队…'
                              : `挑战 ${bossItem.displayName} ${bossItem.version}`}
                            <Icon name="arrow" />
                          </Button>
                        ) : (
                          <Button disabled>关主尚未导入</Button>
                        )}
                      </div>
                    </div>
                  )
                })}
              </div>
            </div>

            {activeBoard && (
              <div className="r4-board-wrap" data-testid="boss-leaderboard">
                <div className="r4-board-head">
                  <div>
                    <h3>{activeBoard.bossLabel} · 动态净胜分排行榜（近 {activeBoard.windowSize ?? 3} 场均分）</h3>
                    <p className="muted"><small>须对阵 {activeBoard.bossLabel} 使用系统随机种子完成至少 {activeBoard.windowSize ?? 3} 场不同种子的完赛双局方可上榜；严格取最近 {activeBoard.windowSize ?? 3} 场有效双局净胜分的滑动均值（复用/重复同一种子复测仅限调试，不计入任何关主榜）；默认除分数外全部匿名，均分 &lt; 0 默认不上榜，可自主切换。</small></p>
                  </div>
                  <div className="r4-board-head-right">
                    {leaderboards.length > 1 && (
                      <div className="r4-seg-tabs" role="tablist" aria-label="切换关主独立榜单">
                        {leaderboards.map(board => {
                          const key = board.bossKey ?? board.bossLabel
                          const active = (activeBoard.bossKey ?? activeBoard.bossLabel) === key
                          return (
                            <button
                              key={key}
                              type="button"
                              role="tab"
                              aria-selected={active}
                              className={`r4-seg-btn ${active ? 'is-active' : ''}`}
                              onClick={() => setSelectedBoardKey(key)}
                            >
                              {board.bossLabel} 榜（{board.totalListed}）
                            </button>
                          )
                        })}
                      </div>
                    )}
                    <span className="mono muted">公开上榜 {activeBoard.totalListed} 队</span>
                  </div>
                </div>

                {!session.isJudge && activeBoard.own && (
                  <div className="r4-privacy-bar" data-testid="trials-privacy-bar">
                    <div className="r4-privacy-meta">
                      <span>本队匿名代号：<strong className="mono">{activeBoard.own.callsign}</strong></span>
                      <span>
                        对 {activeBoard.bossLabel} 近 {activeBoard.own.sampleCount || (activeBoard.windowSize ?? 3)} 场动态均分：
                        <strong>
                          {activeBoard.own.hasPlayed
                            ? <NetScore text={activeBoard.own.netScoreText} halfPoints={activeBoard.own.netHalfPoints} />
                            : '尚未完赛'}
                        </strong>
                        {activeBoard.own.hasPlayed && activeBoard.own.latestNetScoreText && (
                          <small className="muted">（最新一场 {activeBoard.own.latestNetScoreText}）</small>
                        )}
                      </span>
                      <span className={`status ${activeBoard.own.listedPublicly ? 'status-completed' : 'status-queued'}`}>
                        {!activeBoard.own.hasPlayed
                          ? `尚未挑战 ${activeBoard.bossLabel}`
                          : (activeBoard.own.sampleCount ?? 0) < (activeBoard.windowSize ?? 3)
                            ? `未满 ${activeBoard.windowSize ?? 3} 场暂不上榜（${activeBoard.own.sampleCount ?? 0}/${activeBoard.windowSize ?? 3}）`
                            : activeBoard.own.listedPublicly
                              ? `已上榜 · 当前第 #${activeBoard.own.publicRank}`
                              : (activeBoard.own.netHalfPoints ?? 0) < 0
                                ? '负分默认未上榜'
                                : '已设为不上榜'}
                      </span>
                    </div>
                    <form className="r4-privacy-form" onSubmit={e => void handleSavePrivacy(e)}>
                      <label className="r4-check-row">
                        <input type="checkbox" data-testid="privacy-show-name" checked={showName} onChange={e => setShowName(e.target.checked)} />
                        <span>公开本队队名</span>
                      </label>
                      <label className="r4-check-row">
                        <input type="checkbox" data-testid="privacy-show-version" checked={showVersion} onChange={e => setShowVersion(e.target.checked)} />
                        <span>公开上榜版本</span>
                      </label>
                      <label className="r4-privacy-select">
                        <span>上榜设置</span>
                        <select
                          data-testid="privacy-listing-mode"
                          value={listingMode}
                          onChange={e => setListingMode(e.target.value as 'default' | 'always' | 'hidden')}
                        >
                          <option value="default">默认（净分 ≥ 0 上榜，负分不上榜）</option>
                          <option value="always">允许上榜（含负分）</option>
                          <option value="hidden">隐藏不上榜（仅自己与裁判可见）</option>
                        </select>
                      </label>
                      <Button type="submit" disabled={privacyBusy} data-testid="privacy-save-btn">
                        {privacyBusy ? '保存中…' : '保存榜单偏好'}
                      </Button>
                    </form>
                    {privacyNotice && <p role="status" className="notice">{privacyNotice}</p>}
                    {privacyError && <p role="alert" className="notice notice-error">{privacyError}</p>}
                  </div>
                )}

                <div className="table-wrap">
                  <table className="match-table">
                    <thead>
                      <tr>
                        <th scope="col">排名</th>
                        <th scope="col">参赛方</th>
                        <th scope="col">最新出战版本</th>
                        <th scope="col">近 {activeBoard.windowSize ?? 3} 场动态净分（含最新一场）</th>
                        {session.isJudge && <th scope="col">裁判核查（真实队名 / 版本 / 隐私状态）</th>}
                      </tr>
                    </thead>
                    <tbody>
                      {activeBoard.entries.length === 0 ? (
                        <tr>
                          <td colSpan={session.isJudge ? 5 : 4} className="muted">
                            {activeBoard.bossLabel} 暂无公开上榜记录。击败 {activeBoard.bossLabel}（净胜分 ≥ 0）将默认匿名上榜，负分也可自主开启上榜。
                          </td>
                        </tr>
                      ) : (
                        activeBoard.entries.map((row, idx) => (
                          <tr
                            key={`${activeBoard.bossLabel}-${row.displayName}-${idx}`}
                            className={row.isOwn ? 'r4-own-row' : session.isJudge && !row.listedPublicly ? 'r4-hidden-row' : ''}
                          >
                            <td>
                              {row.rank !== null
                                ? <span className={`r4-rank-badge ${row.rank <= 3 ? 'is-top' : ''}`}>#{row.rank}</span>
                                : <span className="muted">未上榜</span>}
                            </td>
                            <td>
                              <strong>{row.displayName}</strong>
                              {row.isOwn && <> <span className="instrument-tag">本队</span></>}
                              {row.isAnonymousName && <> <small className="muted">匿名</small></>}
                            </td>
                            <td>
                              {row.isVersionHidden
                                ? <span className="muted">已隐藏</span>
                                : <span className="quiet-tag mono">{row.versionLabel}</span>}
                            </td>
                            <td>
                              <NetScore text={row.netScoreText} halfPoints={row.netHalfPoints} />
                              {row.sampleCount ? <> <span className="quiet-tag mono">近{row.sampleCount}场</span></> : null}
                              {row.latestNetScoreText && <> <small className="muted">最新 {row.latestNetScoreText}</small></>}
                              {row.isNegativeOptIn && <> <small className="muted">自主展示</small></>}
                            </td>
                            {session.isJudge && (
                              <td>
                                <strong>{row.judgeTeamName}</strong> · <span className="quiet-tag mono">{row.judgeVersionLabel}</span>
                                <div><small className="muted">{row.privacyNote}</small></div>
                              </td>
                            )}
                          </tr>
                        ))
                      )}
                    </tbody>
                  </table>
                </div>

                {activeBoard.bossKey === 'poet-evo' && data.evoHallOfFame && data.evoHallOfFame.length > 0 && (
                  <div className="r4-hof-wrap" data-testid="evo-hall-of-fame">
                    <h4>poeT-Evo 历代进化荣誉殿堂（已归档版本正净分破关前 3）</h4>
                    <div className="r4-hof-grid">
                      {data.evoHallOfFame.map(gen => (
                        <div key={gen.submissionId} className="r4-hof-card">
                          <div className="r4-hof-head">
                            <strong>poeT-Evo {gen.version}</strong>
                            <small className="muted">共 {gen.totalCleared} 队正净分破关 · 归档于 {describeBeijing(gen.retiredUtc)}</small>
                          </div>
                          {gen.top3.length === 0 ? (
                            <p className="muted"><small>该代在位期间尚无满 3 场正净分破关记录。</small></p>
                          ) : (
                            <ol className="r4-hof-list">
                              {gen.top3.map(w => (
                                <li key={w.rank}>
                                  <span><strong>#{w.rank}</strong> {w.displayName} <small className="muted">({w.versionLabel})</small></span>
                                  <span className="r4-pos mono">{w.netScoreText}</span>
                                </li>
                              ))}
                            </ol>
                          )}
                        </div>
                      ))}
                    </div>
                  </div>
                )}
              </div>
            )}
          </Panel>
        </>
      )}
    </>
  )
}
