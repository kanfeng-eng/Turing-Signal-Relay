import { useMemo, useState } from 'react'
import { Link } from '@tanstack/react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { validId } from './api'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { apiGet, apiPost, featureErrorMessage } from './r4-modules-api'
import type {
  JudgeTeamListItem,
  JudgeTeamListResponse,
  JudgeTeamOverview,
  JudgeUserListItem,
} from './r4-modules-api'
import { ActivityHeatmap } from './heatmap'
import { JudgeServerStatusPanel } from './judge-server-status'
import { Button, Empty, ErrorNotice, Heading, Icon, Panel, Pending, Status, formatTime, kindName } from './ui'
import './r4-modules.css'

type TabKey = 'overview' | 'submissions' | 'matches' | 'audit'
type ViewMode = 'teams' | 'users' | 'detail'
type TeamStatusFilter = 'all' | 'active' | 'archived' | 'in-reg' | 'not-in-reg'
type UserFilter = 'all' | 'unassigned' | 'locked'

const INV_STATUS: Record<string, string> = {
  pending: '待回应',
  accepted: '已接受',
  declined: '已拒绝',
  cancelled: '已取消',
  expired: '已过期',
}

function outcomeTag(outcome: string) {
  if (outcome === 'win') return <span className="status status-ready">胜</span>
  if (outcome === 'loss') return <span className="status status-failed">负</span>
  if (outcome === 'draw') return <span className="status status-default">平</span>
  if (outcome === 'self') return <span className="status status-default">自测</span>
  if (outcome === 'failed') return <span className="status status-failed">失败</span>
  return <Status value={outcome} />
}

