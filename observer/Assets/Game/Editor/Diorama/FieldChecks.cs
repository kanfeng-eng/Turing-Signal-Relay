using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static TuringSignalRelay.BenchMesh;
using static TuringSignalRelay.Editor.Observer3DChecks;

namespace TuringSignalRelay.Editor
{
    public static class FieldChecks
    {
        static string Folder=>Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts/p2"));
        static void Check(bool condition,string message)
        {
            if(!condition) throw new InvalidOperationException(message);
        }

        [MenuItem("Turing Signal Relay/Diorama/Full board checks")]
        public static void Run()
        {
            Directory.CreateDirectory(Folder);
            if(!File.Exists(Path.Combine(Folder,"regular.replay.json"))) FieldRecordings.Generate();
            var holder=new GameObject("Full field checks");
            var view=holder.AddComponent<ObserverWorld3D>();
            try
            {
                view.Initialize();
                var pixels=new Vector2(2560,1440);
                view.SetViewport(pixels,pixels);
                var camera=holder.GetComponentInChildren<Camera>();
                int version=0;
                string PathFor(string file)=>Path.Combine(Folder,file+".png");
                void Shot(ObserverFrame f,string name,float scale=1,float x=48,float y=48,int side=-1,bool run=false)
                {
                    view.DrawField(f,null,side,0,version,scale,null,true,run,false,false,0);
                    view.SetCamera(scale,new Vector2(x,y)-view.BoardCenter);
                    view.RenderCamera();
                    if(name!=null) Save(view.Image,PathFor(name));
                }
                void Detail(ObserverFrame f,string name,float x,float y,float size)
                {
                    Shot(f,null,4,x,y);
                    var rotation=camera.transform.localRotation;
                    var position=camera.transform.localPosition;
                    float ortho=camera.orthographicSize;
                    camera.transform.localRotation=Quaternion.Euler(32,24,0);
                    camera.transform.localPosition=V(x,.49f,y)+camera.transform.localRotation*Vector3.back*130;
                    camera.orthographicSize=size;
                    view.RenderCamera();
                    Save(view.Image,PathFor(name));
                    camera.transform.localRotation=rotation;
                    camera.transform.localPosition=position;
                    camera.orthographicSize=ortho;
                }
                var trace=new System.Text.StringBuilder("scene,tick,hash,progress,winner,links,visible_units\n");
                ObserverFrame overview=null;
                foreach(string name in new[]{"regular","attack","defense"})
                {
                    var rec=JsonUtility.FromJson<RelayRecording>(File.ReadAllText(Path.Combine(Folder,name+".replay.json")));
                    var builder=new ObserverSnapshotBuilder(rec.config,rec.map);
                    version++;
                    int checks=0;
                    foreach(var engine in RelayReplay.VerifiedSteps(rec))
                    {
                        int tick=engine.Tick;
                        bool regular=name=="regular";
                        bool capture=regular?(tick==0 || tick==1800 || tick==4500 || tick==7200 || tick==9000):
                            (tick==0 || tick==255 || engine.Completed);
                        if(regular && !capture && tick!=2400 && (tick<1800 || tick>2033)) continue;
                        var hash=engine.StateHash();
                        var state=engine.GetSnapshot();
                        var f=builder.Create(state);
                        var zone=f.entities.FirstOrDefault(e=>e.activity=="frontline");
                        if(regular && tick>=1800 && tick<=2033)
                        {
                            Check(zone!=null && Mathf.Abs(TableField.Progress(zone)-state.frontline[0].heldTicks/80f)<.0001f,"Frontline progress mismatch: "+tick);
                            checks++;
                        }
                        if(!regular)
                        {
                            Check(TableField.Outcome(f)==state.duel.winnerSide && Mathf.Abs(f.hubProgressBySide[0]-state.duel.heldTicks/100f)<.0001f,"Duel outcome or charge changed: "+tick);
                            checks++;
                        }
                        if(capture)
                        {
                            Shot(f,name+"-"+tick);
                            Check(view.Field.Count==14 && view.Field.Low,"Roster or distance LOD failed");
                            CheckGround(f,view.Field,camera,-1);
                            Check(view.Field.Winner==(regular?-1:state.duel.winnerSide),"Premature result");
                            if(!regular) Check(camera.orthographicSize<24,"Island framing too loose");
                            if(regular && tick==1800)
                            {
                                overview=f;
                                Check(Mathf.Abs(view.Field.FigureScale-1.6f)<.0001f && Mathf.Abs(view.Field.FacilityScale-1.28f)<.0001f && Mathf.Abs(view.Field.AccentScale-1.3f)<.0001f,"Far scale");
                                Shot(f,"regular-1800-red",1,48,48,0);
                                CheckGround(f,view.Field,camera,0);
                                Check(f.entities.All(e=>view.Field.Visible(e.id)==f.Visible(e,0)),"Side mask mismatch");
                                Check(view.Field.signals.History==f.links.Count(l=>view.Field.Visible(l.from)&&view.Field.Visible(l.to)),"Hidden wire");
                                Shot(f,"regular-1800-blue",1,48,48,1);
                                CheckGround(f,view.Field,camera,1);
                                Check(f.entities.All(e=>view.Field.Visible(e.id)==f.Visible(e,1)),"Blue mask mismatch");
                                Shot(f,"regular-1800-4x",4,44,45);
                                Check(!view.Field.Low,"Near LOD missing");
                                Check(view.Field.FigureScale==1.05f && view.Field.FacilityScale==1 && view.Field.AccentScale==1,"Near scale");
                                Shot(f,"regular-1800-2x",2,48,48);
                                view.UpdateScene(f,null,-1,0,version,false,false);
                                view.SetCamera(1,Vector2.zero);view.RenderCamera();
                                Save(view.Image,PathFor("old-1800"));
                                Shot(f,null);
                                Check(view.Field.Count==14 && view.Field.Allocated==14,"Pool grew on a side or style switch");
                                var table=view.Field.Root.Find("Inlaid table").GetComponent<Renderer>().sharedMaterial;
                                var updates=view.Field.scenery.Updates;
                                var frozen=table.GetFloat("_ReelTime");
                                Shot(f,null);
                                Check(table.GetFloat("_ReelTime")==frozen && updates==view.Field.scenery.Updates,"Pause changed ground");
                                view.DrawField(f,null,-1,.5f,version,1,null,false,true,false,false,0);
                                Check(table.GetFloat("_ReelTime")==0,"Motion off advanced the environment");
                                Shot(f,null);
                                Check(table.GetFloat("_ReelTime")==frozen,"Seek changed the visual phase");
                                Debug.Log("P25_CLOCK_OK time="+frozen+" off=0");
                                Detail(f,"chain",20.5f,30.5f,1.88f);
                                Detail(f,"ferry-closed",75.5f,30.5f,1.62f);
                                Detail(f,"tower",40.5f,40.5f,2.44f);
                                Detail(f,"headquarters",8.5f,8.5f,2.85f);
                                Detail(f,"depot",32.5f,24.5f,1.56f);
                            }
                        }
                        if(regular && tick==2400)
                        {
                            Check(f.entities.Any(e=>e.activity=="Ferry:available"),"No open ferry");
                            Detail(f,"ferry-open",75.5f,30.5f,1.62f);
                        }
                        if(regular && (tick==1841 || tick==1842 || tick==2030 || tick==2031))
                        {
                            if(tick==1842) Check(zone.side<0 && TableField.Progress(zone)==0,"Control did not reset");
                            if(tick==2031) Check(state.frontline[0].winnerSide==0 && TableField.Progress(zone)==1,"No real capture");
                            Detail(f,"frontline-"+tick,48,48,4.28f);
                        }
                        if(capture || regular && tick>=1800 && tick<=2033 || !regular)
                            trace.AppendLine(FormattableString.Invariant($"{name},{tick},{hash},{(regular?(zone==null?0:TableField.Progress(zone)):f.hubProgressBySide[0])},{(regular?state.frontline[0].winnerSide:state.duel.winnerSide)},{f.links.Length},{f.entities.Count(e=>e.kind<3)}"));
                        Check(engine.StateHash()==hash,"Renderer touched authoritative state");
                    }
                    Debug.Log($"P2_VERIFIED {name} steps={rec.frames.Length} progress={checks} hash={rec.frames.Last().stateHash}");
                }
                File.WriteAllText(Path.Combine(Folder,"trace.csv"),trace.ToString());
                version++;
                var take=DioramaTake.Load();
                // Same legal sequence, sampled without the mini-reel's automatic shot.
                Check(take.frames.All(f=>f.terrain.SequenceEqual(take.frames[0].terrain)),"Unexpected map change");
                Detail(take.unbuilt,"unbuilt",40.5f,30.5f,1.67f);
                Check(view.Field.Decks==0 && view.Field.Stakes==6,"Deck before construction");
                Detail(take.frames[0],"built",40.5f,30.5f,1.67f);
                Check(view.Field.Decks==1 && view.Field.Stakes==5,"Built bridge missing");
                var pb=new ObserverPlayback();
                pb.Frames.AddRange(take.frames);
                void Sample(bool playing=true,bool motion=true)
                {
                    var f=pb.Current;
                    view.DrawField(f,pb.Frames[pb.Index+1],-1,pb.Fraction,version,4,pb,motion,playing,false,false,pb.SeekVersion);
                    view.SetCamera(4,new Vector2(-8,-17));view.RenderCamera();
                }
                void AtTick(int tick) {pb.Seek(tick-take.frames[0].tick); Sample(false);}
                AtTick(1538);
                Save(view.Image,PathFor("crossing-1538-4x"));
                AtTick(1531);
                pb.Playing=true;pb.Advance(.01);Sample();
                var figure=view.Field.Figure(0);
                var left=figure.Root.Find("Left boot");var right=figure.Root.Find("Right boot");
                var l=left.position;var r=right.position;
                pb.Advance(.01); Sample();
                float slip=Mathf.Min(Vector3.Distance(l,left.position),Vector3.Distance(r,right.position));
                Check(slip<.002f,"Stance foot slipped "+slip);
                var pose=figure.Root.GetComponentsInChildren<Transform>().Select(b=>b.localToWorldMatrix).ToArray();
                bool Same()=>figure.Root.GetComponentsInChildren<Transform>().Select((b,i)=>b.localToWorldMatrix.Equals(pose[i])).All(v=>v);
                Sample(false); Check(Same(),"Pause drift");
                AtTick(1515);pb.Step();Sample(false);
                Check(pb.Current.tick==1516,"Step changed time");
                AtTick(1530);pb.Playing=true;pb.Speed=3;pb.Advance(.04);Sample();
                Check(Same(),"Seek or 3x drift");
                AtTick(1628);pb.Playing=true;pb.Speed=1;
                for(int t=1629;t<=1674;t++)
                {
                    pb.Advance(.1);Sample();
                    if(t==1630) Check(view.Field.signals.Priority==2,"Suppression cue missing");
                    if(t==1673) Check(view.Field.signals.Priority==3,"Recovery cue missing");
                    if(t==1632 || t==1644 || t==1673)
                    {
                        Check(view.Field.signals.Lines>0,"Suppression or recovery missing");
                        float saved=camera.orthographicSize;camera.orthographicSize=4;
                        view.RenderCamera();Save(view.Image,PathFor("signal-"+t));camera.orthographicSize=saved;
                    }
                }
                int lineCapacity=view.Field.signals.Allocated;
                AtTick(1628);pb.Playing=true;
                for(int i=1629;i<=1674;i++) {pb.Advance(.1);Sample();}
                Check(view.Field.signals.Allocated==lineCapacity,"Wire pool grew on identical replay");
                Sample(false);
                Check(view.Field.signals.Priority==0 && view.Field.signals.History==pb.Current.links.Length,"Pause left stale wires");
                Sample(true,false);
                Check(view.Field.signals.Priority==0,"Reduced motion still animated");
                Debug.Log("P2_TIME_OK slip="+slip+" pool="+view.Field.Allocated+" lines="+view.Field.signals.Allocated);
                Roles(view,camera);
                UnityEngine.Object.DestroyImmediate(holder);
                Hud(overview);
                Debug.Log("P2_CHECKS_PASSED");
            }
            finally { if(holder!=null) UnityEngine.Object.DestroyImmediate(holder); }
        }

