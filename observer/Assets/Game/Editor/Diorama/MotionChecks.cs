using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using static TuringSignalRelay.FieldWorks;

namespace TuringSignalRelay.Editor
{
    public static class MotionChecks
    {
        [Serializable] sealed class Slim
        {
            public string type="tsr-view-replay-v1";
            public int ownSide=0;
            public string[] terrain;
            public Row[] frames;
        }
        [Serializable] sealed class Row
        {
            public int tick;
            public int[] scores;
            public ObserverEntity[] models;
        }
        static void Check(bool ok,string message)
        {
            if(!ok) throw new InvalidOperationException(message);
        }
        static ObserverEntity Unit(ObserverPlayback pb,int tick,int id)=>TableField.Lookup(pb.Frames[tick],id);
        static Vector3 Point(ObserverPlayback pb,int tick,int id)=>At(Unit(pb,tick,id));

        static void Boundaries(Slim slim)
        {
            var a=new ObserverEntity{id=3,side=0,kind=0,x=20,y=20,activity="move",visibleToMask=1};
            var b=new ObserverEntity{id=3,side=0,kind=0,x=21,y=20,activity="move",visibleToMask=1};
            var before=new ObserverFrame{tick=0,terrain=new int[9216],entities=new[]{a}};
            var after=new ObserverFrame{tick=10,terrain=before.terrain,entities=new[]{b}};
            bool Valid()=>ObserverMotion.Connected(before,a,after,b,0);
            Check(Valid(),"Ordinary road segment rejected");
            b.visibleToMask=2; Check(!Valid(),"Fog"); b.visibleToMask=1;
            b.kind=1; Check(!Valid(),"Reused identity"); b.kind=0;
            b.x=23; Check(!Valid(),"Overspeed"); b.x=21;
            before.terrain[20*96+21]=2;
            Check(!Valid(),"Unconfirmed river crossing");
            var test=new Slim {terrain=slim.terrain,frames=new[]{
                new Row{tick=0,scores=new[]{0,0},models=new[]{a}},
                new Row{tick=10,scores=new[]{2,0},models=Array.Empty<ObserverEntity>()},
                new Row{tick=20,scores=new[]{4,0},models=new[]{b}},
                new Row{tick=30,scores=new[]{6,0},models=new[]{new ObserverEntity{id=3,kind=0,x=63,y=48}}}
            }};
            var pb=new ObserverPlayback();
            pb.Load(JsonUtility.ToJson(test));
            Check(Unit(pb,9,3).x==20 && Unit(pb,10,3)==null && Unit(pb,19,3)==null && Unit(pb,20,3).x==21 &&
                Unit(pb,29,3).x==21 && Unit(pb,30,3).x==63 && pb.Frames[29].scoreHalfPoints[0]==4,"Gap/teleport leaked");
            Debug.Log("MOTION_GUARDS_OK fog identity speed river reappearance teleport score");
        }

