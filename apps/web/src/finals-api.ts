import { ApiError } from './api'
import { partyGet } from './party-api'

async function finalsPost<T>(path: string, payload?: Record<string, unknown> | FormData): Promise<T> {
  const auth = await partyGet<{ token?: string }>('/api/session/csrf')
  if (typeof auth.token !== 'string' || !auth.token) throw new ApiError(502)
  const headers = new Headers({ 'X-CSRF-TOKEN': auth.token, Accept: 'application/json' })
  if (!(payload instanceof FormData) && payload !== undefined) {
    headers.set('Content-Type', 'application/json')
  }
  const res = await fetch(path, {
    method: 'POST',
    credentials: 'same-origin',
    cache: 'no-store',
    redirect: 'error',
    headers,
    body: payload instanceof FormData ? payload : payload === undefined ? null : JSON.stringify(payload),
  })
  if (!res.ok) {
    let detail = ''
    try {
      if ((res.headers.get('Content-Type') ?? '').includes('application/json')) {
        const body = (await res.json()) as { error?: unknown }
        if (typeof body?.error === 'string') detail = body.error.trim().slice(0, 240)
      }
    } catch { /* ignore */ }
    throw new ApiError(res.status, 0, detail)
  }
  return res.json() as Promise<T>
}

export type FinalsSubView = {
  id: string
  displayName: string
  version: string
  label: string
  note: string
  status: string
  diagnostic: string
  sourceHash: string
  binaryHash: string
  createdUtc: string
}

export type FinalsHotfixAttemptView = {
  submissionId: string
  label: string
  sourceHash: string
  note: string
  uploadedBy: string
  uploadedUtc: string
  receivedWithinWindow: boolean
  judgeProxy: boolean
  compileStatus: string
  compileDiagnostic: string
  smokeStatus: 'pending_compile' | 'queued' | 'running' | 'passed' | 'failed' | 'skipped_no_baseline'
  smokeSummary: string
  smokeMatchId: string | null
  smokeSelfScore: number | null
  smokeBaselineScore: number | null
  verified: boolean
}

export type FinalsReplayPackView = {
  fileName: string
  sha256: string
  bytes: number
  boundUtc: string | null
  note: string
  canDownload: boolean
}

export type FinalsAccessData = {
  isJudge: boolean
  isFinalist: boolean
  isTest?: boolean
  canAccess: boolean
  seed?: number
  pool?: string
  hotfixEligible: boolean
  hotfixPhase: 'idle' | 'open' | 'grace' | 'sealed'
  initialFrozen: boolean
}

export type FinalsTeamWorkspace = {
  isJudge: boolean
  isFinalist: boolean
  isTest?: boolean
  serverNowUtc: string
  teamId?: string
  teamName?: string
  seed?: number
  pool?: string
  isCaptain?: boolean
  captainOnly?: boolean
  announcementNote?: string
  initialDeadlineUtc?: string | null
  initialFrozen?: boolean
  initialEffectivelyFrozen?: boolean
  initialOverrideOpen?: boolean
  canEditInitial?: boolean
  initialBlockedReason?: string | null
  hotfixEligible?: boolean
  hotfixPhase?: 'idle' | 'open' | 'grace' | 'sealed'
  hotfixStartUtc?: string | null
  hotfixEndUtc?: string | null
  hotfixGraceSeconds?: number
  hotfixDurationMinutes?: number
  canSubmitHotfix?: boolean
  hotfixBlockedReason?: string | null
  canToggleRevert?: boolean
  revertToBaseline?: boolean
  smokeBaselineLabel?: string | null
  replayPack?: FinalsReplayPackView | null
  initialSelection?: FinalsSubView | null
  initialFallback?: FinalsSubView | null
  baseline?: FinalsSubView | null
  effective?: FinalsSubView | null
  effectiveMode?: string
  effectiveExplain?: string
  readyVersions?: FinalsSubView[]
  recentSubmissions?: FinalsSubView[]
  hotfixAttempts?: FinalsHotfixAttemptView[]
  history?: Array<{
    action: string
    submissionId: string
    label: string
    actorUsername: string
    atUtc: string
    detail: string
  }>
  finalists?: Array<{ seed: number; pool: string; teamName: string }>
}

export type JudgeFinalsTeamRow = {
  teamId: string
  teamName: string
  seed: number
  pool: string
  isTest?: boolean
  initialOverrideOpen: boolean
  hotfixEligible: boolean
  revertToBaseline: boolean
  initialStatus: 'locked' | 'fallback' | 'missing'
  initialLocked: FinalsSubView | null
  initialLockedBy: string | null
  initialLockedUtc: string | null
  baseline: FinalsSubView | null
  effective: FinalsSubView | null
  effectiveMode: string
  effectiveExplain: string
  readyCount: number
  readyVersions: FinalsSubView[]
  hotfixAttempts: FinalsHotfixAttemptView[]
}

