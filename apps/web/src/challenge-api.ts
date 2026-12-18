import { ApiError, validId } from './api'
export type Item = {id:string; fromTeamName:string; toTeamName:string; fromDisplayName:string; fromVersion:string; status:string; expiresUtc:string; matchId?:string; requestedSeed?:number|null; requiredOwnSubmissionId?:string; canRespond:boolean; canCancel:boolean}
export type Mail = {pendingInvitationCount?:number; pendingInvitationLimit?:number; canPractice:boolean; canQueuePractice:boolean; activePracticeMatchCount:number; practiceQueueLimit:number; incomingPage:number; incomingPages:number; playedPage:number; playedPages:number; incomingPendingCount:number; incoming:Item[]; outgoing:Item[]; legacyIncoming:Item[]; legacyOutgoing:Item[]; played:{id:string; teamAVersionLabel:string; teamBVersionLabel:string; status:string}[]}
export type Team = {id:string; name:string; captainUsername:string; readySubmissions:{id:string}[]}
export type Opponent = {id:string; displayName:string; version:string; description:string}
export class InvitationQuotaError extends ApiError {
  constructor(public readonly notice: string) { super(400) }
}
// Show only the recognized capacity messages, not arbitrary API error bodies.
function invitationQuotaNotice(error: string) {
  if (/^本队待应答约战邀请已满（上限 [1-9][0-9]{0,2} 条）；可撤回已发邀请或处理收到的邀请。$/.test(error) ||
      error === '对方队伍待应答约战邀请已满，请稍后重试或选择其他队伍。') return error
  if (/^每队最多保留[0-9]+个待回应对战邀请。$/.test(error)) {
    return '有一方队伍的待回应邀请已满，约战未发出。请刷新本队名额，或稍后再试。'
  }
}
export function invitationQuota(mail: Mail | undefined) {
  const count = mail?.pendingInvitationCount, limit = mail?.pendingInvitationLimit
  if (typeof count !== 'number' || typeof limit !== 'number' ||
      !Number.isSafeInteger(count) || !Number.isSafeInteger(limit) || count < 0 || limit < 1) return undefined
  return { count, limit, full: count >= limit }
}
async function request(path:string, init?:RequestInit) {
  if (!path.startsWith('/api/') || /[\\#\r\n]/.test(path)) throw new ApiError(400)
  const r=await fetch(path,{...init,credentials:'same-origin',cache:'no-store',redirect:'error'})
  if (!r.ok) {
    if (path === '/api/invitations' && init?.method === 'POST' && r.status === 400 &&
        r.headers.get('content-type')?.includes('application/json')) {
      const body: unknown = await r.json().catch(() => null)
      if (body && typeof body === 'object' && 'error' in body && typeof body.error === 'string') {
        const notice = invitationQuotaNotice(body.error)
        if (notice) throw new InvitationQuotaError(notice)
      }
    }
    throw new ApiError(r.status)
  }
  return r
}
export async function get<T>(path:string, signal?:AbortSignal):Promise<T> {
  const r=await request(path,{headers:{Accept:'application/json'},signal:signal??null})
  if (!r.headers.get('content-type')?.includes('application/json')) throw new ApiError(502)
  return await r.json() as T
}
export async function post<T>(path:string,data:object):Promise<T> {
  const {token}=await get<{token:string}>('/api/session/csrf')
  if (typeof token!=='string'||!token) throw new ApiError(502)
  const r=await request(path,{method:'POST',headers:{'X-CSRF-TOKEN':token,'Content-Type':'application/json',Accept:'application/json'},body:JSON.stringify(data)})
  return (r.status===204?undefined:await r.json()) as T
}
export function matchUrl(id:unknown) {return validId(id)?'/matches/'+encodeURIComponent(id):undefined}
export function invitationPath(id:string,action:'cancel'|'respond') { if (!validId(id)) throw new ApiError(400);return '/api/invitations/'+encodeURIComponent(id)+'/'+action }
