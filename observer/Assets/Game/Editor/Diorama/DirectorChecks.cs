using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using Shot=TuringSignalRelay.DirectorController.Shot;

namespace TuringSignalRelay.Editor
{
    public static class DirectorChecks
    {
        static string Folder=>Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts/p3"));
        static void Check(bool value,string what)
        {
            if(!value) throw new InvalidOperationException("P3: "+what);
        }

        public static void Run()
        {
            Directory.CreateDirectory(Folder);
            var take=DioramaTake.Load();
            CheckCuts(take);
            CheckControl();
            Film(take);
            Debug.Log("P3_DIRECTOR_CHECKS_PASSED");
        }

        static void CheckCuts(DioramaTake take)
        {
            var d=new DirectorController();
            float zoom=1;
            var pan=Vector2.zero;
            ObserverFrame At(int tick)=>take.frames.First(f=>f.tick==tick);
            void Sample(ObserverFrame f,float now,bool motion=false,int side=-1,bool following=false)
                =>d.Sample(f,side,1,0,now,true,motion,following,ref zoom,ref pan);
            void Reset() { d=new DirectorController(); d.Enable(true); }
            Check(!d.Enabled,"must opt in");
            Reset();
            Sample(At(1500),0);
            Check(d.Current==Shot.Wide,"a deck alone cannot trigger crossing");
            Sample(At(1528),3);
            Sample(At(1531),3.1f,true);
            Check(d.Current==Shot.Crossing && zoom==1,"real bridge crossing / ease-in");
            Sample(At(1535),3.45f,true);
            Check(zoom>1 && zoom<2.35f,"transition must interpolate");
            Sample(At(1538),3.8f);
            Check(zoom==2.35f,"disabled motion must hard cut");
            Sample(At(1595),9,true);
            Sample(At(1595),10,true);
            Check(d.Current==Shot.Wide && zoom==1 && pan==Vector2.zero,"idle return");
            Reset();Sample(At(1629),0);Sample(At(1630),3);
            Check(d.Current==Shot.Link,"disappearing edge");
            Sample(At(1669),6.9f);Sample(At(1670),7f);
            Check(d.Current==Shot.Link && zoom<=2.2f,"hold both ends through reconnection");
            Reset();Sample(At(1669),0);Sample(At(1670),3);
            Check(d.Current==Shot.Link,"visible restored edge");
            ObserverEntity Front(int id,int x,string status,int mask=3)=>new ObserverEntity {
                id=id,kind=4,x=x,y=48,side=0,activity="frontline",label=status,visibleToMask=mask };
            ObserverFrame Frame(int tick,params ObserverEntity[] entities)=>new ObserverFrame {
                tick=tick,rulesVersion="signal-relay-1.0/relay-frontline-v3",entities=entities };
            var west=Front(21,22,"红方 7.2/8秒");
            var east=Front(22,74,"蓝方 6.3/8秒");east.side=1;
            Reset();Sample(Frame(0,west,east),0);
            Check(d.Current==Shot.Wide,"opening orientation");
            Sample(Frame(30,west,east),3);
            Check(d.Current==Shot.Wings && zoom==1.15f && pan==Vector2.zero,"two wings");
            var prefix=Frame(72,west);
            Reset();Sample(prefix,0);var saved=pan;float scale=zoom;
            Check(d.Current==Shot.Front && scale>1,"frontline anticipation");
            Sample(Frame(80,Front(21,22,"红方已夺取")),1);
            Check(pan==saved && zoom==scale,"held shot");
            Reset();Sample(prefix,0);Check(pan==saved && zoom==scale,"identical prefix");
            Sample(Frame(80,Front(21,22,"中断")),1);
            Check(pan==saved && zoom==scale,"interruption must respect minimum hold");
            Sample(Frame(130,Front(21,22,"中断")),6);
            Sample(Frame(160,west),9);
            Check(d.Current==Shot.Wide,"regional cooldown");
            Sample(Frame(180,west),11);
            Check(d.Current==Shot.Front,"cooldown expiry");
            d.Interrupt(11);zoom=3.1f;
            Sample(Frame(220,west),18.99f);
            Check(!d.Taking && zoom==3.1f,"manual cooldown");
            Sample(Frame(221,west),19.1f,false,-1,true);
            Check(!d.Taking && zoom==3.1f,"follow must win");
            Sample(Frame(222,west),20);
            Check(d.Taking,"camera can resume");
            Sample(Frame(223,Front(21,22,"红方 7.8/8秒",2)),21,false,0);
            Check(d.Current==Shot.Wide && zoom==1 && pan==Vector2.zero,"hidden subject");
            var minimal=Frame(224,west);minimal.rulesVersion="observer-fixture";
            Sample(minimal,22);
            Check(d.Current==Shot.Wide,"reduced data");
            var q=new ObserverQuality();
            q.Select(true);
            Check(q.Low(1.49f,true) && !q.Low(1.5f,true) && !q.Low(1,false),"finals LOD");
            Check(ObserverWorld3D.TargetSize(new Vector2(7680,4320),true,true)==new Vector2Int(3840,2160),"4K ceiling");
            for(int i=0;i<200;i++) q.Measure(.1f,false);
            Check(q.Step==0,"paused downgrade");
            for(int step=1;step<=3;step++)
            {
                for(int i=0;i<40;i++) q.Measure(.1f,true);
                Check(q.Step==step && q.Scale<1 && q.Soft==(step<2) && q.Low(4,true)==(step==3),"quality ladder");
            }
            Debug.Log("P3_CUTS_OK opening crossing link front wings visibility idle cooldown reduced-motion fallback");
        }

