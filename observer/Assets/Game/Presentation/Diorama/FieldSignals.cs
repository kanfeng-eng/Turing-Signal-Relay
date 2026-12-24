using System;
using System.Collections.Generic;
using UnityEngine;
using static TuringSignalRelay.BenchMesh;
using static TuringSignalRelay.FieldWorks;

namespace TuringSignalRelay
{
    // Only pairs seen together may enter the history. A visibility boundary cancels both ends, including afterglow.
    internal sealed class FieldSignals
    {
        struct Edge
        {
            public int a,b;
            public float changed;
            public bool up;
        }
        readonly Dictionary<long,Edge> history=new Dictionary<long,Edge>();
        readonly HashSet<long> present=new HashSet<long>();
        readonly List<long> keys=new List<long>();
        readonly List<LineRenderer> pool=new List<LineRenderer>();
        readonly MaterialPropertyBlock options=new MaterialPropertyBlock();
        readonly Transform parent;
        readonly Material wire;
        int used;
        float now,started;
        int target=-1,priority,awardSide;
        ObserverFrame last;
        public int Lines=>used;
        public int History=>history.Count;
        public int Allocated=>pool.Count;
        public int Priority=>priority;
        public FieldSignals(Transform root,Material material) {parent=root; wire=material;}

        public void Reset()
        {
            last=null; history.Clear(); keys.Clear(); target=-1; priority=0;
            foreach(var line in pool) line.enabled=false;
            used=0;
        }

        LineRenderer Rent(int count,float width,Color color,float dash=0,float sweep=-1,bool twin=false)
        {
            if(used==pool.Count)
            {
                var renderer=new GameObject("Copper wire").AddComponent<LineRenderer>();
                renderer.gameObject.layer=parent.gameObject.layer;
                renderer.transform.SetParent(parent,false);
                renderer.sharedMaterial=wire;
                renderer.useWorldSpace=false;
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                pool.Add(renderer);
            }
            var line=pool[used++];
            line.enabled=true;
            line.positionCount=count;
            line.startWidth=line.endWidth=width;
            options.SetColor("_Tint",color); options.SetFloat("_Dash",dash); options.SetFloat("_Sweep",sweep);
            options.SetFloat("_Twin",twin?1:0);
            line.SetPropertyBlock(options);
            return line;
        }

        void Ring(Vector3 p,float radius,Color c,bool broken=false)
        {
            var line=Rent(33,.087f,c,broken?9:0);
            for(int j=0;j<=32;j++) line.SetPosition(j,p+Rad(j*Mathf.PI/16)*radius);
        }

        void Cue(int rank,int id,int side)
        {
            if(rank<priority) return;
            started=now; target=id; priority=rank; awardSide=side;
        }

        static long Key(int a,int b)=>((long)Math.Min(a,b)<<32)|(uint)Math.Max(a,b);
        static Vector3 Curve(Vector3 a,Vector3 b,float t)=>Vector3.Lerp(a,b,t)+Vector3.up*(1.76f*t*(1-t));

