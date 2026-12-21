import { useState, useRef } from 'react'
import { Link } from '@tanstack/react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { lobby, validId } from './api'
import type { Session, VersionOption } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { Button, Panel, ErrorNotice, Pending, Empty, formatTime, Status } from './ui'
import { get, post, matchUrl, invitationPath, invitationQuota, InvitationQuotaError } from './challenge-api'
import type { Item, Mail, Team } from './challenge-api'
import './challenges.css'

export function OwnVersion({session,label,value,onChange,exclude,requiredId}:{session:Session;label:string;value:string;onChange:(id:string)=>void;exclude?:string;requiredId?:string}) {
  const [q,setQ]=useState(''),[page,setPage]=useState(1),[hidden,setHidden]=useState(false)
  const [pinned,setPinned]=useState<VersionOption>()
  const search=requiredId??q
  const versions=useQuery({queryKey:[...scope(session),'choose',search,hidden||!!requiredId,page],queryFn:({signal})=>lobby(search,hidden||!!requiredId,page,signal)})
  useExpireOnUnauthorized(versions.error)
  const list=(versions.data?.versions??[]).filter(v=>v.canSelect&&v.id!==exclude&&(!requiredId||v.id===requiredId))
  if(pinned?.id===value && value!==exclude && (!requiredId||pinned.id===requiredId) && !list.some(v=>v.id===value)) list.unshift(pinned)
  return <fieldset className="challenge-picker"><legend>{label}</legend>
    {!requiredId&&<><label>搜索 AI 名称、版本或 ID<input value={q} onChange={e=>{setQ(e.target.value);setPage(1)}} maxLength={80}/></label><label><input type="checkbox" checked={hidden} onChange={e=>{setHidden(e.target.checked);setPage(1)}}/>包含个人隐藏</label></>}
    {versions.isPending&&<Pending/>}{versions.error&&<ErrorNotice error={versions.error}/>}
    <select aria-label={label} value={value} onChange={e=>{setPinned(list.find(v=>v.id===e.target.value));onChange(e.target.value)}}>
      <option value="">请选择已编译版本</option>{list.map(v=><option value={v.id} key={v.id}>{v.name} · {v.version || '旧版本'}</option>)}
    </select>
    {requiredId&&list.length===0&&!versions.isPending&&<p>邀请指定的本队版本不可用。</p>}
    {!requiredId&&<Pager index={page} pages={Math.max(1,Math.ceil((versions.data?.total??0)/25))} change={setPage}/>}
  </fieldset>
}
function Pager({index,pages,change}:{index:number;pages:number;change:(page:number)=>void}) {
  return <div className="challenge-actions"><Button disabled={index<=1} onClick={()=>change(index-1)}>上一页</Button><span>{index} / {pages}</span><Button disabled={index>=pages} onClick={()=>change(index+1)}>下一页</Button></div>
}
const labels:Record<string,string>={pending:'待答复',accepted:'已接受',declined:'已拒绝',rejected:'已拒绝',expired:'已过期',cancelled:'已撤回',canceled:'已撤回'}
export function ChallengesPage({session}:{session:Session}) {
  const client=useQueryClient(), base=[...scope(session),'challenge'] as const
  const [incomingPage,setIncoming]=useState(1),[playedPage,setPlayed]=useState(1)
  const [target,setTarget]=useState(''),[source,setSource]=useState('')
  const [reply,setReply]=useState<Item>(),[choice,setChoice]=useState('')
  const [question,setQuestion]=useState<{item:Item;action:'decline'|'cancel'}>()
  const [busy,setBusy]=useState(false),[error,setError]=useState<unknown>(),[notice,setNotice]=useState('')
  const lock=useRef(false)
  const enabled=!!session.teamId&&!session.isJudge
  const mail=useQuery({queryKey:[...base,incomingPage,playedPage],queryFn:({signal})=>get<Mail>('/api/invitations?incomingPage='+incomingPage+'&playedPage='+playedPage,signal),enabled,refetchInterval:15000})
  const teams=useQuery({queryKey:[...base,'teams'],queryFn:({signal})=>get<Team[]>('/api/teams',signal),enabled})
  useExpireOnUnauthorized(error||mail.error||teams.error)
  // The personal mailbox is paginated and actor-scoped; never derive a team cap from its rows.
  const quota = invitationQuota(mail.isError ? undefined : mail.data)
  const canSend = !!mail.data?.canPractice && quota?.full !== true && validId(target) && validId(source)
  const update=async (path:string, body:object, success:string) => {
    if(lock.current)return
    lock.current=true;setBusy(true);setError(undefined);setNotice('')
    try {
      const result=await post<{matchId?:string}>(path,body)
      setNotice(success+(matchUrl(result?.matchId)?'，可从该邀请进入比赛。':''))
      setReply(undefined);setQuestion(undefined);setChoice('')
    } catch(e){setError(e)}
    finally {
      await client.invalidateQueries({queryKey:base})
      await client.invalidateQueries({queryKey:[...scope(session),'matches']})
      lock.current=false;setBusy(false)
    }
  }
  const cards=(items:Item[], incoming:boolean)=>items.length?<ul className="challenge-list">{items.map(i=><li key={i.id}>
    <strong>{(incoming?i.fromTeamName:i.toTeamName)||'队伍名称未记录'}</strong><span>{labels[i.status]??i.status} · 截止 {formatTime(i.expiresUtc)}</span>
    <span>发起版本：{i.fromDisplayName||'旧版本'} {i.fromVersion}</span>
    {typeof i.requestedSeed==='number'&&<span>锁定原场种子：{i.requestedSeed}（同种子复测）</span>}
    {matchUrl(i.matchId)&&<a className="plain-link" href={matchUrl(i.matchId)}>查看比赛</a>}
    <div className="challenge-actions">
      {incoming&&i.canRespond&&<><Button disabled={busy||!mail.data?.canQueuePractice} onClick={()=>{setQuestion(undefined);setReply(i);setChoice('')}}>选版并接受</Button><Button disabled={busy} onClick={()=>{setReply(undefined);setQuestion({item:i,action:'decline'})}}>拒绝</Button></>}
      {!incoming&&i.canCancel&&<Button disabled={busy} onClick={()=>{setReply(undefined);setQuestion({item:i,action:'cancel'})}}>撤回</Button>}
    </div>
    {reply?.id===i.id&&<OwnVersion key={i.id} session={session} label="接受所用版本" value={choice} onChange={setChoice} {...(i.requiredOwnSubmissionId?{requiredId:i.requiredOwnSubmissionId}:{})}/>}
    {reply?.id===i.id&&<div className="challenge-actions"><Button disabled={busy||!validId(choice)||!mail.data?.canQueuePractice} variant="primary" onClick={()=>void update(invitationPath(i.id,'respond'),{accept:true,submissionId:choice},'已接受约战')}>确认接受</Button><Button disabled={busy} onClick={()=>setReply(undefined)}>关闭</Button></div>}
    {question?.item.id===i.id&&<div className="challenge-actions"><Button disabled={busy} onClick={()=>void update(invitationPath(i.id,question.action==='cancel'?'cancel':'respond'),question.action==='cancel'?{}:{accept:false},question.action==='cancel'?'已撤回约战':'已拒绝约战')}>{question.action==='cancel'?'确认撤回':'确认拒绝'}</Button><Button disabled={busy} onClick={()=>setQuestion(undefined)}>返回</Button></div>}
  </li>)}</ul>:<Empty title="暂无邀请">新的邀请会出现在此处。</Empty>
  return <div className="challenge-page"><header><h1>约战信箱</h1><p>本队所有成员均可查看并应答发给本队的约战邀请（每 15 秒自动刷新），历史队伍邀请单独存放。想免确认直接切磋或开启匿名约战？<Link to="/playground" className="plain-link">前往赛后游乐场</Link></p></header>
  {!enabled?<Empty title="当前账号不能进行约战">请使用已入队的参赛账号。</Empty>:<>
    {error instanceof InvitationQuotaError
      ? <p className="notice notice-error" role="alert">{error.notice}</p>
      : error && <ErrorNotice error={error}/>}
    <div role="status" aria-live="polite">{notice}</div>
    {mail.isPending&&<Pending/>}{mail.error&&<ErrorNotice error={mail.error} retry={()=>void mail.refetch()}/>}
    {mail.data&&<>
      <Panel title="发起约战" caption={'练习比赛排队名额 '+mail.data.activePracticeMatchCount+' / '+mail.data.practiceQueueLimit}>
        <div className="challenge-quota">
          <div aria-live="polite">
            <strong>本队待回应邀请</strong>
            <span id="team-invitation-quota" data-testid="team-invitation-quota" className={quota?.full ? 'challenge-quota-full' : ''}>
              {quota ? quota.count+' / '+quota.limit : '暂未显示'}
            </span>
          </div>
          <Button disabled={busy||mail.isFetching} onClick={()=>void mail.refetch()} aria-controls="team-invitation-quota">刷新邀请名额</Button>
          <p id="invitation-quota-help" className="muted">
            {quota?.full
              ? '本队待回应邀请已满。撤回发信、处理来信或等邀请过期后，可以再发。队友处理后，点「刷新邀请名额」。'
              : quota
                ? '只计本队有效的待回应来信和发信。撤回、拒绝、接受或过期后不再占用。'
                : '提交时由平台核对本队名额，不以信箱历史记录计数。'}
          </p>
        </div>
        {teams.isPending&&<Pending/>}{teams.error&&<ErrorNotice error={teams.error} retry={()=>void teams.refetch()}/>}
        {mail.data.canPractice?<form onSubmit={e=>{e.preventDefault();if(canSend&&!busy)void update('/api/invitations',{targetTeamId:target,submissionId:source},'已发送约战')}}>
          <label>对方队伍<select aria-label="对方队伍" value={target} onChange={e=>setTarget(e.target.value)}><option value="">选择队伍</option>{(teams.data??[]).filter(t=>validId(t.id)&&t.id!==session.teamId&&t.captainUsername&&t.readySubmissions.length>0).map(t=><option key={t.id} value={t.id}>{t.name}</option>)}</select></label>
          <OwnVersion session={session} label="发起所用版本" value={source} onChange={setSource}/><Button type="submit" disabled={busy||!canSend} variant="primary" aria-describedby="invitation-quota-help">发送约战</Button>
        </form>:<p>当前队伍没有练习资格。</p>}
      </Panel>
      <details open><summary>本队来信 · {mail.data.incomingPendingCount} 待处理</summary>{cards(mail.data.incoming,true)}<Pager index={mail.data.incomingPage} pages={mail.data.incomingPages} change={setIncoming}/></details>
      <details><summary>个人发信</summary>{cards(mail.data.outgoing,false)}</details>
      <details><summary>旧版队伍邀请</summary><h3>队伍来信</h3>{cards(mail.data.legacyIncoming,true)}<h3>队伍发信</h3>{cards(mail.data.legacyOutgoing,false)}</details>
      <details><summary>个人已结束比赛</summary>{mail.data.played.length===0?<p>暂无已结束比赛。</p>:<ul className="challenge-list">{mail.data.played.map(m=><li key={m.id}><strong>{m.teamAVersionLabel||'旧版本'} 对 {m.teamBVersionLabel||'旧版本'}</strong><Status value={m.status}/>{matchUrl(m.id)&&<a className="plain-link" href={matchUrl(m.id)}>比赛详情</a>}</li>)}</ul>}<Pager index={mail.data.playedPage} pages={mail.data.playedPages} change={setPlayed}/></details>
    </>}
  </>}</div>
}
