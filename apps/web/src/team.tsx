import { useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import type { FormEvent } from 'react'
import { scope, useExpireOnUnauthorized, useSession } from './auth'
import { currentSession } from './api'
import type { Session } from './api'
import { partyGet, partyPost, partyId, partyError } from './party-api'
import type { TeamData, TeamInvite } from './party-api'
import { Heading, Panel, Button, Empty, Pending, ErrorNotice, formatTime, Status } from './ui'
import './party.css'

export function TeamPage({ session }: { session: Session }) {
  const store = useQueryClient(), auth = useSession()
  const [message, announce] = useState('')
  const [confirm, setConfirm] = useState<{ path: string; body: Record<string, unknown>; label: string; done: string } | null>(null)
  const key = [...scope(session), 'team-center']
  const state = useQuery({ queryKey: key, queryFn: ({ signal }) => partyGet<TeamData>('/api/team', signal) })
  const act = useMutation({
    mutationFn: ({ path, body }: { path: string; body: Record<string, unknown> }) => partyPost(path, body),
    onSuccess: async (_, request) => {
      // A successful write does not become a failed request if refreshing the view fails.
      const latest = await currentSession().catch(() => undefined)
      if (latest !== undefined && (latest?.teamId !== session.teamId || latest?.teamName !== session.teamName)) await auth.set(latest)
      await store.invalidateQueries({ queryKey: scope(session) })
      announce(request.path.endsWith('/create') ? '队伍已创建。' : '已保存，名单以服务器刷新结果为准。')
    },
  })
  useExpireOnUnauthorized(state.error ?? act.error)
  function submit(e: FormEvent<HTMLFormElement>, path: string, field: string) {
    e.preventDefault()
    if (act.isPending) return
    const form = e.currentTarget
    const value = String(new FormData(form).get(field) ?? '').trim()
    if (!value) return
    announce('')
    act.mutate({ path, body: { [field]: value } }, { onSuccess: () => form.reset() })
  }
  function widgets(rows: TeamInvite[], kind: 'incoming' | 'outgoing') {
    if (!rows.length) return <p className="muted">暂无邀请记录。</p>
    return <ul className="party-list">{rows.map(v => <li key={v.id}>
      <strong>{kind === 'incoming' ? v.teamName : v.username}</strong>
      <p className="muted">邀请人：{v.inviterUsername || '未记录'} · 截止 {formatTime(v.expiresUtc)}</p>
      <div className="party-actions"><Status value={v.status}/>
        {kind === 'incoming' && v.canRespond && !session.isJudge && <><Button disabled={act.isPending} variant="primary" onClick={() => act.mutate({ path: '/api/team/member-invitations/' + partyId(v.id) + '/respond', body: { accept: true } })}>接受</Button>
          <Button disabled={act.isPending} onClick={() => act.mutate({ path: '/api/team/member-invitations/' + partyId(v.id) + '/respond', body: { accept: false } })}>拒绝</Button></>}
        {kind === 'outgoing' && v.canCancel && <Button disabled={act.isPending} onClick={() => act.mutate({ path: '/api/team/member-invitations/' + partyId(v.id) + '/cancel', body: {} })}>撤回</Button>}
      </div>
    </li>)}</ul>
  }
  const data = state.data
  return <>
    <Heading channel="参赛准备" title="我的队伍" detail="核对参赛身份、管理队员和加入邀请。"/>
    {message && <p role="status" className="notice">{message}</p>}
    {act.error && <p role="alert" className="notice notice-error">{partyError(act.error)}</p>}
    {state.isPending ? <Pending/> : state.isError || !data ? <ErrorNotice error={state.error} retry={() => void state.refetch()}/> :
      <div className="party-grid">
        <Panel title={data.team?.name ?? '尚未加入队伍'} caption={data.team ? '参赛身份和成员名册' : '可以创建队伍，或接受另一队发来的邀请。'}>
          {!data.team ? session.isJudge ? <Empty title="裁判账号">裁判身份不创建参赛队伍。</Empty> :
            <form className="party-form" onSubmit={e => submit(e, '/api/team/create', 'name')}>
              <label>队伍名称<input name="name" required maxLength={80} autoComplete="off"/></label>
              <Button type="submit" variant="primary" disabled={act.isPending}>创建队伍</Button>
            </form> : <>
            {data.team.disqualified && <p role="status" className="notice">此队当前没有参赛资格。</p>}
            <p className="muted">队长：{data.team.captainUsername || '未记录'}</p>
            <ul className="party-list">{data.members.map(member => <li key={member.id}>
              <strong>{member.username}{member.isCaptain ? '（队长）' : ''}</strong>
              {data.isCaptain && !data.team?.disqualified && !member.isCaptain && <div className="party-actions">
                <Button disabled={act.isPending} onClick={() => setConfirm({ path: '/api/team/captain', body: { userId: member.id }, label: '转让队长给 ' + member.username, done: '确认转让' })}>转让队长</Button>
                <Button disabled={act.isPending} onClick={() => setConfirm({ path: '/api/team/members/' + partyId(member.id) + '/remove', body: {}, label: '移除队员 ' + member.username, done: '确认移除' })}>移除</Button>
              </div>}
            </li>)}</ul>
            {data.isCaptain && !data.team.disqualified && <>
              <form className="party-form" onSubmit={e => submit(e, '/api/team', 'name')}>
                <label>新队名<input name="name" required maxLength={80} /></label>
                <Button type="submit" disabled={act.isPending}>修改队名</Button>
              </form>
              <form className="party-form" onSubmit={e => submit(e, '/api/team/member-invitations', 'username')}>
                <label>被邀请人的用户名<input name="username" required maxLength={64} autoComplete="off"/></label>
                <Button type="submit" variant="primary" disabled={act.isPending}>发出入队邀请</Button>
              </form>
            </>}
            {confirm && <section aria-label="确认队伍变更" className="notice">
              <p>{confirm.label}？</p><div className="party-actions">
                <Button disabled={act.isPending} onClick={() => act.mutate(confirm, {onSuccess: () => setConfirm(null)})}>{confirm.done}</Button>
                <Button disabled={act.isPending} onClick={() => setConfirm(null)}>取消</Button>
              </div>
            </section>}
          </>}
        </Panel>
        <div>
          <Panel title="收到的入队邀请">{widgets(data.incomingInvitations, 'incoming')}</Panel>
          {(data.isCaptain || data.outgoingInvitations.length > 0) && <Panel title="发出的入队邀请">{widgets(data.outgoingInvitations, 'outgoing')}</Panel>}
        </div>
      </div>}
  </>
}