        public void Draw(ObserverFrame f,Dictionary<int,ObserverEntity> visible,Dictionary<int,Vector3> positions,
            BenchMesh details,float ticks,bool motion,bool running,int winner,int perspective,float accentScale,float facilityScale)
        {
            now=ticks; used=0;
            bool effects=motion && running;
            if(!effects || last==null || now<last.tick || now-last.tick>30) Reset();
            bool step=effects && last!=null && last.tick!=f.tick;
            if(now-started>=7.5f || !visible.ContainsKey(target)) {priority=0;target=-1;}
            if(step)
            {
                foreach(var e in visible.Values)
                {
                    if(!e.suppressed && e.activity!="BuiltBridge:available" && e.activity!="frontline") continue;
                    var previous=TableField.Lookup(last,e.id);
                    if(previous==null || !last.Visible(previous,perspective)) continue;
                    if(e.activity=="frontline" && TableField.Progress(e)==1 && TableField.Progress(previous)<1) Cue(4,e.id,e.side);
                    if(e.suppressed && !previous.suppressed) Cue(2,e.id,e.side);
                    if(e.activity=="BuiltBridge:available" && e.activity!=previous.activity) Cue(3,e.id,e.side);
                }
                if(visible.TryGetValue(f.eventFocusId,out var focus))
                {
                    Cue(1,focus.id,focus.side);
                    for(int i=0;i<2;i++)
                        if(f.scoreHalfPoints[i]>last.scoreHalfPoints[i] && (focus.side<0 || focus.side==i)) Cue(4,focus.id,i);
                }
            }
            if(winner>=0 || f.tick==f.durationTicks) { priority=5; target=-1; }
            bool recovered=false;
            present.Clear();
            foreach(var link in f.links)
            {
                if(!visible.ContainsKey(link.from) || !visible.ContainsKey(link.to)) continue;
                long key=Key(link.from,link.to);
                present.Add(key);
                if(!history.TryGetValue(key,out var edge))
                {
                    edge=new Edge{a=link.from,b=link.to,up=link.connected,changed=-100};
                    keys.Add(key);
                }
                else if(edge.up!=link.connected) { edge.changed=now; edge.up=link.connected; }
                history[key]=edge;
            }
            for(int i=keys.Count-1;i>=0;i--)
            {
                long key=keys[i];
                var edge=history[key];
                bool active=present.Contains(key);
                if(!visible.ContainsKey(edge.a) || !visible.ContainsKey(edge.b) ||
                    (!active && !effects))
                {
                    history.Remove(key); keys.RemoveAt(i); continue;
                }
                if(!active && edge.up) {edge.up=false;edge.changed=now;history[key]=edge;}
                float elapsed=now-edge.changed;
                bool disrupted=visible[edge.a].suppressed || visible[edge.b].suppressed;
                if(!active && elapsed>=10 && !disrupted) continue;
                Vector3 Node(int id)
                {
                    var p=positions[id];
                    p.y=visible[id].activity=="relay"?2.53f*facilityScale:2.53f;
                    return p;
                }
                var a=Node(edge.a); var b=Node(edge.b);
                int side=visible[edge.a].side;
                bool restoring=edge.up && effects && elapsed<6;
                float sweep=restoring?elapsed/6:motion && edge.up?Mathf.Repeat(now*.056f,1):-1;
                Color color=edge.up?Mint:Color.Lerp(Mint,C(0x484e4b),Mathf.Clamp01(elapsed/4));
                var line=Rent(17,(side==1?.312f:.161f)*accentScale,color,edge.up?0:11,sweep,side==1);
                for(int j=0;j<=16;j++) line.SetPosition(j,Curve(a,b,j/16f));
                var bead=Curve(a,b,sweep>=0?sweep:.5f);
                if(edge.up)
                {
                    if(side==1) details.Box(bead,Vector3.one*.259f,C(0xf4eccb),6);
                    else details.Oval(bead,Vector3.one*.157f,C(0xf4eccb),6,3,6);
                }
                if(restoring && priority<=3)
                {
                    // A reconnected pair gets exactly one ring, without an additional generic cue.
                    recovered=true;
                    priority=3;
                    Ring(V(b.x,.16f,b.z),.3f+elapsed*.32f,Mint);
                }
                if(!edge.up && effects && elapsed<1.4f && priority<=2)
                {
                    var spark=Curve(a,b,.5f);
                    for(int j=0;j<4;j++) details.Beam(spark,spark+Rad(j*1.57f)*.34f+Vector3.up*.18f,.044f,.045f,C(0xffdea1),6);
                }
                if(disrupted)
                {
                    var arc=Rent(21,.114f,Violet,8);
                    for(int j=0;j<=20;j++) arc.SetPosition(j,Curve(a,b,j/20f)+Vector3.up*(j%2==0?.12f:-.105f));
                }
            }
            if(recovered) target=-1;
            if(effects && !recovered && positions.TryGetValue(target,out var origin))
            {
                float u=(now-started)/7.5f;
                Color hue=priority==2?Violet:priority==3?Mint:Team(awardSide);
                hue.a=1-u;
                Ring(origin+Vector3.up*.16f,.65f+u*1.1f,hue);
                if(priority==4) for(int j=0;j<3;j++)
                {
                    var p=origin+Rad(j*2.0944f)*.39f+Vector3.up*(.45f+j*.17f+u*1.73f);
                    details.Oval(p,Vector3.one*(.124f*(1-u)),hue,5,2,6);
                }
            }
            foreach(var e in visible.Values)
            {
                if(!e.suppressed && e.activity!="suppress") continue;
                var p=positions[e.id]+Vector3.up*.228f;
                Ring(p,1.04f+(motion && priority<=2?.083f*Mathf.Sin(now*2):0),Violet,true);
                var arc=Rent(19,.078f,Violet,7);
                for(int j=0;j<=18;j++) arc.SetPosition(j,p+Rad(j*Mathf.PI/9)*.721f+Vector3.up*(j%2==0?1.64f:1.38f));
            }
            for(int i=used;i<pool.Count;i++) pool[i].enabled=false;
            last=f;
        }

        public void Trail(Vector3 p,Vector3 delta)
        {
            var line=Rent(2,.086f,C(0x807554),5);
            p.y=.114f; delta.y=0;
            line.SetPosition(0,p); line.SetPosition(1,p-delta);
        }
    }
}
