using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using static TuringSignalRelay.BenchMesh;
using static TuringSignalRelay.FieldWorks;
[assembly:System.Runtime.CompilerServices.InternalsVisibleTo("TuringSignalRelay.Editor")]

namespace TuringSignalRelay
{
    // One field per viewport. Persistent geometry changes only on map, mask or facility changes.
    internal sealed class TableField : IDisposable
    {
        sealed class Batch
        {
            public readonly BenchMesh data=new BenchMesh();
            public readonly Mesh mesh;
            public Batch(Transform parent,string name,Material paint)
            {
                var go=data.Bake(parent,name,paint);
                go.GetComponent<MeshRenderer>().shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                mesh=go.GetComponent<MeshFilter>().sharedMesh;
                mesh.MarkDynamic();
            }
            public void Flush()=>data.Upload(mesh);
        }

        sealed class Actor
        {
            public readonly Signalman[] rigs=new Signalman[2];
            public int role,side,at=-1;
            public float distance,heading;
            public Vector3 from,position;
            public bool active,walking;
            public void Hide() { foreach(var rig in rigs) if(rig!=null) rig.Root.gameObject.SetActive(false); active=false; }
        }

        public readonly Transform Root;
        readonly Material paint,shadow,wire;
        readonly Batch terrain,works,contact,detail,feet,groundShade;
        internal readonly TableScenery scenery=new TableScenery();
        readonly List<Actor> pool=new List<Actor>();
        readonly Dictionary<int,Actor> actors=new Dictionary<int,Actor>();
        readonly List<int> retired=new List<int>();
        readonly Dictionary<int,ObserverEntity> visible=new Dictionary<int,ObserverEntity>();
        readonly Dictionary<int,Vector3> positions=new Dictionary<int,Vector3>();
        readonly List<ObserverEntity> installed=new List<ObserverEntity>();
        public readonly FieldSignals signals;
        int source=-1,side=-2,seek=-1;
        ObserverFrame previous;
        Rect bounds;
        float received;
        public bool Low {get;private set;}
        public int Winner {get;private set;}
        public int Count=>actors.Count;
        public int Allocated=>pool.Count;
        public int Decks {get;private set;}
        public int Stakes {get;private set;}
        public bool Visible(int id)=>visible.ContainsKey(id);
        public Vector3 Position(ObserverEntity e)=>positions.TryGetValue(e.id,out var p)?p:At(e);
        public Signalman Figure(int id)=>actors[id].rigs[Low?1:0];
        public bool Lean=>Application.platform==RuntimePlatform.WebGLPlayer;

        public TableField(Transform parent)
        {
            Root=new GameObject("Walnut field").transform;
            Root.gameObject.layer=31;
            Root.SetParent(parent,false);
            paint=new Material(Resources.Load<Shader>("Relay3D_Diorama/Enamel"));
            paint.mainTexture=Resources.Load<Texture2D>("Relay3D_Diorama/Workshop");
            paint.SetFloat("_RiverPulse",-1);
            shadow=new Material(Resources.Load<Shader>("Relay3D_Diorama/Contact"));
            wire=new Material(Resources.Load<Shader>("Relay3D_Diorama/Wire"));
            terrain=new Batch(Root,"Inlaid table",paint);
            groundShade=new Batch(Root,"Soft ground impressions",shadow);
            works=new Batch(Root,"Visible fieldworks",paint);
            contact=new Batch(Root,"Foundations",shadow);
            detail=new Batch(Root,"Beacons and event marks",paint);
            feet=new Batch(Root,"Foot contact",shadow);
            signals=new FieldSignals(Root,wire);
        }

