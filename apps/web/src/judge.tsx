import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { Link } from '@tanstack/react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { validId } from './api'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { partyError, partyGet, partyPost } from './party-api'
import { Button, Empty, ErrorNotice, Heading, Icon, Panel, Pending, Status } from './ui'
import { cancelPlan, describeBeijing, fromBeijingInput, newRequestKey, savePlan, scheduleRows, teamRows, toBeijingInput } from './judge-api'
import type { JudgeTeam, Plan, ScheduleItem } from './judge-api'
import { JudgeServerStatusPanel } from './judge-server-status'
import { JudgeFinalsPanel } from './judge-finals'
import { JudgeFinalEntryPanel } from './judge-final-entry'
import { JudgeDossiersPanel } from './judge-dossiers'
import { JudgeMessagesPanel } from './judge-messages'
import { JudgeSurveyPanel } from './judge-survey'
import './judge.css'
import './party.css'

type Intent = { kind:'save'; id?:string; plan:Plan; pair:string } | { kind:'cancel'; row:ScheduleItem }
function SeatChoice({ label, teams, teamId, selected, forbid, onChange }: { label:string; teams:JudgeTeam[]; teamId:string; selected:string; forbid:string; onChange:(id:string,v:string)=>void }) {
  const [search,setSearch]=useState(''), [page,setPage]=useState(1)
  const t=teams.find(row=>row.id===teamId)
  const q=search.trim().toLowerCase()
  const list=t?.readySubmissions.filter(v=>[v.displayName,v.version,v.id].some(x=>x.toLowerCase().includes(q))) ?? []
  return <fieldset>
    <legend>{label}</legend>
    <label>队伍<select value={teamId} required onChange={e=>{onChange(e.target.value,'');setSearch('');setPage(1)}}>
      <option value="">请选择</option>{teams.filter(v=>v.id!==forbid).map(v=><option key={v.id} value={v.id}>{v.name}</option>)}
    </select></label>
    {t && <>
      <label>筛选可用版本<input type="search" value={search} onChange={e=>{setSearch(e.target.value);setPage(1)}} /></label>
      {!list.length && <p className="muted">没有匹配的可用版本。</p>}
      <div className="judge-version-list" aria-label={label+'版本'}>
        {list.slice((page-1)*10,page*10).map(v=><label key={v.id}>
          <input type="radio" name={label} checked={selected===v.id} onChange={()=>onChange(t.id,v.id)}/>
          <span>{v.displayName || '未命名版本'} {v.version}<br/><code>{v.id}</code></span>
        </label>)}
      </div>
      {selected && <p>已选版本：<code>{selected}</code></p>}
      {list.length>10 && <div className="party-actions">
        <Button type="button" disabled={page===1} onClick={()=>setPage(p=>p-1)}>上一页</Button>
        <Button type="button" disabled={page*10>=list.length} onClick={()=>setPage(p=>p+1)}>下一页</Button>
      </div>}
    </>}
  </fieldset>
}

