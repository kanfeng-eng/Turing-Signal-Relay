import { apiGet, apiPost } from './r4-modules-api'

export type SurveyEffectiveState = 'closed' | 'upcoming' | 'open' | 'ended'
export type SurveyMode = 'closed' | 'scheduled' | 'open'

export interface SurveyResponsePayload {
  workflowLevel: string
  aiCodeShare: string
  rewriteDepth: string
  primaryModels: string[]
  moduleDivision: Record<string, string>
  localHarness: string
  codePacking: string
  bestHelpVsPitfall: string
  trueDifferentiator: string
  calibrationOptIn: boolean
}

export interface SavedSurveyResponse extends SurveyResponsePayload {
  updatedByUsername: string
  updatedUtc: string
}

export interface SurveyStatusDto {
  effectiveState: SurveyEffectiveState
  mode: SurveyMode
  openAtUtc: string | null
  closeAtUtc: string | null
  serverNowUtc: string
  teaserNote: string
  eligible: boolean
  isJudge: boolean
  teamName: string
  myResponse: SavedSurveyResponse | null
}

export interface SurveySubmitResult {
  saved: boolean
  updatedByUsername: string
  updatedUtc: string
}

export interface JudgeSurveyEntryRow {
  teamName: string
  rankTier: string
  workflowLevel: string
  aiCodeShare: string
  rewriteDepth: string
  calibrationOptIn: boolean
  updatedByUsername: string
  updatedUtc: string
}

export interface JudgeSurveyConfigDto {
  mode: SurveyMode
  openAtUtc: string | null
  closeAtUtc: string | null
  teaserNote: string
  updatedUtc: string
}

export interface JudgeSurveyOverviewDto {
  effectiveState: SurveyEffectiveState
  serverNowUtc: string
  config: JudgeSurveyConfigDto
  formalTotal: number
  formalSubmittedCount: number
  exhibitionSubmittedCount: number
  otherSubmittedCount: number
  calibrationOptInCount: number
  formalEntries: JudgeSurveyEntryRow[]
}

export function getSurveyStatus(signal?: AbortSignal) {
  return apiGet<SurveyStatusDto>('/api/survey/status', signal)
}

export function submitSurvey(payload: SurveyResponsePayload) {
  return apiPost<SurveySubmitResult>('/api/survey/submit', payload)
}

export function getJudgeSurveyOverview(signal?: AbortSignal) {
  return apiGet<JudgeSurveyOverviewDto>('/api/judge/survey/overview', signal)
}

export function saveJudgeSurveyConfig(payload: {
  mode: SurveyMode
  openAtUtc: string | null
  closeAtUtc: string | null
  teaserNote: string
}) {
  return apiPost<{
    effectiveState: SurveyEffectiveState
    serverNowUtc: string
    config: JudgeSurveyConfigDto
  }>('/api/judge/survey/config', payload)
}