        static void CheckGround(ObserverFrame f,TableField field,Camera camera,int side)
        {
            var forest=field.scenery;
            bool island=f.rulesVersion.Contains(RelayDuelDefinition.FeatureSet);
            Check(forest.Count>0 && forest.Rocks>0 && (island || forest.Trees>0 && forest.Props>0),"Bare landscape");
            foreach(var e in f.entities)
            {
                if(!f.Visible(e,side)) continue;
                float margin=FieldWorks.Crossing(e.activity)?3:e.kind==3?1:2;
                for(int z=Mathf.CeilToInt(e.y-margin-e.zoneHeight*.5f);z<=e.y+margin+e.zoneHeight*.5f;z++)
                for(int x=Mathf.CeilToInt(e.x-margin-e.zoneWidth*.5f);x<=e.x+margin+e.zoneWidth*.5f;x++)
                    if(x>=0 && x<f.width && z>=0 && z<f.height)
                        Check(!forest.DrawnAt(x,z),"Occupied scenery tile "+x+","+z);
            }
            Mesh mesh=field.Root.Find("Inlaid table").GetComponent<MeshFilter>().sharedMesh;
            var vertices=mesh.vertices;var uv=mesh.uv;
            var dir=camera.transform.localRotation*Vector3.forward;
            int roads=0,bluffs=0;
            foreach(int i in mesh.triangles)
            {
                int tag=(int)uv[i].x;
                if(i>=forest.InteriorVertices && tag!=8 && tag!=10) continue;
                var v=vertices[i];
                var q=v-dir*(v.y/dir.y);
                if(i>=forest.InteriorVertices)
                {
                    float half=island?18:48;
                    Check(Mathf.Max(Mathf.Abs(q.x-48),Mathf.Abs(q.z-48))>half,"Outer relief overlaps board");
                    bluffs++;
                }
                else if(q.x>=0 && q.z>=0 && q.x<f.width && q.z<f.height &&
                    f.terrain[Mathf.FloorToInt(q.z)*f.width+Mathf.FloorToInt(q.x)]==1) roads++;
            }
            Debug.Log($"P25_GROUND tick={f.tick} side={side} patches={forest.Count} hidden={forest.Hidden} pines={forest.Trees} rocks={forest.Rocks} props={forest.Props} shore={forest.Banks} rimIndices={bluffs} roadIndices={roads} terrainTris={mesh.GetIndexCount(0)/3}");
            Check(roads==0 && bluffs>0,"Decoration projected across road");
        }