export function JudgePage({session}:{session:Session}) {
  const key=scope(session), cache=useQueryClient()
  const teams=useQuery({queryKey:[...key,'judge-teams'],queryFn:({signal})=>teamRows(signal),enabled:session.isJudge})
  const schedule=useQuery({queryKey:[...key,'judge-schedule'],queryFn:({signal})=>scheduleRows(signal),enabled:session.isJudge})
  const [seats,select]=useState({ a:'', av:'', b:'', bv:'' })
  const [editing,edit]=useState<ScheduleItem|null>(null)
  const [intent,setIntent]=useState<Intent|null>(null)
  const confirmation=useRef<HTMLElement>(null)
  useEffect(()=>{ if(intent) confirmation.current?.focus() },[intent])
  const [invalid,report]=useState(''), [notice,note]=useState('')
  const [retry,setRetry]=useState<{ signature:string; key:string }|null>(null)
  const action=useMutation({
    mutationFn:(i:Intent)=>i.kind==='save' ? savePlan(i.id,i.plan) : cancelPlan(i.row.id),
    onSuccess:async(_,i)=>{
      setIntent(null);edit(null);setRetry(null)
      note(i.kind==='cancel'?'已取消赛程，保留记录。':i.id?'赛程已更新。':'已加入正式赛程。')
      await cache.invalidateQueries({queryKey:[...key,'judge-schedule']})
    }
  })
  useExpireOnUnauthorized(teams.error ?? schedule.error ?? action.error)
  function prepare(e:FormEvent<HTMLFormElement>) {
    e.preventDefault(); report('');note('');action.reset()
    const form=new FormData(e.currentTarget)
    const at=fromBeijingInput(String(form.get('when')??''))
    const seed=editing?.seed ?? Number(form.get('seed'))
    const eventName=String(form.get('event')??'').trim(), roundName=String(form.get('round')??'').trim()
    if(!at || new Date(at).getTime()<=Date.now()) return report('请选择未来的北京时间。')
    if(!eventName || !roundName || !Number.isSafeInteger(seed) || seed<-2147483648 || seed>2147483647) return report('请填写赛事、轮次以及合法的整数种子。')
    const first=editing?.firstSubmissionId ?? seats.av, second=editing?.secondSubmissionId ?? seats.bv
    const a=teams.data?.find(t=>t.id===seats.a), b=teams.data?.find(t=>t.id===seats.b)
    if(!editing && (!a || !b || a.id===b.id || !a.readySubmissions.some(v=>v.id===first) || !b.readySubmissions.some(v=>v.id===second))) return report('请为不同的两队各选择一个可用版本。')
    const plan:Plan={firstSubmissionId:first,secondSubmissionId:second,scheduledUtc:at,eventName,roundName,seed}
    if(!editing){
      const signature=JSON.stringify(plan), k=retry?.signature===signature?retry.key:newRequestKey()
      plan.requestKey=k;setRetry({ signature,key:k })
    }
    const pair=editing ? editing.teamAName+' vs '+editing.teamBName : (a?.name??'A 队')+' vs '+(b?.name??'B 队')
    setIntent(editing?{kind:'save',id:editing.id,plan,pair}:{kind:'save',plan,pair})
  }
  if(!session.isJudge) return <Empty title="没有裁判权限">此页面仅供裁判使用。</Empty>
  return <>
    <Heading
      channel="赛事管理"
      title="裁判工作台"
      detail="正式排期使用北京时间；提交前核对参赛版本和时段。"
      right={
        <div className="inline-actions">
          <a href="#judge-finals-panel" className="button button-secondary"><Icon name="trophy"/>总决赛封版与热修</a>
          <a href="#judge-messages-panel" className="button button-secondary"><Icon name="radio"/>裁判来信</a>
          <a href="#judge-survey-panel" className="button button-secondary"><Icon name="file"/>协作调研</a>
          <a href="#judge-dossiers-panel" className="button button-secondary"><Icon name="file"/>查看结赛登记</a>
          <Link to="/judge/teams" search={{}} className="button button-primary"><Icon name="search"/>队伍与账号管理</Link>
        </div>
      }
    />
    <JudgeServerStatusPanel session={session}/>
    <JudgeFinalsPanel session={session}/>
    <JudgeMessagesPanel session={session}/>
    <JudgeFinalEntryPanel session={session}/>
    <JudgeSurveyPanel session={session}/>
    <JudgeDossiersPanel session={session}/>
    {notice && <p role="status" className="notice">{notice}</p>}
    {action.error && <p role="alert" className="notice notice-error">{partyError(action.error)}</p>}
    {intent && <section ref={confirmation} tabIndex={-1} aria-label="确认赛程变更" className="judge-confirm">
      <strong>{intent.kind==='cancel'?'取消赛程？':intent.id?'更新赛程？':'创建正式赛程？'}</strong>
      {intent.kind==='cancel'?<p>{intent.row.eventName} · {intent.row.roundName} · {describeBeijing(intent.row.scheduledUtc)}。将保留取消记录。</p>:
        <><div>{intent.pair} · {intent.plan.eventName} · {intent.plan.roundName}</div><div>{describeBeijing(intent.plan.scheduledUtc)} · 种子 {intent.plan.seed}</div><div>锁定版本：<code>{intent.plan.firstSubmissionId}</code> / <code>{intent.plan.secondSubmissionId}</code></div></>}
      <div className="party-actions"><Button disabled={action.isPending} variant="primary" onClick={()=>action.mutate(intent)}>{intent.kind==='cancel'?'确认取消':'确认保存'}</Button>
        <Button disabled={action.isPending} onClick={()=>{setIntent(null);action.reset()}}>返回检查</Button></div>
    </section>}
    <div className="judge-grid">
      <Panel title={editing?'改期或更新轮次':'新建正式赛程'} caption="仅未执行的赛程可以改期；AI 版本和种子新建后锁定。">
        {teams.isPending ? <Pending/> : teams.isError ? <ErrorNotice error={teams.error} retry={()=>void teams.refetch()}/> :
          <form key={editing?.id??'new'} className="judge-fields" onSubmit={prepare}>
            {editing?<div><strong>{editing.teamAName} vs {editing.teamBName}</strong><p>已锁定双方版本和种子 {editing.seed}。</p></div>:<>
              <SeatChoice label="A 席" teams={teams.data??[]} teamId={seats.a} selected={seats.av} forbid={seats.b} onChange={(a,av)=>select(v=>({...v,a,av}))}/>
              <SeatChoice label="B 席" teams={teams.data??[]} teamId={seats.b} selected={seats.bv} forbid={seats.a} onChange={(b,bv)=>select(v=>({...v,b,bv}))}/>
              <label>地图种子<input name="seed" type="number" defaultValue="17" required step="1" min="-2147483648" max="2147483647"/></label>
            </>}
            <label>赛事名称<input name="event" defaultValue={editing?.eventName??''} required maxLength={80}/></label>
            <label>比赛轮次<input name="round" defaultValue={editing?.roundName??''} required maxLength={80}/></label>
            <label>北京时间（UTC+8）<input name="when" type="datetime-local" defaultValue={editing?toBeijingInput(editing.scheduledUtc):''} required/></label>
            {invalid && <p role="alert" className="notice notice-error">{invalid}</p>}
            <div className="party-actions">
              <Button variant="primary" type="submit" disabled={action.isPending || intent!==null}>{editing?'核对修改':'核对赛程'}</Button>
              {editing && <Button type="button" disabled={action.isPending || intent!==null} onClick={()=>{edit(null);report('')}}>返回新建</Button>}
            </div>
          </form>}
      </Panel>
      <Panel title="正式赛程" action={<Button onClick={()=>void schedule.refetch()}>刷新</Button>}>
        {schedule.isPending?<Pending/>:schedule.isError?<ErrorNotice error={schedule.error} retry={()=>void schedule.refetch()}/>:!schedule.data?.length?<Empty title="还没有正式赛程">由裁判创建后在这里显示。</Empty>:
          <ul className="party-list judge-list">{schedule.data.slice().reverse().map(row=><li key={row.id}>
            <strong>{row.eventName} · {row.roundName}</strong><div>{row.teamAName} vs {row.teamBName}</div>
            <p>{describeBeijing(row.scheduledUtc)}</p><Status value={row.status}/>
            {row.canManage && <div className="party-actions">
              <Button disabled={action.isPending || intent!==null} onClick={()=>{edit(row);report('');note('')}}>改期</Button>
              <Button disabled={action.isPending || intent!==null} onClick={()=>{action.reset();note('');setIntent({kind:'cancel',row})}}>取消赛程</Button>
            </div>}
          </li>)}</ul>}
      </Panel>
    </div>
    <JudgeReviews session={session}/>
  </>
}