        public static void Run()
        {
            string folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts/motion"));
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,"../p2/regular.replay.json");
            if(!File.Exists(file)) FieldRecordings.Generate();
            var full=new ObserverPlayback();
            full.Load(File.ReadAllText(file));
            var slim=new Slim {
                terrain=Enumerable.Range(0,96).Select(y=>string.Concat(full.Current.terrain.Skip(y*96).Take(96))).ToArray(),
                frames=full.Frames.Where(f=>f.tick%10==0).Select(f=>new Row{tick=f.tick,scores=f.scoreHalfPoints,
                    models=f.entities.Where(e=>e.kind<3 && e.side>=0).ToArray()}).ToArray()
            };
            Boundaries(slim);
            string json=JsonUtility.ToJson(slim);
            File.WriteAllText(Path.Combine(folder,"sampled.json"),json);
            var sparse=new ObserverPlayback();
            sparse.Load(json);
            Check(sparse.Frames.Count==full.Frames.Count,"Duration");
            foreach(var row in slim.frames)
                foreach(var e in row.models)
                    Check(Point(sparse,row.tick,e.id).Equals(At(e)),"Sample was changed");
            var root=new GameObject("Render motion checks");
            var view=root.AddComponent<ObserverWorld3D>();
            var csv=new StringBuilder("source,window,id,index,displayTick,x,z,step,yaw,turn,stanceDrift,oldStep,walkDistance\n");
            try
            {
                view.Initialize();
                var pixels=new Vector2(800,480);
                view.SetViewport(pixels,pixels);
                var camera=root.GetComponentInChildren<Camera>();
                int version=0;
                void Draw(ObserverPlayback pb,float zoom=4)
                {
                    view.DrawField(pb.Current,pb.Frames[pb.Index+1],-1,pb.Fraction,version,zoom,pb,true,pb.Playing,false,false,pb.SeekVersion);
                }
                void Sequence(ObserverPlayback pb,int id,int tick,string name)
                {
                    string source=pb==full?"full":"sparse";
                    string dir=Path.Combine(folder,source,name);
                    Directory.CreateDirectory(dir);
                    pb.Seek(tick-1);pb.Speed=1;pb.Playing=true;
                    Vector3 center=Point(pb,tick,id),prev=default,l=default,r=default,old=default;
                    float yaw=0,total=0,maxTurn=0,maxSlip=0,minStep=1,maxStep=0;
                    for(int n=0;n<=12;n++)
                    {
                        if(n>0) pb.Advance(1.0/60);
                        Draw(pb);
                        var rig=view.Field.Figure(id).Root;
                        Vector3 p=rig.localPosition,left=rig.Find("Left boot").position,right=rig.Find("Right boot").position;
                        Check(p.Equals(view.Field.Position(Unit(pb,pb.Index,id))),"Different display anchors");
                        float angle=rig.localEulerAngles.y;
                        int stride=pb==full?1:10,i=pb.Index;
                        var prior=Vector3.Lerp(Point(pb,i/stride*stride,id),Point(pb,(i+1)/stride*stride,id),pb.Fraction);
                        p.y=0;
                        float step=n==0?0:Vector3.Distance(p,prev);
                        float turn=n==0?0:Mathf.Abs(Mathf.DeltaAngle(yaw,angle));
                        float slip=n==0?0:Mathf.Min(Vector3.Distance(left,l),Vector3.Distance(right,r));
                        float oldStep=n==0?0:Vector3.Distance(prior,old);
                        total+=step;maxTurn=Mathf.Max(maxTurn,turn);maxSlip=Mathf.Max(maxSlip,slip);
                        if(n>0) minStep=Mathf.Min(minStep,step);
                        maxStep=Mathf.Max(maxStep,step);
                        csv.AppendLine(FormattableString.Invariant($"{source},{name},{id},{n},{pb.Index+pb.Fraction:F6},{p.x:F7},{p.z:F7},{step:F7},{angle:F5},{turn:F5},{slip:F7},{oldStep:F7},{total:F7}"));
                        prev=p;l=left;r=right;old=prior;yaw=angle;
                        view.SetCamera(4,new Vector2(center.x,center.z)-view.BoardCenter);
                        // Inspection camera only. The production board camera never changes for these crops.
                        camera.transform.localRotation=Quaternion.Euler(26,28,0);
                        camera.transform.localPosition=center+Vector3.up*.84f-camera.transform.localRotation*Vector3.forward*65;
                        camera.orthographicSize=1.68f;
                        view.RenderCamera();
                        Observer3DChecks.Save(view.Image,Path.Combine(dir,n.ToString("D2")+".png"));
                    }
                    Debug.Log($"MOTION_WINDOW {source} {name} id={id} tick={tick} min={minStep} max={maxStep} turn={maxTurn} slip={maxSlip}");
                    Check(maxTurn<7.6f && maxStep<.027f && total>0,"Render discontinuity");
                    Check(maxSlip<.002f,"Support foot slipped");
                    if(name=="straight") Check(minStep>.0001f,"Stride");
                    if(name=="turn") Check(minStep>.0001f && maxTurn>1,"Turn");
                }
                // Choose the same real actor and timestamp in both streams, away from the spawn stack.
                foreach(string name in new[]{"straight","turn","start","stop"})
                {
                    bool Found(ObserverPlayback pb,int i,int id)
                    {
                        Vector3 Delta(int j)=>Point(pb,j+1,id)-Point(pb,j,id);
                        var a=Delta(i-1);var b=Delta(i);
                        if(name=="start") return a==Vector3.zero && b.magnitude>.02f;
                        if(name=="stop") return b==Vector3.zero && a.magnitude>.02f;
                        if(a.magnitude<.02f || b.magnitude<.02f) return false;
                        if(name=="turn") return Vector3.Angle(a,b)>40;
                        for(int j=i-6;j<=i+2;j++) if((Delta(j)-a).magnitude>.0001f) return false;
                        return true;
                    }
                    bool found=false;
                    for(int i=100;i<full.Frames.Count-11 && !found;i+=10)
                        foreach(int id in new[]{0,3,5,1,2,4,6})
                        {
                            if(!Found(sparse,i,id)) continue;
                            // An onset or stop between samples is only localizable to that ten-tick span.
                            int earliest=name=="stop"?i-9:i;
                            int count=name=="start" || name=="stop"?10:1;
                            int dense=Enumerable.Range(earliest,count).FirstOrDefault(j=>Found(full,j,id));
                            if(dense==0) continue;
                            var point=Point(full,i,id);
                            if(full.Frames[i].entities.Any(e=>e.id!=id && e.kind<3 && (At(e)-point).sqrMagnitude<2)) continue;
                            version++;Sequence(full,id,dense,name);
                            version++;Sequence(sparse,id,i,name);
                            found=true;break;
                        }
                    Check(found,"Missing real window "+name);
                }
                File.WriteAllText(Path.Combine(folder,"frames.csv"),csv.ToString());
                foreach(var pb in new[]{full,sparse})
                {
                    version++;
                    foreach(float zoom in new[]{1f,2f,4f})
                    {
                        int i=Enumerable.Range(30,600).First(t=>(Point(pb,t+1,0)-Point(pb,t,0)).magnitude>.02f);
                        pb.Seek(i);pb.Speed=1;pb.Playing=true;pb.Advance(.02);Draw(pb,zoom);
                        var joints=view.Field.Figure(0).Root.GetComponentsInChildren<Transform>();
                        var pose=joints.Select(b=>b.localToWorldMatrix).ToArray();
                        bool Same()=>joints.Select((b,k)=>b.localToWorldMatrix.Equals(pose[k])).All(x=>x);
                        pb.Playing=false;pb.Advance(5);Draw(pb,zoom);Check(Same(),"Pause drift");
                        pb.Step();Draw(pb,zoom);Check(pb.Index==i+1 && pb.Fraction==0 && !pb.Playing,"Step");
                        pb.Seek(i-1);pb.Speed=3;pb.Playing=true;pb.Advance(.04);Draw(pb,zoom);Check(Same(),"3x seek drift");
                        pb.Seek(0);Draw(pb,zoom);pb.Seek(i);pb.Speed=1;pb.Advance(.02);Draw(pb,zoom);Check(Same(),"Rewind drift");
                        if(zoom==4)
                        {
                            pb.Load(pb==full?File.ReadAllText(file):json);
                            version++;pb.Seek(i);pb.Playing=true;pb.Advance(.02);Draw(pb,zoom);
                            Check(view.Field.Figure(0).Root.GetComponentsInChildren<Transform>().Select((b,k)=>b.localToWorldMatrix.Equals(pose[k])).All(x=>x),"Reload drift");
                        }
                    }
                }
                Debug.Log("MOTION_CHECKS_PASSED dense+sparse 1x/2x/4x pause step seek 3x reload");
            }
            finally {UnityEngine.Object.DestroyImmediate(root);}
        }
    }
}