        static void CheckControl()
        {
            var root=new GameObject("P3 manual input");
            try
            {
                var c=root.AddComponent<ObserverController>();c.enabled=false;c.LoadDemo();
                root.AddComponent<ObserverHud>().Initialize(c);
                ObserverInteractionChecks.Render(root);
                var maps=root.GetComponentsInChildren<ObserverMap>();
                var main=maps.First(m=>!m.Mini);
                var mini=maps.First(m=>m.Mini);
                var e=new PointerEventData(root.GetComponentInChildren<EventSystem>()) {
                    delta=new Vector2(6,3),scrollDelta=Vector2.up,position=new Vector2(300,250) };
                int tick=c.Frame.tick;float speed=c.Playback.Speed;
                foreach(var name in new[]{"drag","wheel","select","minimap"})
                {
                    var d=main.Director;
                    d.Enable(true);
                    float z=1;var p=Vector2.zero;
                    d.Sample(c.Frame,-1,1,0,Time.realtimeSinceStartup+20,true,true,false,ref z,ref p);
                    Check(d.Taking,"director was not active");
                    var clock=System.Diagnostics.Stopwatch.StartNew();
                    if(name=="drag") main.OnDrag(e);
                    if(name=="wheel") main.OnScroll(e);
                    if(name=="select") main.OnPointerClick(e);
                    if(name=="minimap") mini.OnPointerClick(e);
                    clock.Stop();
                    Check(!d.Taking && c.Frame.tick==tick && c.Playback.Speed==speed,"input failed "+name);
                    Debug.Log("P3_TAKEOVER "+name+" synchronous_ms="+clock.Elapsed.TotalMilliseconds.ToString("F4"));
                }
            }
            finally {UnityEngine.Object.DestroyImmediate(root);}
        }

        static void Film(DioramaTake take)
        {
            var root=new GameObject("4K optical checks");
            var view=root.AddComponent<ObserverWorld3D>();
            try
            {
                view.Initialize();
                var camera=root.GetComponentInChildren<Camera>();
                var size=new Vector2(3840,2160);
                int version=1;
                var metrics=new System.Text.StringBuilder("file,tick,zoom,width,height,msaa,ortho,lod,aniso\n");
                void Photo(ObserverFrame f,float scale,string name)
                {
                    view.SetViewport(size,size);
                    view.DrawField(f,null,-1,0,version,scale,null,true,false,false,false,0);
                    view.SetCamera(scale,scale==1?Vector2.zero:new Vector2(41,31.5f)-view.BoardCenter);
                    view.RenderCamera();
                    var rt=view.Image;
                    var atlas=Resources.Load<Texture2D>("Relay3D_Diorama/Workshop");
                    if(view.Quality.Finals) Check(!view.Field.Low && rt.width==3840 && rt.height==2160 && atlas.anisoLevel==16,"4K LOD0 / filtering");
                    Observer3DChecks.Save(rt,Path.Combine(Folder,name+".png"));
                    metrics.AppendLine(FormattableString.Invariant($"{name},{f.tick},{scale},{rt.width},{rt.height},{rt.antiAliasing},{camera.orthographicSize},{(view.Field.Low?1:0)},{atlas.anisoLevel}"));
                }
                var hero=take.frames.First(f=>f.tick==1595);
                foreach(bool finals in new[]{false,true})
                {
                    view.Quality.Select(finals);
                    float start=0;
                    foreach(float zoom in new[]{1f,2f,2.8f,4f})
                    {
                        Photo(hero,zoom,(finals?"finals-":"ordinary-")+zoom.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture)+"x");
                        if(zoom==1) start=camera.orthographicSize;
                        Check(Mathf.Abs(camera.orthographicSize*zoom-start)<.001f,"non-optical magnification");
                    }
                }
                foreach(string name in new[]{"attack","defense"})
                {
                    version++;
                    var rec=JsonUtility.FromJson<RelayRecording>(File.ReadAllText(Path.Combine(Folder,"../p2",name+".replay.json")));
                    var builder=new ObserverSnapshotBuilder(rec.config,rec.map);
                    var director=new DirectorController();director.Enable(true);
                    float z=1;var p=Vector2.zero;bool sawHub=false,finished=false;
                    foreach(var engine in RelayReplay.VerifiedSteps(rec))
                    {
                        var f=builder.Create(engine.GetSnapshot());
                        director.Sample(f,-1,version,0,f.tick*.1f,!engine.Completed,true,false,ref z,ref p);
                        sawHub|=director.Current==Shot.Hub;
                        if(f.tick==0 || engine.Completed) Photo(f,1,name+(f.tick==0?"-island":"-end"));
                        if(!engine.Completed) Check(director.Current!=Shot.Finish,"spoiler");
                        else finished=director.Current==Shot.Finish && TableField.Outcome(f)==(name=="attack"?0:1);
                    }
                    Check(sawHub && finished,name+" hub and official finish");
                    Debug.Log("P3_DUEL_OK "+name);
                }
                File.WriteAllText(Path.Combine(Folder,"optics.csv"),metrics.ToString());
            }
            finally {UnityEngine.Object.DestroyImmediate(root);}
        }
    }
}
