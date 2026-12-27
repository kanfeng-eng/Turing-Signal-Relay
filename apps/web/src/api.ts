// M1 wire boundary. Generated API types describe the public contract; runtime
// decoders project only screen-appropriate fields from the compatibility DTOs.
import type { components, operations } from './api.generated'

type Wire = components['schemas']
export type Side = NonNullable<Wire['MatchRound']['ownSide']>
export type Seat = Wire['MatchRound']['redSeat']
export type Game = Wire['MatchRound']['game']

export type Session = Omit<Wire['SessionProfile'], 'username'> & { username: string; teamName?: string; isScreen?: boolean }
export type VersionOption = Wire['LobbyVersion']
export type Lobby = Wire['LobbyVersionsPage']
export type MatchRow = Pick<Wire['MatchMetadata'], 'id' | 'kind' | 'status' | 'createdUtc' | 'teamAId' | 'teamBId' |
  'teamAVersionLabel' | 'teamBVersionLabel' | 'roundName'> & {
  teamAName: string; teamBName: string; seed: number | null; teamASubmissionId: string; teamBSubmissionId: string; eventName?: string
  winnerTeam: 0 | 1 | null; totals: readonly [number, number] | null; decision: string
}
export type Round = Wire['MatchRound'] & { scores: readonly [number, number] | null }
export type MysteryCommentary = {
  rarityTier: string
  outcome: string
  opponentFaultRefund: boolean
  metrics: { key: string; label: string; level: string; levelLabel: string; hint: string }[]
  beats: { phase: string; label: string; text: string }[]
}
export type MatchDetail = {
  match: MatchRow; rounds: Round[]; totals: readonly [number, number] | null; decision: string
  winnerTeam: 0 | 1 | null; bestGame: readonly [number, number] | null; frontlineCaptures: readonly [number, number] | null
  conditions: { seed: number | null; rules: string } | null
  mysteryCommentary: MysteryCommentary | null
}
export type ReplayFrame = { tick: number; scores: readonly [number, number]; units: readonly (readonly [Side, number, number])[] }
export type ReplayMap = { terrain: string[]; frames: ReplayFrame[] }

export class ApiError extends Error {
  constructor(public readonly status: number, public readonly retrySeconds = 0, public readonly detail = '') {
    super(detail || 'TSR request failed (' + status + ')')
  }
}
export function failure(error: unknown): string {
  if (!(error instanceof ApiError)) return '暂时连接不上赛事平台。请稍后重试。'
  switch (error.status) {
    case 400: return '请求未被接受。请刷新后重试。'
    case 401: return '登录已过期，请重新登录。'
    case 403: return '当前账号无权查看这个内容。'
    case 404: return '没有找到这个内容，或当前账号无法查看。'
    case 429: return error.retrySeconds > 0
      ? '尝试次数过多，请 ' + error.retrySeconds + ' 秒后再试。'
      : '尝试次数过多，请稍后重试。'
    default: return '赛事服务暂时不可用。请稍后重试。'
  }
}
type Json = Record<string, unknown>
const asObject = (v: unknown): Json => v !== null && typeof v === 'object' && !Array.isArray(v) ? v as Json : {}
const asList = (v: unknown): unknown[] => Array.isArray(v) ? v : []
const str = (v: unknown): string => typeof v === 'string' ? v : ''
const maybeString = (v: unknown): string | null => typeof v === 'string' && v ? v : null
const number = (v: unknown, defaultValue: number): number => typeof v === 'number' && Number.isSafeInteger(v) && v >= 0 ? v : defaultValue
const side = (v: unknown): Side | null => v === 0 || v === 1 ? v : null
const seat = (v: unknown): Seat | null => v === 'A' || v === 'B' ? v : null
const score = (v: unknown): readonly [number, number] | null => {
  const x = asList(v)
  return x.length === 2 && typeof x[0] === 'number' && typeof x[1] === 'number' &&
    Number.isSafeInteger(x[0]) && Number.isSafeInteger(x[1]) ? [x[0], x[1]] : null
}
export function validId(v: unknown): v is string {
  return typeof v === 'string' && /^[A-Za-z0-9_-]{1,80}$/.test(v)
}
export function apiMatch(id: string): string {
  if (!validId(id)) throw new ApiError(404)
  return '/api/matches/' + encodeURIComponent(id)
}
export function gameNumber(raw: unknown): Game {
  return raw === '2' || raw === 2 ? 2 : raw === '3' || raw === 3 ? 3 : 1
}
function belongsTo(url: unknown, exact: string): string | null {
  return url === exact ? exact : null
}