type ReviewDecision = 'approved' | 'disqualified'
type ReviewOption = {id:string; teamName:string; name:string; version:string; status:string}
type ReviewRow = {id:string; submissionId:string; decision:ReviewDecision; reason:string; createdUtc:string}
type ReviewData = {reviews:ReviewRow[]; submissions:ReviewOption[]}
function JudgeReviews({session}:{session:Session}) {
  const cache=useQueryClient()
  const [selected,select]=useState('')
  const [term,filter]=useState('')
  const [pending,setPending]=useState<{submissionId:string; decision:ReviewDecision; reason:string}|null>(null)
  const [message,note]=useState('')
  const queryKey=[...scope(session),'judge-reviews']
  const list=useQuery({queryKey, queryFn:({signal})=>partyGet<ReviewData>('/api/judge/reviews',signal)})
  const record=useMutation({
    mutationFn:(body:NonNullable<typeof pending>)=>partyPost('/api/judge/reviews',body),
    onSuccess:async()=>{setPending(null);note('已保存复核结论。');await cache.invalidateQueries({queryKey})},
  })
  useExpireOnUnauthorized(list.error ?? record.error)
  const q=term.trim().toLowerCase()
  const options=list.data?.submissions.filter(v=>!q||[v.id,v.name,v.teamName,v.version].some(s=>s.toLowerCase().includes(q))) ?? []
  function review(e:FormEvent<HTMLFormElement>){
    e.preventDefault()
    note('');record.reset()
    const form=new FormData(e.currentTarget)
    const reason=String(form.get('reason')??'').trim()
    const decision=form.get('decision')
    if(!selected || !options.some(v=>v.id===selected) || !reason || (decision!=='approved' && decision!=='disqualified')){
      note('请选择提交与结论，并填写理由。')
      return
    }
    setPending({submissionId:selected, decision, reason})
  }
  return <Panel title="参赛提交复核" caption="复核记录仅裁判可见。取消参赛资格会影响该队关联比赛。">
    {message && <p role="status" className="notice">{message}</p>}
    {record.error && <p role="alert" className="notice notice-error">{partyError(record.error)}</p>}
    {list.isPending ? <Pending/> : list.isError ? <ErrorNotice error={list.error} retry={()=>void list.refetch()}/> : <div className="judge-grid">
      <form className="judge-fields" onSubmit={review}>
        <label>查找提交<input type="search" value={term} maxLength={80} onChange={e=>{filter(e.target.value);select('')}}/></label>
        <label>复核提交<select required value={selected} onChange={e=>select(e.target.value)}>
          <option value="">请选择</option>
          {options.slice(0,100).map(v=><option key={v.id} value={v.id}>{v.teamName} · {v.name || '历史未命名'} {v.version} · {v.id}</option>)}
        </select></label>
        {validId(selected) && <div className="party-actions"><a className="button button-secondary" data-testid="judge-download-source" href={'/api/submissions/' + encodeURIComponent(selected) + '/source'} download="ai.cpp"><Icon name="download"/>下载所选源码</a></div>}
        <label>复核结论<select name="decision" defaultValue="approved"><option value="approved">审核通过</option><option value="disqualified">取消队伍参赛资格</option></select></label>
        <label>复核理由<textarea name="reason" required maxLength={2000} rows={3}/></label>
        <Button type="submit" disabled={record.isPending || pending!==null}>核对复核结论</Button>
        {pending && <section className="judge-confirm" aria-label="确认复核">
          <strong>{pending.decision==='approved'?'确认记为审核通过？':'确认取消该队参赛资格？'}</strong>
          <code>{pending.submissionId}</code><p>{pending.reason}</p>
          <div className="party-actions"><Button variant="primary" type="button" disabled={record.isPending} onClick={()=>record.mutate(pending)}>确认复核</Button>
            <Button type="button" disabled={record.isPending} onClick={()=>setPending(null)}>暂不提交</Button></div>
        </section>}
      </form>
      <ul className="party-list judge-list" aria-label="最近复核记录">
        {!list.data?.reviews.length && <li>暂无复核记录。</li>}
        {list.data?.reviews.map(r=><li key={r.id}><strong>{r.decision==='approved'?'审核通过':'取消队伍参赛资格'}</strong><code>{r.submissionId}</code><p>{r.reason}</p><div className="party-actions"><span>{describeBeijing(r.createdUtc)}</span>{validId(r.submissionId) && <a className="plain-link" href={'/api/submissions/' + encodeURIComponent(r.submissionId) + '/source'} download="ai.cpp"><Icon name="download"/>下载源码</a>}</div></li>)}
      </ul>
    </div>}
  </Panel>
}