        static void Roles(ObserverWorld3D view,Camera camera)
        {
            var field=view.Field;
            var paint=field.Figure(0).Root.GetComponent<SkinnedMeshRenderer>().sharedMaterial;
            field.Root.gameObject.SetActive(false);
            var stage=new GameObject("Pose study").transform;
            stage.SetParent(camera.transform.parent,false);
            stage.gameObject.layer=31;
            var plinth=new BenchMesh();
            var shade=new BenchMesh();
            var sheet=new System.Text.StringBuilder("role,lod0,lod1\n");
            var rigs=new System.Collections.Generic.List<Signalman>();
            try
            {
                for(int role=0;role<3;role++)
                {
                    int[] tris=new int[2];
                    for(int lod=0;lod<2;lod++)
                    {
                        var rig=new Signalman(stage,paint,lod==1,role,role==1?1:0,true);
                        rigs.Add(rig);
                        tris[lod]=rig.Triangles;
                        rig.Root.gameObject.SetActive(false);
                    }
                    Debug.Log($"P2_LOD {role} {tris[0]} {tris[1]}");
                    sheet.AppendLine($"{role},{tris[0]},{tris[1]}");
                    Check(tris[0]<=2500 && tris[1]<=800,"Role exceeds mesh budget");
                }
                File.WriteAllText(Path.Combine(Folder,"lod.csv"),sheet.ToString());
                camera.transform.localRotation=Quaternion.Euler(16,0,0);
                const float studySize=13.24f;
                camera.orthographicSize=studySize/4;
                camera.transform.localPosition=V(0,.72f,0)+camera.transform.localRotation*Vector3.back*130;
                for(int row=0;row<3;row++)
                for(int col=0;col<4;col++)
                {
                    float depth=(1-row)*2.13f;
                    var p=V((col-1.5f)*2.44f,depth*Mathf.Cos(16*Mathf.Deg2Rad),depth*Mathf.Sin(16*Mathf.Deg2Rad));
                    var rig=new Signalman(stage,paint,false,row,row==1?1:0,true);
                    rigs.Add(rig);
                    rig.Sample(14.25f,p,col==0?220:col==1?126:col==2?58:151,.068f,col==1,col==2?.5f:-1,col==3?1:0,true);
                    plinth.Rod(p-Vector3.up*.128f,p-Vector3.up*.034f,.85f,C(0x684432),32,3);
                    plinth.Rod(p-Vector3.up*.036f,p-Vector3.up*.014f,.835f,C(0xbb945e),32,1);
                    plinth.Rod(p+Vector3.up*.014f,p+Vector3.up*.022f,.795f,C(0x7e896d),32,4);
                    shade.Shadow(p+Vector3.up*.025f,.62f,.42f,.71f);
                }
                plinth.Bake(stage,"Walnut specimen stands",paint);
                shade.Bake(stage,"Study contact",field.Root.Find("Foot contact").GetComponent<Renderer>().sharedMaterial);
                view.RenderCamera();
                Save(view.Image,Path.Combine(Folder,"roles-study-4x.png"));
            }
            finally
            {
                foreach(var rig in rigs) {UnityEngine.Object.DestroyImmediate(rig.Skin); UnityEngine.Object.DestroyImmediate(rig.Clip);}
                foreach(var m in stage.GetComponentsInChildren<MeshFilter>(true)) if(m.sharedMesh!=null) UnityEngine.Object.DestroyImmediate(m.sharedMesh);
                UnityEngine.Object.DestroyImmediate(stage.gameObject);
            }
        }