        public static ObserverEntity Lookup(ObserverFrame f,int id)
        {
            if(f!=null) foreach(var e in f.entities) if(e.id==id) return e;
            return null;
        }
        ObserverEntity Read(ObserverFrame f,int id)
        {
            var e=Lookup(f,id);
            return e!=null && f.Visible(e,side)?e:null;
        }
        // Frozen snapshots expose heldTicks in tenths of seconds, never infer control from presence.
        public static float Progress(ObserverEntity zone)
        {
            string s=zone.label;
            if(zone.side<0 || string.IsNullOrEmpty(s)) return 0;
            if(s.Contains("已夺取")) return 1;
            int end=s.IndexOf("/8秒",StringComparison.Ordinal);
            if(end<1) return 0;
            int start=s.LastIndexOf(' ',end)+1;
            return float.TryParse(s.AsSpan(start,end-start),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out float seconds)
                ?Mathf.Clamp01(seconds*10/RelayFrontlineDefinition.HoldTicks):0;
        }
        public static int Outcome(ObserverFrame f)
        {
            if(!f.rulesVersion.Contains(RelayDuelDefinition.FeatureSet)) return -1;
            // These are the two terminal strings generated by ObserverSnapshotBuilder from winnerSide.
            if(f.matchSummary=="攻防决胜结束 · 红方突破获胜") return 0;
            if(f.matchSummary=="攻防决胜结束 · 蓝方守住获胜") return 1;
            return -1;
        }
        public void Invalidate()
        {
            previous=null;
            signals.Reset();
            foreach(var a in actors.Values) a.Hide();
            actors.Clear();
            installed.Clear();
        }

        Actor Rent(ObserverEntity e)
        {
            Actor a=null;
            foreach(var item in pool)
                if(!item.active && item.role==e.kind && item.side==e.side) {a=item; break;}
            if(a==null) {a=new Actor{role=e.kind,side=e.side};pool.Add(a);}
            a.active=true; a.walking=false; a.heading=e.side==1?211:31; a.at=-1; a.distance=0;
            a.from=a.position=At(e);
            actors.Add(e.id,a);
            return a;
        }
        void Lod(bool low)
        {
            if(Low==low) return;
            Low=low;
            foreach(var a in actors.Values)
            {
                var old=a.rigs[low?0:1];
                if(old!=null) old.Root.gameObject.SetActive(false);
            }
        }

        static bool Work(string task)=>task=="setupStation" || task=="decode" || task=="buildBridge" || task=="buildRelay" ||
            task=="pickup" || task=="deliverMaterials" || task=="loadMsg" || task=="deliverMsg";

