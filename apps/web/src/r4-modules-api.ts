import { ApiError } from './api'

export class R4FeatureError extends ApiError {
  constructor(status: number, public readonly messageText: string) {
    super(status)
  }
}

export function featureErrorMessage(error: unknown): string {
  if (error instanceof R4FeatureError && error.messageText) return error.messageText
  if (error instanceof ApiError) {
    if (error.status === 401) return '登录已过期，请重新登录。'
    if (error.status === 403) return '当前账号无权执行此操作。'
    if (error.status === 404) return '当前环境未启用此功能，或记录不存在。'
  }
  return '请求未完成，请刷新页面后重试。'
}

async function rawRequest(path: string, init?: RequestInit): Promise<Response> {
  if (!/^\/api\/[^\\\r\n#]*$/.test(path)) throw new ApiError(400)
  const response = await fetch(path, {
    ...init,
    credentials: 'same-origin',
    redirect: 'error',
    cache: 'no-store',
  })
  if (!response.ok) {
    let message = ''
    try {
      const payload = (await response.json()) as { error?: unknown; detail?: unknown }
      if (typeof payload.error === 'string') message = payload.error
      else if (typeof payload.detail === 'string') message = payload.detail
    } catch {
      // ignore non-json error body
    }
    throw new R4FeatureError(response.status, message)
  }
  return response
}

async function csrfToken(): Promise<string> {
  const res = await rawRequest('/api/session/csrf', { headers: { Accept: 'application/json' } })
  const data = (await res.json()) as { token?: unknown }
  if (typeof data.token !== 'string' || !data.token) throw new ApiError(502)
  return data.token
}

export async function apiGet<T>(path: string, signal?: AbortSignal): Promise<T> {
  const res = await rawRequest(path, { headers: { Accept: 'application/json' }, signal: signal ?? null })
  return (await res.json()) as T
}

export async function apiPost<T>(path: string, body: unknown): Promise<T> {
  const token = await csrfToken()
  const res = await rawRequest(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', 'X-CSRF-TOKEN': token },
    body: JSON.stringify(body),
  })
  if (res.status === 204) return undefined as T
  return (await res.json()) as T
}

export async function apiDelete<T>(path: string): Promise<T> {
  const token = await csrfToken()
  const res = await rawRequest(path, {
    method: 'DELETE',
    headers: { Accept: 'application/json', 'X-CSRF-TOKEN': token },
  })
  if (res.status === 204) return undefined as T
  return (await res.json()) as T
}

export function newRequestKey(): string {
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), b => b.toString(16).padStart(2, '0')).join('')
}

export type FeatureEligibility = {
  teamId: string | null
  eligible: boolean
  limit: number
  active: number
  available: number
  selfTest: number
  practice: number
  officialAi: number
  officialAiEnabled: boolean
  rematchEnabled: boolean
  dossierEnabled: boolean
}

export type ActivityDay = {
  date: string
  weekday: number
  total: number
  ready: number
  level: number
  frozen?: boolean
  freezeState?: 'pre' | 'frozen' | 'frosted' | 'thawed' | 'warm-thawed'
  thawedByToday?: boolean
}

export type ActivityHour = {
  hour: number
  total: number
  ready: number
  frozen?: boolean
}

export type ActivityFreezeState = {
  isFrozen: boolean
  todayState: 'frozen' | 'frosted' | 'thawed'
  todayCount: number
  dailyThreshold: number
  emptyRunThreshold: number
  remainingToThaw: number
  currentHour: number
  currentHourCount: number
  hoursSinceLast: number | null
  slotFrozen: boolean
  frozenDaysCount: number
  frozenSlotsCount: number
  warmThawThreshold?: number
  warmThawStep?: number
  warmThawLookbackDays?: number
  warmThawBudget?: number
  warmThawedDaysCount?: number
  warmThawedDates?: string[]
  reason: string
}

export type ActivityHeatmapData = {
  offset: string
  total: number
  ready: number
  weeks: number
  freeze?: ActivityFreezeState
  stats: {
    totalSubmissions: number
    readySubmissions: number
    activeDays: number
    currentStreak: number
    longestStreak: number
    peakHour: number
    peakHourCount: number
    lateNightCount: number
    lateNightPercent: number
    rangeStart: string
    rangeEnd: string
  }
  calendar: ActivityDay[]
  hours: ActivityHour[]
}

export type TrialTierSlot = {
  tier: number
  rankTag: string
  label: string
  available: boolean
  submissionId: string | null
  displayName: string
  version: string
  description: string
  ownBestNetHalfPoints: number | null
  ownBestNetText: string | null
  ownCleared: boolean
  ownBestMatchId: string | null
}

export type TrialDimensionCard = {
  code: string
  name: string
  tagline: string
  summary: string
  availableCount: number
  clearedCount: number
  tiers: TrialTierSlot[]
}

