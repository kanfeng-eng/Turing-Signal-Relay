import { partyGet, partyId, partyPost } from './party-api'
export type JudgeVersion = {id:string; displayName:string; version:string; createdUtc:string}
export type JudgeTeam = { id:string; name:string; readySubmissions:JudgeVersion[] }
export type ScheduleItem = { id:string; eventName:string; roundName:string; scheduledUtc:string; status:string; teamAId:string; teamAName:string; teamBId:string; teamBName:string; firstSubmissionId:string; secondSubmissionId:string; seed:number; canManage:boolean }
export type Plan = { firstSubmissionId:string; secondSubmissionId:string; scheduledUtc:string; eventName:string; roundName:string; seed:number; requestKey?:string }
export const scheduleRows = (signal:AbortSignal) => partyGet<ScheduleItem[]>('/api/schedule',signal)
export const teamRows = (signal:AbortSignal) => partyGet<JudgeTeam[]>('/api/teams',signal)
export const schedulePath = (id?:string) => '/api/schedule' + (id ? '/' + partyId(id) : '')
export const savePlan = (id:string|undefined, body:Plan) => partyPost(schedulePath(id), body)
export const cancelPlan = (id:string) => partyPost(schedulePath(id) + '/cancel', {})
export const newRequestKey = () => Array.from(crypto.getRandomValues(new Uint8Array(16)), x => x.toString(16).padStart(2,'0')).join('')
export function toBeijingInput(iso:string) {
  const t = new Date(new Date(iso).getTime() + 8*3600_000)
  return isNaN(t.valueOf()) ? '' : t.toISOString().slice(0,16)
}
export function fromBeijingInput(value:string) {
  if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(value)) return null
  const dt = new Date(value + ':00+08:00')
  return isNaN(dt.valueOf()) || toBeijingInput(dt.toISOString()) !== value ? null : dt.toISOString()
}
export function describeBeijing(iso:string) {
  const t = toBeijingInput(iso)
  return t ? t.replace('T',' ') + '（UTC+8）' : '时间未记录'
}