        void Pose(ObserverEntity e,ObserverFrame f,ObserverFrame next,ObserverPlayback replay,float fraction,bool live,bool hold,bool motion,float ticks)
        {
            if(!actors.TryGetValue(e.id,out var a)) a=Rent(e);
            int index=Low?1:0;
            var rig=a.rigs[index];
            if(rig==null)
            {
                rig=a.rigs[index]=new Signalman(Root,paint,Low,e.kind,e.side,true);
                rig.Root.localScale=Vector3.one*1.215f;
            }
            if(!rig.Root.gameObject.activeSelf) rig.Root.gameObject.SetActive(true);
            Vector3 p=At(e),delta=Vector3.zero;
            float travel=a.distance,work=Work(e.activity)?1:0;
            if(replay!=null)
            {
                int i=replay.Index;
                // Rebuild from visible samples on seek; never integrate render deltaTime or a hidden track.
                if(a.at>i) { a.at=-1; a.distance=0; a.heading=e.side==1?211:31; }
                for(int j=a.at+1;j<=i;j++)
                {
                    var sample=Read(replay.Frames[j],e.id);
                    var prior=j==0?null:Read(replay.Frames[j-1],e.id);
                    if(sample==null || prior==null) { a.distance=0; a.heading=e.side==1?211:31; continue; }
                    var stride=At(sample)-At(prior);
                    a.distance+=stride.magnitude;
                    if(stride.sqrMagnitude>.0000001f) a.heading=Mathf.Atan2(stride.x,stride.z)*Mathf.Rad2Deg;
                }
                a.at=i;
                travel=a.distance;
                int run=0;
                while(run<5 && i>run)
                {
                    var prior=Read(replay.Frames[i-run-1],e.id);
                    if(prior==null || Work(prior.activity)!=Work(e.activity)) break;
                    run++;
                }
                float blend=Mathf.SmoothStep(0,1,(run+fraction+1)*.2f);
                if(i>run && Read(replay.Frames[i-run-1],e.id)!=null) work=work>0?blend:1-blend;
            }
            var following=Read(next,e.id);
            if(following!=null)
            {
                delta=At(following)-p;
                p+=delta*fraction;
                travel+=delta.magnitude*fraction;
            }
            if(live || hold)
            {
                if(previous!=f) a.from=a.position;
                p=hold?a.position:Vector3.Lerp(a.from,p,Mathf.Clamp01((Time.realtimeSinceStartup-received)/.35f));
                delta=p-a.position;
                if(!hold) a.distance+=delta.magnitude;
                travel=a.distance;
            }
            if(delta.sqrMagnitude>.0000001f) a.heading=Mathf.Atan2(delta.x,delta.z)*Mathf.Rad2Deg;
            if(!hold) a.walking=delta.sqrMagnitude>.0000001f;
            bool walking=a.walking;
            a.position=p;
            int x=Mathf.FloorToInt(p.x), z=Mathf.FloorToInt(p.z);
            p.y=.067f;
            if(x>=0 && x<f.width && z>=0 && z<f.height && f.terrain[z*f.width+x]==2)
                p.y=.168f;
            positions[e.id]=p;
            rig.Sample(ticks,p,a.heading,travel/rig.Root.localScale.x,walking,work>0?.5f:-1,e.suppressed?1:0,motion,work);
            var basePoint=p-Vector3.up*.054f;
            feet.data.Shadow(basePoint,.856f,.613f,.65f);
            feet.data.Shadow(basePoint+V(.174f,0,-.121f),1,.75f,.28f);
            Color team=Team(e.side);
            // Shape is independent of colour, and only the base grows for the distant tactical view.
            float r=Low?1.033f:.574f;
            var rim=C(0x4b3c2c);
            if(e.kind==2)
            {
                detail.data.Box(basePoint+Vector3.up*.021f,V(2*r,.036f,1.73f*r),rim,2);
                detail.data.Box(basePoint+Vector3.up*.042f,V(1.81f*r,.026f,1.54f*r),team,6);
            }
            else
            {
                int edges=e.kind==0?14:3;
                if(e.kind==1) r*=1.26f;
                detail.data.Rod(basePoint,basePoint+Vector3.up*.036f,r,rim,edges,2);
                detail.data.Rod(basePoint+Vector3.up*.038f,basePoint+Vector3.up*.052f,r*.88f,team,edges,6);
            }
            if(e.kind==0) detail.data.Oval(Root.InverseTransformPoint(rig.Tip),Vector3.one*.052f,C(0xfff6d4),5,2,6);
            if(walking && replay!=null)
            {
                var end=p;
                for(int j=replay.Index;j>0 && j>replay.Index-24;j--)
                {
                    var prior=Read(replay.Frames[j-1],e.id);
                    if(prior==null) break;
                    var q=At(prior);
                    var span=p-q; span.y=0;
                    if(Vector3.Cross(delta,span).sqrMagnitude>.000001f || Vector3.Dot(delta,span)<0) break;
                    end=q;
                }
                if((p-end).sqrMagnitude>.18f) signals.Trail(p,p-end);
            }
        }

        void Structures(bool reset,bool duel)
        {
            int at=0;
            foreach(var e in visible.Values)
            {
                if(e.kind!=4 || e.activity=="hub" || e.activity=="frontline") continue;
                if(!reset && at<installed.Count)
                {
                    var old=installed[at];
                    reset=old.id!=e.id || old.activity!=e.activity || old.side!=e.side || old.x!=e.x || old.y!=e.y;
                }
                else reset=true;
                at++;
            }
            if(!reset && at==installed.Count) return;
            installed.Clear();works.data.Clear();contact.data.Clear();
            Decks=Stakes=0;
            foreach(var e in visible.Values)
            {
                if(e.kind!=4 || e.activity=="hub" || e.activity=="frontline") continue;
                bool duplicate=false;
                foreach(var other in installed)
                    if(other.x==e.x && other.y==e.y && other.activity==e.activity) {duplicate=true;break;}
                installed.Add(e);
                if(duplicate) continue;
                if(e.activity!=null && e.activity.StartsWith("BuiltBridge:",StringComparison.Ordinal))
                { if(Open(e.activity)) Decks++; else Stakes++; }
                Building(works.data,contact.data,e,duel,duel);
            }
            works.Flush();contact.Flush();
        }