        static void Hud(ObserverFrame frame)
        {
            var root=new GameObject("Table HUD");
            var camera=new GameObject("Interface proof").AddComponent<Camera>();
            try
            {
                var c=root.AddComponent<ObserverController>();
                c.enabled=false;
                c.LoadReplay(Path.Combine(Folder,"regular.replay.json"));
                Check(c.Error=="" && c.Playback.Frames.Count==9001,"Incomplete HUD recording: "+c.Error);
                c.Playback.Seek(frame.tick);
                frame=c.Frame;
                root.AddComponent<ObserverHud>().Initialize(c);
                var canvas=root.GetComponentInChildren<Canvas>();
                camera.enabled=false;camera.clearFlags=CameraClearFlags.SolidColor;
                camera.cullingMask=~(1<<31);
                canvas.renderMode=RenderMode.ScreenSpaceCamera;
                canvas.worldCamera=camera;canvas.planeDistance=1;
                var main=root.GetComponentsInChildren<ObserverMap>().First(m=>!m.Mini);
                Button Button(string name)=>root.GetComponentsInChildren<Button>().Single(b=>b.name==name);
                ObserverInteractionChecks.Render(root);
                Button("Table style").onClick.Invoke();ObserverInteractionChecks.Render(root);
                Check(!main.GetComponent<ObserverWorld3D>().UsingField,"A/B did not switch to legacy");
                Button("Table style").onClick.Invoke();Button("Map labels").onClick.Invoke();
                ObserverInteractionChecks.Render(root);
                Check(main.GetComponent<ObserverWorld3D>().UsingField && !main.Labels && c.Frame==frame,"A/B time or label drift");
                CheckDisplays(root,camera,Folder);
                var pb=c.Playback;
                var field=main.GetComponent<ObserverWorld3D>().Field;
                main.MotionEnabled=true;
                foreach(int id in new[]{0,3,5})
                {
                    int index=Enumerable.Range(3,700).First(i=>{
                        var a=TableField.Lookup(pb.Frames[i],id);
                        var b=TableField.Lookup(pb.Frames[i+1],id);
                        return a.activity=="move" && (a.x!=b.x || a.y!=b.y);
                    });
                    pb.Seek(index); pb.Speed=1; pb.Playing=true; pb.Advance(.02); ObserverInteractionChecks.Render(root);
                    var rig=field.Figure(id);
                    var joints=rig.Root.GetComponentsInChildren<Transform>();
                    var pose=joints.Select(b=>b.localToWorldMatrix).ToArray();
                    Check(rig.Pose=="Walk","No stride on "+id);
                    pb.Seek(index-1); pb.Speed=3; pb.Advance(.04); ObserverInteractionChecks.Render(root);
                    Check(joints.Select((b,j)=>b.localToWorldMatrix.Equals(pose[j])).All(v=>v),"3x changed role "+id);
                    pb.Playing=false; ObserverInteractionChecks.Render(root);
                    Check(joints.Select((b,j)=>b.localToWorldMatrix.Equals(pose[j])).All(v=>v),"Pause moved role "+id);
                }
                pb.Seek(2030); pb.Playing=true; pb.Speed=1; ObserverInteractionChecks.Render(root);
                pb.Advance(.1); ObserverInteractionChecks.Render(root);
                Check(field.signals.Priority==4,"Capture did not win event arbitration");
                pb.Playing=false; ObserverInteractionChecks.Render(root);
                Check(field.signals.Priority==0,"Paused transient survived");
                pb.Seek(frame.tick); ObserverInteractionChecks.Render(root);
                Debug.Log("P2_POSES_PASSED roles=3 seek=3x hold=true score=4");
                var stage=main.GetComponent<ObserverWorld3D>();
                float maxError=0;
                foreach(var size in new[]{new Vector2Int(1366,768),new Vector2Int(1920,1080),new Vector2Int(390,844)})
                {
                    var buffer=new RenderTexture(size.x,size.y,24);
                    camera.targetTexture=buffer;
                    ObserverInteractionChecks.Render(root);
                    Canvas.ForceUpdateCanvases();
                    var viewport=(RectTransform)main.transform;
                    var e=frame.entities.First(v=>v.id==1);
                    var point=stage.Project(e,1.6f);
                    var screen=RectTransformUtility.WorldToScreenPoint(camera,viewport.TransformPoint(viewport.rect.center+point));
                    var input=new UnityEngine.EventSystems.PointerEventData(root.GetComponentInChildren<UnityEngine.EventSystems.EventSystem>()){
                        position=screen,pointerPressRaycast=new UnityEngine.EventSystems.RaycastResult{module=canvas.GetComponent<GraphicRaycaster>()}};
                    main.OnPointerClick(input);
                    Check(main.Selected==e.id,"Click target missed at "+size);
                    var marker=(RectTransform)viewport.Find("World/Entity "+e.id);
                    maxError=Mathf.Max(maxError,Vector2.Distance(screen,RectTransformUtility.WorldToScreenPoint(camera,marker.position)));
                    main.Labels=true;
                    main.Follow=true;
                    float last=1;
                    foreach(var magnification in new[]{1f,2f,2.8f,4f})
                    {
                        input.position=RectTransformUtility.WorldToScreenPoint(camera,viewport.TransformPoint(viewport.rect.center));
                        input.scrollDelta=Vector2.up*((magnification/last-1)/.12f);
                        main.OnScroll(input);
                        last=magnification;
                        ObserverInteractionChecks.Render(root);
                        Canvas.ForceUpdateCanvases();
                        var ring=(RectTransform)viewport.Find("World/Selected vision");
                        Check(ring.gameObject.activeSelf && marker.GetComponentInChildren<Text>().enabled,"Selected UI hidden");
                        float labelError=(marker.anchoredPosition-stage.Project(e,1.6f)).magnitude*canvas.scaleFactor;
                        float ringError=(ring.anchoredPosition-stage.Project(e,.2f)).magnitude*canvas.scaleFactor;
                        maxError=Mathf.Max(maxError,Mathf.Max(labelError,ringError));
                        input.position=RectTransformUtility.WorldToScreenPoint(camera,marker.position);
                        main.OnPointerClick(input);
                        Check(main.Selected==e.id,"Zoomed hit test failed");
                        main.Follow=true;
                    }
                    main.ResetCamera();
                    main.Selected=-1;
                    camera.targetTexture=null;
                    buffer.Release(); UnityEngine.Object.DestroyImmediate(buffer);
                }
                Debug.Log("P2_CLICK px="+maxError);
                Check(maxError<.1f,"Physical coordinate drift");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); UnityEngine.Object.DestroyImmediate(camera.gameObject); }
        }
    }
}