export type TrialClassicBot = {
  submissionId: string
  displayName: string
  version: string
  description: string
  ownBestNetHalfPoints: number | null
  ownBestNetText: string | null
  ownCleared: boolean
  ownBestMatchId: string | null
}

export type TrialBossInfo = {
  key?: string
  badge?: string
  available: boolean
  submissionId: string | null
  displayName: string
  version: string
  tagline: string
  summary: string
  totalListed?: number
  ownBestNetHalfPoints: number | null
  ownBestNetText: string | null
  ownBestVersionLabel: string | null
  ownSampleCount?: number
  ownLatestNetText?: string | null
  ownCleared: boolean
  ownBestMatchId: string | null
}

export type BossLeaderboardEntry = {
  rank: number | null
  displayName: string
  isAnonymousName: boolean
  versionLabel: string
  isVersionHidden: boolean
  netHalfPoints: number
  netScoreText: string
  sampleCount?: number
  latestNetHalfPoints?: number
  latestNetScoreText?: string
  isOwn: boolean
  isPositive: boolean
  isNegativeOptIn: boolean
  listedPublicly?: boolean
  judgeTeamName?: string
  judgeVersionLabel?: string
  judgeMatchId?: string
  privacyNote?: string
}

export type TrialBossLeaderboard = {
  bossKey?: string
  bossLabel: string
  tagline?: string
  windowSize?: number
  totalListed: number
  entries: BossLeaderboardEntry[]
  own: {
    hasPlayed: boolean
    netHalfPoints: number | null
    netScoreText: string | null
    sampleCount?: number
    latestNetHalfPoints?: number | null
    latestNetScoreText?: string | null
    versionLabel: string | null
    callsign: string
    listedPublicly: boolean
    publicRank: number | null
    preferences: {
      showTeamName: boolean
      showVersion: boolean
      optInLeaderboard: boolean | null
    }
  } | null
}

export type BossBoardResetNotice = {
  teamId: string
  teamName: string
  bossKey: string
  bossLabel: string
  resetUtc: string
  reason: string
}

export type EvoCutoverInfo = {
  nextVersion: string
  scheduledCutoverUtc: string
  behavioralBadge: string | null
  generation: number
}

export type EvoHallOfFameEntry = {
  submissionId: string
  version: string
  releasedUtc: string
  retiredUtc: string
  totalCleared: number
  top3: Array<{
    rank: number
    displayName: string
    isAnonymousName: boolean
    versionLabel: string
    netScoreText: string
    sampleCount: number
  }>
}

export type EvoHuntLogItem = {
  matchId: string
  status: string
  teamName: string | null
  ownVersionLabel: string
  bossVersionLabel: string
  netHalfPoints: number | null
  netScoreText: string | null
  createdUtc: string
}

export type TrialsOverviewData = {
  isJudge: boolean
  hasTeam: boolean
  totalOfficialReady: number
  evoCutover?: EvoCutoverInfo | null
  recentHunts?: EvoHuntLogItem[]
  evoHallOfFame?: EvoHallOfFameEntry[]
  boardResetNotices?: BossBoardResetNotice[]
  dimensions: TrialDimensionCard[]
  classicAndBoss: {
    code: string
    name: string
    tagline: string
    summary: string
    classics: TrialClassicBot[]
    boss: TrialBossInfo
    bosses?: TrialBossInfo[]
  }
  leaderboard: TrialBossLeaderboard
  leaderboards?: TrialBossLeaderboard[]
}

export type DossierData = {
  teamName: string
  isCaptain: boolean
  hasRegistration: boolean
  isExpired: boolean
  retentionDays: number
  pr: string
  email: string
  maskedEmail: string | null
  allowEmailDelivery: boolean
  allowPublishedName: boolean
  updatedUtc: string | null
  expiresUtc: string | null
  warning: string | null
}

export type RematchResponse = {
  matchId?: string
  invitationId?: string
  seed?: number
  requestedSeed?: number | null
  lockedOpponentVersion?: boolean
}

export type JudgeTeamListItem = {
  id: string
  name: string
  disqualified: boolean
  isOfficial: boolean
  captainUsername: string | null
  inRegistration: boolean | null
  memberCount: number
  submissionCount: number
  readyCount: number
  latestReadySubmissionId: string | null
  latestReadyLabel: string | null
  matchCount: number
  latestSubmissionUtc: string | null
}

export type JudgeTeamListSummary = {
  totalTeams: number
  activeTeams: number
  archivedTeams: number
  registrationCount: number | null
  queuedMatches: number
  runningMatches: number
  queuedSubmissions: number
  unassignedUsersCount: number
}

export type JudgeTeamListResponse = {
  teams: JudgeTeamListItem[]
  summary?: JudgeTeamListSummary
}

export type JudgeUserListItem = {
  id: string
  username: string
  teamId: string | null
  teamName: string | null
  teamDisqualified: boolean
  isCaptain: boolean
  isLockedOut: boolean
  lockoutEndUtc: string | null
  accessFailedCount: number
}

