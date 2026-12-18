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
}

export type ActivityHour = {
  hour: number
  total: number
  ready: number
}

export type ActivityHeatmapData = {
  offset: string
  total: number
  ready: number
  weeks: number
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

export type TrialsOverviewData = {
  isJudge: boolean
  hasTeam: boolean
  totalOfficialReady: number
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
