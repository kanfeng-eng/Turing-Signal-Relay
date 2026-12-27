'use strict';
const el=id=>document.getElementById(id);
const esc=x=>String(x??'').replace(/[&<>"']/g,c=>'&#'+c.charCodeAt(0)+';');
const local=location.pathname==='/broadcast'&&!document.querySelector('meta[name=tsr-host]');
const api='/api/broadcast/program',stage=el('view').getContext('2d');
let deck=[],p=1,start=0,halt=false,position=0,live=false,stamp=0,latest=null,teamData,csrf='',lastPage,seenRound;
function choose(i){
 p=+i;start=performance.now();position=0;halt=false;live=false;el('pause').textContent='暂停';el('lesson').value=p;
 el('notes').innerHTML=deck[p].slice(1,5).map(s=>'<li>'+esc(s)+'</li>').join('');
 el('follow').classList.remove('on');
}
function draw(ts){
 let t=halt?position:(ts-start)/1000;
 if(live&&latest?.lesson!=null){
    const a=latest.lesson;
    if(p!==a.page){choose(a.page);live=true;el('follow').classList.add('on')}
    t=a.time+(a.paused?0:(ts-stamp)/1000)
 }
 if(!document.hidden&&el('view').getBoundingClientRect().top<innerHeight+50)Field.chapter(stage,deck,p,Math.max(0,t));
 requestAnimationFrame(draw)
}
async function sync(){
 if(sync.busy)return;sync.busy=true;
 try{
  let res=await fetch(api,{cache:'no-store',signal:AbortSignal.timeout(4500)});
  if(!res.ok)throw Error();
  latest=await res.json();stamp=performance.now();
  let d=latest;
  el('sync').textContent=(d.mode==='demo'?'本机联排':'现场信号')+'　/　'+d.title;
  el('headline').textContent=d.champion?'冠军　'+d.champion:d.match?d.match.names.join('　对　'):'电波接力';
  el('stageNo').textContent=d.champion?'决赛落幕':d.match?d.match.key+'　 /　 双败淘汰赛':'第十九届中兴图灵杯　 /　 线下总决赛';
  el('result').innerHTML=d.published.slice().reverse().map(x=>`<li><strong>${esc(x.key)}</strong><span>${esc(x.names[0])}</span><b>${x.score.join(' : ')}</b><span>${esc(x.names[1])}</span></li>`).join('')||'<li class="empty">等待裁判揭晓第一场。赛果将按播出顺序更新。</li>';
  el('count').textContent=d.published.length+' 场已揭晓';
  el('follow').disabled=!d.lesson;
  if(live&&!d.lesson)choose(p);
  el('activity').textContent=d.lesson?'正在讲解　'+deck[d.lesson.page][0]:d.breakEnd?'四强热修　/　以决赛专区倒计时为准':'现场节目　/　'+d.title;
  if(!d.lesson)el('follow').textContent='等待讲堂开播';else el('follow').textContent='跟随大屏';
  const msg=el('announcement');
  const a=d.award;
  msg.textContent=a?a.label+'　 /　 '+(a.nums?a.nums.map(v=>String(v).padStart(3,'0')).join('　'):a.phase+(a.done==null?'':'　'+a.done+' / '+a.total)):'';
  msg.setAttribute('aria-live','polite');
  msg.hidden=!d.award;
 }catch(e){el('announcement').hidden=true;el('sync').textContent='信号接续中　/　保留已公布信息';el('follow').disabled=true;if(live)choose(p)}finally{sync.busy=false}
}
async function files11(){
 if(local||document.hidden||files11.busy)return;
 files11.busy=true;
 try{
  const r=await fetch('/api/broadcast/replays',{cache:'no-store',signal:AbortSignal.timeout(4500)});
  const games=r.ok?await r.json():[];
  el('publishedGames').hidden=!games.length;
  el('gameFiles').innerHTML=games.map(g=>'<p><a download href="/api/broadcast/replays/'+encodeURIComponent(g.key)+'">'+esc(g.key)+'　'+esc(g.red)+' 对 '+esc(g.blue)+'　下载单场回放 ↓</a></p>').join('')
 }catch{el('publishedGames').hidden=true}finally{files11.busy=false}
}
async function account(){
 if(local)return;
 const auth=await fetch('/api/broadcast/workspace');
 if(!auth.ok)return;
 csrf=(await auth.json()).token;
 if(!files11.timer){files11();files11.timer=setInterval(files11,5000)}
 const resp=await fetch('/api/finals/me');
 if(!resp.ok)return;
 teamData=await resp.json();
 const a=teamData;
 if(!a.isFinalist&&!a.isJudge)return;
 el('member').hidden=false;
 if(a.isJudge){el('memberBody').innerHTML='<p>裁判席已登录。此页仅显示已经公开的赛况。</p><a href="/Judge">返回裁判管理</a>';return}
 const read=x=>esc(x||'待确定');
 let hot=a.hotfixEligible&&a.hotfixPhase==='open';
 el('memberBody').innerHTML=`<h3>${read(a.teamName)}　/　${read(a.effective?.label)}</h3><p>${read(a.effectiveExplain)}</p>
 <p>初始封版　${a.initialEffectivelyFrozen?'已截止':'征集中'}　 ·　 热修　${read(({open:'开放',grace:'在途宽限',sealed:'已封版',idle:'未开始'})[a.hotfixPhase])}</p>
 ${a.hotfixEndUtc&&hot?'<p>热修截止　'+new Date(a.hotfixEndUtc).toLocaleString('zh-CN',{timeZone:'Asia/Shanghai'})+' 北京时间</p>':''}
 ${a.canEditInitial||a.canSubmitHotfix?'<input id="file" type="file" accept=".zip,.cpp"><button id="upload">'+(hot?'提交热修':'提交初始版本')+'</button>':''}
 ${a.canEditInitial&&a.readyVersions.length?`<select id="version">${a.readyVersions.map(v=>`<option value="${esc(v.id)}">${esc(v.label)}</option>`).join('')}</select><button id="lock">锁定初始版本</button>`:''}
 ${a.canToggleRevert?`<button id="revert">${a.revertToBaseline?'恢复热修选择':'改回基线 A'}</button>`:''}
 ${a.replayPack?.canDownload?'<a href="/api/finals/replay-pack">下载上半场回放包</a>':''}
 <p>${(a.recentSubmissions||[]).slice(0,3).map(v=>esc(v.label)+'　'+esc(v.status)).join('<br>')}</p><button id="reload">更新版本状态</button>`;
 el('reload').onclick=account;
 if(el('upload'))el('upload').onclick=()=>{
  const file=el('file').files[0];if(!file)return;
  const form=new FormData();form.append('file',file);
  submit(hot?'hotfix-submit':'initial-upload',form,'确认提交 '+file.name+'？')
 };
 if(el('lock'))el('lock').onclick=()=>submit('initial-lock',{submissionId:el('version').value},'确认锁定 '+el('version').selectedOptions[0].text+'？');
 if(el('revert'))el('revert').onclick=()=>submit('hotfix-revert',{revertToBaseline:!a.revertToBaseline},'确认调整本队出战版本？')
}
async function submit(cmd,data,question){
 if(!confirm(question))return;
 let headers={'X-CSRF-TOKEN':csrf},isForm=data instanceof FormData;
 if(!isForm)headers['Content-Type']='application/json';
 const btns=el('memberBody').querySelectorAll('button');btns.forEach(b=>b.disabled=true);
 try{
  let r=await fetch('/api/finals/'+cmd,{method:'POST',headers,body:isForm?data:JSON.stringify(data)});
  const d=await r.json().catch(()=>({}));
  el('reply').textContent=r.ok?d.message||'操作完成，已更新本队版本。':d.error||'操作未完成，请核对权限和开放时段。';
  await account()
 }catch{el('reply').textContent='未收到回执，请先更新版本状态，避免重复提交。'}
 finally{btns.forEach(b=>b.disabled=false)}
}
(async()=>{
 deck=await fetch('/relay/deck.json').then(r=>r.json());
 await Field.init('/relay/');
 el('lesson').innerHTML=deck.map((q,i)=>`<option value="${i}">${String(i+1).padStart(2,'0')}　${esc(q[0])}</option>`).join('');
 el('lesson').onchange=()=>choose(el('lesson').value);
 el('again').onclick=()=>choose(p);
 el('pause').onclick=()=>{
   if(live){live=false;position=latest.lesson.time+(latest.lesson.paused?0:(performance.now()-stamp)/1000);halt=true;el('follow').classList.remove('on')}
   else {if(!halt)position=(performance.now()-start)/1000;else start=performance.now()-position*1000;halt=!halt}
   el('pause').textContent=halt?'继续':'暂停'
 };
 el('follow').onclick=()=>{live=!!latest?.lesson;el('follow').classList.toggle('on',live);el('pause').textContent='暂停'};
 choose(1);requestAnimationFrame(draw);sync();setInterval(()=>{if(!document.hidden)sync()},2000);
 account().catch(()=>el('reply').textContent='专区暂不可用，请稍后更新。')
})()