export function JudgeTeamPage({
  session,
  teamId,
  onSelectTeam,
}: {
  session: Session
  teamId?: string | undefined
  onSelectTeam: (id: string) => void
}) {
  const queryClient = useQueryClient()
  const [viewMode, setViewMode] = useState<ViewMode>(teamId ? 'detail' : 'teams')
  const [search, setSearch] = useState('')
  const [teamFilter, setTeamFilter] = useState<TeamStatusFilter>('all')
  const [selectedIds, setSelectedIds] = useState<Set<string>>(() => new Set())
  const [userSearch, setUserSearch] = useState('')
  const [userFilter, setUserFilter] = useState<UserFilter>('all')
  const [assignTeamMap, setAssignTeamMap] = useState<Record<string, string>>({})
  const [tab, setTab] = useState<TabKey>('overview')
  const [subFilter, setSubFilter] = useState('all')
  const [matchKind, setMatchKind] = useState('all')
  const [matchOutcome, setMatchOutcome] = useState('all')

  const [notice, setNotice] = useState('')
  const [actionError, setActionError] = useState('')
  const [tempCred, setTempCred] = useState<{ username: string; password: string } | null>(null)
  const [credModalOpen, setCredModalOpen] = useState(false)
  const [copiedMode, setCopiedMode] = useState<'' | 'both' | 'pwd'>('')

  const [renaming, setRenaming] = useState(false)
  const [renameDraft, setRenameDraft] = useState('')
  const [addMemberName, setAddMemberName] = useState('')

  const teamsQuery = useQuery({
    queryKey: [...scope(session), 'judge-team-list'],
    queryFn: ({ signal }) => apiGet<JudgeTeamListResponse>('/api/judge/teams', signal),
    enabled: session.isJudge,
  })

  const teams = teamsQuery.data?.teams ?? []
  const listSummary = teamsQuery.data?.summary
  const activeTeamId = teamId && teams.some(t => t.id === teamId) ? teamId : ''
  const effectiveView: ViewMode = activeTeamId && viewMode === 'detail' ? 'detail' : viewMode === 'users' ? 'users' : 'teams'

  const filteredTeams = useMemo(() => {
    const q = search.trim().toLowerCase()
    return teams.filter(t => {
      if (teamFilter === 'active' && t.disqualified) return false
      if (teamFilter === 'archived' && !t.disqualified) return false
      if (teamFilter === 'in-reg' && t.inRegistration !== true) return false
      if (teamFilter === 'not-in-reg' && (t.isOfficial || t.inRegistration !== false)) return false
      if (!q) return true
      return (
        t.name.toLowerCase().includes(q) ||
        t.id.toLowerCase().includes(q) ||
        (t.captainUsername?.toLowerCase().includes(q) ?? false)
      )
    })
  }, [teams, search, teamFilter])

  const selectOptions = useMemo(() => {
    if (!activeTeamId || filteredTeams.some(t => t.id === activeTeamId)) return filteredTeams
    const current = teams.find(t => t.id === activeTeamId)
    return current ? [current, ...filteredTeams] : filteredTeams
  }, [activeTeamId, filteredTeams, teams])

  const overviewQuery = useQuery({
    queryKey: [...scope(session), 'judge-team-overview', activeTeamId],
    queryFn: ({ signal }) =>
      apiGet<JudgeTeamOverview>('/api/judge/teams/' + encodeURIComponent(activeTeamId) + '/overview', signal),
    enabled: session.isJudge && Boolean(activeTeamId),
  })

  const usersQuery = useQuery({
    queryKey: [...scope(session), 'judge-users', userFilter, userSearch.trim()],
    queryFn: ({ signal }) =>
      apiGet<{ total: number; users: JudgeUserListItem[] }>(
        `/api/judge/users?filter=${encodeURIComponent(userFilter)}&q=${encodeURIComponent(userSearch.trim())}`,
        signal,
      ),
    enabled: session.isJudge && effectiveView === 'users',
  })

  useExpireOnUnauthorized(teamsQuery.error ?? overviewQuery.error ?? usersQuery.error)

  const refreshAll = async () => {
    await queryClient.invalidateQueries({ queryKey: [...scope(session), 'judge-team-list'] })
    await queryClient.invalidateQueries({ queryKey: [...scope(session), 'judge-users'] })
    if (activeTeamId) {
      await queryClient.invalidateQueries({ queryKey: [...scope(session), 'judge-team-overview', activeTeamId] })
    }
  }

  const archiveMutation = useMutation({
    mutationFn: ({ id, archived }: { id: string; archived: boolean }) =>
      apiPost<{ id: string; name: string; disqualified: boolean }>(
        `/api/judge/teams/${encodeURIComponent(id)}/archive`,
        { archived },
      ),
    onSuccess: async res => {
      setActionError('')
      setNotice(res.disqualified ? `已归档队伍「${res.name}」。` : `已恢复队伍「${res.name}」为活跃状态。`)
      await refreshAll()
    },
    onError: err => setActionError(featureErrorMessage(err)),
  })

  const bulkArchiveMutation = useMutation({
    mutationFn: ({ teamIds, archived }: { teamIds: string[]; archived: boolean }) =>
      apiPost<{ updatedCount: number; matchedCount: number; archived: boolean }>(
        '/api/judge/teams/bulk-archive',
        { teamIds, archived },
      ),
    onSuccess: async res => {
      setActionError('')
      setSelectedIds(new Set())
      setNotice(
        res.archived
          ? `批量归档完成：共处理 ${res.matchedCount} 支，实际变更 ${res.updatedCount} 支。`
          : `批量恢复完成：共处理 ${res.matchedCount} 支，实际变更 ${res.updatedCount} 支。`,
      )
      await refreshAll()
    },
    onError: err => setActionError(featureErrorMessage(err)),
  })

  const renameMutation = useMutation({
    mutationFn: ({ id, name }: { id: string; name: string }) =>
      apiPost<{ id: string; name: string }>(`/api/judge/teams/${encodeURIComponent(id)}/rename`, { name }),
    onSuccess: async res => {
      setActionError('')
      setRenaming(false)
      setNotice(`队伍已更名为「${res.name}」。`)
      await refreshAll()
    },
    onError: err => setActionError(featureErrorMessage(err)),
  })

  const captainMutation = useMutation({
    mutationFn: ({ id, userId }: { id: string; userId: string }) =>
      apiPost<{ captainUsername: string }>(`/api/judge/teams/${encodeURIComponent(id)}/captain`, { userId }),
    onSuccess: async res => {
      setActionError('')
      setNotice(`已将队长设为「${res.captainUsername}」。`)
      await refreshAll()
    },
    onError: err => setActionError(featureErrorMessage(err)),
  })

  const addMemberMutation = useMutation({
    mutationFn: ({ id, username }: { id: string; username: string }) =>
      apiPost<{ username: string }>(`/api/judge/teams/${encodeURIComponent(id)}/members/add`, { username }),
    onSuccess: async res => {
      setActionError('')
      setAddMemberName('')
      setNotice(`已将账号「${res.username}」加入队伍。`)
      await refreshAll()
    },
    onError: err => setActionError(featureErrorMessage(err)),
  })

  const removeMemberMutation = useMutation({
    mutationFn: ({ id, userId }: { id: string; userId: string }) =>
      apiPost(`/api/judge/teams/${encodeURIComponent(id)}/members/${encodeURIComponent(userId)}/remove`, {}),
    onSuccess: async () => {
      setActionError('')
      setNotice('已将该成员移出队伍。')
      await refreshAll()
    },
    onError: err => setActionError(featureErrorMessage(err)),
  })

  const resetPwdMutation = useMutation({
    mutationFn: ({ userId, password }: { userId: string; password?: string }) =>
      apiPost<{ userId: string; username: string; temporaryPassword: string }>(
        `/api/judge/users/${encodeURIComponent(userId)}/reset-password`,
        { password: password ?? '' },
      ),
    onSuccess: async res => {
      setActionError('')
      setCopiedMode('')
      setTempCred({ username: res.username, password: res.temporaryPassword })
      setCredModalOpen(true)
      setNotice(`已重置账号「${res.username}」的密码并清除登录锁定，请立即复制发送给选手。`)
      await refreshAll()
    },
    onError: err => setActionError(featureErrorMessage(err)),
  })

  const unlockMutation = useMutation({
    mutationFn: (userId: string) =>
      apiPost<{ username: string }>(`/api/judge/users/${encodeURIComponent(userId)}/unlock`, {}),
    onSuccess: async res => {
      setActionError('')
      setNotice(`已解除账号「${res.username}」的登录锁定。`)
      await refreshAll()
    },
    onError: err => setActionError(featureErrorMessage(err)),
  })

  const requeueMatchMutation = useMutation({
    mutationFn: (matchId: string) =>
      apiPost(`/api/judge/matches/${encodeURIComponent(matchId)}/requeue`, {}),
    onSuccess: async () => {
      setActionError('')
      setNotice('该失败对局已重新放回评测队列。')
      await refreshAll()
    },
    onError: err => setActionError(featureErrorMessage(err)),
  })

  const requeueSubMutation = useMutation({
    mutationFn: (subId: string) =>
      apiPost(`/api/judge/submissions/${encodeURIComponent(subId)}/requeue`, {}),
    onSuccess: async () => {
      setActionError('')
      setNotice('该编译失败提交已重新放回编译队列。')
      await refreshAll()
    },
    onError: err => setActionError(featureErrorMessage(err)),
  })

  const busy =
    archiveMutation.isPending ||
    bulkArchiveMutation.isPending ||
    renameMutation.isPending ||
    captainMutation.isPending ||
    addMemberMutation.isPending ||
    removeMemberMutation.isPending ||
    resetPwdMutation.isPending ||
    unlockMutation.isPending ||
    requeueMatchMutation.isPending ||
    requeueSubMutation.isPending

  const data = overviewQuery.data
  const filteredSubs = useMemo(() => {
    if (!data) return []
    return data.submissions.filter(s => {
      if (subFilter === 'active-ready') return s.status === 'ready' && !s.archivedUtc
      if (subFilter === 'failed') return s.status === 'failed'
      if (subFilter === 'archived') return Boolean(s.archivedUtc)
      if (subFilter === 'pending') return s.status === 'queued' || s.status === 'compiling'
      return true
    })
  }, [data, subFilter])

  const filteredMatches = useMemo(() => {
    if (!data) return []
    return data.matches.filter(m => {
      if (matchKind !== 'all' && m.kind !== matchKind) return false
      if (matchOutcome !== 'all' && m.outcome !== matchOutcome) return false
      return true
    })
  }, [data, matchKind, matchOutcome])

  if (!session.isJudge) {
    return (
      <Empty title="无裁判权限">
        <Link to="/lobby">返回对战大厅</Link>
      </Empty>
    )
  }

  const openTeam = (id: string) => {
    setTab('overview')
    setRenaming(false)
    setViewMode(id ? 'detail' : 'teams')
    onSelectTeam(id)
  }

  const toggleSelect = (id: string) => {
    setSelectedIds(prev => {
      const next = new Set(prev)
      if (next.has(id)) next.delete(id)
      else next.add(id)
      return next
    })
  }

  const confirmArchive = (team: { id: string; name: string; disqualified: boolean }) => {
    const nextArchived = !team.disqualified
    const msg = nextArchived
      ? `确认归档队伍「${team.name}」？（归档后不参与榜单与正式赛，可随时一键恢复）`
      : `确认恢复队伍「${team.name}」为正常活跃状态？`
    if (!window.confirm(msg)) return
    archiveMutation.mutate({ id: team.id, archived: nextArchived })
  }

  const confirmResetPassword = (userId: string, username: string) => {
    if (!window.confirm(`确认一键重置账号「${username}」的密码？旧登录态将失效并生成新的 14 位随机临时密码。`)) return
    resetPwdMutation.mutate({ userId })
  }

  const copyTextSafe = async (text: string): Promise<boolean> => {
    try {
      if (navigator.clipboard && window.isSecureContext) {
        await navigator.clipboard.writeText(text)
        return true
      }
    } catch {
      // Fallback below for HTTP or restricted clipboard permissions
    }
    try {
      const ta = document.createElement('textarea')
      ta.value = text
      ta.style.position = 'fixed'
      ta.style.left = '-9999px'
      ta.style.top = '0'
      document.body.appendChild(ta)
      ta.focus()
      ta.select()
      const ok = document.execCommand('copy')
      document.body.removeChild(ta)
      return ok
    } catch {
      return false
    }
  }

  const copyTempCred = async (mode: 'both' | 'pwd' = 'both') => {
    if (!tempCred) return
    const text = mode === 'pwd'
      ? tempCred.password
      : `账号：${tempCred.username}\n临时密码：${tempCred.password}`
    const ok = await copyTextSafe(text)
    setCopiedMode(ok ? mode : '')
    if (!ok) {
      window.prompt('浏览器未授予剪贴板权限，请手动全选复制：', text)
    }
  }

  const selectableFiltered = filteredTeams.filter(t => !t.isOfficial)
  const bossTrial = data
    ? data.officialTrials.find(t => /poeT/i.test(t.opponentName)) ?? data.officialTrials.find(t => /poem/i.test(t.opponentName)) ?? data.officialTrials[0]
    : undefined
  const decided = data ? data.summary.wins + data.summary.losses + data.summary.draws : 0
  const winRate = decided > 0 && data ? Math.round((data.summary.wins * 1000) / decided) / 10 : 0

  return (
    <>
      <Heading
        channel="裁判席"
        title="队伍与账号管理"
        detail="一站式管理队伍归档/恢复、改名、报名表核对、密码重置、解锁、成员调配与对局档案。"
        right={
          <div className="r4-jt-head-actions">
            <Link to="/judge" className="button button-secondary">返回裁判工作台</Link>
            <a className="button button-secondary" href="/api/judge/teams/export.csv?scope=active" download="teams-active.csv">
              <Icon name="download" />导出活跃名单 CSV
            </a>
            <a className="button button-secondary" href="/api/judge/teams/export.csv?scope=all" download="teams-all.csv">
              <Icon name="download" />导出全量 CSV
            </a>
            <Button
              onClick={() => {
                void teamsQuery.refetch()
                if (activeTeamId) void overviewQuery.refetch()
                if (effectiveView === 'users') void usersQuery.refetch()
              }}
              disabled={teamsQuery.isFetching || overviewQuery.isFetching || usersQuery.isFetching}
            >
              刷新
            </Button>
          </div>
        }
      />

      <JudgeServerStatusPanel session={session} defaultCollapsed={true} />

      {listSummary && (
        <div className="r4-hm-kpis" style={{ marginBottom: 14 }}>
          <div className="r4-hm-kpi">
            <span>活跃参赛队伍</span>
            <strong>{listSummary.activeTeams}</strong>
            <small>总建队 {listSummary.totalTeams}（含官方）</small>
          </div>
          <div className="r4-hm-kpi">
            <span>已归档队伍</span>
            <strong>{listSummary.archivedTeams}</strong>
            <small>均可随时一键恢复</small>
          </div>
          <div className="r4-hm-kpi">
            <span>实时报名表队伍</span>
            <strong>{listSummary.registrationCount ?? '—'}</strong>
            <small>与腾讯文档实时同步核对</small>
          </div>
          <div className="r4-hm-kpi">
            <span>评测队列 / 无队账号</span>
            <strong>{listSummary.runningMatches} 运行 / {listSummary.queuedMatches} 排队</strong>
            <small>待编译 {listSummary.queuedSubmissions} · 无队账号 {listSummary.unassignedUsersCount} 人</small>
          </div>
        </div>
      )}

      {notice && <p role="status" className="notice">{notice}</p>}
      {actionError && <p role="alert" className="notice notice-error">{actionError}</p>}

      {tempCred && (
        <section className="r4-jt-secret-box" role="status" aria-label="临时密码已生成">
          <div>
            <strong>临时密码已生成（仅显示一次，请立即发送给选手）：</strong>
            <span>账号 <code>{tempCred.username}</code> · 新密码 <code>{tempCred.password}</code></span>
          </div>
          <div className="r4-jt-btn-row">
            <Button variant="primary" className="r4-jt-btn-sm" onClick={() => void copyTempCred('both')}>
              {copiedMode === 'both' ? '已复制账号与密码 ✓' : '一键复制账号与密码'}
            </Button>
            <Button className="r4-jt-btn-sm" onClick={() => void copyTempCred('pwd')}>
              {copiedMode === 'pwd' ? '已复制密码 ✓' : '仅复制密码'}
            </Button>
            <Button className="r4-jt-btn-sm" onClick={() => setCredModalOpen(true)}>放大查看</Button>
            <Button className="r4-jt-btn-sm" onClick={() => { setCredModalOpen(false); setTempCred(null) }}>清除</Button>
          </div>
        </section>
      )}

      {tempCred && credModalOpen && (
        <div
          className="r4-jt-modal-backdrop"
          role="dialog"
          aria-modal="true"
          aria-label="临时密码重置成功"
          onClick={e => { if (e.target === e.currentTarget) setCredModalOpen(false) }}
        >
          <div className="r4-jt-modal">
            <h3>密码重置成功</h3>
            <p className="muted">
              旧登录态已失效并已解除登录锁定。该临时密码仅在本次操作中显示，请立即复制发给选手：
            </p>
            <div className="r4-jt-modal-cred">
              <div>
                <span>选手账号</span>
                <code>{tempCred.username}</code>
              </div>
              <div>
                <span>新临时密码</span>
                <code className="r4-jt-modal-pwd">{tempCred.password}</code>
              </div>
            </div>
            <div className="r4-jt-btn-row" style={{ marginTop: 16 }}>
              <Button variant="primary" onClick={() => void copyTempCred('both')}>
                {copiedMode === 'both' ? '已复制账号与密码 ✓' : '一键复制账号与密码'}
              </Button>
              <Button onClick={() => void copyTempCred('pwd')}>
                {copiedMode === 'pwd' ? '已复制密码 ✓' : '仅复制新密码'}
              </Button>
              <Button onClick={() => setCredModalOpen(false)}>关闭弹窗（顶部仍保留）</Button>
            </div>
          </div>
        </div>
      )}

      <div className="r4-segmented r4-jt-tabs" role="tablist" aria-label="裁判管理视图">
        <button
          type="button"
          role="tab"
          className="r4-seg-btn"
          aria-selected={effectiveView === 'teams'}
          aria-pressed={effectiveView === 'teams'}
          onClick={() => setViewMode('teams')}
        >
          全部队伍总表 ({teams.length})
        </button>
        <button
          type="button"
          role="tab"
          className="r4-seg-btn"
          aria-selected={effectiveView === 'users'}
          aria-pressed={effectiveView === 'users'}
          onClick={() => setViewMode('users')}
        >
          账号与密码速查 ({listSummary?.unassignedUsersCount ?? 0} 无队)
        </button>
        <button
          type="button"
          role="tab"
          className="r4-seg-btn"
          aria-selected={effectiveView === 'detail'}
          aria-pressed={effectiveView === 'detail'}
          onClick={() => setViewMode('detail')}
        >
          单队详情档案{activeTeamId && data ? ` · ${data.team.name}` : ''}
        </button>
      </div>

      <Panel title="快速定位队伍" caption={`共 ${teams.length} 支`}>
        {teamsQuery.isError && <ErrorNotice error={teamsQuery.error} retry={() => void teamsQuery.refetch()} />}
        <div className="r4-jt-picker-grid">
          <label className="r4-field">
            <span>快速搜索队伍（队名 / 队长 / ID）</span>
            <input
              type="search"
              value={search}
              maxLength={80}
              placeholder="输入队名、队长用户名或 ID…"
              onChange={e => setSearch(e.target.value)}
            />
          </label>
          <label className="r4-field">
            <span>直达单队详情档案</span>
            <select
              aria-label="选择要查看的队伍"
              data-testid="judge-team-picker"
              value={activeTeamId}
              onChange={e => openTeam(e.target.value)}
            >
              <option value="">
                {teamsQuery.isPending ? '正在加载队伍列表…' : `请选择队伍（当前筛选 ${filteredTeams.length} 支）`}
              </option>
              {selectOptions.map(t => {
                const tags: string[] = []
                if (t.isOfficial) tags.push('官方')
                if (t.disqualified) tags.push('已归档')
                if (t.inRegistration === false && !t.isOfficial) tags.push('未在报名表')
                tags.push(`${t.readyCount}可用/${t.submissionCount}提交`)
                tags.push(`${t.matchCount}场`)
                return (
                  <option key={t.id} value={t.id}>
                    {t.name} [{tags.join(' · ')}]
                  </option>
                )
              })}
            </select>
          </label>
        </div>
      </Panel>

      {effectiveView === 'teams' && (
        <Panel
          title="全部队伍总表（一键归档 / 恢复 / 对表）"
          caption={`当前显示 ${filteredTeams.length} 支（已勾选 ${selectedIds.size} 支）。点击队名进入完整档案与成员密码重置。`}
        >
          <div className="r4-jt-toolbar">
            <div className="r4-jt-toolbar-group">
              {(
                [
                  ['all', '全部'],
                  ['active', '正常活跃'],
                  ['archived', '已归档'],
                  ['in-reg', '报名表已匹配'],
                  ['not-in-reg', '未在报名表'],
                ] as const
              ).map(([k, label]) => (
                <Button
                  key={k}
                  variant={teamFilter === k ? 'primary' : 'secondary'}
                  className="r4-jt-btn-sm"
                  onClick={() => setTeamFilter(k)}
                >
                  {label}
                </Button>
              ))}
            </div>
            <div className="r4-jt-toolbar-group">
              <Button
                className="r4-jt-btn-sm"
                onClick={() => setSelectedIds(new Set(selectableFiltered.map(t => t.id)))}
              >
                全选当前 ({selectableFiltered.length})
              </Button>
              <Button
                className="r4-jt-btn-sm"
                onClick={() =>
                  setSelectedIds(
                    new Set(
                      teams
                        .filter(t => !t.isOfficial && !t.disqualified && t.inRegistration === false)
                        .map(t => t.id),
                    ),
                  )
                }
              >
                勾选未在表活跃队
              </Button>
              {selectedIds.size > 0 && (
                <>
                  <Button className="r4-jt-btn-sm" onClick={() => setSelectedIds(new Set())}>
                    清空选择
                  </Button>
                  <Button
                    className="r4-jt-btn-sm"
                    disabled={busy}
                    onClick={() => {
                      if (!window.confirm(`确认批量归档已勾选的 ${selectedIds.size} 支队伍？`)) return
                      bulkArchiveMutation.mutate({ teamIds: Array.from(selectedIds), archived: true })
                    }}
                  >
                    批量归档 ({selectedIds.size})
                  </Button>
                  <Button
                    variant="primary"
                    className="r4-jt-btn-sm"
                    disabled={busy}
                    onClick={() => {
                      if (!window.confirm(`确认批量恢复已勾选的 ${selectedIds.size} 支队伍？`)) return
                      bulkArchiveMutation.mutate({ teamIds: Array.from(selectedIds), archived: false })
                    }}
                  >
                    批量恢复 ({selectedIds.size})
                  </Button>
                </>
              )}
            </div>
          </div>

          {teamsQuery.isPending ? (
            <Pending>正在加载队伍列表…</Pending>
          ) : filteredTeams.length === 0 ? (
            <Empty title="没有符合条件的队伍">请调整搜索关键词或状态筛选。</Empty>
          ) : (
            <div className="r4-table-wrap">
              <table className="r4-table">
                <thead>
                  <tr>
                    <th style={{ width: 32 }}>选</th>
                    <th>队名 / ID</th>
                    <th>状态 / 报名表</th>
                    <th>队长 / 人数</th>
                    <th>AI 版本</th>
                    <th>比赛数</th>
                    <th>操作</th>
                  </tr>
                </thead>
                <tbody>
                  {filteredTeams.map((t: JudgeTeamListItem) => (
                    <tr key={t.id} className={t.disqualified ? 'r4-jt-row-archived' : undefined}>
                      <td>
                        {!t.isOfficial && (
                          <input
                            type="checkbox"
                            className="r4-jt-check"
                            aria-label={`勾选 ${t.name}`}
                            checked={selectedIds.has(t.id)}
                            onChange={() => toggleSelect(t.id)}
                          />
                        )}
                      </td>
                      <td>
                        <button type="button" className="r4-jt-link-btn" onClick={() => openTeam(t.id)}>
                          {t.name}
                        </button>
                        <div className="muted"><code>{t.id.slice(0, 8)}</code></div>
                      </td>
                      <td>
                        <div className="r4-jt-badge-col">
                          {t.isOfficial ? (
                            <span className="status status-default">官方陪练</span>
                          ) : (
                            <span className={`status ${t.disqualified ? 'status-failed' : 'status-ready'}`}>
                              {t.disqualified ? '已归档' : '活跃'}
                            </span>
                          )}
                          {!t.isOfficial && t.inRegistration === true && (
                            <span className="status status-ready">报名表✓</span>
                          )}
                          {!t.isOfficial && t.inRegistration === false && (
                            <span className="status status-default">未在报名表</span>
                          )}
                        </div>
                      </td>
                      <td>
                        <div>{t.captainUsername || <span className="muted">（无队长）</span>}</div>
                        <div className="muted">{t.memberCount} 人</div>
                      </td>
                      <td className="r4-num">
                        <div><strong>{t.readyCount}</strong> 可用 / {t.submissionCount} 总</div>
                        {t.latestReadyLabel && <div className="muted">{t.latestReadyLabel}</div>}
                      </td>
                      <td className="r4-num">{t.matchCount}</td>
                      <td>
                        <div className="r4-jt-btn-row">
                          <Button className="r4-jt-btn-sm" onClick={() => openTeam(t.id)}>详情</Button>
                          {!t.isOfficial && (
                            <Button
                              variant={t.disqualified ? 'primary' : 'secondary'}
                              className="r4-jt-btn-sm"
                              disabled={busy}
                              onClick={() => confirmArchive(t)}
                            >
                              {t.disqualified ? '一键恢复' : '一键归档'}
                            </Button>
                          )}
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Panel>
      )}

      {effectiveView === 'users' && (
        <Panel
          title="全站选手账号速查（一键重置密码 / 解锁 / 分配队伍）"
          caption={`支持按用户名或队名检索（最多展示 200 条；严禁操作裁判账号）。`}
        >
          <div className="r4-jt-toolbar">
            <div className="r4-jt-toolbar-group">
              <input
                type="search"
                value={userSearch}
                maxLength={80}
                placeholder="输入用户名或队名搜索…"
                onChange={e => setUserSearch(e.target.value)}
              />
              {(
                [
                  ['all', '全部选手账号'],
                  ['unassigned', '仅未入队账号'],
                  ['locked', '已锁定 / 输错密码'],
                ] as const
              ).map(([k, label]) => (
                <Button
                  key={k}
                  variant={userFilter === k ? 'primary' : 'secondary'}
                  className="r4-jt-btn-sm"
                  onClick={() => setUserFilter(k)}
                >
                  {label}
                </Button>
              ))}
            </div>
          </div>

          {usersQuery.isPending ? (
            <Pending>正在加载账号列表…</Pending>
          ) : usersQuery.isError ? (
            <ErrorNotice error={usersQuery.error} retry={() => void usersQuery.refetch()} />
          ) : !usersQuery.data?.users.length ? (
            <Empty title="没有匹配的选手账号">请尝试更改搜索词或筛选状态。</Empty>
          ) : (
            <div className="r4-table-wrap">
              <table className="r4-table">
                <thead>
                  <tr>
                    <th>用户名</th>
                    <th>所属队伍</th>
                    <th>登录状态</th>
                    <th>快捷操作</th>
                  </tr>
                </thead>
                <tbody>
                  {usersQuery.data.users.map(u => (
                    <tr key={u.id}>
                      <td>
                        <strong>{u.username}</strong>
                        <div className="muted"><code>{u.id.slice(0, 8)}</code></div>
                      </td>
                      <td>
                        {u.teamId && u.teamName ? (
                          <div className="r4-jt-badge-col">
                            <button type="button" className="r4-jt-link-btn" onClick={() => openTeam(u.teamId!)}>
                              {u.teamName}
                            </button>
                            {u.isCaptain && <span className="status status-ready">队长</span>}
                            {u.teamDisqualified && <span className="status status-failed">队已归档</span>}
                          </div>
                        ) : (
                          <div className="r4-jt-btn-row">
                            <select
                              aria-label={`将 ${u.username} 分配到队伍`}
                              value={assignTeamMap[u.id] ?? ''}
                              onChange={e => setAssignTeamMap(prev => ({ ...prev, [u.id]: e.target.value }))}
                            >
                              <option value="">选择目标队伍…</option>
                              {teams
                                .filter(t => !t.isOfficial)
                                .map(t => (
                                  <option key={t.id} value={t.id}>
                                    {t.name}{t.disqualified ? '（已归档）' : ''}
                                  </option>
                                ))}
                            </select>
                            <Button
                              className="r4-jt-btn-sm"
                              disabled={busy || !assignTeamMap[u.id]}
                              onClick={() =>
                                addMemberMutation.mutate({ id: assignTeamMap[u.id]!, username: u.username })
                              }
                            >
                              拉入该队
                            </Button>
                          </div>
                        )}
                      </td>
                      <td>
                        {u.isLockedOut ? (
                          <span className="status status-failed">已锁定（失败 {u.accessFailedCount} 次）</span>
                        ) : u.accessFailedCount > 0 ? (
                          <span className="status status-default">输错 {u.accessFailedCount} 次</span>
                        ) : (
                          <span className="status status-ready">正常</span>
                        )}
                      </td>
                      <td>
                        <div className="r4-jt-btn-row">
                          <Button
                            variant="primary"
                            className="r4-jt-btn-sm"
                            disabled={busy}
                            onClick={() => confirmResetPassword(u.id, u.username)}
                          >
                            一键重置密码
                          </Button>
                          {tempCred && tempCred.username === u.username && (
                            <code className="r4-jt-inline-pwd" title="新临时密码，点击全选">{tempCred.password}</code>
                          )}
                          {(u.isLockedOut || u.accessFailedCount > 0) && (
                            <Button
                              className="r4-jt-btn-sm"
                              disabled={busy}
                              onClick={() => unlockMutation.mutate(u.id)}
                            >
                              解锁账号
                            </Button>
                          )}
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Panel>
      )}

      {effectiveView === 'detail' && (
        teamsQuery.isPending && teamId ? (
          <Pending>正在加载队伍列表…</Pending>
        ) : !activeTeamId ? (
          <Empty title="请选择一支队伍">
            从上方下拉框或「全部队伍总表」点击队伍即可查看详情并执行管理操作。
          </Empty>
        ) : overviewQuery.isPending ? (
          <Pending>正在汇总该队伍的全部情况…</Pending>
        ) : overviewQuery.isError || !data ? (
          <ErrorNotice error={overviewQuery.error ?? new Error('加载失败')} retry={() => void overviewQuery.refetch()} />
        ) : (
          <>
            <section className="r4-jt-banner" data-testid="judge-team-banner">
              <div>
                <div className="r4-jt-banner-title">
                  <h2>{data.team.name}</h2>
                  <span className={`status ${data.team.disqualified ? 'status-failed' : 'status-ready'}`}>
                    {data.team.disqualified ? '已归档 / 停用' : '资格正常'}
                  </span>
                  {data.team.isOfficial && <span className="status status-default">官方陪练队</span>}
                  {!data.team.isOfficial && data.team.inRegistration === true && (
                    <span className="status status-ready">报名表✓</span>
                  )}
                  {!data.team.isOfficial && data.team.inRegistration === false && (
                    <span className="status status-default">未在报名表</span>
                  )}
                </div>
                <p className="muted">
                  ID: <code>{data.team.id}</code> · 队长：{data.team.captainUsername || '（未设置）'} · 成员 {data.members.length} 人
                </p>
                {!data.team.isOfficial && (
                  <div className="r4-jt-btn-row" style={{ marginTop: 8 }}>
                    <Button
                      variant={data.team.disqualified ? 'primary' : 'secondary'}
                      className="r4-jt-btn-sm"
                      disabled={busy}
                      onClick={() => confirmArchive(data.team)}
                    >
                      {data.team.disqualified ? '一键恢复队伍' : '一键归档队伍'}
                    </Button>
                    {!renaming ? (
                      <Button
                        className="r4-jt-btn-sm"
                        disabled={busy}
                        onClick={() => {
                          setRenameDraft(data.team.name)
                          setRenaming(true)
                        }}
                      >
                        修改队名
                      </Button>
                    ) : (
                      <form
                        className="r4-jt-btn-row"
                        onSubmit={e => {
                          e.preventDefault()
                          if (!renameDraft.trim()) return
                          renameMutation.mutate({ id: data.team.id, name: renameDraft.trim() })
                        }}
                      >
                        <input
                          type="text"
                          value={renameDraft}
                          maxLength={80}
                          required
                          aria-label="新队名"
                          onChange={e => setRenameDraft(e.target.value)}
                        />
                        <Button variant="primary" type="submit" className="r4-jt-btn-sm" disabled={busy}>保存队名</Button>
                        <Button type="button" className="r4-jt-btn-sm" onClick={() => setRenaming(false)}>取消</Button>
                      </form>
                    )}
                    <Button className="r4-jt-btn-sm" onClick={() => setViewMode('teams')}>返回全部队伍</Button>
                  </div>
                )}
              </div>
              <div className="r4-jt-kind-pills">
                {(
                  [
                    ['正式赛', data.summary.byKind.official, false],
                    ['官方试炼', data.summary.byKind.officialAi, false],
                    ['练习约战', data.summary.byKind.practice, false],
                    ['队内自测', data.summary.byKind.selfTest, true],
                  ] as const
                ).map(([label, bucket, isSelf]) => (
                  <span key={label} className="r4-jt-kind-pill">
                    <strong>{label}</strong>{' '}
                    {isSelf
                      ? `${bucket.completed}/${bucket.total} 场`
                      : `${bucket.wins}W-${bucket.losses}L-${bucket.draws}D (${bucket.total})`}
                  </span>
                ))}
              </div>
            </section>

            <div className="r4-hm-kpis" data-testid="judge-team-kpis">
              <div className="r4-hm-kpi">
                <span>可用 AI 版本</span>
                <strong>{data.summary.activeReadySubmissions}</strong>
                <small>
                  总提交 {data.summary.totalSubmissions} · 失败 {data.summary.failedSubmissions} · 归档 {data.summary.archivedSubmissions}
                </small>
              </div>
              <div className="r4-hm-kpi">
                <span>总战绩（胜 / 负 / 平）</span>
                <strong>{data.summary.wins}W / {data.summary.losses}L / {data.summary.draws}D</strong>
                <small>
                  已完成 {data.summary.completedMatches}/{data.summary.totalMatches} 场（胜率 {winRate}%）· 队列 {data.summary.queuedOrRunningMatches}
                </small>
              </div>
              <div className="r4-hm-kpi">
                <span>官方关主最佳净分</span>
                <strong>{bossTrial ? bossTrial.bestNetText : '暂无'}</strong>
                <small>
                  {bossTrial
                    ? `${bossTrial.opponentName} ${bossTrial.opponentVersion}（${bossTrial.wins}胜/${bossTrial.attempts}场）`
                    : '暂未挑战官方试炼'}
                </small>
              </div>
              <div className="r4-hm-kpi">
                <span>成员与人工复核</span>
                <strong>{data.members.length} 人 / {data.summary.reviewCount} 条</strong>
                <small>通过 {data.summary.approvedReviews} · 取消资格 {data.summary.disqualifiedReviews}</small>
              </div>
            </div>

            <div className="r4-segmented r4-jt-tabs" role="tablist" aria-label="队伍全景分区">
              {(
                [
                  ['overview', '总览与成员管理'],
                  ['submissions', `AI 版本 (${data.summary.totalSubmissions})`],
                  ['matches', `全部比赛 (${data.summary.totalMatches})`],
                  ['audit', `约战与复核 (${data.reviews.length + data.matchInvitations.length})`],
                ] as const
              ).map(([key, label]) => (
                <button
                  key={key}
                  type="button"
                  role="tab"
                  className="r4-seg-btn"
                  aria-selected={tab === key}
                  aria-pressed={tab === key}
                  data-testid={`judge-team-tab-${key}`}
                  onClick={() => setTab(key)}
                >
                  {label}
                </button>
              ))}
            </div>

            {tab === 'overview' && (
              <div className="r4-jt-stack">
                <div className="r4-jt-two-col">
                  <Panel title="队伍成员与账号操作" caption="支持一键重置密码、解锁锁定账号、转让队长、移出或拉入成员。">
                    {data.members.length === 0 ? (
                      <p className="muted">暂无成员。</p>
                    ) : (
                      <div className="r4-table-wrap">
                        <table className="r4-table">
                          <thead>
                            <tr>
                              <th>账号</th>
                              <th>身份 / 状态</th>
                              <th>提交</th>
                              <th>快捷操作</th>
                            </tr>
                          </thead>
                          <tbody>
                            {data.members.map(m => (
                              <tr key={m.id}>
                                <td>
                                  <strong>{m.username}</strong>
                                  <div className="muted"><code>{m.id.slice(0, 8)}</code></div>
                                </td>
                                <td>
                                  <div className="r4-jt-badge-col">
                                    <span className={`status ${m.isCaptain ? 'status-ready' : 'status-default'}`}>
                                      {m.isCaptain ? '队长' : '成员'}
                                    </span>
                                    {m.isLockedOut && (
                                      <span className="status status-failed">已锁定</span>
                                    )}
                                  </div>
                                </td>
                                <td className="r4-num">{m.readyCount}/{m.submissionCount}</td>
                                <td>
                                  <div className="r4-jt-btn-row">
                                    <Button
                                      variant="primary"
                                      className="r4-jt-btn-sm"
                                      disabled={busy}
                                      onClick={() => confirmResetPassword(m.id, m.username)}
                                    >
                                      重置密码
                                    </Button>
                                    {tempCred && tempCred.username === m.username && (
                                      <code className="r4-jt-inline-pwd" title="新临时密码，点击全选">{tempCred.password}</code>
                                    )}
                                    {(m.isLockedOut || m.accessFailedCount > 0) && (
                                      <Button
                                        className="r4-jt-btn-sm"
                                        disabled={busy}
                                        onClick={() => unlockMutation.mutate(m.id)}
                                      >
                                        解锁
                                      </Button>
                                    )}
                                    {!m.isCaptain && !data.team.isOfficial && (
                                      <Button
                                        className="r4-jt-btn-sm"
                                        disabled={busy}
                                        onClick={() => {
                                          if (!window.confirm(`确认将「${m.username}」设为本队队长？`)) return
                                          captainMutation.mutate({ id: data.team.id, userId: m.id })
                                        }}
                                      >
                                        设为队长
                                      </Button>
                                    )}
                                    {!data.team.isOfficial && (
                                      <Button
                                        className="r4-jt-btn-sm"
                                        disabled={busy}
                                        onClick={() => {
                                          if (!window.confirm(`确认将「${m.username}」移出队伍「${data.team.name}」？`)) return
                                          removeMemberMutation.mutate({ id: data.team.id, userId: m.id })
                                        }}
                                      >
                                        移出
                                      </Button>
                                    )}
                                  </div>
                                </td>
                              </tr>
                            ))}
                          </tbody>
                        </table>
                      </div>
                    )}

                    {!data.team.isOfficial && (
                      <form
                        className="r4-jt-inline-form"
                        onSubmit={e => {
                          e.preventDefault()
                          if (!addMemberName.trim()) return
                          addMemberMutation.mutate({ id: data.team.id, username: addMemberName.trim() })
                        }}
                      >
                        <input
                          type="text"
                          value={addMemberName}
                          maxLength={64}
                          placeholder="输入无队选手用户名拉入本队…"
                          onChange={e => setAddMemberName(e.target.value)}
                        />
                        <Button type="submit" className="r4-jt-btn-sm" disabled={busy || !addMemberName.trim()}>
                          拉入成员
                        </Button>
                      </form>
                    )}
                  </Panel>

                  <Panel title="结赛登记与成员邀请" caption="邮箱仅展示脱敏摘要">
                    {!data.dossier.hasRegistration ? (
                      <p className="muted">该队伍尚未填写结赛档案登记。</p>
                    ) : (
                      <dl className="r4-jt-kv">
                        <dt>登记状态</dt>
                        <dd>
                          <span className={`status ${data.dossier.isExpired ? 'status-failed' : 'status-ready'}`}>
                            {data.dossier.isExpired ? '已过期' : '有效'}
                          </span>
                        </dd>
                        <dt>GitHub PR</dt>
                        <dd><code>{data.dossier.pr ? `#${data.dossier.pr}` : '未填写'}</code></dd>
                        <dt>脱敏邮箱</dt>
                        <dd><code>{data.dossier.maskedEmail || '未同意发信 / 未填写'}</code></dd>
                        <dt>授权选项</dt>
                        <dd>
                          {data.dossier.allowPublishedName ? '允许公示队名' : '不公示队名'} ·{' '}
                          {data.dossier.allowEmailDelivery ? '允许发信' : '不发信'}
                        </dd>
                        <dt>更新 / 到期</dt>
                        <dd>
                          {data.dossier.updatedUtc ? formatTime(data.dossier.updatedUtc) : '—'} /{' '}
                          {data.dossier.expiresUtc ? formatTime(data.dossier.expiresUtc) : '—'}
                        </dd>
                      </dl>
                    )}
                    <div className="r4-jt-subblock">
                      <h3>成员邀请记录</h3>
                      {data.memberInvitations.length === 0 ? (
                        <p className="muted">暂无成员邀请记录。</p>
                      ) : (
                        <ul className="r4-jt-mini-list">
                          {data.memberInvitations.map(inv => (
                            <li key={inv.id}>
                              <span>
                                <strong>{inv.username}</strong>{' '}
                                <small className="muted">由 {inv.inviterUsername} 邀请 · {formatTime(inv.createdUtc)}</small>
                              </span>
                              <span className="status status-default">{INV_STATUS[inv.status] ?? inv.status}</span>
                            </li>
                          ))}
                        </ul>
                      )}
                    </div>
                  </Panel>
                </div>

                <Panel title="官方试炼成绩">
                  {data.officialTrials.length === 0 ? (
                    <p className="muted">该队伍暂未完成任何官方试炼对局。</p>
                  ) : (
                    <div className="r4-table-wrap">
                      <table className="r4-table">
                        <thead>
                          <tr>
                            <th>官方对手</th>
                            <th>场次</th>
                            <th>胜 / 负 / 平</th>
                            <th>最佳比分（净分）</th>
                            <th>最新净分</th>
                            <th>跳转</th>
                          </tr>
                        </thead>
                        <tbody>
                          {data.officialTrials.map(t => (
                            <tr key={`${t.opponentName}-${t.opponentVersion}-${t.opponentSubmissionId}`}>
                              <td>
                                <strong>{t.opponentName}</strong>{' '}
                                {t.opponentVersion && <code>{t.opponentVersion}</code>}
                              </td>
                              <td className="r4-num">{t.attempts}</td>
                              <td className="r4-num">{t.wins} / {t.losses} / {t.draws}</td>
                              <td className="r4-num">
                                <strong>{t.bestScoreText}</strong>{' '}
                                <span className={t.bestNetHalfPoints > 0 ? 'r4-pos' : t.bestNetHalfPoints < 0 ? 'r4-neg' : 'muted'}>
                                  ({t.bestNetText})
                                </span>
                              </td>
                              <td className={`r4-num ${t.latestNetHalfPoints > 0 ? 'r4-pos' : t.latestNetHalfPoints < 0 ? 'r4-neg' : 'muted'}`}>
                                {t.latestNetText}
                              </td>
                              <td>
                                <Link className="plain-link" to="/matches/$matchId" params={{ matchId: t.bestMatchId }} search={{ game: 1 }}>
                                  最佳局
                                </Link>
                                {t.latestMatchId && t.latestMatchId !== t.bestMatchId && (
                                  <>
                                    {' · '}
                                    <Link className="plain-link" to="/matches/$matchId" params={{ matchId: t.latestMatchId }} search={{ game: 1 }}>
                                      最新局
                                    </Link>
                                  </>
                                )}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
                </Panel>

                <ActivityHeatmap session={session} forcedTeamId={data.team.id} />
              </div>
            )}

            {tab === 'submissions' && (
              <Panel
                title="全部 AI 提交版本"
                caption={`显示 ${filteredSubs.length} 份（累计 ${data.summary.totalSubmissions} 份，最多加载最近 200 份）。`}
                action={
                  <select aria-label="筛选提交状态" value={subFilter} onChange={e => setSubFilter(e.target.value)}>
                    <option value="all">全部状态</option>
                    <option value="active-ready">可用（未归档）</option>
                    <option value="failed">编译失败</option>
                    <option value="archived">已归档</option>
                    <option value="pending">排队/编译中</option>
                  </select>
                }
              >
                {filteredSubs.length === 0 ? (
                  <p className="muted">没有符合筛选条件的提交版本。</p>
                ) : (
                  <div className="r4-table-wrap">
                    <table className="r4-table">
                      <thead>
                        <tr>
                          <th>AI 名称 / 版本</th>
                          <th>上传者</th>
                          <th>提交时间</th>
                          <th>状态 / 复核</th>
                          <th>源码与诊断</th>
                        </tr>
                      </thead>
                      <tbody>
                        {filteredSubs.map(s => (
                          <tr key={s.id}>
                            <td>
                              <strong>{s.displayName || s.note || '未命名版本'}</strong>{' '}
                              {s.version && <code>{s.version}</code>}
                              <div className="muted">
                                <code>{s.id.slice(0, 8)}</code>
                                {s.compiler ? ` · ${s.compiler}` : ''}
                              </div>
                              {s.note && s.note !== s.displayName && <div className="muted">{s.note}</div>}
                            </td>
                            <td>{s.uploaderUsername}</td>
                            <td className="r4-num">{formatTime(s.createdUtc)}</td>
                            <td>
                              <div className="r4-jt-badge-col">
                                {s.archivedUtc ? <Status value="archived" /> : <Status value={s.status} />}
                                {s.latestReviewDecision && (
                                  <span className={`status ${s.latestReviewDecision === 'disqualified' ? 'status-failed' : 'status-ready'}`}>
                                    {s.latestReviewDecision === 'disqualified' ? '复核取消资格' : '复核通过'}
                                  </span>
                                )}
                              </div>
                            </td>
                            <td>
                              <div className="r4-jt-btn-row r4-jt-sub-actions">
                                {validId(s.id) && (
                                  <a className="plain-link" href={'/api/submissions/' + encodeURIComponent(s.id) + '/source'} download="ai.cpp">
                                    <Icon name="download" />下载源码
                                  </a>
                                )}
                                {s.status === 'failed' && (
                                  <Button
                                    className="r4-jt-btn-sm"
                                    disabled={busy}
                                    onClick={() => requeueSubMutation.mutate(s.id)}
                                  >
                                    重新排队编译
                                  </Button>
                                )}
                              </div>
                              <details className="r4-jt-details">
                                <summary>编译诊断 / SHA256</summary>
                                <pre className="r4-jt-pre">{s.diagnostic || '尚无编译诊断。'}</pre>
                                <small className="muted"><code>{s.sourceHash || '—'}</code></small>
                              </details>
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </Panel>
            )}

            {tab === 'matches' && (
              <Panel
                title="全部比赛记录"
                caption={`显示 ${filteredMatches.length} 场（累计 ${data.summary.totalMatches} 场，最多加载最近 200 场）。`}
                action={
                  <div className="r4-hm-actions">
                    <select aria-label="按比赛类型筛选" value={matchKind} onChange={e => setMatchKind(e.target.value)}>
                      <option value="all">全部类型</option>
                      <option value="official">正式赛</option>
                      <option value="official-ai">官方试炼</option>
                      <option value="practice">练习约战</option>
                      <option value="self-test">队内自测</option>
                    </select>
                    <select aria-label="按胜负筛选" value={matchOutcome} onChange={e => setMatchOutcome(e.target.value)}>
                      <option value="all">全部结果</option>
                      <option value="win">仅胜场</option>
                      <option value="loss">仅负场</option>
                      <option value="draw">仅平局</option>
                      <option value="pending">排队/进行中</option>
                      <option value="failed">失败</option>
                    </select>
                  </div>
                }
              >
                {filteredMatches.length === 0 ? (
                  <p className="muted">没有符合筛选条件的比赛。</p>
                ) : (
                  <div className="r4-table-wrap">
                    <table className="r4-table">
                      <thead>
                        <tr>
                          <th>类型 / 赛事</th>
                          <th>对手与版本</th>
                          <th>结果 / 比分</th>
                          <th>时间 / 种子</th>
                          <th>操作</th>
                        </tr>
                      </thead>
                      <tbody>
                        {filteredMatches.map(m => (
                          <tr key={m.id}>
                            <td>
                              <span className="status status-default">{kindName(m.kind)}</span>
                              {(m.eventName || m.roundName) && (
                                <div className="muted">{[m.eventName, m.roundName].filter(Boolean).join(' · ')}</div>
                              )}
                            </td>
                            <td>
                              <div>
                                {m.isSelfTest ? (
                                  <span className="muted">队内自测</span>
                                ) : (
                                  <button
                                    type="button"
                                    className="r4-jt-link-btn"
                                    onClick={() => openTeam(m.opponentTeamId)}
                                  >
                                    {m.opponentTeamName}
                                  </button>
                                )}
                              </div>
                              <div className="muted">己方：{m.ownVersionLabel}</div>
                              <div className="muted">对方：{m.opponentVersionLabel}</div>
                            </td>
                            <td>
                              <div className="r4-jt-badge-col">
                                {outcomeTag(m.outcome)}
                                {m.faults !== null && m.faults > 0 && (
                                  <span className="status status-failed">fault×{m.faults}</span>
                                )}
                              </div>
                              {m.scoreText && (
                                <div className="r4-num">
                                  <strong>{m.scoreText}</strong>{' '}
                                  <span className={(m.netHalf ?? 0) > 0 ? 'r4-pos' : (m.netHalf ?? 0) < 0 ? 'r4-neg' : 'muted'}>
                                    ({m.netText})
                                  </span>
                                </div>
                              )}
                            </td>
                            <td className="r4-num">
                              <div>{formatTime(m.createdUtc)}</div>
                              <div className="muted"><code>seed {m.seed}</code></div>
                            </td>
                            <td>
                              <div className="r4-jt-btn-row">
                                <Link className="plain-link" to="/matches/$matchId" params={{ matchId: m.id }} search={{ game: 1 }}>
                                  详情 / 回放 →
                                </Link>
                                {m.status === 'failed' && (
                                  <Button
                                    className="r4-jt-btn-sm"
                                    disabled={busy}
                                    onClick={() => requeueMatchMutation.mutate(m.id)}
                                  >
                                    重新排队
                                  </Button>
                                )}
                              </div>
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </Panel>
            )}

            {tab === 'audit' && (
              <div className="r4-jt-two-col">
                <Panel title="源码人工复核记录" caption="该队伍所有提交的历史复核结论。">
                  {data.reviews.length === 0 ? (
                    <p className="muted">暂无人工复核记录。</p>
                  ) : (
                    <div className="r4-table-wrap">
                      <table className="r4-table">
                        <thead>
                          <tr>
                            <th>提交版本</th>
                            <th>结论</th>
                            <th>理由</th>
                            <th>裁判 / 时间</th>
                          </tr>
                        </thead>
                        <tbody>
                          {data.reviews.map(r => (
                            <tr key={r.id}>
                              <td>
                                <strong>{r.submissionLabel}</strong>
                                <div className="muted"><code>{r.submissionId.slice(0, 8)}</code></div>
                              </td>
                              <td>
                                <span className={`status ${r.decision === 'disqualified' ? 'status-failed' : 'status-ready'}`}>
                                  {r.decision === 'disqualified' ? '取消资格' : '复核通过'}
                                </span>
                              </td>
                              <td>{r.reason}</td>
                              <td className="r4-num">
                                <div>{r.judgeUsername}</div>
                                <div className="muted">{formatTime(r.createdUtc)}</div>
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
                </Panel>

                <Panel title="约战邀请记录" caption="最近 50 条发出与收到的跨队约战邀请。">
                  {data.matchInvitations.length === 0 ? (
                    <p className="muted">暂无约战邀请记录。</p>
                  ) : (
                    <div className="r4-table-wrap">
                      <table className="r4-table">
                        <thead>
                          <tr>
                            <th>方向</th>
                            <th>对方队伍</th>
                            <th>状态</th>
                            <th>时间 / 比赛</th>
                          </tr>
                        </thead>
                        <tbody>
                          {data.matchInvitations.map(inv => {
                            const isOut = inv.direction === 'outgoing'
                            const otherId = isOut ? inv.toTeamId : inv.fromTeamId
                            const otherName = isOut ? inv.toTeamName : inv.fromTeamName
                            return (
                              <tr key={inv.id}>
                                <td><span className="status status-default">{isOut ? '发出' : '收到'}</span></td>
                                <td>
                                  <button
                                    type="button"
                                    className="r4-jt-link-btn"
                                    onClick={() => openTeam(otherId)}
                                  >
                                    {otherName}
                                  </button>
                                  <div className="muted">
                                    {inv.fromVersionLabel}
                                    {inv.toVersionLabel ? ` vs ${inv.toVersionLabel}` : ''}
                                  </div>
                                </td>
                                <td><span className="status status-default">{INV_STATUS[inv.status] ?? inv.status}</span></td>
                                <td className="r4-num">
                                  <div>{formatTime(inv.createdUtc)}</div>
                                  {inv.matchId && (
                                    <Link className="plain-link" to="/matches/$matchId" params={{ matchId: inv.matchId }} search={{ game: 1 }}>
                                      查看比赛 →
                                    </Link>
                                  )}
                                </td>
                              </tr>
                            )
                          })}
                        </tbody>
                      </table>
                    </div>
                  )}
                </Panel>
              </div>
            )}
          </>
        )
      )}
    </>
  )
}