async function request(path: string, init?: RequestInit): Promise<Response> {
  if (!/^\/(?:api\/|observer\/)[^\\\r\n#]*$/.test(path)) throw new ApiError(400)
  const response = await fetch(path, { ...init, credentials: 'same-origin', redirect: 'error', cache: 'no-store' })
  if (!response.ok) {
    const seconds = Number(response.headers.get('Retry-After') ?? 0)
    throw new ApiError(response.status, Math.max(0, Math.min(86400, Number.isSafeInteger(seconds) ? seconds : 0)))
  }
  return response
}
async function getJson(path: string, signal?: AbortSignal): Promise<unknown> {
  const result = await request(path, { headers: { Accept: 'application/json' }, signal: signal ?? null })
  if (!(result.headers.get('Content-Type') ?? '').includes('application/json')) throw new ApiError(502)
  return result.json()
}
async function ownPost(path: string, body: object): Promise<Response> {
  const token = str(asObject(await getJson('/api/session/csrf')).token)
  if (!token) throw new ApiError(502)
  return request(path, {
    method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json', 'X-CSRF-TOKEN': token },
    body: JSON.stringify(body),
  })
}
function asSession(body: unknown): Session {
  const v = asObject(body)
  const username = str(v.username)
  if (!username || typeof v.isJudge !== 'boolean') throw new ApiError(502)
  const teamName = str(v.teamName)
  return { username, teamId: maybeString(v.teamId), isJudge: v.isJudge, isScreen: v.isScreen === true, ...(teamName ? { teamName } : {}) }
}
export async function currentSession(signal?: AbortSignal): Promise<Session | null> {
  try { return asSession(await getJson('/api/session', signal)) }
  catch (err) { if (err instanceof ApiError && err.status === 401) return null; throw err }
}
export async function login(username: string, password: string): Promise<Session> {
  const credentials: Wire['LoginInput'] = { username, password }
  const response = await ownPost('/api/session/login', credentials)
  return asSession(await response.json())
}
export async function logout(): Promise<void> {
  try { await ownPost('/api/session/logout', {}) }
  catch (err) { if (!(err instanceof ApiError) || err.status !== 401) throw err }
}
export async function lobby(q: string, includeHidden: boolean, page: number, signal?: AbortSignal): Promise<Lobby> {
  const args = { q, includeHidden, page } satisfies NonNullable<operations['getLobbyVersions']['parameters']['query']>
  const search = new URLSearchParams({ q: args.q, includeHidden: String(args.includeHidden), page: String(args.page) })
  const data = asObject(await getJson('/api/lobby?' + search.toString(), signal))
  if (!Array.isArray(data.versions) || data.versions.length > 25 || data.pageSize !== 25) throw new ApiError(502)
  return {
    teamId: maybeString(data.teamId), page: number(data.page, page), pageSize: data.pageSize,
    total: number(data.total, data.versions.length),
    versions: data.versions.map(asObject).filter(v => validId(v.id)).map(v => ({
      id: str(v.id), name: str(v.name), version: str(v.version), status: str(v.status),
      createdUtc: str(v.createdUtc), canSelect: v.canSelect === true, hidden: v.hidden === true,
    })),
  }
}
function matchRow(body: unknown): MatchRow {
  const m = asObject(body)
  if (!validId(m.id)) throw new ApiError(502)
  const rawSeed = m.seed
  const seed = typeof rawSeed === 'number' && Number.isInteger(rawSeed) && rawSeed >= -2147483648 && rawSeed <= 2147483647 ? rawSeed : null
  const rawWinner = m.winnerTeam
  const winnerTeam: 0 | 1 | null = rawWinner === 0 ? 0 : rawWinner === 1 ? 1 : null
  return {
    id: m.id, status: str(m.status), kind: str(m.kind), createdUtc: str(m.createdUtc),
    teamAId: str(m.teamAId), teamBId: str(m.teamBId), teamAName: str(m.teamAName), teamBName: str(m.teamBName),
    teamAVersionLabel: str(m.teamAVersionLabel), teamBVersionLabel: str(m.teamBVersionLabel),
    roundName: str(m.roundName), eventName: str(m.eventName),
    seed, teamASubmissionId: str(m.teamASubmissionId), teamBSubmissionId: str(m.teamBSubmissionId),
    winnerTeam, totals: score(m.totalScoreHalfPoints), decision: str(m.decision),
  }
}
export async function matches(signal?: AbortSignal): Promise<MatchRow[]> {
  const raw = await getJson('/api/matches', signal)
  if (!Array.isArray(raw)) throw new ApiError(502)
  return raw.map(matchRow)
}
export async function matchDetail(id: string, signal?: AbortSignal): Promise<MatchDetail> {
  const root = apiMatch(id)
  const raw = asObject(await getJson(root, signal))
  const match = matchRow(raw.match)
  if (match.id !== id || !Array.isArray(raw.rounds)) throw new ApiError(502)
  const result = asObject(raw.result)
  const games = asList(result.games)
  const rounds: Round[] = []
  for (const entry of raw.rounds) {
    const r = asObject(entry)
    const g = r.game
    const redSeat = seat(r.redSeat), blueSeat = seat(r.blueSeat)
    if (!(g === 1 || g === 2 || g === 3) || !redSeat || !blueSeat || redSeat === blueSeat || rounds.some(x => x.game === g)) {
      throw new ApiError(502)
    }
    const event = asObject(g === 3 ? result.decisiveGame : games[g - 1])
    const original = asObject(asObject(event.result).finalSnapshot)
    const ownSide = side(r.ownSide)
    rounds.push({
      game: g, redSeat, blueSeat, ownSide,
      redVersionLabel: str(r.redVersionLabel), blueVersionLabel: str(r.blueVersionLabel),
      ownLogUrl: ownSide === null ? null : belongsTo(r.ownLogUrl, root + '/logs/' + g + '/download'),
      ownReplayUrl: ownSide === null ? null : belongsTo(r.ownReplayUrl, root + '/own-replay/' + g + '/download'),
      viewReplayUrl: belongsTo(r.viewReplayUrl, root + '/view-replay/' + g),
      scores: score(event.scoreHalfPoints) ?? score(original.scoreHalfPoints),
    })
  }
  const metadata = asObject(raw.match)
  const seed = metadata.seed
  const knownSeed = typeof seed === 'number' && Number.isInteger(seed) && seed >= -2147483648 && seed <= 2147483647 ? seed : null
  const conditions = match.status === 'completed' && games.length === 2
    ? { seed: knownSeed, rules: str(metadata.seriesRulesVersion) || str(result.seriesRulesVersion) }
    : null
  const rawWinner = result.winnerTeam
  const winnerTeam: 0 | 1 | null = rawWinner === 0 ? 0 : rawWinner === 1 ? 1 : null
  const rawCaps = result.frontlineCaptures
  const frontlineCaptures: readonly [number, number] | null = Array.isArray(rawCaps) && rawCaps.length === 2
    && typeof rawCaps[0] === 'number' && typeof rawCaps[1] === 'number' ? [rawCaps[0], rawCaps[1]] : null
  const rawMc = raw.mysteryCommentary ? asObject(raw.mysteryCommentary) : null
  const mysteryCommentary: MysteryCommentary | null = rawMc && Array.isArray(rawMc.beats)
    ? {
        rarityTier: str(rawMc.rarityTier) || 'R',
        outcome: str(rawMc.outcome),
        opponentFaultRefund: Boolean(rawMc.opponentFaultRefund),
        metrics: asList(rawMc.metrics).map(asObject).map(m => ({
          key: str(m.key), label: str(m.label), level: str(m.level) || 'even',
          levelLabel: str(m.levelLabel), hint: str(m.hint),
        })),
        beats: asList(rawMc.beats).map(asObject).map(b => ({ phase: str(b.phase), label: str(b.label), text: str(b.text) })),
      }
    : null
  return { match, rounds: rounds.sort((a, b) => a.game - b.game), totals: score(result.totalScoreHalfPoints),
    decision: str(result.decision), winnerTeam: winnerTeam ?? match.winnerTeam, bestGame: score(result.bestGameScoreHalfPoints), frontlineCaptures, conditions, mysteryCommentary }
}
export async function readLog(path: string, signal?: AbortSignal): Promise<string> {
  const response = await request(path, { headers: { Accept: 'text/plain' }, signal: signal ?? null })
  if (!(response.headers.get('Content-Type') ?? '').startsWith('text/plain')) throw new ApiError(502)
  const reader = response.body?.getReader()
  if (!reader) return ''
  const decoder = new TextDecoder()
  const limit = 65536
  let text = '', size = 0
  try {
    while (true) {
      const { value, done } = await reader.read()
      if (done) return text + decoder.decode()
      const available = limit - size
      text += decoder.decode(value.subarray(0, available), { stream: value.length <= available })
      size += value.length
      if (size > limit) {
        await reader.cancel()
        return text + '\n\n（此处仅预览前 64 KiB，完整内容可下载。）'
      }
    }
  } finally { reader.releaseLock() }
}
export async function observerConfigured(wantOwn: boolean, signal?: AbortSignal): Promise<boolean> {
  const conf = asObject(await getJson('/observer/observer-config.json', signal))
  return typeof conf.loaderUrl === 'string' && (!wantOwn || conf.ownReplaySupported === true)
}
export async function read2d(path: string, expectedSide: Side | null, signal?: AbortSignal): Promise<ReplayMap> {
  const data = asObject(await getJson(path, signal))
  const terrain = asList(data.terrain).map(str)
  if (data.type !== 'tsr-view-replay-v1' || (side(data.ownSide) !== expectedSide) ||
      terrain.length !== 96 || !terrain.every(row => /^[0-9]{96}$/.test(row))) throw new ApiError(502)
  const raw = asList(data.frames)
  if (raw.length < 1 || raw.length > 902) throw new ApiError(502)
  let last = -1
  const frames: ReplayFrame[] = raw.map(asObject).map(f => {
    const tick = number(f.tick, -1), scores = score(f.scores)
    if (tick <= last || tick > 9000 || scores === null) throw new ApiError(502)
    last = tick
    const units: [Side, number, number][] = []
    for (const row of asList(f.units)) {
      if (!Array.isArray(row) || row.length !== 4) continue
      const team = side(row[1]), x = number(row[2], -1), y = number(row[3], -1)
      if (team !== null && x >= 0 && y >= 0 && x < 96 && y < 96) units.push([team, x, y])
    }
    return { tick, scores, units }
  })
  return { terrain, frames }
}
