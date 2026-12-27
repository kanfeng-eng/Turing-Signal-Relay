'use strict';
// Signal desk. All timings are measured in dot units. No random filler characters.
window.Wire=(()=>{
 const dict=Object.fromEntries([...('ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789')].map((x,i)=>[x,'.- -... -.-. -.. . ..-. --. .... .. .--- -.- .-.. -- -. --- .--. --.- .-. ... - ..- ...- .-- -..- -.-- --.. ----- .---- ..--- ...-- ....- ..... -.... --... ---.. ----.'.split(' ')[i]]));
 const cache=new Map();
 function encode(msg){
   if(cache.has(msg))return cache.get(msg);
   let pulses=[],letters=[],u=0;
   for(const a of msg.toUpperCase()){
     if(a===' '){u+=4;continue}
     if(!dict[a])throw Error('Unsupported radio character '+a);
     if(pulses.length)u+=3;
     let start=u;
     for(let v of dict[a]){let n=v==='.'?1:3;pulses.push([u,n]);u+=n+1}
     u--;letters.push({start,end:u,a})
   }
   let out={pulses,letters,units:u};cache.set(msg,out);return out
 }
 function draw(ctx,msg,t,x,y,w,unit=.075,tint='#fc6849',height=7){
  let {units,pulses,letters}=encode(msg),u=Math.min(units,Math.max(0,t/unit)),pitch=w/units,lit=false;
  for(let [at,n] of pulses){
    const end=Math.min(n,Math.max(0,u-at));
    ctx.fillStyle='#746d5d70';ctx.fillRect(x+pitch*at,y,pitch*n,height);
    if(end){ctx.fillStyle=tint;ctx.fillRect(x+pitch*at,y,pitch*end,height)}
    if(u>=at&&u<at+n)lit=true
  }
  return {lit,read:letters.filter(v=>v.end<=u).map(v=>v.a).join(''),done:u>=units,ratio:u/units}
 }
 return {encode,draw}
})();
window.Field=(()=>{
 const book=[
 ['地图','两座指挥所之间，','隔着一张怎样的地图？','96 × 96','每 0.1 秒，程序重看一次战场。','96'],
 ['分队','谁把一封报文，','送到山的另一边？','七人分队','同一支队伍，三种不同的职责。','322'],
 ['地形','同一段路，','谁会先到河岸？','通行时间','相同速度出发，地形决定耗时。','1422'],
 ['组网','报文已交到台站，','为什么还没有得分？','断链暂存','路走完了，信号还要回到指挥所。','Q'],
 ['报文','这封报文，','还能等多久？','时限','先看种类，再看送达的那一秒。','MSG'],
 ['天气','一场雷暴，','会切断哪一段信号？','通信半径','两端中较短的半径，决定能否相连。','WX'],
 ['补给','箱子从哪里来，','又该往哪里送？','器材','仓库、兵站与中央空投。','MAT'],
 ['工程','同样一批器材，','修一座桥，还是一座台？','工程选择','一座桥改变路线，一座台延伸覆盖。','ENG'],
 ['夺点','明明先到了，','为什么还得从头计时？','连续八秒','看的是区内联网人数，追平立即清零。','8'],
 ['窗口','守住中央，','还是把人分到两翼？','八轮前线','中央和两翼交替开放，每次 75 秒。','870'],
 ['枢纽','最后一秒，','哪些分还能拿到？','联合枢纽','人员、网络、器材，三项分开算。','120'],
 ['程序','选手离开键盘后，','是谁在指挥？','逐帧决策','收到观察，选择动作，再提交一帧。','SDK'],
 ['换边','打完红方，','为什么还要再打一场？','同种换边','同一颗种子，每队各执一次红蓝。','BO2'],
 ['赛制','输掉一轮，','还可以夺冠吗？','平等双败','主赛两负出局。中场另打 P7，定最后一席三等奖。','GF']
 ];
 const beat=[3.8,10,17],end=24;
 const P='#f5ecd9',T='#bdb3a0',K='#101210',R='#f3583e',B='#64b9e8',G='#83dcc2',Y='#ffbf62',line='#625e525e',serif='STZhongsong',sans='Microsoft YaHei',digits='Bahnschrift',mono='Consolas';
 const images={},stages=['1x_board','tripod_station','bridge_truss','central_hub','3x_frontline'];
 const studies=[
  [0,.5,.5,.87,'全场地形'],null,[2,.50,.475,.34,'指定桥位'],[1,.63,.47,.47,'通信链路'],
  [1,.66,.38,.32,'台站与指挥所'],[1,.68,.48,.58,'信号覆盖'],[2,.65,.29,.235,'器材箱'],
  [2,.49,.465,.24,'工兵过河'],[4,.50,.457,.29,'前线争夺'],[4,.49,.48,.67,'中央前线'],
  [3,.502,.475,.266,'联合枢纽'],null,[0,.5,.5,.85,'同图换边'],null
 ];
 let prefixPath;
 function photo(key){
    if(!images[key]){let im=images[key]=new Image();im.src=prefixPath+key+'.png'}
    return images[key]
 }
 function study(n,t){
    const spec=studies[n];if(!spec)return false;
    const [k,x,y,v,label]=spec,img=photo('stage_'+stages[k]);
    if(!img.naturalWidth||!img.complete)return false;
    const w=img.naturalWidth,h=img.naturalHeight,sw=Math.min(h*855/580,w*v)*(1-.068*f(t,0,3.8)),sh=sw*580/855;
    const left=Math.min(w-sw,Math.max(0,w*x-sw/2)),up=Math.min(h-sh,Math.max(0,h*y-sh/2));
    scope(0,0,()=>{
     ctx.drawImage(img,left,up,sw,sh,977,191,855,580);
     for(let dx of [0,1])for(let dy of [0,1]){
        let xx=986+837*dx,yy=200+562*dy;pen(xx,yy,dx?-37:37,3,P);pen(xx,yy,3,dy?-37:37,P)
     }
     pen(977,783,47,4,R);txt('沙盘实景　/　'+label,977,835,31,P);txt('R4   /   3D',1829,835,25,T,mono,'right')
    },f(t,.05,.48));return true
 }
 let ctx,art=new Image(),map,grain,topo;
 const bound=n=>Math.min(1,Math.max(0,n)),smooth=n=>bound(n)**2*(3-2*bound(n)),f=(v,a,d=1)=>smooth((v-a)/d),mix=(a,b,x)=>a+(b-a)*x;
 function init(prefix='/ui/'){
   prefixPath=prefix;
   const model=['radio','worker','carrier'].map(k=>photo('unit-'+k).decode().catch(()=>{}));
   art.src=prefix+'signals.png';
   return Promise.all([...model,art.decode().catch(()=>{}),fetch(prefix+'terrain.json').then(r=>r.json()).then(d=>map=d).catch(()=>{})])
 }
 function pen(x,y,w,h,col){ctx.fillStyle=col;ctx.fillRect(x,y,w,h)}
 function pol(v,col,w=0){ctx.beginPath();v.forEach(([x,y],i)=>i?ctx.lineTo(x,y):ctx.moveTo(x,y));if(w){ctx.strokeStyle=col;ctx.lineWidth=w;ctx.stroke()}else{ctx.fillStyle=col;ctx.fill()}}
 function dot(x,y,size,col,w=0){ctx.beginPath();ctx.arc(x,y,size,0,6.284);if(w){ctx.strokeStyle=col;ctx.lineWidth=w;ctx.stroke()}else{ctx.fillStyle=col;ctx.fill()}}
 function txt(v,x,y,h,col=P,font=sans,align='left',max=1850,bold=600){
    ctx.font=bold+' '+h+'px "'+font+'"';ctx.textAlign=align;ctx.textBaseline='middle';ctx.fillStyle=col;ctx.fillText(String(v),x,y,max)
 }
 function scope(x,y,fn,alpha=1){if(alpha<=0)return;ctx.save();ctx.globalAlpha*=bound(alpha);ctx.translate(x,y);fn();ctx.restore()}
 function noise(ctxForPass=ctx){
   const ctx=ctxForPass;
   if(!grain){grain=document.createElement('canvas');grain.width=grain.height=256;let a=grain.getContext('2d'),j=7729;
    for(let i=0;i<4700;i++){j=(j*16807)%2147483647;a.fillStyle=i%5?'#ffedce0d':'#20140830';a.fillRect(j%256,(j>>8)%256,i%4?1:2,1)}
   }
   ctx.fillStyle=ctx.createPattern(grain,'repeat');ctx.fillRect(0,0,1920,1080)
 }
 function bed(c){
   ctx=c;ctx.save();ctx.letterSpacing='0px';
   let g=c.createRadialGradient(1320,490,50,1250,520,1200);g.addColorStop(0,'#26332f');g.addColorStop(.6,'#171b19');g.addColorStop(1,'#0d0f0f');pen(0,0,1920,1080,g);
   for(let i=0;i<89;i++)pen(80+20*i,0,1,i%5?8:20,'#6a6556');
 }
 function top(id,topic,code,t){
   pen(82,57,9,35,R);txt('电 波 接 力',110,75,29);txt('／   '+topic,315,75,27,T);
   txt(id,1826,76,28,P,mono,'right');
   let sig=Wire.draw(ctx,code,t,949,72,258,.055,R,7);
   dot(923,75,6,sig.lit?R:'#685146');txt(sig.read+(sig.done?'':'_'),1245,75,27,T,mono);
   pen(84,125,1744,1,'#625e52')
 }
 function glow(x,y,col,size){let a=ctx.createRadialGradient(x,y,0,x,y,size);a.addColorStop(0,col+'66');a.addColorStop(1,col+'00');pen(x-size,y-size,size*2,size*2,a)}
 function pipe(x,y,x2,y2,t,ok=true){
  ctx.save();if(!ok)ctx.setLineDash([11,13]);pol([[x,y],[x2,y2]],ok?G:R,3);ctx.restore();
  if(ok){let q=(Math.max(0,t)*.6)%1,u=mix(x,x2,q),v=mix(y,y2,q);glow(u,v,G,38);dot(u,v,7,P)}
 }
 function tent(x,y,k=1){
  scope(x,y,()=>{ctx.scale(k,k);
   pol([[-88,0],[-60,-83],[26,-92],[96,-10],[2,15]],'#a68b60');pol([[-88,0],[-14,-91],[40,9]],'#f2dfaf');pol([[-57,4],[-14,-60],[14,10]],'#2f3027');
   pol([[-14,-91],[41,9],[96,-10],[45,-93]],'#c7b284');pen(-5,-175,4,89,P);pol([[-1,-175],[54,-163],[-1,-149]],R)
  })
 }
 function tower(x,y,k=1,h=1,col=P){
  scope(x,y,()=>{ctx.scale(k,k);let y0=-155*h;
   for(let i=0;i<5;i++){let a=i/5,b=(i+1)/5,d=44-33*a,e=44-33*b;
    pol([[-d,y0*a],[e,y0*b],[-e,y0*b],[d,y0*a]],col,2.5)}
   for(let d of [-1,1])pol([[d*46,0],[d*10,y0],[0,y0-51]],col,5);
   pen(-18,y0-6,36,9,col);dot(0,y0-51,6,Y);glow(0,y0-51,Y,22)
  })
 }
 function letter(x,y,col=P,k=1){
  scope(x,y,()=>{ctx.scale(k,k);pen(-53,-34,106,68,col);pol([[-53,-34],[0,3],[53,-34]],K,3);pol([[-52,34],[-11,-5],[0,4],[11,-5],[52,34]],K,2);dot(0,4,10,R)})
 }
 function crate(x,y,k=1){
  scope(x,y,()=>{ctx.scale(k,k);
   pol([[-42,-32],[15,-40],[44,-26],[44,20],[-13,33],[-42,15]],'#987346');
   pol([[-42,-32],[15,-40],[44,-26],[-13,-16]],'#ffdb94');pol([[-13,-16],[44,-26],[44,20],[-13,33]],'#ca965d');
   for(let i=0;i<2;i++){let a=18*i;pol([[-31+a,-34-a/6],[0+a,-18-a/6],[0+a,30-a/6]],'#3a3930',6)}
  })
 }
 function grid(){
  for(let x=0;x<19;x++)for(let y=0;y<12;y++)pen(855+x*53,200+y*54,2,2,'#8c938552');
  for(let x of [855,1810])for(let y of [192,832]){pen(x-10,y,21,1,T);pen(x,y-10,1,21,T)}
 }
 function portrait(i,x,y,w,h){
   if(!art.naturalWidth)return;
   const sw=art.naturalWidth/3-22,sh=art.naturalHeight,ratio=Math.max(w/sw,h/sh),dx=w/ratio,dy=h/ratio;
   ctx.drawImage(art,(i+.5)*art.naturalWidth/3-dx/2,0,dx,dy,x,y,w,h)
 }
 function mapFrame(x,y,size,t,mini=false){
   if(!map)return;
   if(!topo){
    topo=document.createElement('canvas');topo.width=topo.height=768;
    const cc=topo.getContext('2d');
    map.rows.forEach((row,j)=>[...row].forEach((v,i)=>{cc.fillStyle=['#5c6b52','#cab789','#528292','#423d34'][+v];cc.fillRect(i*8,j*8,8,8);cc.fillStyle='#211c170c';cc.fillRect(i*8,j*8,(i*j)%7,7)}));
   }
   ctx.drawImage(topo,x,y,size,size);
   if(mini)return;
   for(let i=0;i<9;i++){pen(x+size*i/8,y,1,size,'#eee8b655');pen(x,y+size*i/8,size,1,'#eee8b655')}
   for(let a of map.sites){
    const hq=a.kind==='headquarters',u=x+size*(a.x+.5)/96,v=y+size*(a.y+.5)/96,col=a.side===0?R:a.side===1?B:Y;
    dot(u,v,hq?14:5,K);dot(u,v,hq?10:3,col);
    if(hq)scope(u,v,()=>{dot(0,0,18+32*(t%2),P,2)},1-(t%2)/2)
   }
 }
 function exhibit(n,t,i,u){
   const bar=(label,value,col=G)=>{pen(875,766,914,1,line);txt(label,880,810,28,T);txt(value,1790,810,37,col,sans,'right',630)};
   const cap=(v,x,y,h=30,col=P)=>txt(v,x,y,h,col,sans,'center');
   const led=(v,x,y,h=110,col=P)=>txt(v,x,y,h,col,digits,'center');
   const x=1334;
   switch(n){
    case 0:{
      scope(0,966,()=>{ctx.scale(1,-1);mapFrame(1050,209,548,t)});
      for(let u of [0,1]){let j=u?1610:1038;txt(u?'蓝方':'红方',j,u?260:706,30,u?B:R,sans,u?'left':'right')}
      pen(1050,207+548*((t/6)%1),548,2,G);
      bar('官方地形  /  map-v1',['96 × 96 格','双边中心对称','战争迷雾 · 示意全图'][i]);break}
    case 1:{
      const swap=f(t,6.2,.52),swap2=f(t,13.2,.52);
      let X=880;
      for(let j=0;j<3;j++){
        const weight=[1-swap,swap-swap2,swap2][j],col=j===i?P:'#bcb7a6',w=209+271*weight;
        scope(0,0,()=>{
          ctx.beginPath();ctx.rect(X,228,w,445);ctx.clip();
          const im=photo(['unit-radio','unit-worker','unit-carrier'][j]);
          if(im.naturalWidth&&im.complete){
            const width=485+24*f(u,0,6)*weight;
            ctx.drawImage(im,X+(w-width)/2,451-width*.48,width,width*.96);
            if(weight>.7)scope(0,0,()=>{pen(X+14,241,207,48,'#101311e8');txt(['天线 · 圆底','黄帽 · 三角底','背箱 · 方底'][j],X+28,265,25,P)},f(u,.2,.35))
          }else portrait(j,X+(w-480)/2,228,480,548)
        },.30+.70*weight);
        pen(X,672,w,j===i?6:1,j===i?R:T);txt(['通信员','工兵','运输员'][j],X,717,35,col);txt('×'+[3,2,2][j],X+w,717,33,col,digits,'right');X+=w+19
      }
      bar('携带上限',['1 份报文','3 份器材','6 份器材 或 3 份报文'][i]);break}
    case 2:{
      if(i===2){
        cap('04:00 起　 /　每 45 秒一轮',1335,275,36);
        for(let j=0;j<45;j++)pen(887+j*20,347,16,43,j<15?G:line);
        cap('开放 15 秒',1030,430,27,G);cap('关闭 30 秒',1480,430,27,T);
        for(let j=0;j<2;j++){
          const y=532+j*107,k=j?6:3;
          txt(j?'运输员':'其他队员',889,y,30);
          pen(1066,y-17,587,36,'#254046');
          for(let x=0;x<58;x++)pen(1066+10*x,y+Math.sin(u*3+x)*6,5,2,'#558080');
          const target=1066+587*bound(u/k);
          dot(target,y,14,j?Y:G);glow(target,y,j?Y:G,47);
          txt(k+' 秒',1773,y,33,P,digits,'right')
        }
        bar('渡口 · 示意','已入渡可继续通过');break
      }
      for(let j=0;j<3;j++){
       let y=303+j*166,k=[1,1.4,2.2][j],q=bound(t/6/k);
       txt(['道路','草地','山地'][j],884,y-42,31);txt('× '+k.toFixed(1),1770,y-42,35,T,digits,'right');
       for(let v=0;v<36;v++){let a=884+24*v;pen(a,y+10,23,9,[P,'#8caa84','#c4a679'][j]);if(j===2)pol([[a,y+10],[a+9,y-9-Math.cos(v*7)*12],[a+24,y+10]],'#a88863');if(j===1)pen(a+8,y-1,3,11,G)}
       dot(884+864*q,y,14,R);glow(884+864*q,y,R,45)
      }bar('同样的路程','草地比道路多耗时 40%');break}
    case 3:{
      let on=t>=9,through=t>=12,tx=mix(1334,980,f(t,9,3));
      tent(987,592,1.1);tower(1340,595,1,f(t,7,2));tower(1680,595,.89);
      pipe(1680,402,1340,402,t);pipe(1340,402,990,402,t,on);
      if(!through)letter(t<=4?mix(1680,1340,f(t,0,4)):tx,346,P,.83);
      ['指挥所','临时台站','固定中继'].forEach((v,j)=>cap(v,[985,1340,1680][j],665));
      if(through)led('+15',1000,287,101,Y);
      cap(on?'重新接通':'信号中断',1175,463,27,on?G:R);
      bar('示例 · 平报',through?'时限内接通   /   15 分入账':t>=4?'暂存中   ·   已用 '+Math.floor(24+t)+' 秒':'交付至台站',through?Y:on?G:R);break}
    case 4:{
      let expired=u>=5.15,v=Math.max(0,Math.min(1,u/4.45)),s=i===0?90:120,early=i===0?60:90;
      if(i===2){tower(1030,623,1);tower(1645,623,1);pipe(1030,418,1645,418,u);cap('两点同时连通',x,304,42);led(Math.min(3,u).toFixed(1)+' s',x,586,92,u>=3?Y:P);bar('通播',u>=3?'保持 3 秒   +20':'不能断链');break}
      letter(1010,378,i?Y:P,1.8);led(expired?'失效':(v*s>early?(i?'25':'10'):(i?'37.5':'15'))+' 分',1480,386,103,expired?R:Y);
      let z=880+900*early/s;pen(880,595,z-880,19,G);pen(z,595,1780-z,19,Y);pen(880+900*v-3+(expired?25:0),557,6,93,expired?R:P);
      for(let k of [0,early,s])cap(k+' s',880+900*k/s,690,29);
      bar(i?'密报 · 先连续译电 5 秒':'平报 · 主动装载',expired?s+'.1 秒 · 逾期失效':v===1?s+'.0 秒 · 仍可送达':v*s>early?'延迟送达':'按时送达');break}
    case 5:{
      const radius=[9,6,4][i],base=[12,9,7][i];
      for(let j=0;j<2;j++){let X=1155+j*360,h=[radius,base][j]*19;dot(X,465,h,'#8cd8bd11');dot(X,465,h,'#8cd8bdab',2);tower(X,535,.64);cap([radius,base][j]+' 格',X,685)}
      pipe(1155,413,1515,413,t,i===0);
      if(i)for(let k=0;k<60;k++){
        let y=230+(k*113+t*181)%430,X=910+(k*421)%852;
        pol([[X,y],[X+(i===1?-6:20),y+(i===1?31:0)]],'#b6d9e150',2)}
      bar('两站相距 8 格',i===0?'晴朗   /   连通':i===1?'雷暴  −3 格   /   断链':'强干扰  −5 格   /   断链',i?R:G);break}
    case 6:{
      let k=f(u,.1,3.5),X=1350,Y=mix(291,591,k);
      if(i===1){scope(X,Y,()=>{pol([[-117,-120],[-88,-186],[-36,-215],[38,-215],[89,-186],[117,-120]],P);for(let dx of [-117,-38,38,117])pol([[dx,-120],[0,0]],P,2)},1-f(u,3,1))}
      let count=i===1?4:i===0?Math.min(6,2+2*Math.floor(u/2)):6;
      for(let j=0;j<count;j++)crate((i===1?X:1334)+(j%3-1)*154,(i===1?Y:574)-Math.floor(j/3)*125,1.65);
      pen(900,646,875,3,T);bar(['己方兵站','02:00 · 中央空投','09:00 · 枢纽收货'][i],i===1?'公共器材 × 4':i===2?'累计 6 份，终局考核':count+' / 6 份');break}
    case 7:{
      let q=bound(t/6);
      if(i===0){
        for(let j=0;j<25;j++){let y=270+j*18,x=1185+Math.sin(t*1.2+j)*19;pen(x,y,300,7,'#77b7ca55')}
        for(let j of [0,1]){let X=j?1550:1110;pen(X-14,298,28,311,'#dfc597');pen(j?X:X-195,557,195,35,'#7c8263')}
        for(let j=0;j<20*q;j++)pen(1110+j*22,530,19,42,'#d8b179');
        for(let x of [1110,1550])for(let a of [-1,1])pol([[x,310],[x+197*q*a,530]],P,3);
        bar('桥梁  /  3 份器材',q===1?'建成  +20  ·  双方通行':(q*6).toFixed(1)+' / 6.0 秒')
      }else{
        let q=i===2?1:bound(u/5);tower(1334,655,1.77,q);
        if(q===1)for(let j=0;j<3;j++)scope(x,310,()=>dot(0,0,37+46*j,G,2),.45+.3*Math.sin(t*4-j));
        for(let a=0;a<2;a++)crate(1080+a*492,645,1.25);
        bar('固定中继  /  2 份器材',q===1?'建成  +15  ·  半径 12 格':(5*q).toFixed(1)+' / 5.0 秒')
      }break}
    case 8:{
      const interrupted=t>=7&&t<9,z=interrupted?0:Math.min(t<7?t:t-9,8);
      cap('区内联网人数',x,254,31,T);
      led('2',1110,389,138,R);led(':',x,390,99,T);led(interrupted?'2':'1',1555,389,138,B);
      for(let j=0;j<8;j++){
        pen(883+j*114,530,104,74,'#4c5047');pen(883+j*114,530,104*bound(z-j),74,interrupted?R:Y);
        led(j+1,935+j*114,649,28,T)
      }
      if(interrupted)pen(883,523,902,6,R);
      bar(interrupted?'追平 · 清零':z>=8?'中央前线 · 夺取成功':'持续领先',z===8?'+90 分':z.toFixed(1)+'  /  8.0 s',interrupted?R:Y);break}
    case 9:{
      const idx=Math.min(7,Math.floor(t/2.25));
      for(let j=0;j<8;j++){let X=900+112*j;
       for(let k=0;k<3;k++){let y=311+k*127;let on=j%2!==k%2;
        pen(X,y,94,90,on?(j===idx?Y:'#6d624a'):'#29342f');if(on)led(k===1?(j===6?120:90):60,X+47,y+46,38,j===idx?K:P)}
       let tm=180+j*90;led(String(Math.floor(tm/60)).padStart(2,'0')+':'+(tm%60?'30':'00'),X+47,714,26,T)
      }bar('西翼  /  中央  /  东翼','第 '+(idx+1)+' 轮  ·  '+(idx%2?'两翼同时开放':'中央开放'));break}
    case 10:{
      for(let j=0;j<4;j++){let X=1160+j%2*170,Y=328+Math.floor(j/2)*170;pen(X,Y,161,161,'#89755950');if(j<3)dot(X+80,Y+80,33,R)}
      if(i>0){tower(1609,525,.83);pipe(1609,356,1409,411,t)}
      if(i>1)for(let j=0;j<6;j++)crate(1574+j%3*63,630-Math.floor(j/3)*61,.68);
      led('+'+40*(i+1),x,245,86,Y);
      bar('15:00 · 三项可叠加',['人员达标','人员 + 通信','人员 + 通信 + 器材'][i]);break}
    case 11:{
      const cmds=['while (client.getframeinfo()) {','    client.moveTo(uid, x, y);','    client.submit();','}'];
      txt('ai.cpp     /     C++17',897,277,26,Y,mono);
      cmds.forEach((v,j)=>{pen(878,340+j*80,912,72,i===j?'#3c5145':'#171d1c');txt('0'+(j+1),897,378+j*80,26,T,mono);txt(j===i?v.slice(0,Math.floor(u*22)):(j<i||j===3?v:''),960,378+j*80,41,j===i?P:G,mono)});
      bar('10 ms CPU  /  帧',['获取观察','下达移动指令','提交 · 等待下一帧'][i]);break}
    case 12:{
      let q=f(t,6,1.2);
      for(let j=0;j<2;j++){let X=1080+497*j;pen(X-180,282,360,13,[R,B][j]);cap(['红方','蓝方'][j],X,346)}
      for(let j=0;j<2;j++){let X=1080+497*(j?1-q:q),Y=515+(j?-1:1)*104*Math.sin(Math.PI*q);cap(j?'乙队':'甲队',X,Y,103)}
      bar('同一颗种子',i===0?'第一场':i===1?'第二场  ·  交换红蓝':'比较两场合计');break}
    case 13:{
      if(i===2){
        cap('四强热修期间    /    初始封版  A',1336,259,30,T);
        const meet=f(u,.15,1.38);
        for(let side=0;side<2;side++){
          const dir=side?1:-1, x=1336+dir*323;
          cap('L'+(side+1)+' 负者',x,418,43);
          pen(x-dir*96,417,-dir*128*meet,3,side?B:R)
        }
        scope(1336,417,()=>{
          pen(-92,-65,184,130,'#8d2d22');txt('P7',0,7,90,P,digits,'center',178,800)
        },f(u,.74,.43));
        pen(1335,487,2,62*f(u,1.29,.37),T);
        scope(0,0,()=>{
          cap('胜者第七    ·    获三等奖',1336,604,47,Y);
          cap('负者第八',1336,687,34,T)
        },f(u,1.62,.42));
        bar('赛事奖项','一等奖 1 席    二等奖 2 席    三等奖 4 席',P);
        break
      }
      for(let j=0;j<8;j++){
        let X=910+(j%4)*226,Y=302+Math.floor(j/4)*202;
        txt('#0'+(j+1),X,Y,56,P,digits);
        for(let h=0;h<2;h++){pen(X+55*h,Y+57,46,14,(i>0&&j%2&&h===0)?R:'#898579')}
      }
      bar('双败结构示意',i===0?'全部从胜者组出发':'一负仍可晋级');break}
   }
 }
 const names=[
 ['指挥所','中心对称','战争迷雾'],['通信员','工兵','运输员'],['道路','山地','过河'],['报文暂存','架台接通','平报入账'],['平报','密报','通播'],['晴朗','雷暴','强干扰'],['兵站','空投','交付'],['架桥','建中继','延伸覆盖'],['先到两人','追平清零','重新夺取'],['中央','两翼','决战波'],['人员','联网','器材'],['观察','行动','提交'],['首场','换边','合计'],['抽签','一负','中场排位']];
 const focus=[[0,1,3],[0,1,2],[0,0,2],[2,1,3],[0,2,3],[0,1,2],[0,1,3],[0,2,3],[0,1,2],[0,1,2],[1,2,3],[0,1,2],[0,0,1],[0,1,3]];
 function chapter(c,deck,n,clock){
  const t=Math.max(0,Math.min(end,clock)),[section,line1,line2,keyword,desc,call]=book[n],q=deck[n],d=Math.max(0,t-beat[0]),i=t<10?0:t<17?1:2;
  bed(c);top('讲堂   '+String(n+1).padStart(2,'0')+'   /   14',section,n===13&&i===2?'P7':call,n===13&&i===2?t-17:t);
  let a=f(t,3,.8);
  scope(0,0,()=>{
    if(!study(n,t))for(let j=0;j<3;j++){
      scope(0,0,()=>portrait(j,954+298*j,188,283,642),.73*f(t,j*.15,.64))
    }
    pen(86,242,112,10,R);txt(line1,80,390,92,P,serif,'left',904,900);
    scope(0,0,()=>txt(line2,80,543,92,P,serif,'left',877,900),f(t,.4,.6));
    txt(desc,89,725,37,T,sans,'left',900);txt('关 键 词',90,930,27,T);
    txt(keyword,273,930,52,Y,serif)
  },1-a);
  scope(0,0,()=>{
   const tag=n===8&&i===1?(d<7?'仍在领先':d>=9?'重启读秒':'追平清零'):n===3&&i===1&&d<9?'正在架台':names[n][i];
   txt(keyword,91,205,31,T);
   scope(91,331,()=>{txt(tag,0,12*(1-f(t,beat[i],.38)),112,P,serif,'left',710,900);pen(2,90,117,9,R)});
   let rows=q.slice(1,5);
   const concise=[
   ['96 × 96 格，中心对称','双方各 7 人，整场 9000 步','送报 · 建设 · 夺点 · 枢纽 · 结余','敌方动态和库存受视野限制'],
   ['通信员 ×3　速度 1.2　视野 5','工兵 ×2　　速度 0.9　视野 4','运输员 ×2　速度 0.7　视野 3','指挥所　视野 3　半径 9　免疫压制'],
   ['道路 ×1　草地 ×1.4　山地 ×2.2','过桥 2 秒，渡口 3 秒，不能涉水','运输员过河耗时翻倍','普通陆地单格独占，不能迎面换位'],
   ['指挥所、临时台站 9 格，固定中继 12 格','两站以较短半径为限，逐跳接回指挥所','通信员架台 2 秒，移动会撤台','断链暂存，超时前接通才能得分'],
   ['00:20 起每 30 秒一份，共 30 份','60 秒内 15 分，延迟至 90 秒得 10 分','04:00 起每 180 秒一份密报，共 4 份','90 秒内 37.5 分，延迟至 120 秒得 25 分'],
   ['两站的有效半径都要够得着对方','06:00–06:45　雷暴减 3 格','08:00–08:30　强干扰减 5 格','压制距离 7 格，持续 4 秒，冷却 25 秒'],
   ['兵站每 25 秒补 2 份，最多存 6 份','02:00 空投 4 份公共器材','05:00 公共兵站开放，05:25 首次刷新','同方同格可以转交器材'],
   ['桥梁　3 份器材，6 秒，20 分','指定桥位邻岸施工，最多计 3 座','固定中继　2 份器材，5 秒，15 分','道路或草地空格可建，最多计 4 座'],
   ['区内至少 2 名己方单位联网','联网人数严格领先，连续保持 8 秒','追平或失去优势，进度清零','共 8 轮，12 次机会，总计 870 分'],
   ['03:00、06:00、09:00　中央 90 分','04:30、07:30、10:30　每翼 60 分','12:00 中央 120 分，13:30 每翼 60 分','每轮 75 秒，两个侧翼独立结算'],
   ['09:00 开放，交付后不可取回','终局区内至少 3 人，得 40 分','至少 1 格联网，得 40 分','累计交付至少 6 份，再得 40 分'],
   ['C++17　每帧接收一次观察','CPU 10 ms　墙钟 100 ms','每帧最多 128 条动作，空帧也提交','单场累计 3 次超时判负'],
   ['同一颗种子，双方各执一次红蓝','先比合计，再比单场最高和夺点次数','三项仍平，换新种子再打两场','先赢两颗种子拿下本轮'],
   ['前两名分居上下半区，其余分档抽签','累计两轮失利才淘汰','第十轮后四强统一热修 25 分钟','败者组冠军赢下总决赛，触发重置']];
   rows=concise[n];
   if(n===13&&i===2)rows=['四强热修 25 分钟期间，另赛 P7','L1、L2 负者用周日 19 点初版','三局两胜换边，胜者第七获三等奖','L3、L4 负者并列五至六，同获三等奖'];
   if(n===4&&i===2)rows=['06:00 起每 180 秒一轮，共 3 轮','60 秒内让两点同时连通','保持 3 秒得 20 分，断链重计','通播没有延迟计分档'];
   if(n===6&&i===2)rows=['运输员前往联合枢纽','09:00 开放器材交付','累计至少 6 份，终局得 40 分','交付后不能取回'];
   rows.forEach((v,j)=>{
    let hi=(n===4&&i===2?2:n===6&&i===2?2:focus[n][i])===j,y=506+93*j;
    pen(89,y-44,690,1,line);if(hi)pen(88,y-20,6,40,R);
    txt(v,111,y,32,hi?P:T,sans,'left',665,hi?700:400)
   });
   grid();exhibit(n,d,i,t-beat[i]);
   pen(86,897,1744,1,'#696457');
   txt('›',89,957,53,R,mono);txt(n===1?"速度单位为格 / 秒　　运输员不可混装器材和报文":q[5],137,956,33,P,mono,'left',1560,500);
   txt('0'+(i+1)+' / 03',1831,957,24,T,mono,'right')
  },a);
  for(let j=0;j<96;j++)pen(87+j*18.3,1032,14,j%4?3:8,j/96<t/end?R:'#4b4c43');
  noise();ctx.restore()
 }
 function locator(context,f,pick,x){
   if(!map)return;
   ctx=context;ctx.save();
   // In the 3D shot the red HQ is at the lower left. Align the local map the same way.
   const u=f.u[pick],side=+(pick>=7),a=side?B:R;
   scope(x+5,952,()=>{ctx.scale(1,-1);mapFrame(0,0,150,0,true)});
   pen(x+5,802,150,150,'#10130e63');
   for(let i=0;i<f.u.length;i++){
     const v=f.u[i],cx=x+5+(v[7]+.5)*150/96,cy=952-(v[8]+.5)*150/96;
     dot(cx,cy,5,K);dot(cx,cy,3.4,i<7?R:B)
   }
   const dx=x+5+(u[7]+.5)*150/96,dy=952-(u[8]+.5)*150/96;
   dot(dx,dy,10,K,4);dot(dx,dy,10,P,2);dot(dx,dy,5,a);
   txt('跟拍',x+172,831,24,T);
   txt(['通','通','通','工','工','运','运'][pick%7]+[1,2,3,1,2,1,2][pick%7],x+171,877,34,P);
   txt(u[7]+','+u[8],x+171,924,23,a,mono);
   ctx.restore()
 }
 return {locator,init,chapter,book,names,beat,end,portrait,bed,noise,top}
})();

