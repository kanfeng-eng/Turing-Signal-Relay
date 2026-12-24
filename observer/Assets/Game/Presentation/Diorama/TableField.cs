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
            public readonly MeshRenderer renderer;
            public Batch(Transform parent,string name,Material paint)
            {
                var go=data.Bake(parent,name,paint);
                renderer=go.GetComponent<MeshRenderer>();
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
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
            public Vector3 from,position,trail,action,prior;
            public float fromHeading;
            public Signalman.Footfall left,right;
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
        public float FigureScale {get;private set;}
        public float FacilityScale {get;private set;}
        public float AccentScale {get;private set;}
        float baseRadius;
        readonly MaterialPropertyBlock facilityOptions=new MaterialPropertyBlock();
        void ScaleForView(float zoom)
        {
            float far=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(1,2.8f,zoom));
            FigureScale=1.05f+.55f*far;
            float facilityScale=1+.28f*far;
            AccentScale=1+.30f*far;
            baseRadius=Mathf.Lerp(.574f,1.033f,far)*AccentScale;
            if(FacilityScale==facilityScale) return;
            FacilityScale=facilityScale;
            // Non-facility meshes can alias missing TEXCOORD1 to UV0. Never displace them.
            facilityOptions.SetFloat("_FacilityBoost",FacilityScale-1);
            works.renderer.SetPropertyBlock(facilityOptions);
            contact.renderer.SetPropertyBlock(facilityOptions);
        }
        public int Winner {get;private set;}
        public int Count=>actors.Count;
        public int Allocated=>pool.Count;
        public int Decks {get;private set;}
        public int Stakes {get;private set;}
        public bool Visible(int id)=>visible.ContainsKey(id);
        public Vector3 Position(ObserverEntity e)=>positions.TryGetValue(e.id,out var p)?p:At(e);
        public Signalman Figure(int id)=>actors[id].rigs[Low?1:0];
        public bool Lean=>Application.platform==RuntimePlatform.WebGLPlayer;
        ObserverQuality quality;
        int normalAniso;
        bool finals;
        internal void ApplyQuality(ObserverQuality value)
        {
            quality=value;
            if(finals!=value.Finals)
            {
                finals=value.Finals;
                paint.mainTexture.anisoLevel=finals?16:normalAniso;
            }
            if(contact.renderer.enabled!=value.Soft)
                contact.renderer.enabled=groundShade.renderer.enabled=feet.renderer.enabled=value.Soft;
        }

        public TableField(Transform parent)
        {
            Root=new GameObject("Walnut field").transform;
            Root.gameObject.layer=31;
            Root.SetParent(parent,false);
            paint=new Material(Resources.Load<Shader>("Relay3D_Diorama/Enamel"));
            paint.mainTexture=Resources.Load<Texture2D>("Relay3D_Diorama/Workshop");
            normalAniso=paint.mainTexture.anisoLevel;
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
            a.left=a.right=default;
            a.fromHeading=a.heading; a.trail=a.action=a.prior=Vector3.zero;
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

        internal static float DeckHeight(ObserverFrame f,Vector3 p)
        {
            // Short ramps remove the vertical pop at the edge of the bridge deck.
            int x=Mathf.FloorToInt(p.x),z=Mathf.FloorToInt(p.z);
            if(x>=0 && x<f.width && z>=0 && z<f.height)
            {
                int dx=p.x<x+.5f?-1:1,dz=p.z<z+.5f?-1:1;
                bool Wet(int col,int row)=>col>=0 && col<f.width && row>=0 && row<f.height &&
                    f.terrain[row*f.width+col]==(int)TerrainKind.River;
                float edge=Wet(x,z)?Mathf.Max(Mathf.Abs(p.x-x-.5f),Mathf.Abs(p.z-z-.5f)):Wet(x+dx,z)?Mathf.Abs(p.x-x-.5f-dx):
                    Wet(x,z+dz)?Mathf.Abs(p.z-z-.5f-dz):1;
                return .067f+.101f*Mathf.SmoothStep(1,0,Mathf.InverseLerp(.48f,.78f,edge));
            }
            return .067f;
        }

        static float Turn(float yaw,Vector3 direction,float ticks)
        {
            if(direction.sqrMagnitude<.0000001f || ticks<=0) return yaw;
            var from=Quaternion.Euler(0,yaw,0);
            var to=Quaternion.LookRotation(direction);
            float angle=Quaternion.Angle(from,to);
            return Quaternion.Slerp(from,to,angle<.001f?1:Mathf.Min(1,45/angle)*ticks).eulerAngles.y;
        }
        static void Contacts(Actor a,Vector3 p,Vector3 delta,
            ref Signalman.Footfall left,ref Signalman.Footfall right,float range=1)
        {
            float length=delta.magnitude;
            if(length==0 || range<=0) return;
            float half=Signalman.Stride(a.role)*1.05f*.5f;
            float distance=a.distance;
            if(!a.walking)
            {
                // Start the supporting leg at the actual idle/work pose, not an old stride from before the stop.
                var rest=new Signalman.Footfall{center=p,yaw=a.heading,planted=true,rest=true,work=Mathf.SmoothStep(0,1,Blend(a.prior,a.action,Vector3.right,0).y/.39f)};
                bool leftDown=(Mathf.FloorToInt(distance/half)&1)==0;
                left=leftDown?rest:default;
                right=leftDown?default:rest;
            }
            int step=Mathf.FloorToInt((distance+length*range)/half);
            if(step==Mathf.FloorToInt(distance/half)) return;
            float t=Mathf.Clamp01((step*half-distance)/length);
            var heel=new Signalman.Footfall{center=p+delta*t,yaw=Turn(a.heading,delta,t),planted=true};
            if(step%2==0) left=heel; else right=heel;
        }
        static Vector3 Action(ObserverEntity e,bool moving)=>e.suppressed?Vector3.forward:
            moving?Vector3.right:Work(e.activity)?Vector3.up:Vector3.zero;

        // A 160 ms smooth transition over the last two tick boundaries, independent of render cadence.
        static Vector3 Blend(Vector3 older,Vector3 prior,Vector3 now,float t)
        {
            float enter=Mathf.SmoothStep(0,1,t/1.6f);
            float leave=Mathf.SmoothStep(0,1,(1+t)/1.6f);
            return older*(1-leave)+prior*(leave-enter)+now*enter;
        }

        void Pose(ObserverEntity e,ObserverFrame f,ObserverFrame next,ObserverPlayback replay,float fraction,bool live,bool hold,bool motion,float ticks)
        {
            if(!actors.TryGetValue(e.id,out var a)) a=Rent(e);
            int index=Low?1:0;
            var rig=a.rigs[index];
            if(rig==null)
            {
                rig=a.rigs[index]=new Signalman(Root,paint,Low,e.kind,e.side,true);
            }
            rig.Root.localScale=Vector3.one*FigureScale;
            if(!rig.Root.gameObject.activeSelf) rig.Root.gameObject.SetActive(true);
            Vector3 p=At(e),delta=Vector3.zero;
            var following=Read(next,e.id);
            if(ObserverMotion.Connected(f,e,next,following,side)) delta=At(following)-p;
            bool moving=delta.sqrMagnitude>.0000001f;
            Vector3 weights=Action(e,moving);
            float travel=a.distance,yaw=a.heading;
            Signalman.Footfall left=default,right=default;
            if(replay!=null)
            {
                int i=replay.Index;
                // Integrate only integer samples, replaying the same prefix after a rewind.
                if(a.at>i) a.at=-1;
                for(int j=a.at+1;j<=i;j++)
                {
                    var frame=replay.Frames[j];
                    var before=j>0?replay.Frames[j-1]:null;
                    var sample=Read(frame,e.id);
                    var prior=Read(before,e.id);
                    if(!ObserverMotion.Connected(before,prior,frame,sample,side))
                    {
                        a.distance=0; a.heading=e.side==1?211:31; a.walking=false;
                        a.left=a.right=default;
                        a.prior=a.action=sample==null?Vector3.zero:Action(sample,false);
                        continue;
                    }
                    var stride=At(sample)-At(prior);
                    Contacts(a,At(prior),stride,ref a.left,ref a.right);
                    a.distance+=stride.magnitude;
                    a.heading=Turn(a.heading,stride,1);
                    a.walking=stride.sqrMagnitude>.0000001f;
                    a.prior=a.action;
                    a.action=Action(prior,a.walking);
                }
                a.at=i;
                weights=Blend(a.prior,a.action,weights,fraction);
                float t=fraction;
                if(moving)
                {
                    var after=i+2<replay.Frames.Count?replay.Frames[i+2]:null;
                    var later=Read(after,e.id);
                    bool stopping=ObserverMotion.Connected(next,following,after,later,side) &&
                        later.x==following.x && later.y==following.y;
                    // Hermite: zero velocity at rest, unit derivative at consecutive moving samples.
                    if(!a.walking) t-=fraction*(1-fraction)*(1-fraction);
                    if(stopping) t+=fraction*fraction*(1-fraction);
                }
                left=a.left; right=a.right;
                Contacts(a,p,delta,ref left,ref right,t);
                p+=delta*t;
                travel=a.distance+delta.magnitude*t;
                yaw=Turn(a.heading,delta,fraction);
            }
            else if(live || hold)
            {
                if(previous!=f)
                {
                    bool safe=ObserverMotion.Connected(previous,Read(previous,e.id),f,e,side);
                    a.from=safe?a.position:p;
                    a.fromHeading=a.heading;
                    if(!safe) {a.distance=0; a.action=weights;}
                    a.prior=a.action;
                }
                float elapsed=Time.realtimeSinceStartup-received;
                float t=Mathf.Clamp01(elapsed/.35f);
                delta=p-a.from;
                if(!hold)
                {
                    p=Vector3.Lerp(a.from,p,t);
                    a.distance+=Vector3.Distance(p,a.position);
                    a.heading=Turn(a.fromHeading,delta,Mathf.Min(1,elapsed*10));
                    a.walking=delta.sqrMagnitude>.0000001f && t<1;
                    a.action=Vector3.Lerp(a.prior,Action(e,a.walking),Mathf.SmoothStep(0,1,elapsed/.16f));
                }
                else p=a.position;
                weights=a.action; moving=a.walking; travel=a.distance; yaw=a.heading;
            }
            else p+=delta*fraction;
            a.position=p;
            p.y=DeckHeight(f,p);
            positions[e.id]=p;
            rig.Sample(ticks,p,yaw,travel/1.05f,moving,weights.y>0?.5f:-1,weights.z,motion,weights.y,weights.x,1.05f/FigureScale,left,right,f);
            var basePoint=p-Vector3.up*.054f;
            feet.data.Shadow(basePoint,.856f*AccentScale,.613f*AccentScale,.65f);
            feet.data.Shadow(basePoint+V(.174f,0,-.121f),AccentScale,.75f*AccentScale,.28f);
            Color team=Team(e.side);
            float r=baseRadius;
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
            a.trail=Vector3.zero;
            if(moving && replay!=null && replay.Playing)
            {
                var end=p;
                for(int j=replay.Index;j>0 && j>replay.Index-24;j--)
                {
                    var prior=Read(replay.Frames[j-1],e.id);
                    var current=replay.Frames[j];
                    if(!ObserverMotion.Connected(replay.Frames[j-1],prior,current,Read(current,e.id),side)) break;
                    var q=At(prior);
                    var span=p-q; span.y=0;
                    if(Vector3.Cross(delta,span).sqrMagnitude>.000001f || Vector3.Dot(delta,span)<0) break;
                    end=q;
                }
                if((p-end).sqrMagnitude>.18f) a.trail=p-end;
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
                int start=works.data.VertexCount,shadeStart=contact.data.VertexCount;
                Building(works.data,contact.data,e,duel,duel);
                string kind=e.activity;
                if(kind=="relay" || kind=="headquarters" || kind=="depot" || kind=="central-depot" ||
                   (Crossing(kind) && !kind.StartsWith("Ferry:",StringComparison.Ordinal)))
                {
                    works.data.MarkFacility(start,At(e));
                    contact.data.MarkFacility(shadeStart,At(e));
                }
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
            ScaleForView(zoom);
            Lod(quality.Low(zoom,Lean));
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
                else if(e.activity=="relay") detail.data.Oval(p+Vector3.up*(2.65f*FacilityScale),Vector3.one*FacilityScale*((Low?.233f:.135f)+(motion?.02f*Mathf.Sin(ticks*.34f):0)),e.suppressed?Violet:Mint,6,3,6);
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
            foreach(var e in visible.Values) if(e.kind<=2) Pose(e,f,next,replay,fraction,live,hold,motion,ticks);
            signals.Draw(f,visible,positions,detail.data,ticks,motion,playing && !jump,Winner,side,AccentScale,FacilityScale);
            if(playing && !jump && replay!=null)
                foreach(var pair in actors)
                    if(pair.Value.trail!=Vector3.zero) signals.Trail(positions[pair.Key],pair.Value.trail);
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
            if(finals) paint.mainTexture.anisoLevel=normalAniso;
            Drop(terrain.mesh);Drop(groundShade.mesh);Drop(works.mesh);Drop(contact.mesh);Drop(detail.mesh);Drop(feet.mesh);
            Drop(paint);Drop(shadow);Drop(wire);Drop(Root.gameObject);
        }
    }
}
