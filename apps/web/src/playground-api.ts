import { apiGet, apiPost } from './r4-modules-api'

export interface OpenChallengeConfig {
  enabled: boolean
  submissionId: string
  anonymousTeam: boolean
  anonymousVersion: boolean
  aliasCode: string
  tagline: string
}

export interface OpenChallengeListing {
  listingId: string
  isSelf: boolean
  anonymousTeam: boolean
  anonymousVersion: boolean
  displayName: string
  versionLabel: string
  prelimRank: number | null
  tagline: string
  updatedUtc: string
}

export interface OpenChallengeOverview {
  eligible: boolean
  ownConfig: OpenChallengeConfig
  listings: OpenChallengeListing[]
}

export interface IncomingOpenMatch {
  id: string
  challengerName: string
  challengerVersion: string
  ownVersion: string
  status: string
  verdict: '' | 'win' | 'loss' | 'draw'
  createdUtc: string
}

export interface OwnNpcStatus {
  teamId: string
  teamName: string
  prelimRank: number
  tier: string
  isTop8: boolean
  styleLabel: string
  enabled: boolean
  battleCry: string
  emblemUrl: string
}

export interface PlayerNpcCard {
  teamId: string
  teamName: string
  prelimRank: number
  tier: string
  styleLabel: string
  seriesWins: number
  seriesLosses: number
  battleCry: string
  emblemUrl: string
  totalChallenges: number
  defenseWinRate: number | null
  viewerStatus: 'self' | 'unplayed' | 'attempted' | 'defeated'
  isSelf: boolean
}

export interface PlayerNpcOverview {
  eligible: boolean
  isCaptain: boolean
  catalogTotal: number
  enabledTotal: number
  defeatedCount: number
  challengeableTotal: number
  ownNpc: OwnNpcStatus | null
  npcs: PlayerNpcCard[]
}

export interface MysteryBeat {
  phase: string
  label: string
  text: string
}

export interface MysteryMetric {
  key: string
  label: string
  level: 'dominant' | 'edge' | 'even' | 'behind' | 'pressured'
  levelLabel: string
  hint: string
}

export interface MysteryStampChip {
  code: string
  name: string
}

export interface MysteryTierEntry {
  tier: 'SSR' | 'SR' | 'R' | 'N'
  hits: number
  wins: number
  unlocked: boolean
}

export interface MysteryStampEntry {
  code: string
  name: string
  description: string
  count: number
  unlocked: boolean
}

export interface MysteryCollection {
  unlockedTiers: number
  totalTiers: number
  unlockedStamps: number
  totalStamps: number
  tiers: MysteryTierEntry[]
  stamps: MysteryStampEntry[]
}

export interface MysteryHistoryRow {
  id: string
  status: string
  rarityTier: 'SSR' | 'SR' | 'R' | 'N'
  outcome: '' | 'win' | 'draw' | 'loss'
  archetype?: string
  refunded: boolean
  ownVersionLabel: string
  metrics?: MysteryMetric[]
  stamps?: MysteryStampChip[]
  beats: MysteryBeat[]
  createdUtc: string
}

export interface MysteryBoxOverview {
  eligible: boolean
  dailyLimit: number
  todayUsed: number
  remainingToday: number
  inFlight: boolean
  pitySrRemaining: number
  pitySsrRemaining: number
  rates: { ssr: number; sr: number; r: number; n: number }
  stats: {
    total: number
    wins: number
    draws: number
    losses: number
    currentStreak: number
    bestStreak: number
    ssrHits: number
  }
  collection?: MysteryCollection
  history: MysteryHistoryRow[]
}

export function newRequestKey(): string {
  const bytes = new Uint8Array(16)
  crypto.getRandomValues(bytes)
  return Array.from(bytes, b => b.toString(16).padStart(2, '0')).join('')
}

export const getOpenChallenges = (signal?: AbortSignal) =>
  apiGet<OpenChallengeOverview>('/api/playground/open-challenges', signal)

export const saveOpenChallenge = (body: {
  enabled: boolean
  submissionId: string
  anonymousTeam: boolean
  anonymousVersion: boolean
  tagline: string
}) => apiPost<OpenChallengeConfig>('/api/playground/open-challenges/config', body)

export const getIncomingOpenChallenges = (signal?: AbortSignal) =>
  apiGet<{ matches: IncomingOpenMatch[] }>('/api/playground/open-challenges/incoming', signal)

export const fightOpenChallenge = (listingId: string, ownSubmissionId: string) =>
  apiPost<{ matchId: string; status: string }>(
    '/api/playground/open-challenges/' + encodeURIComponent(listingId) + '/fight',
    { ownSubmissionId, requestKey: newRequestKey() }
  )

export const getPlayerNpcs = (signal?: AbortSignal) =>
  apiGet<PlayerNpcOverview>('/api/playground/npcs', signal)

export const saveNpcConsent = (body: {
  enabled: boolean
  battleCry: string
  confirmPreFinalsRisk: boolean
}) => apiPost<{ enabled: boolean; battleCry: string }>('/api/playground/npcs/consent', body)

export const fightPlayerNpc = (teamId: string, ownSubmissionId: string) =>
  apiPost<{ matchId: string; status: string }>(
    '/api/playground/npcs/' + encodeURIComponent(teamId) + '/fight',
    { ownSubmissionId, requestKey: newRequestKey() }
  )

export const getMysteryBox = (signal?: AbortSignal) =>
  apiGet<MysteryBoxOverview>('/api/playground/mystery-box', signal)

export const drawMysteryBox = (ownSubmissionId: string) =>
  apiPost<{ matchId: string; status: string; rarityTier: string }>(
    '/api/playground/mystery-box/draw',
    { ownSubmissionId, requestKey: newRequestKey() }
  )
