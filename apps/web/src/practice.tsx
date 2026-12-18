import { useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ApiError, validId } from './api'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { Panel, Button, Pending, ErrorNotice, Empty, Icon } from './ui'
import { OwnVersion } from './challenges'
import { get, post, matchUrl } from './challenge-api'
import type { Opponent } from './challenge-api'
import './r4-modules.css'

type Eligibility = {eligible:boolean; limit:number; active:number; available:number; selfTest:number; practice:number; officialAi:number; officialAiEnabled:boolean}
export function PracticePage({session}:{session:Session}) {
  const client=useQueryClient(),base=scope(session)
  const enabled=!!session.teamId&&!session.isJudge
  const [first,setFirst]=useState(''),[second,setSecond]=useState(''),[ours,setOurs]=useState(''),[opponent,setOpponent]=useState('')
  const [error,setError]=useState<unknown>(),[busy,setBusy]=useState(false),[url,setUrl]=useState<string>()
  const lock=useRef(false)
  const keys=useRef(new Map<string,string>())
  const mail=useQuery({queryKey:[...base,'practice-eligibility'],queryFn:({signal})=>get<Eligibility>('/api/lobby/eligibility',signal),enabled})
  const official=useQuery({queryKey:[...base,'official-ai'],queryFn:({signal})=>get<Opponent[]>('/api/official-ai',signal),enabled,retry:false})
  const disabled=official.error instanceof ApiError&&official.error.status===404
  useExpireOnUnauthorized(error||mail.error||official.error)
  const selected=(official.data??[]).find(o=>o.id===opponent)
  const submit=async(path:string,body:Record<string,string>)=>{
    if(lock.current)return
    lock.current=true;setBusy(true);setUrl(undefined);setError(undefined)
    const fingerprint=JSON.stringify([path,body])
    try {
      let requestKey=keys.current.get(fingerprint)
      if(!requestKey) {
        requestKey=Array.from(crypto.getRandomValues(new Uint8Array(16)),b=>b.toString(16).padStart(2,'0')).join('')
        keys.current.set(fingerprint,requestKey)
      }
      const result=await post<{id?:string;matchId?:string}>(path,{...body,requestKey})
      const match=matchUrl(result?.id??result?.matchId)
      if(!match)throw new ApiError(502)
      keys.current.delete(fingerprint);setUrl(match)
    }catch(e){setError(e)}
    finally{await Promise.all([mail.refetch(),client.invalidateQueries({queryKey:[...base,'challenge']})]);lock.current=false;setBusy(false)}
  }
  return <div className="challenge-page practice-page"><header><h1>练习比赛</h1><p>队内自测和官方 AI 练习不计正式排名。</p></header>
  {!enabled?<Empty title="该账号不能发起练习">请使用已入队的参赛账号。</Empty>:<>
    {mail.isPending&&<Pending/>}{mail.error&&<ErrorNotice error={mail.error} retry={()=>void mail.refetch()}/>}
    {error&&<ErrorNotice error={error}/>}
    {url&&<p role="status">已加入评测队列。 <a href={url} className="plain-link">查看排队状态</a></p>}
    <Panel title="队内自测" caption={mail.data?'练习名额 '+mail.data.active+' / '+mail.data.limit+'（自测 '+mail.data.selfTest+' · 约战 '+mail.data.practice+' · 官方 AI '+mail.data.officialAi+'）':'正在核对名额'}>
      <form onSubmit={e=>{e.preventDefault();if(validId(first)&&validId(second)&&first!==second&&(mail.data?.available??0)>0)void submit('/api/self-tests',{firstSubmissionId:first,secondSubmissionId:second})}}>
        <OwnVersion session={session} label="第一个本队版本" value={first} onChange={setFirst} exclude={second}/><OwnVersion session={session} label="第二个本队版本" value={second} onChange={setSecond} exclude={first}/>
        <Button type="submit" variant="primary" disabled={busy||(mail.data?.available??0)<=0||!validId(first)||!validId(second)||first===second}>加入自测队列</Button>
      </form>
    </Panel>
    <Panel title="官方 AI 试炼场（7 卡入口）" caption="按六大战术维度分阶试炼，或挑战常规梯度、反套路彩蛋与双赛季总关主 poem 5.0.0 / 4.0.0 并查看独立匿名净分榜。">
      <div className="r4-trials-banner">
        <div className="r4-trials-banner-copy">
          <div className="r4-dim-pills">
            <span className="r4-dim-pill">破阵 · 正面攻坚</span>
            <span className="r4-dim-pill">星驿 · 极速信网</span>
            <span className="r4-dim-pill">铁脊 · 断链抗压</span>
            <span className="r4-dim-pill">逆风 · 雷暴突围</span>
            <span className="r4-dim-pill">奇正 · 双翼博弈</span>
            <span className="r4-dim-pill">孤锋 · 决战单挑</span>
            <span className="r4-dim-pill is-boss">poem 5.0 / 4.0 双关主独立榜</span>
          </div>
        </div>
        <Link to="/trials" className="button button-primary" data-testid="practice-trials-link">进入 7 卡试炼场 <Icon name="arrow"/></Link>
      </div>
    </Panel>
    <Panel title="挑战官方 AI" caption="官方 AI 与自测、约战共享练习名额，正式赛不占用。">
      {official.isPending&&<Pending/>}
      {disabled?<p>当前环境未开放官方 AI。</p>:official.error?<ErrorNotice error={official.error} retry={()=>void official.refetch()}/>:official.data?.length===0?<p>暂无可用官方对手。</p>:official.data&&<form onSubmit={e=>{e.preventDefault();if(validId(ours)&&selected&&mail.data?.eligible && mail.data.available>0)void submit('/api/official-ai/challenges',{ownSubmissionId:ours,opponentId:selected.id})}}>
        <label>官方对手<select aria-label="官方对手" value={opponent} onChange={e=>setOpponent(e.target.value)}><option value="">选择对手</option>{official.data.filter(o=>validId(o.id)).map(o=><option value={o.id} key={o.id}>{o.displayName} · {o.version}</option>)}</select></label>
        {selected?.description&&<p>{selected.description}</p>}
        <OwnVersion session={session} label="挑战所用版本" value={ours} onChange={setOurs}/><Button type="submit" variant="primary" disabled={busy||!mail.data?.eligible||(mail.data?.available??0)<=0||!validId(ours)||!selected}>加入官方 AI 练习</Button>
      </form>}
    </Panel>
  </>}</div>
}
