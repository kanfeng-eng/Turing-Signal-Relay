import { useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { lobby } from './api'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { featureErrorMessage } from './r4-modules-api'
import { Button, Empty, ErrorNotice, Pending, Status, formatTime } from './ui'
import {
  drawMysteryBox,
  fightOpenChallenge,
  fightPlayerNpc,
  getIncomingOpenChallenges,
  getMysteryBox,
  getOpenChallenges,
  getPlayerNpcs,
  saveNpcConsent,
  saveOpenChallenge,
} from './playground-api'
import { playShortwaveSfx, useCardTilt } from './playground-fx'
import './playground.css'

type PlaygroundTab = 'open' | 'npc' | 'mystery'
type TierFilter = 'all' | 'top8' | 'rank_9_20' | 'rank_21_40' | 'rank_41_61' | 'exhibition'

const TAB_INDEX: Record<PlaygroundTab, number> = { open: 0, npc: 1, mystery: 2 }

const raritySubLabel: Record<string, string> = {
  SSR: '八强频段',
  SR: '强队频段',
  R: '初赛正选',
  N: '历史切片',
}

const rarityLabel: Record<string, string> = {
  SSR: 'SSR · 八强频段',
  SR: 'SR · 强队频段',
  R: 'R · 初赛正选',
  N: 'N · 历史切片',
}

const tierNeedlePos: Record<string, string> = {
  N: '16%',
  R: '46%',
  SR: '74%',
  SSR: '93%',
}

const outcomeLabel: Record<string, string> = {
  win: '胜',
  loss: '负',
  draw: '平',
}

const npcStatusLabel: Record<string, string> = {
  defeated: '已胜出',
  attempted: '曾交手',
  unplayed: '未交手',
  self: '本队影子',
}

function tierPillClass(tier: string) {
  if (tier === 'SSR') return 'pg-pill pg-mono pg-pill-ssr'
  if (tier === 'SR') return 'pg-pill pg-mono pg-pill-sr'
  if (tier === 'R') return 'pg-pill pg-mono pg-pill-r'
  return 'pg-pill pg-mono pg-pill-n'
}

function specimenClass(tier: string) {
  if (tier === 'top8') return 'pg-specimen pg-specimen-top8'
  if (tier === 'rank_9_20') return 'pg-specimen pg-specimen-sr'
  return 'pg-specimen'
}

export function PlaygroundPage({ session, initialTab }: { session: Session; initialTab?: PlaygroundTab }) {
  const client = useQueryClient()
  const baseKey = [...scope(session), 'playground'] as const
  const [tab, setTab] = useState<PlaygroundTab>(initialTab ?? 'open')
  const [ownSubId, setOwnSubId] = useState('')
  const [busyKey, setBusyKey] = useState('')
  const [notice, setNotice] = useState('')
  const [errorMsg, setErrorMsg] = useState('')
  const [sfxEnabled, setSfxEnabled] = useState(true)

  // Drawers
  const [openConfigExpanded, setOpenConfigExpanded] = useState(false)
  const [incomingExpanded, setIncomingExpanded] = useState(false)
  const [npcConsentExpanded, setNpcConsentExpanded] = useState(false)
  const [tierFilter, setTierFilter] = useState<TierFilter>('all')

  // Open-challenge own config state
  const [ocEnabled, setOcEnabled] = useState(false)
  const [ocSubId, setOcSubId] = useState('')
  const [ocAnonTeam, setOcAnonTeam] = useState(false)
  const [ocAnonVer, setOcAnonVer] = useState(false)
  const [ocTagline, setOcTagline] = useState('')
  const [ocHydrated, setOcHydrated] = useState(false)

  // NPC consent form state
  const [npcEnabled, setNpcEnabled] = useState(false)
  const [npcCry, setNpcCry] = useState('')
  const [npcRiskAck, setNpcRiskAck] = useState(false)
  const [npcHydrated, setNpcHydrated] = useState(false)

  // Mystery Box choreography state
  const [capsuleFlipped, setCapsuleFlipped] = useState(false)
  const [replayPulse, setReplayPulse] = useState(0)
  const [expandedLogs, setExpandedLogs] = useState<Record<string, boolean>>({})
  const prevTopStatusRef = useRef<{ id: string; status: string } | null>(null)

  const tiltStation = useCardTilt(5)
  const tiltSpecimen = useCardTilt(7)
  const tiltCapsule = useCardTilt(6)
  const canFight = !session.isJudge && !!session.teamId

  const versionsQ = useQuery({
    queryKey: [...scope(session), 'playground-versions'],
    queryFn: ({ signal }) => lobby('', false, 1, signal),
    enabled: canFight,
  })

  const openQ = useQuery({
    queryKey: [...baseKey, 'open'],
    queryFn: ({ signal }) => getOpenChallenges(signal),
    refetchInterval: tab === 'open' ? 12000 : false,
  })

  const incomingQ = useQuery({
    queryKey: [...baseKey, 'open-incoming'],
    queryFn: ({ signal }) => getIncomingOpenChallenges(signal),
    enabled: canFight && tab === 'open' && incomingExpanded,
    refetchInterval: incomingExpanded ? 15000 : false,
  })

  const npcQ = useQuery({
    queryKey: [...baseKey, 'npc'],
    queryFn: ({ signal }) => getPlayerNpcs(signal),
    enabled: tab === 'npc' || tab === 'open',
    refetchInterval: tab === 'npc' ? 15000 : false,
  })

  const mysteryQ = useQuery({
    queryKey: [...baseKey, 'mystery'],
    queryFn: ({ signal }) => getMysteryBox(signal),
    enabled: tab === 'mystery' || tab === 'open',
    refetchInterval: query => (tab === 'mystery' && query.state.data?.inFlight ? 2500 : tab === 'mystery' ? 12000 : false),
  })

  useExpireOnUnauthorized(versionsQ.error || openQ.error || npcQ.error || mysteryQ.error)

  const selectableVersions = useMemo(
    () => (versionsQ.data?.versions ?? []).filter(v => v.canSelect),
    [versionsQ.data],
  )

  useEffect(() => {
    if (!ownSubId && selectableVersions.length > 0) {
      setOwnSubId(selectableVersions[0]!.id)
    }
  }, [ownSubId, selectableVersions])

  useEffect(() => {
    const cfg = openQ.data?.ownConfig
    if (cfg && !ocHydrated) {
      setOcEnabled(cfg.enabled)
      setOcSubId(cfg.submissionId || selectableVersions[0]?.id || '')
      setOcAnonTeam(cfg.anonymousTeam)
      setOcAnonVer(cfg.anonymousVersion)
      setOcTagline(cfg.tagline)
      setOcHydrated(true)
    }
  }, [openQ.data, ocHydrated, selectableVersions])

  useEffect(() => {
    const own = npcQ.data?.ownNpc
    if (own && !npcHydrated) {
      setNpcEnabled(own.enabled)
      setNpcCry(own.battleCry)
      setNpcHydrated(true)
    }
  }, [npcQ.data, npcHydrated])

  // Detect Mystery Box live settlement -> trigger 3D flip + SFX + auto-expand latest telegraph
  const latestMystery = mysteryQ.data?.history[0] ?? null
  useEffect(() => {
    if (!latestMystery) return
    const prev = prevTopStatusRef.current
    if (!prev) {
      prevTopStatusRef.current = { id: latestMystery.id, status: latestMystery.status }
      if (latestMystery.status === 'completed') {
        setCapsuleFlipped(true)
        setExpandedLogs(cur => ({ ...cur, [latestMystery.id]: true }))
      } else {
        setCapsuleFlipped(false)
      }
      return
    }
    if (prev.id !== latestMystery.id) {
      prevTopStatusRef.current = { id: latestMystery.id, status: latestMystery.status }
      if (latestMystery.status === 'completed') {
        setCapsuleFlipped(false)
        setTimeout(() => {
          setCapsuleFlipped(true)
          playShortwaveSfx(
            latestMystery.rarityTier === 'SSR' ? 'reveal-ssr' : latestMystery.rarityTier === 'SR' ? 'reveal-rare' : 'reveal-common',
            sfxEnabled,
          )
        }, 120)
        setExpandedLogs(cur => ({ ...cur, [latestMystery.id]: true }))
      } else {
        setCapsuleFlipped(false)
      }
      return
    }
    if (prev.status !== 'completed' && latestMystery.status === 'completed') {
      prevTopStatusRef.current = { id: latestMystery.id, status: latestMystery.status }
      setCapsuleFlipped(true)
      setExpandedLogs(cur => ({ ...cur, [latestMystery.id]: true }))
      playShortwaveSfx(
        latestMystery.rarityTier === 'SSR' ? 'reveal-ssr' : latestMystery.rarityTier === 'SR' ? 'reveal-rare' : 'reveal-common',
        sfxEnabled,
      )
    }
  }, [latestMystery, sfxEnabled])

  const filteredNpcs = useMemo(() => {
    const list = npcQ.data?.npcs ?? []
    if (tierFilter === 'all') return list
    return list.filter(item => item.tier === tierFilter)
  }, [npcQ.data, tierFilter])

  const clearFeedback = () => {
    setErrorMsg('')
    setNotice('')
  }

  const switchTab = (next: PlaygroundTab) => {
    clearFeedback()
    playShortwaveSfx('click', sfxEnabled)
    setTab(next)
  }

  const handleSaveOpenConfig = async () => {
    if (busyKey) return
    clearFeedback()
    setBusyKey('save-open')
    try {
      const saved = await saveOpenChallenge({
        enabled: ocEnabled,
        submissionId: ocSubId || ownSubId,
        anonymousTeam: ocAnonTeam,
        anonymousVersion: ocAnonTeam || ocAnonVer,
        tagline: ocTagline,
      })
      setOcEnabled(saved.enabled)
      setOcSubId(saved.submissionId)
      setOcAnonTeam(saved.anonymousTeam)
      setOcAnonVer(saved.anonymousVersion)
      setOcTagline(saved.tagline)
      setNotice(saved.enabled ? '已开启本队自动约战，其他队伍可直接向你发起切磋。' : '已关闭本队自动约战。')
      playShortwaveSfx('click', sfxEnabled)
      await client.invalidateQueries({ queryKey: [...baseKey, 'open'] })
    } catch (e) {
      setErrorMsg(featureErrorMessage(e))
    } finally {
      setBusyKey('')
    }
  }

  const handleFightOpen = async (listingId: string) => {
    if (busyKey || !ownSubId) return
    clearFeedback()
    setBusyKey('open:' + listingId)
    playShortwaveSfx('tune', sfxEnabled)
    try {
      const res = await fightOpenChallenge(listingId, ownSubId)
      setNotice('自动约战已入队，可前往「我的比赛」查看进度（对局编号 ' + res.matchId.slice(0, 8) + '）。')
      await client.invalidateQueries({ queryKey: [...scope(session), 'matches'] })
    } catch (e) {
      setErrorMsg(featureErrorMessage(e))
    } finally {
      setBusyKey('')
    }
  }

  const handleSaveNpcConsent = async () => {
    if (busyKey) return
    clearFeedback()
    setBusyKey('save-npc')
    try {
      const saved = await saveNpcConsent({
        enabled: npcEnabled,
        battleCry: npcCry,
        confirmPreFinalsRisk: npcRiskAck,
      })
      setNpcEnabled(saved.enabled)
      setNpcCry(saved.battleCry)
      setNotice(saved.enabled ? '已将本队初赛终版开放至初赛图鉴。' : '已关闭本队初赛影子授权。')
      playShortwaveSfx('click', sfxEnabled)
      await client.invalidateQueries({ queryKey: [...baseKey, 'npc'] })
    } catch (e) {
      setErrorMsg(featureErrorMessage(e))
    } finally {
      setBusyKey('')
    }
  }

  const handleFightNpc = async (teamId: string, teamName: string) => {
    if (busyKey || !ownSubId) return
    clearFeedback()
    setBusyKey('npc:' + teamId)
    playShortwaveSfx('tune', sfxEnabled)
    try {
      const res = await fightPlayerNpc(teamId, ownSubId)
      setNotice(`已向「${teamName}」的初赛影子发起切磋（对局编号 ${res.matchId.slice(0, 8)}）。`)
      await client.invalidateQueries({ queryKey: [...scope(session), 'matches'] })
      setTimeout(() => {
        void client.invalidateQueries({ queryKey: [...baseKey, 'npc'] })
      }, 2800)
    } catch (e) {
      setErrorMsg(featureErrorMessage(e))
    } finally {
      setBusyKey('')
    }
  }

  const handleDrawMystery = async () => {
    if (busyKey || !ownSubId) return
    clearFeedback()
    setBusyKey('mystery-draw')
    setCapsuleFlipped(false)
    playShortwaveSfx('tune', sfxEnabled)
    try {
      const res = await drawMysteryBox(ownSubId)
      setNotice(`加密频段已锁频（${rarityLabel[res.rarityTier] ?? res.rarityTier}），正在双局换边评测，结算后自动拆封短波战报。`)
      await client.invalidateQueries({ queryKey: [...baseKey, 'mystery'] })
      await client.invalidateQueries({ queryKey: [...scope(session), 'matches'] })
    } catch (e) {
      setErrorMsg(featureErrorMessage(e))
    } finally {
      setBusyKey('')
    }
  }

  const handleReplayReveal = () => {
    if (!latestMystery || latestMystery.status !== 'completed') return
    setCapsuleFlipped(false)
    playShortwaveSfx('tune', sfxEnabled)
    setTimeout(() => {
      setCapsuleFlipped(true)
      setReplayPulse(n => n + 1)
      playShortwaveSfx(
        latestMystery.rarityTier === 'SSR' ? 'reveal-ssr' : latestMystery.rarityTier === 'SR' ? 'reveal-rare' : 'reveal-common',
        sfxEnabled,
      )
    }, 420)
  }

  const isTuning = busyKey === 'mystery-draw' || Boolean(mysteryQ.data?.inFlight)
  const activeTier = latestMystery?.rarityTier ?? ''
  const receiverStage = isTuning ? 'tuning' : latestMystery && capsuleFlipped ? 'revealed' : 'idle'
  const needlePos = activeTier ? tierNeedlePos[activeTier] ?? '46%' : '18%'

  // Circular gauge math for NPC Pokédex
  const dexPct =
    npcQ.data && npcQ.data.challengeableTotal > 0
      ? Math.round((100 * npcQ.data.defeatedCount) / npcQ.data.challengeableTotal)
      : 0
  const ringCirc = 2 * Math.PI * 22
  const ringOffset = ringCirc * (1 - dexPct / 100)

  return (
    <div className="pg-page">
      {/* Unified Alpine Shortwave Masthead */}
      <header className="pg-masthead">
        <div className="pg-masthead-top">
          <div className="pg-title-block">
            <span className="pg-eyebrow pg-mono">
              <span className={'pg-beacon ' + (isTuning ? 'pg-beacon-live' : '')} aria-hidden="true" />
              SIGNAL RELAY · POST-PRELIMS OBSERVATORY
            </span>
            <h1>赛后游乐场</h1>
            <p>免确认自动约战、61 队初赛影子图鉴与加密短波信号盲盒</p>
          </div>

          <div className="pg-tabs" role="tablist" aria-label="游乐场玩法切换">
            <span
              className="pg-tab-glider"
              aria-hidden="true"
              style={{ transform: `translateX(${TAB_INDEX[tab] * 100}%)` }}
            />
            <button
              type="button"
              role="tab"
              className="pg-tab"
              aria-selected={tab === 'open'}
              onClick={() => switchTab('open')}
            >
              自动约战
              {openQ.data && <span className="pg-tab-count pg-mono">{openQ.data.listings.length}</span>}
            </button>
            <button
              type="button"
              role="tab"
              className="pg-tab"
              aria-selected={tab === 'npc'}
              onClick={() => switchTab('npc')}
            >
              初赛图鉴
              {npcQ.data && <span className="pg-tab-count pg-mono">{npcQ.data.enabledTotal}</span>}
            </button>
            <button
              type="button"
              role="tab"
              className="pg-tab"
              aria-selected={tab === 'mystery'}
              onClick={() => switchTab('mystery')}
            >
              信号盲盒
              {mysteryQ.data && <span className="pg-tab-count pg-mono">{mysteryQ.data.remainingToday}</span>}
            </button>
          </div>
        </div>

        {canFight && (
          <div className="pg-loadout">
            <label className="pg-version-pick">
              <span className="pg-version-label">本队出战版本</span>
              <select value={ownSubId} onChange={e => setOwnSubId(e.target.value)} aria-label="本队出战版本">
                {selectableVersions.length === 0 && <option value="">暂无已编译通过的版本</option>}
                {selectableVersions.map(v => (
                  <option key={v.id} value={v.id}>
                    {v.name} · {v.version || '旧版本'}
                  </option>
                ))}
              </select>
            </label>
            <div className="pg-loadout-actions">
              <button
                type="button"
                className="pg-sfx-btn"
                aria-pressed={sfxEnabled}
                onClick={() => {
                  const next = !sfxEnabled
                  setSfxEnabled(next)
                  if (next) playShortwaveSfx('click', true)
                }}
              >
                <span aria-hidden="true">{sfxEnabled ? '●' : '○'}</span>
                短波音效 {sfxEnabled ? '开' : '关'}
              </button>
              <Link to="/matches" search={{}} className="plain-link">我的比赛 →</Link>
            </div>
          </div>
        )}
      </header>

      {errorMsg && <p className="notice notice-error" role="alert">{errorMsg}</p>}
      {notice && <p className="notice" role="status">{notice}</p>}

      {/* ==================== TAB 1: Open Auto-Challenge ==================== */}
      {tab === 'open' && (
        <div className="pg-panel" key="panel-open">
          {canFight && (
            <div className="pg-dock-grid">
              <button
                type="button"
                className="pg-dock-card"
                aria-expanded={openConfigExpanded}
                onClick={() => {
                  playShortwaveSfx('click', sfxEnabled)
                  setOpenConfigExpanded(x => !x)
                }}
              >
                <div className="pg-dock-main">
                  <span className="pg-dock-title">
                    <span
                      className={'pg-beacon ' + (openQ.data?.ownConfig.enabled ? 'pg-beacon-live' : '')}
                      style={openQ.data?.ownConfig.enabled ? undefined : { background: '#94a0bc', animation: 'none' }}
                      aria-hidden="true"
                    />
                    本队自动约战 · {openQ.data?.ownConfig.enabled ? '在线接战' : '已关闭'}
                  </span>
                  <span className="pg-sub">
                    {openQ.data?.ownConfig.enabled
                      ? openQ.data.ownConfig.anonymousTeam
                        ? `匿名电台 #${openQ.data.ownConfig.aliasCode} · 版本已隐藏`
                        : '已对外开放免确认切磋'
                      : '开启后其他队伍无需确认即可直接向你发起切磋'}
                  </span>
                </div>
                <span className="pg-dock-cta">{openConfigExpanded ? '收起' : '配置'}</span>
              </button>

              <button
                type="button"
                className="pg-dock-card"
                aria-expanded={incomingExpanded}
                onClick={() => {
                  playShortwaveSfx('click', sfxEnabled)
                  setIncomingExpanded(x => !x)
                }}
              >
                <div className="pg-dock-main">
                  <span className="pg-dock-title">收到的自动约战记录</span>
                  <span className="pg-sub">独立收纳，不占用主「我的比赛」列表</span>
                </div>
                <span className="pg-dock-cta">{incomingExpanded ? '收起' : '查看'}</span>
              </button>
            </div>
          )}

          {canFight && openConfigExpanded && (
            <section className="pg-drawer">
              <div className="pg-checks">
                <label>
                  <input type="checkbox" checked={ocEnabled} onChange={e => setOcEnabled(e.target.checked)} />
                  允许其他队伍免确认直接发起切磋
                </label>
                <label>
                  <input
                    type="checkbox"
                    checked={ocAnonTeam}
                    onChange={e => {
                      setOcAnonTeam(e.target.checked)
                      if (e.target.checked) setOcAnonVer(true)
                    }}
                  />
                  匿名队伍名称（同步隐藏版本号）
                </label>
                <label>
                  <input
                    type="checkbox"
                    checked={ocAnonTeam || ocAnonVer}
                    disabled={ocAnonTeam}
                    onChange={e => setOcAnonVer(e.target.checked)}
                  />
                  仅隐藏版本号
                </label>
              </div>
              <div className="pg-form-grid">
                <label className="pg-field">
                  <span>对外开放的守擂版本</span>
                  <select value={ocSubId} onChange={e => setOcSubId(e.target.value)}>
                    <option value="">请选择版本</option>
                    {selectableVersions.map(v => (
                      <option key={v.id} value={v.id}>{v.name} · {v.version || '旧版本'}</option>
                    ))}
                  </select>
                </label>
                <label className="pg-field">
                  <span>给挑战者的简短说明（最多 40 字，选填）</span>
                  <input
                    type="text"
                    maxLength={40}
                    value={ocTagline}
                    onChange={e => setOcTagline(e.target.value)}
                    placeholder="例如：欢迎测试前线波次与雷暴稳定性"
                  />
                </label>
              </div>
              <div>
                <Button variant="primary" className="pg-btn-spring" disabled={busyKey === 'save-open'} onClick={() => void handleSaveOpenConfig()}>
                  {busyKey === 'save-open' ? '正在保存…' : '保存自动约战配置'}
                </Button>
              </div>
            </section>
          )}

          {canFight && incomingExpanded && (
            <section className="pg-drawer">
              {incomingQ.isPending && <Pending>正在加载收到的切磋记录…</Pending>}
              {incomingQ.isError && <ErrorNotice error={incomingQ.error} retry={() => void incomingQ.refetch()} />}
              {incomingQ.data && incomingQ.data.matches.length === 0 && (
                <p className="pg-sub">暂未收到其他队伍发起的自动约战。</p>
              )}
              {incomingQ.data && incomingQ.data.matches.length > 0 && (
                <div className="pg-incoming-list">
                  {incomingQ.data.matches.map(m => (
                    <div key={m.id} className="pg-incoming-row">
                      <div>
                        <strong>{m.challengerName}</strong>
                        <span className="pg-sub"> · {m.challengerVersion} 对阵我方 {m.ownVersion}</span>
                      </div>
                      <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                        <Status value={m.status} />
                        {m.verdict && (
                          <span className={'pg-pill ' + (m.verdict === 'win' ? 'pg-pill-win' : m.verdict === 'loss' ? 'pg-pill-loss' : '')}>
                            我方{outcomeLabel[m.verdict]}
                          </span>
                        )}
                        <span className="pg-sub pg-mono">{formatTime(m.createdUtc)}</span>
                        <Link to="/matches/$matchId" params={{ matchId: m.id }} search={{ game: 1 }} className="plain-link">回放</Link>
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </section>
          )}

          <div className="pg-section-bar">
            <h2>
              在线约战电台
              {openQ.data && <span className="pg-pill pg-mono">{openQ.data.listings.length} 在线</span>}
            </h2>
            <span className="pg-sub">即点即战 · 双局换边 Bo2</span>
          </div>

          {openQ.isPending && <Pending>正在扫描在线自动约战电台…</Pending>}
          {openQ.isError && <ErrorNotice error={openQ.error} retry={() => void openQ.refetch()} />}
          {openQ.data && openQ.data.listings.length === 0 && (
            <Empty title="暂无开启自动约战的队伍">点击上方「本队自动约战」成为今天第一座在线约战电台。</Empty>
          )}
          {openQ.data && openQ.data.listings.length > 0 && (
            <div className="pg-open-grid">
              {openQ.data.listings.map((item, idx) => (
                <article
                  key={item.listingId}
                  className={'pg-station-card ' + (item.anonymousTeam ? 'pg-station-anon' : '')}
                  style={{ '--i': idx } as CSSProperties}
                  onPointerMove={tiltStation.onPointerMove}
                  onPointerLeave={tiltStation.onPointerLeave}
                >
                  <div className="pg-station-top">
                    <div className="pg-station-id">
                      <div className="pg-station-avatar pg-mono" aria-hidden="true">
                        {item.anonymousTeam ? 'RF' : item.prelimRank ? `#${item.prelimRank}` : item.displayName.slice(0, 2)}
                      </div>
                      <div className="pg-station-name">
                        <strong title={item.displayName}>{item.displayName}</strong>
                        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
                          {item.prelimRank && <span className="pg-pill pg-mono">初赛 #{item.prelimRank}</span>}
                          {item.anonymousTeam && <span className="pg-pill">匿名电台</span>}
                          {item.isSelf && <span className="pg-pill pg-pill-accent">本队</span>}
                        </div>
                      </div>
                    </div>
                    <span className="pg-eq" aria-hidden="true">
                      <i /><i /><i /><i />
                    </span>
                  </div>

                  {item.tagline && <p className="pg-station-quote">{item.tagline}</p>}

                  <div className="pg-station-foot">
                    <div style={{ display: 'grid', gap: 2 }}>
                      <span className="pg-sub">版本：{item.versionLabel}</span>
                      <span className="pg-sub pg-mono">更新 {formatTime(item.updatedUtc)}</span>
                    </div>
                    {canFight && !item.isSelf && (
                      <Button
                        variant="primary"
                        className="pg-btn-spring"
                        disabled={!ownSubId || busyKey !== ''}
                        onClick={() => void handleFightOpen(item.listingId)}
                      >
                        {busyKey === 'open:' + item.listingId ? '接通中…' : '立即开战'}
                      </Button>
                    )}
                  </div>
                </article>
              ))}
            </div>
          )}
        </div>
      )}

      {/* ==================== TAB 2: Player Ghost NPC Pokédex ==================== */}
      {tab === 'npc' && (
        <div className="pg-panel" key="panel-npc">
          {npcQ.data && (
            <div className="pg-dex-bento">
              <div className="pg-dex-gauge">
                <div className="pg-ring-wrap">
                  <svg className="pg-ring-svg" viewBox="0 0 56 56" aria-hidden="true">
                    <defs>
                      <linearGradient id="pgRingGrad" x1="0%" y1="0%" x2="100%" y2="100%">
                        <stop offset="0%" stopColor="#5274f8" />
                        <stop offset="100%" stopColor="#1e9688" />
                      </linearGradient>
                    </defs>
                    <circle className="pg-ring-bg" cx="28" cy="28" r="22" />
                    <circle
                      className="pg-ring-fg"
                      cx="28"
                      cy="28"
                      r="22"
                      strokeDasharray={ringCirc}
                      strokeDashoffset={ringOffset}
                    />
                  </svg>
                  <span className="pg-ring-val pg-mono">{dexPct}%</span>
                </div>
                <div className="pg-dex-info">
                  <strong className="pg-mono">
                    初赛图鉴 · 已胜出 {npcQ.data.defeatedCount} / {npcQ.data.challengeableTotal}
                  </strong>
                  <span className="pg-sub">
                    全服已授权开放 {npcQ.data.enabledTotal} / {npcQ.data.catalogTotal} 支初赛影子 · 悬停卡片感受 3D 徽章折射
                  </span>
                  <div className="pg-dex-bar" aria-hidden="true">
                    <div className="pg-dex-bar-fill" style={{ width: `${dexPct}%` }} />
                  </div>
                </div>
              </div>

              {npcQ.data.ownNpc ? (
                <button
                  type="button"
                  className="pg-dock-card"
                  aria-expanded={npcConsentExpanded}
                  onClick={() => {
                    playShortwaveSfx('click', sfxEnabled)
                    setNpcConsentExpanded(x => !x)
                  }}
                >
                  <div className="pg-dock-main">
                    <span className="pg-dock-title">
                      <span
                        className={'pg-beacon ' + (npcQ.data.ownNpc.enabled ? 'pg-beacon-live' : '')}
                        style={npcQ.data.ownNpc.enabled ? undefined : { background: '#94a0bc', animation: 'none' }}
                        aria-hidden="true"
                      />
                      本队影子（{npcQ.data.ownNpc.tier === 'exhibition' ? '展演特邀' : `#${npcQ.data.ownNpc.prelimRank}`}）· {npcQ.data.ownNpc.enabled ? '已开放' : '未开放'}
                    </span>
                    <span className="pg-sub">{npcQ.data.ownNpc.styleLabel} · 随时可开启或关闭</span>
                  </div>
                  <span className="pg-dock-cta">
                    {npcConsentExpanded ? '收起' : npcQ.data.isCaptain ? '队长管理' : '本队徽章'}
                  </span>
                </button>
              ) : (
                <div className="pg-dock-card" style={{ cursor: 'default' }}>
                  <div className="pg-dock-main">
                    <span className="pg-dock-title">初赛影子收藏说明</span>
                    <span className="pg-sub">每枚几何徽章均由初赛 60 场胜负与六维雷达参数化生成</span>
                  </div>
                </div>
              )}
            </div>
          )}

          {npcQ.data?.ownNpc && npcConsentExpanded && (
            <section className="pg-drawer">
              <div style={{ display: 'flex', flexWrap: 'wrap', gap: 16, alignItems: 'center' }}>
                <div className="pg-emblem-mini">
                  <img src={npcQ.data.ownNpc.emblemUrl} alt="本队初赛徽章" />
                </div>
                <div style={{ flex: '1 1 220px', display: 'grid', gap: 5 }}>
                  <strong>{npcQ.data.ownNpc.teamName} · {npcQ.data.ownNpc.styleLabel}</strong>
                  <p className="pg-sub" style={{ margin: 0 }}>
                    外环 60 刻度记录初赛 60 场胜负，内芯 6 维星图编码初赛公开战绩与迭代节奏；同源矢量徽章将同步收录至赛季个人档案。
                  </p>
                </div>
              </div>
              {npcQ.data.ownNpc.isTop8 && (
                <div className="pg-archive-note">
                  档案提示：本队已晋级线下双败决赛。初赛影子切磋允许挑战方查看己方视角回放，建议待线下决赛结束后再开启授权。
                </div>
              )}
              {npcQ.data.isCaptain ? (
                <>
                  <div className="pg-checks">
                    <label>
                      <input type="checkbox" checked={npcEnabled} onChange={e => setNpcEnabled(e.target.checked)} />
                      同意将本队初赛终版开放为图鉴影子，供全服切磋（随时可关闭）
                    </label>
                    {npcQ.data.ownNpc.isTop8 && npcEnabled && (
                      <label>
                        <input type="checkbox" checked={npcRiskAck} onChange={e => setNpcRiskAck(e.target.checked)} />
                        已知悉决赛前开放回放风险，确认开放
                      </label>
                    )}
                  </div>
                  <label className="pg-field">
                    <span>留给挑战者的一句话（最多 30 字，选填）</span>
                    <input
                      type="text"
                      maxLength={30}
                      value={npcCry}
                      onChange={e => setNpcCry(e.target.value)}
                      placeholder="例如：3600 帧后再见分晓"
                    />
                  </label>
                  <div>
                    <Button
                      variant="primary"
                      className="pg-btn-spring"
                      disabled={busyKey === 'save-npc' || (npcQ.data.ownNpc.isTop8 && npcEnabled && !npcRiskAck)}
                      onClick={() => void handleSaveNpcConsent()}
                    >
                      {busyKey === 'save-npc' ? '正在保存…' : '保存授权设置'}
                    </Button>
                  </div>
                </>
              ) : (
                <p className="pg-sub">仅队长可开启或关闭本队的初赛影子授权。</p>
              )}
            </section>
          )}

          <div className="pg-filter-row" role="group" aria-label="按初赛分段筛选">
            {([
              ['all', '全部已开放'],
              ['top8', '八强 · 霜金箔'],
              ['rank_9_20', '9–20 名'],
              ['rank_21_40', '21–40 名'],
              ['rank_41_61', '41–61 名'],
              ['exhibition', '展演特邀 · EX'],
            ] as const).map(([key, label]) => (
              <button
                key={key}
                type="button"
                className="pg-filter-btn"
                aria-pressed={tierFilter === key}
                onClick={() => {
                  playShortwaveSfx('click', sfxEnabled)
                  setTierFilter(key)
                }}
              >
                {label}
              </button>
            ))}
          </div>

          {npcQ.isPending && <Pending>正在加载初赛影子图鉴…</Pending>}
          {npcQ.isError && <ErrorNotice error={npcQ.error} retry={() => void npcQ.refetch()} />}
          {npcQ.data && filteredNpcs.length === 0 && (
            <Empty title="该分段暂无已开放的初赛影子">已完赛队伍的队长可在上方「队长管理」将初赛终版开放为图鉴影子。</Empty>
          )}
          {npcQ.data && filteredNpcs.length > 0 && (
            <div className="pg-specimen-grid">
              {filteredNpcs.map((npc, idx) => (
                <article
                  key={npc.teamId}
                  className={specimenClass(npc.tier)}
                  style={{ '--i': idx } as CSSProperties}
                  onPointerMove={tiltSpecimen.onPointerMove}
                  onPointerLeave={tiltSpecimen.onPointerLeave}
                >
                  <div className="pg-specimen-head">
                    <span className="pg-rank-code pg-mono">
                      {npc.tier === 'exhibition' ? (
                        <>EX<span className="pg-pill pg-pill-accent">展演特邀</span></>
                      ) : (
                        <>
                          NO.{String(npc.prelimRank).padStart(2, '0')}
                          {npc.tier === 'top8' && <span className="pg-pill pg-pill-ssr">八强</span>}
                        </>
                      )}
                    </span>
                    <span
                      className={
                        'pg-pill ' +
                        (npc.viewerStatus === 'defeated'
                          ? 'pg-pill-win'
                          : npc.viewerStatus === 'self'
                            ? 'pg-pill-accent'
                            : '')
                      }
                    >
                      {npcStatusLabel[npc.viewerStatus] ?? npc.viewerStatus}
                    </span>
                  </div>

                  <div className="pg-emblem-stage">
                    <span className="pg-emblem-reticle" aria-hidden="true" />
                    <img src={npc.emblemUrl} alt={npc.tier === 'exhibition' ? `${npc.teamName} 展演特邀徽章` : `初赛第 ${npc.prelimRank} 名徽章`} />
                  </div>

                  <div className="pg-specimen-meta">
                    <div className="pg-specimen-name" title={npc.teamName}>{npc.teamName}</div>
                    <div className="pg-specimen-tags">
                      <span>{npc.styleLabel}</span>
                      <span className="pg-mono">· 初赛 {npc.seriesWins} 胜 {npc.seriesLosses} 负</span>
                    </div>
                    {npc.battleCry && <p className="pg-specimen-cry">{npc.battleCry}</p>}
                  </div>

                  <div className="pg-specimen-foot">
                    <span className="pg-sub pg-mono">
                      {npc.totalChallenges > 0
                        ? `迎战 ${npc.totalChallenges} · 守擂 ${npc.defenseWinRate}%`
                        : '尚无挑战记录'}
                    </span>
                    {canFight && !npc.isSelf && (
                      <Button
                        variant={npc.tier === 'top8' ? 'primary' : 'secondary'}
                        className="pg-btn-spring"
                        disabled={!ownSubId || busyKey !== ''}
                        onClick={() => void handleFightNpc(npc.teamId, npc.teamName)}
                      >
                        {busyKey === 'npc:' + npc.teamId ? '接通中…' : '发起切磋'}
                      </Button>
                    )}
                  </div>
                </article>
              ))}
            </div>
          )}
        </div>
      )}

      {/* ==================== TAB 3: Mystery Box 4-Act Shortwave Stage ==================== */}
      {tab === 'mystery' && (
        <div className="pg-panel" key="panel-mystery">
          {mysteryQ.isPending && <Pending>正在校准短波接收机…</Pending>}
          {mysteryQ.isError && <ErrorNotice error={mysteryQ.error} retry={() => void mysteryQ.refetch()} />}
          {mysteryQ.data && (
            <>
              <div className="pg-mystery-bento">
                {/* Left: Interactive Shortwave Receiver + 3D Flippable Capsule */}
                <section
                  className="pg-receiver"
                  data-stage={receiverStage}
                  data-tier={activeTier || 'NONE'}
                >
                  <div className="pg-scope-bg" aria-hidden="true">
                    <svg className="pg-scope-svg" viewBox="0 0 640 280" preserveAspectRatio="none">
                      <path
                        className="pg-wave-a"
                        d="M 0 152 Q 40 96, 80 152 T 160 152 T 240 152 T 320 152 T 400 152 T 480 152 T 560 152 T 640 152"
                      />
                      <path
                        className="pg-wave-b"
                        d="M 0 176 Q 55 128, 110 176 T 220 176 T 330 176 T 440 176 T 550 176 T 660 176"
                      />
                    </svg>
                  </div>

                  <div className="pg-receiver-left">
                    <div className="pg-freq-scale">
                      <div className="pg-freq-ticks pg-mono">
                        <span>7.04 · N</span>
                        <span>9.60 · R</span>
                        <span>12.18 · SR</span>
                        <span>14.32 · SSR</span>
                      </div>
                      <div className="pg-freq-rail">
                        <span
                          className="pg-freq-needle"
                          style={{ '--needle-pos': needlePos } as CSSProperties}
                        />
                      </div>
                    </div>

                    <div className="pg-receiver-copy">
                      <h2>
                        {isTuning
                          ? '正在截获未知短波频段…'
                          : latestMystery && capsuleFlipped
                            ? `最近一局 · ${rarityLabel[latestMystery.rarityTier] ?? latestMystery.rarityTier}`
                            : '加密短波信号盲盒'}
                      </h2>
                      <p className="pg-sub">
                        全池涵盖初赛 61 支正式队伍（先等概率抽队再抽历史切片）。结算后仅保留胜负、4 维定性体检与 6 段短波战报，不留回放、不暴露种子且不可复测。
                      </p>
                    </div>

                    <div className="pg-rate-strip">
                      <span className="pg-pill pg-mono pg-pill-ssr">SSR {mysteryQ.data.rates.ssr}%</span>
                      <span className="pg-pill pg-mono pg-pill-sr">SR {mysteryQ.data.rates.sr}%</span>
                      <span className="pg-pill pg-mono pg-pill-r">R {mysteryQ.data.rates.r}%</span>
                      <span className="pg-pill pg-mono pg-pill-n">N {mysteryQ.data.rates.n}%</span>
                    </div>

                    <div className="pg-draw-actions">
                      {canFight && (
                        <Button
                          variant="primary"
                          className="pg-draw-trigger pg-btn-spring"
                          disabled={
                            !ownSubId ||
                            busyKey !== '' ||
                            mysteryQ.data.inFlight ||
                            mysteryQ.data.remainingToday <= 0
                          }
                          onClick={() => void handleDrawMystery()}
                        >
                          {mysteryQ.data.inFlight
                            ? '频段锁定 · 沙箱结算中…'
                            : busyKey === 'mystery-draw'
                              ? '正在锁频…'
                              : mysteryQ.data.remainingToday <= 0
                                ? `今日 ${mysteryQ.data.dailyLimit} 次信号已耗尽`
                                : '开启加密盲盒'}
                        </Button>
                      )}
                      {latestMystery && latestMystery.status === 'completed' && !isTuning && (
                        <Button variant="secondary" className="pg-btn-spring" onClick={handleReplayReveal}>
                          重放拆封
                        </Button>
                      )}
                    </div>
                  </div>

                  {/* 3D Flippable Capsule Card — lands calmly once revealed, supports hover tilt */}
                  <div className="pg-capsule-scene">
                    <span className="pg-radar-ring" aria-hidden="true" />
                    <span className="pg-radar-ring pg-radar-ring-2" aria-hidden="true" />
                    <div
                      className="pg-capsule-float"
                      onPointerMove={receiverStage === 'revealed' ? tiltCapsule.onPointerMove : undefined}
                      onPointerLeave={receiverStage === 'revealed' ? tiltCapsule.onPointerLeave : undefined}
                    >
                      <div className={'pg-capsule-inner ' + (capsuleFlipped && !isTuning && latestMystery?.status === 'completed' ? 'is-flipped' : '')}>
                        {/* Front: Sealed Encrypted Signal */}
                        <div className="pg-capsule-face pg-capsule-front">
                          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                            <span className="pg-pill pg-mono">SEALED</span>
                            <span className="pg-sub pg-mono">Bo2</span>
                          </div>
                          <div className="pg-capsule-seal" aria-hidden="true">
                            <svg width="42" height="42" viewBox="0 0 42 42" fill="none">
                              <circle cx="21" cy="21" r="18" stroke="#4f73f6" strokeWidth="1.4" strokeDasharray="4 3" />
                              <path d="M9 21 H14 L17 13 L21 29 L25 16 L28 21 H33" stroke="#3558d6" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" />
                            </svg>
                          </div>
                          <div style={{ textAlign: 'center', display: 'grid', gap: 2 }}>
                            <strong style={{ fontSize: '0.88rem' }}>
                              {isTuning ? '加密握手评测中' : '待截获未知电波'}
                            </strong>
                            <span className="pg-sub pg-mono">
                              {isTuning && activeTier ? `LOCKED · ${activeTier}` : '61 TEAMS · ZERO REPLAY'}
                            </span>
                          </div>
                        </div>

                        {/* Back: Revealed Tier + Verdict Stamp */}
                        <div
                          className="pg-capsule-face pg-capsule-back"
                          data-tier={latestMystery?.rarityTier ?? 'R'}
                          key={`${latestMystery?.id ?? 'none'}-${replayPulse}`}
                        >
                          <div className="pg-capsule-watermark" aria-hidden="true">
                            <svg width="144" height="144" viewBox="0 0 144 144" fill="none">
                              <circle cx="72" cy="72" r="56" stroke="currentColor" strokeWidth="1.2" strokeDasharray="4 4" />
                              <circle cx="72" cy="72" r="36" stroke="currentColor" strokeWidth="1" />
                              <path d="M12 72 H42 L54 46 L68 96 L82 54 L94 72 H132" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" />
                            </svg>
                          </div>

                          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', position: 'relative', zIndex: 1 }}>
                            <span className={tierPillClass(latestMystery?.rarityTier ?? 'R')}>
                              {latestMystery?.rarityTier ?? 'R'}
                            </span>
                            <span className="pg-sub pg-mono">
                              {latestMystery ? formatTime(latestMystery.createdUtc).slice(-5) : ''}
                            </span>
                          </div>

                          <div className="pg-capsule-tier-block">
                            <div className="pg-capsule-tier-big pg-mono">
                              {latestMystery?.rarityTier ?? 'R'}
                            </div>
                            <span className="pg-capsule-tier-sub">
                              {raritySubLabel[latestMystery?.rarityTier ?? 'R'] ?? '未知频段'}
                            </span>
                          </div>

                          {latestMystery?.outcome && (
                            <div
                              className={
                                'pg-capsule-verdict ' +
                                (latestMystery.outcome === 'win'
                                  ? 'pg-capsule-verdict-win'
                                  : latestMystery.outcome === 'loss'
                                    ? 'pg-capsule-verdict-loss'
                                    : 'pg-capsule-verdict-draw')
                              }
                            >
                              判定 · {outcomeLabel[latestMystery.outcome]}
                            </div>
                          )}

                          <div style={{ textAlign: 'center', position: 'relative', zIndex: 1 }}>
                            <span className="pg-sub pg-mono" style={{ fontSize: '0.73rem' }}>
                              回放与种子已阅后即焚
                            </span>
                          </div>
                        </div>
                      </div>
                    </div>
                  </div>
                </section>

                {/* Right: 2x2 Precision Telemetry + Visual Pity Bars */}
                <div className="pg-telemetry-grid">
                  <div className="pg-kpi-card">
                    <small>今日剩余信号</small>
                    <div className="pg-kpi-val pg-mono">
                      {mysteryQ.data.remainingToday} / {mysteryQ.data.dailyLimit}
                    </div>
                    <div className="pg-pips" aria-hidden="true">
                      {Array.from({ length: Math.min(12, mysteryQ.data.dailyLimit) }).map((_, i) => (
                        <span
                          key={i}
                          className={
                            'pg-pip ' +
                            (i < Math.round((mysteryQ.data!.remainingToday / Math.max(1, mysteryQ.data!.dailyLimit)) * Math.min(12, mysteryQ.data!.dailyLimit))
                              ? 'is-lit'
                              : '')
                          }
                        />
                      ))}
                    </div>
                  </div>

                  <div className="pg-kpi-card">
                    <small>盲盒战绩（胜 / 平 / 负）</small>
                    <div className="pg-kpi-val pg-mono">
                      {mysteryQ.data.stats.wins} / {mysteryQ.data.stats.draws} / {mysteryQ.data.stats.losses}
                    </div>
                    <span className="pg-sub pg-mono">
                      当前连胜 {mysteryQ.data.stats.currentStreak} · 最佳 {mysteryQ.data.stats.bestStreak}
                    </span>
                  </div>

                  <div className="pg-kpi-card pg-kpi-wide">
                    <small>保底推进刻度</small>
                    <div className="pg-pity-row">
                      <div className="pg-pity-label pg-mono">
                        <span>今日 6 抽 SR+ 保底</span>
                        <strong>{mysteryQ.data.pitySrRemaining === 0 ? '今日已触发' : `还差 ${mysteryQ.data.pitySrRemaining} 抽`}</strong>
                      </div>
                      <div className="pg-pity-track">
                        <div
                          className="pg-pity-fill-sr"
                          style={{
                            width: `${mysteryQ.data.pitySrRemaining === 0 ? 100 : Math.max(8, Math.round(((6 - mysteryQ.data.pitySrRemaining) / 6) * 100))}%`,
                          }}
                        />
                      </div>
                    </div>

                    <div className="pg-pity-row">
                      <div className="pg-pity-label pg-mono">
                        <span>跨日 18 抽 SSR 硬保底（已命中 {mysteryQ.data.stats.ssrHits} 次）</span>
                        <strong>还差 {mysteryQ.data.pitySsrRemaining} 抽</strong>
                      </div>
                      <div className="pg-pity-track">
                        <div
                          className="pg-pity-fill-ssr"
                          style={{
                            width: `${Math.max(6, Math.round(((18 - mysteryQ.data.pitySsrRemaining) / 18) * 100))}%`,
                          }}
                        />
                      </div>
                    </div>
                  </div>
                </div>
              </div>

              {mysteryQ.data.collection && (
                <section className="pg-codex" aria-label="盲盒短波收集册">
                  <div className="pg-codex-head">
                    <h2>
                      盲盒短波收集册
                      <span className="pg-pill pg-mono">
                        频段 {mysteryQ.data.collection.unlockedTiers} / {mysteryQ.data.collection.totalTiers}
                      </span>
                      <span className="pg-pill pg-pill-accent pg-mono">
                        战术邮戳 {mysteryQ.data.collection.unlockedStamps} / {mysteryQ.data.collection.totalStamps}
                      </span>
                    </h2>
                    <span className="pg-sub">不暴露对手身份 · 按频段与战术成就自动点亮</span>
                  </div>

                  <div className="pg-tier-shelf">
                    {mysteryQ.data.collection.tiers.map(t => (
                      <div
                        key={t.tier}
                        className={'pg-tier-slot ' + (t.unlocked ? 'is-unlocked' : '')}
                        data-tier={t.tier}
                      >
                        <div className="pg-tier-slot-top">
                          <strong className="pg-mono">{t.tier}</strong>
                          <span className={t.unlocked ? tierPillClass(t.tier) : 'pg-pill'}>
                            {t.unlocked ? '已收录' : '未截获'}
                          </span>
                        </div>
                        <span className="pg-sub" style={{ fontSize: '0.76rem' }}>
                          {raritySubLabel[t.tier]}
                        </span>
                        <span className="pg-sub pg-mono" style={{ fontSize: '0.76rem' }}>
                          {t.unlocked ? `截获 ${t.hits} 次 · 胜 ${t.wins} 场` : '等待信号锁定'}
                        </span>
                      </div>
                    ))}
                  </div>

                  <div className="pg-stamp-grid">
                    {mysteryQ.data.collection.stamps.map(s => (
                      <div
                        key={s.code}
                        className={'pg-stamp ' + (s.unlocked ? 'is-unlocked' : '')}
                        title={s.description}
                      >
                        <div className="pg-stamp-top">
                          <span>{s.name}</span>
                          <span className={s.unlocked ? 'pg-pill pg-pill-accent pg-mono' : 'pg-pill pg-mono'}>
                            {s.unlocked ? `×${s.count}` : '未解锁'}
                          </span>
                        </div>
                        <span className="pg-stamp-desc">{s.description}</span>
                      </div>
                    ))}
                  </div>
                </section>
              )}

              <div className="pg-section-bar">
                <h2>
                  短波战报电文墙
                  <span className="pg-pill pg-mono">{mysteryQ.data.history.length} 条</span>
                </h2>
                <span className="pg-sub">点击任意电文卡片展开 4 维体检与 6 段战报</span>
              </div>

              <div className="pg-log-wall">
                {mysteryQ.data.history.length === 0 ? (
                  <Empty title="暂无盲盒战报">点击上方「开启加密盲盒」，截获你的第一段未知频段。</Empty>
                ) : (
                  mysteryQ.data.history.map((item, idx) => {
                    const isOpen = expandedLogs[item.id] ?? idx === 0
                    return (
                      <article key={item.id} className="pg-telegraph" data-tier={item.rarityTier}>
                        <button
                          type="button"
                          className="pg-telegraph-head"
                          aria-expanded={isOpen}
                          onClick={() => {
                            playShortwaveSfx('click', sfxEnabled)
                            setExpandedLogs(cur => ({ ...cur, [item.id]: !isOpen }))
                          }}
                        >
                          <div style={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 8 }}>
                            <span className={tierPillClass(item.rarityTier)}>
                              {rarityLabel[item.rarityTier] ?? item.rarityTier}
                            </span>
                            {item.status === 'completed' && item.outcome ? (
                              <span
                                className={
                                  'pg-pill ' +
                                  (item.outcome === 'win'
                                    ? 'pg-pill-win'
                                    : item.outcome === 'loss'
                                      ? 'pg-pill-loss'
                                      : '')
                                }
                              >
                                判定：{outcomeLabel[item.outcome]}
                              </span>
                            ) : (
                              <Status value={item.status} />
                            )}
                            {item.archetype && <span className="pg-pill">{item.archetype}</span>}
                            {item.refunded && <span className="pg-pill">次数已返还</span>}
                            <span className="pg-sub">我方：{item.ownVersionLabel}</span>
                          </div>
                          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                            <span className="pg-sub pg-mono">{formatTime(item.createdUtc)}</span>
                            <span className="pg-sub" style={{ color: 'var(--primary-dark)', fontWeight: 600 }}>
                              {isOpen ? '收起' : '展开'}
                            </span>
                          </div>
                        </button>

                        {isOpen && (
                          item.beats.length > 0 ? (
                            <>
                              {item.metrics && item.metrics.length > 0 && (
                                <div className="pg-metrics-strip">
                                  {item.metrics.map(mt => (
                                    <div key={mt.key} className="pg-metric-box">
                                      <div className="pg-metric-top">
                                        <span>{mt.label}</span>
                                        <span className={'pg-metric-lvl pg-metric-' + mt.level}>
                                          {mt.levelLabel}
                                        </span>
                                      </div>
                                      <span className="pg-metric-hint">{mt.hint}</span>
                                    </div>
                                  ))}
                                </div>
                              )}
                              {item.stamps && item.stamps.length > 0 && (
                                <div className="pg-match-stamps">
                                  {item.stamps.map(st => (
                                    <span key={st.code} className="pg-pill pg-pill-accent">
                                      邮戳 · {st.name}
                                    </span>
                                  ))}
                                </div>
                              )}
                              <ol className="pg-beats" key={`${item.id}-${idx === 0 ? replayPulse : 0}`}>
                                {item.beats.map((b, bi) => (
                                  <li key={b.phase} className="pg-beat" style={{ '--bi': bi } as CSSProperties}>
                                    <span className="pg-beat-tag pg-mono">{b.label}</span>
                                    <span>{b.text}</span>
                                  </li>
                                ))}
                              </ol>
                            </>
                          ) : (
                            <p className="pg-sub" style={{ padding: '12px 16px', margin: 0 }}>
                              {item.status === 'failed'
                                ? '本场评测出现基础设施异常，已自动返还本次抽卡次数。'
                                : '沙箱正在双局换边结算中，完成后将自动拆封 4 维体检与 6 段短波战报。'}
                            </p>
                          )
                        )}
                      </article>
                    )
                  })
                )}
              </div>
            </>
          )}
        </div>
      )}
    </div>
  )
}
