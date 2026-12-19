import { ApiError, failure, validId } from './api'
export const partyId = (id: string) => {
  if (!validId(id)) throw new ApiError(400)
  return encodeURIComponent(id)
}
const verified = (path: string) => {
  if (!/^\/api\/[a-zA-Z0-9_/-]+(?:\?[^\\\r\n#]*)?$/.test(path) || path.includes('//')) throw new ApiError(400)
  return path
}
async function partyRequest(path: string, init: RequestInit = {}) {
  const res = await fetch(verified(path), { ...init, credentials: 'same-origin', cache: 'no-store', redirect: 'error' })
  if (!res.ok) throw new ApiError(res.status)
  return res
}
export async function partyGet<T>(path: string, signal?: AbortSignal): Promise<T> {
  const response = await partyRequest(path, { signal: signal ?? null, headers: { Accept: 'application/json' } })
  if (!(response.headers.get('Content-Type') ?? '').includes('application/json')) throw new ApiError(502)
  return response.json()
}
export async function partyPost(path: string, payload?: Record<string, unknown> | FormData) {
  const auth = await partyGet<{ token?: string }>('/api/session/csrf')
  if (typeof auth.token !== 'string' || !auth.token) throw new ApiError(502)
  const headers = new Headers({ 'X-CSRF-TOKEN': auth.token, Accept: 'application/json' })
  if (!(payload instanceof FormData) && payload !== undefined) headers.set('Content-Type', 'application/json')
  await partyRequest(path, { method: 'POST', headers, body: payload instanceof FormData ? payload : payload === undefined ? null : JSON.stringify(payload) })
}
export function partyError(error: unknown) {
  if (error instanceof ApiError && error.status === 429) return '本队近 1 小时内练习或提交频率已达上限（日间每小时 40 场 / 夜间 01:00–07:00 每小时 20 场），请稍后再试；禁止使用自动化脚本挂机刷局。'
  if (error instanceof ApiError && error.status === 409) return '目前无法执行：状态已变化、名额已满或记录受保护。刷新后查看最新状态。'
  if (error instanceof ApiError && error.status === 413) return '文件超过大小上限，请检查上传格式和文件大小。'
  if (error instanceof ApiError && error.status === 400) return '请求未被接受，请检查输入、资格和当前状态。'
  return failure(error)
}
export type TeamInvite = { id: string; teamName: string; username: string; inviterUsername: string; status: string; expiresUtc: string; canRespond: boolean; canCancel: boolean }
export type TeamData = { team: { id: string; name: string; captainUsername: string; disqualified: boolean } | null; members: Array<{ id: string; username: string; isCaptain: boolean }>; isCaptain: boolean; isJudge: boolean; incomingInvitations: TeamInvite[]; outgoingInvitations: TeamInvite[] }
export type ManagedVersion = { id: string; name: string; version: string; note: string; status: string; createdUtc: string; legacy: boolean; archived: boolean; hidden?: boolean; canArchive?: boolean; canRestore?: boolean; canHide?: boolean; canShow?: boolean }