export type JudgeFinalsOverview = {
  serverNowUtc: string
  initialDeadlineUtc: string | null
  initialFrozen: boolean
  initialEffectivelyFrozen: boolean
  captainOnly: boolean
  announcementNote: string
  hotfixPhase: 'idle' | 'open' | 'grace' | 'sealed'
  hotfixOpen: boolean
  hotfixSealed: boolean
  hotfixStartUtc: string | null
  hotfixEndUtc: string | null
  hotfixDurationMinutes: number
  hotfixGraceSeconds: number
  smokeOpponentSubmissionId: string
  smokeBaselineLabel: string
  officialBaselines: Array<{ id: string; label: string }>
  replayPack: FinalsReplayPackView | null
  availableReplayFiles: Array<{ fileName: string; bytes: number; updatedUtc: string }>
  extraFinalistTeamIds: string[]
  allTeams: Array<{ id: string; name: string }>
  summary: {
    totalFinalists: number
    initialLockedCount: number
    initialReadyCount: number
    hotfixEligibleCount: number
    hotfixUpgradedCount: number
  }
  teams: JudgeFinalsTeamRow[]
}

export const getFinalsAccess = (signal?: AbortSignal) =>
  partyGet<FinalsAccessData>('/api/finals/access', signal)

export const getFinalsWorkspace = (signal?: AbortSignal) =>
  partyGet<FinalsTeamWorkspace>('/api/finals/me', signal)

export const lockFinalsInitial = (submissionId: string) =>
  finalsPost<FinalsTeamWorkspace>('/api/finals/initial-lock', { submissionId })

export const uploadFinalsInitial = (body: FormData) =>
  finalsPost<{ id: string; status: string; sourceHash: string; message: string }>('/api/finals/initial-upload', body)

export const submitFinalsHotfix = (body: FormData) =>
  finalsPost<{ id: string; status: string; sourceHash: string; message: string }>('/api/finals/hotfix-submit', body)

export const setFinalsHotfixRevert = (revertToBaseline: boolean) =>
  finalsPost<FinalsTeamWorkspace>('/api/finals/hotfix-revert', { revertToBaseline })

export const getJudgeFinalsOverview = (signal?: AbortSignal) =>
  partyGet<JudgeFinalsOverview>('/api/judge/finals/overview', signal)

export const saveJudgeFinalsConfig = (payload: {
  initialDeadlineUtc: string | null
  initialFrozen: boolean
  captainOnly: boolean
  announcementNote: string
  hotfixDurationMinutes: number
  hotfixGraceSeconds: number
  smokeOpponentSubmissionId: string
  extraFinalistTeamIds?: string[]
}) => finalsPost<JudgeFinalsOverview>('/api/judge/finals/config', payload)

export const updateJudgeFinalsTeam = (
  teamId: string,
  payload: {
    initialOverrideOpen?: boolean
    hotfixEligible?: boolean
    initialSubmissionId?: string | null
    clearInitialSelection?: boolean
    revertToBaseline?: boolean
  },
) => finalsPost<JudgeFinalsOverview>(`/api/judge/finals/teams/${encodeURIComponent(teamId)}`, payload)

export const controlJudgeFinalsHotfix = (payload: {
  action: 'open' | 'extend' | 'seal' | 'reset'
  durationMinutes?: number
  extraMinutes?: number
  finalFourTeamIds?: string[]
}) => finalsPost<JudgeFinalsOverview>('/api/judge/finals/hotfix-control', payload)

export const proxyUploadJudgeFinalsHotfix = (teamId: string, body: FormData) =>
  finalsPost<JudgeFinalsOverview>(`/api/judge/finals/teams/${encodeURIComponent(teamId)}/proxy-upload`, body)

export const bindJudgeFinalsReplayPack = (fileName: string, note: string) =>
  finalsPost<JudgeFinalsOverview>('/api/judge/finals/replay-pack/bind', { fileName, note })

export const uploadJudgeFinalsReplayPack = (body: FormData) =>
  finalsPost<JudgeFinalsOverview>('/api/judge/finals/replay-pack/upload', body)

export type JudgeDeskMode = { mode: 'live' | 'rehearsal'; rehearsalAvailable: boolean }

export const getJudgeDeskMode = (signal?: AbortSignal) =>
  partyGet<JudgeDeskMode>('/api/judge/finals/desk-mode', signal)

export const setJudgeDeskMode = (mode: 'live' | 'rehearsal') =>
  finalsPost<JudgeDeskMode>('/api/judge/finals/desk-mode', { mode })

export type JudgePracticeAccessMode = 'finalists_only' | 'lock_all' | 'open_all'

export type JudgePracticeAccess = {
  mode: JudgePracticeAccessMode
  paused: boolean
  allowFinalistsPractice: boolean
  blockSubmissions: boolean
  message: string
}

export const getJudgePracticeAccess = (signal?: AbortSignal) =>
  partyGet<JudgePracticeAccess>('/api/judge/finals/practice-access', signal)

export const setJudgePracticeAccess = (mode: JudgePracticeAccessMode) =>
  finalsPost<JudgePracticeAccess>('/api/judge/finals/practice-access', { mode })