export type JudgeServerStatusData = {
  sampledUtc: string
  os: string
  level: 'idle' | 'normal' | 'busy' | 'high'
  recommendation: string
  cpu: {
    logicalCores: number
    usagePercent: number | null
    load1: number | null
    load5: number | null
    load15: number | null
    runningProcesses: number | null
    totalProcesses: number | null
  }
  memory: {
    totalBytes: number | null
    availableBytes: number | null
    usedBytes: number | null
    usedPercent: number | null
    swapTotalBytes: number | null
    swapUsedBytes: number | null
  }
  disk: {
    mountPath: string
    totalBytes: number | null
    freeBytes: number | null
    usedBytes: number | null
    usedPercent: number | null
  }
  uptime: {
    hostUptimeSeconds: number | null
    processUptimeSeconds: number
    processWorkingSetBytes: number
  }
  contest: {
    runningMatches: number
    queuedMatches: number
    oldestQueuedMatchSeconds: number | null
    failedMatches24h: number
    completedMatchesTotal: number
    matchesLast10m: number
    matchesLast30m: number
    matchesLast60m: number
    compilingSubmissions: number
    queuedSubmissions: number
    readySubmissionsTotal: number
    activeTeams: number
    archivedTeams: number
    registrationCount: number | null
    registrationSyncOk: boolean
  }
}

export type JudgeTeamKindBucket = {
  total: number
  completed: number
  wins: number
  losses: number
  draws: number
}

export type JudgeTeamOverview = {
  team: {
    id: string
    name: string
    disqualified: boolean
    isOfficial: boolean
    inRegistration: boolean | null
    captainUserId: string | null
    captainUsername: string | null
  }
  members: Array<{
    id: string
    username: string
    isCaptain: boolean
    isLockedOut: boolean
    lockoutEndUtc: string | null
    accessFailedCount: number
    submissionCount: number
    readyCount: number
  }>
  memberInvitations: Array<{
    id: string
    username: string
    inviterUsername: string
    status: string
    createdUtc: string
    expiresUtc: string
  }>
  dossier: {
    hasRegistration: boolean
    isExpired: boolean
    pr: string
    maskedEmail: string | null
    allowPublishedName: boolean
    allowEmailDelivery: boolean
    updatedUtc: string | null
    expiresUtc: string | null
  }
  summary: {
    totalSubmissions: number
    readySubmissions: number
    activeReadySubmissions: number
    archivedSubmissions: number
    failedSubmissions: number
    pendingSubmissions: number
    totalMatches: number
    completedMatches: number
    queuedOrRunningMatches: number
    failedMatches: number
    wins: number
    losses: number
    draws: number
    byKind: {
      official: JudgeTeamKindBucket
      officialAi: JudgeTeamKindBucket
      practice: JudgeTeamKindBucket
      selfTest: JudgeTeamKindBucket
    }
    reviewCount: number
    approvedReviews: number
    disqualifiedReviews: number
  }
  officialTrials: Array<{
    opponentName: string
    opponentVersion: string
    opponentSubmissionId: string
    attempts: number
    wins: number
    losses: number
    draws: number
    bestNetHalfPoints: number
    bestNetText: string
    bestScoreText: string
    bestMatchId: string
    latestNetHalfPoints: number
    latestNetText: string
    latestMatchId: string
    latestCreatedUtc: string
  }>
  submissions: Array<{
    id: string
    displayName: string
    version: string
    note: string
    status: string
    archivedUtc: string | null
    createdUtc: string
    compiler: string
    sourceHash: string
    diagnostic: string
    uploaderUsername: string
    latestReviewDecision: string | null
    latestReviewReason: string | null
  }>
  matches: Array<{
    id: string
    kind: string
    eventName: string
    roundName: string
    status: string
    seed: number
    createdUtc: string
    scheduledUtc: string | null
    isSelfTest: boolean
    opponentTeamId: string
    opponentTeamName: string
    ownSubmissionId: string
    ownVersionLabel: string
    opponentSubmissionId: string
    opponentVersionLabel: string
    ownScoreHalf: number | null
    oppScoreHalf: number | null
    netHalf: number | null
    scoreText: string | null
    netText: string | null
    outcome: string
    faults: number | null
  }>
  matchInvitations: Array<{
    id: string
    direction: 'incoming' | 'outgoing'
    fromTeamId: string
    fromTeamName: string
    toTeamId: string
    toTeamName: string
    fromVersionLabel: string
    toVersionLabel: string | null
    status: string
    matchId: string | null
    createdUtc: string
    expiresUtc: string
  }>
  reviews: Array<{
    id: string
    submissionId: string
    submissionLabel: string
    decision: string
    reason: string
    judgeUsername: string
    createdUtc: string
  }>
  activity: ActivityHeatmapData
}