        public void Sample(ObserverFrame f,ObserverFrame next,int perspective,float fraction,int version,Rect area,float zoom,
            ObserverPlayback replay,bool motion,bool playing,bool live,bool hold,int seekVersion)
        {
            bool duel=f.rulesVersion.Contains(RelayDuelDefinition.FeatureSet);
            bool reset=previous==null || source!=version || bounds!=area || side!=perspective;
            if(reset) Invalidate();
            bool jump=reset || seek!=seekVersion || previous.tick>f.tick;
            if(jump) signals.Reset();
            side=perspective;source=version;seek=seekVersion;bounds=area;
            bool rebuild=reset || previous.terrain!=f.terrain || previous.staticTerrainKnown!=f.staticTerrainKnown ||
                (!f.staticTerrainKnown && side>=0 && previous.visibleToMask!=f.visibleToMask);
            if(rebuild)
            {
                paint.SetFloat("_FullField",bounds.width*.5f+1.18f);
                TableLandscape.Build(terrain.data,f,bounds,side,Lean);
                scenery.Build(f,bounds,side,Lean,terrain.data,terrain.mesh,groundShade.mesh);
            }
            if(f!=previous) received=Time.realtimeSinceStartup;
            float ticks=f.tick+fraction;
            paint.SetFloat("_ReelTime",motion?ticks*.1f:0);
            visible.Clear();positions.Clear();
            foreach(var e in f.entities) if(f.Visible(e,side)) { visible.Add(e.id,e); positions.Add(e.id,At(e)); }
            if(rebuild || f!=previous) scenery.Clearings(visible,terrain.mesh,groundShade.mesh);
            retired.Clear();
            foreach(var pair in actors)
                if(!visible.TryGetValue(pair.Key,out var e) || e.kind!=pair.Value.role || e.side!=pair.Value.side)
                    retired.Add(pair.Key);
            foreach(int id in retired) { actors[id].Hide(); actors.Remove(id); }
            Lod(zoom<=1.5f || Lean && zoom<2.8f);
            Structures(reset,duel);
            detail.data.Clear();feet.data.Clear();
            Winner=Outcome(f);
            int hubs=0;
            Vector3 hub=Vector3.zero;
            foreach(var e in visible.Values)
            {
                var p=At(e);
                if(e.kind==3)
                {
                    detail.data.Box(p+V(0,.215f,0),V(.46f,.15f,.325f),C(0xf6d59e),0);
                    detail.data.Box(p+V(0,.228f,0),V(.09f,.165f,.334f),Team(e.side),2);
                }
                else if(e.activity=="frontline") Zone(detail.data,p,e.zoneWidth,e.zoneHeight,Progress(e),e.side,false);
                else if(e.activity=="hub") { hub+=p; hubs++; }
                else if(e.activity=="relay") detail.data.Oval(p+Vector3.up*2.65f,Vector3.one*((Low?.233f:.135f)+(motion?.02f*Mathf.Sin(ticks*.34f):0)),e.suppressed?Violet:Mint,6,3,6);
            }
            if(hubs>0)
            {
                float progress=duel && f.hubProgressBySide!=null && f.hubProgressBySide.Length>0?Mathf.Clamp01(f.hubProgressBySide[0]):0;
                Zone(detail.data,hub/hubs,2,2,Winner>=0?1:progress,Winner>=0?Winner:progress>0?0:-1,true);
            }
            if(Winner>=0)
            {
                var glow=Team(Winner);
                for(int k=0;k<4;k++)
                {
                    var dir=Rad(k*Mathf.PI/2);
                    var mid=V(bounds.center.x,.32f,bounds.center.y)+Rad((k+1)*Mathf.PI/2)*bounds.width*.5f;
                    detail.data.Beam(mid-dir*bounds.width*.5f,mid+dir*bounds.width*.5f,.256f,.062f,glow,6);
                }
            }
            signals.Draw(f,visible,positions,detail.data,ticks,motion,playing && !jump,Winner,side);
            foreach(var e in visible.Values) if(e.kind<=2) Pose(e,f,next,replay,fraction,live,hold,motion,ticks);
            detail.Flush();feet.Flush();
            previous=f;
        }

        static void Drop(UnityEngine.Object o)
        {
            if(Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }
        public void Dispose()
        {
            foreach(var a in pool) foreach(var rig in a.rigs) if(rig!=null) {Drop(rig.Skin);Drop(rig.Clip);}
            Drop(terrain.mesh);Drop(groundShade.mesh);Drop(works.mesh);Drop(contact.mesh);Drop(detail.mesh);Drop(feet.mesh);
            Drop(paint);Drop(shadow);Drop(wire);Drop(Root.gameObject);
        }
    }
}
