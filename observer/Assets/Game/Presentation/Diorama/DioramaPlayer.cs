using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Profiling;
using Unity.Profiling;

namespace TuringSignalRelay
{
    // Explicit opt-in only. This never substitutes the sample data for a match being watched.
    public sealed class DioramaPlayer : MonoBehaviour
    {
        readonly ObserverPlayback playback=new ObserverPlayback();
        DioramaStage stage;
        ObserverWorld3D original;
        RenderTexture target;
        Camera background;
        bool legacy, controls, seeking, smoke;
        Vector2 lastPointer;
        GUIStyle caption, timeStyle;
        Font font;
        int sampleFrame;
        string report;
        ProfilerRecorder calls, triangles, textures;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void EnterSample()
        {
#if UNITY_STANDALONE_WIN
            string[] args=Environment.GetCommandLineArgs();
            if (!args.Contains("-relay-diorama")) return;
            var root=FindAnyObjectByType<ObserverController>();
            if (root==null) return;
            root.enabled=false;
            var player=root.gameObject.AddComponent<DioramaPlayer>();
            player.Begin(args);
#endif
        }

        public void Begin(string[] args)
        {
            var take=DioramaTake.Load();
            playback.Frames.AddRange(take.frames);
            playback.Playing=true;
            background=new GameObject("Projection").AddComponent<Camera>();
            background.transform.SetParent(transform,false);
            background.cullingMask=0; background.clearFlags=CameraClearFlags.SolidColor;
            background.backgroundColor=Color.black;
            QualitySettings.vSyncCount=0;
            Application.targetFrameRate=60;
            Application.runInBackground=true;
            smoke=args.Contains("-reel-smoke");
            var benchmark=Array.IndexOf(args,"-bench-report");
            if(benchmark>=0 && benchmark+1<args.Length)
            {
                report=args[benchmark+1];
                playback.Seek(1673-take.frames[0].tick);
                playback.Playing=false;
                calls=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
                triangles=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Triangles Count");
                textures=ProfilerRecorder.StartNew(ProfilerCategory.Memory,"Texture Memory");
            }
            Switch(args.Contains("-old"));
            if(report!=null && stage!=null) { stage.Zoom=2; stage.Interrupt(); }
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","Segoe UI"},18);
        }

        void Switch(bool useOld)
        {
            legacy=useOld;
            if(legacy && original==null)
            {
                original=new GameObject("Original observer").AddComponent<ObserverWorld3D>();
                original.transform.SetParent(transform,false);
                original.Initialize();
            }
            if(!legacy && stage==null)
            {
                stage=new GameObject("Copper River").AddComponent<DioramaStage>();
                stage.transform.SetParent(transform,false);
                stage.Initialize(playback.Frames.ToArray());
            }
            if(stage!=null) stage.gameObject.SetActive(!legacy);
            if(original!=null)
            {
                original.gameObject.SetActive(legacy);
                transform.Find("Relay 3D world").gameObject.SetActive(legacy);
            }
        }

        void Update()
        {
            if(smoke)
            {
                playback.Playing=false;
                playback.Seek(1594-playback.Frames[0].tick);
                if (sampleFrame==4) Switch(true);
                if (sampleFrame==7) Switch(false);
                if (sampleFrame==10) stage.Interrupt();
                if (sampleFrame==13) { stage.Motion=false; stage.ResetShot(); }
                return;
            }
            if(report==null)
            {
                if(Input.GetKeyDown(KeyCode.F6)) Switch(!legacy);
                if(Input.GetKeyDown(KeyCode.H)) controls=!controls;
                if(Input.GetKeyDown(KeyCode.Space)) playback.Playing=!playback.Playing;
                if(Input.GetKeyDown(KeyCode.RightArrow)) playback.Step();
                if(Input.GetKeyDown(KeyCode.LeftArrow)) { playback.Playing=false; playback.Seek(playback.Index-1); }
                if(Input.GetKeyDown(KeyCode.F)) playback.Speed=playback.Speed==1?3:1;
                if(Input.GetKeyDown(KeyCode.R)) { playback.Seek(0); playback.Playing=true; stage?.ResetShot(); }
                Vector2 pointer=Input.mousePosition;
                if(Input.GetMouseButtonDown(0))
                {
                    lastPointer=pointer;
                    seeking=controls && pointer.y<32;
                    stage?.Interrupt();
                }
                if(Input.GetMouseButtonUp(0)) seeking=false;
                if(seeking)
                {
                    playback.Playing=false;
                    playback.Seek(Mathf.RoundToInt((pointer.x-32)/(Screen.width-64)*(playback.Frames.Count-1)));
                }
                if(!legacy)
                {
                    if(Input.GetKeyDown(KeyCode.M)) stage.Motion=!stage.Motion;
                    if(Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2) || Input.GetKeyDown(KeyCode.Escape)) stage.Interrupt();
                    if(Input.GetKeyDown(KeyCode.Home)) stage.ResetShot();
                    if(Input.GetKeyDown(KeyCode.Alpha1)) SetZoom(1);
                    if(Input.GetKeyDown(KeyCode.Alpha2)) SetZoom(2);
                    if(Input.GetKeyDown(KeyCode.Alpha4)) SetZoom(4);
                    if(Input.mouseScrollDelta.y!=0) SetZoom(Mathf.Clamp(stage.Zoom*Mathf.Pow(1.16f,Input.mouseScrollDelta.y),1,4));
                    if(!seeking && Input.GetMouseButton(0))
                        stage.Pan-=(pointer-lastPointer)*(2*stage.Lens.orthographicSize/Screen.height);
                    lastPointer=pointer;
                }
                if(playback.Index==playback.Frames.Count-1 && playback.Playing) { playback.Seek(0); stage?.ResetShot(); }
                playback.Advance(Time.unscaledDeltaTime);
            }
        }

        void SetZoom(float zoom)
        {
            stage.Interrupt();
            stage.Zoom=zoom;
            stage.Pan=Vector2.zero;
        }

        void LateUpdate()
        {
            var frame=playback.Current;
            var next=playback.Frames[Math.Min(playback.Index+1,playback.Frames.Count-1)];
            var pixels=new Vector2(Screen.width,Screen.height);
            if(legacy)
            {
                original.SetViewport(pixels,pixels);
                original.UpdateScene(frame,next,-1,playback.Fraction,1,false,false);
                original.SetCamera(4,new Vector2(40.5f,30.5f)-original.BoardCenter);
                original.RenderCamera();
            }
            else
            {
                Vector2Int size=ObserverWorld3D.TargetSize(pixels,false);
                if(!target || target.width!=size.x || target.height!=size.y)
                {
                    ReleaseTarget();
                    target=new RenderTexture(size.x,size.y,24){antiAliasing=4};
                }
                stage.Draw(frame,next,playback.Index,playback.Fraction,target);
            }
            if(smoke)
            {
                if(sampleFrame==2 || sampleFrame==5 || sampleFrame==8 || sampleFrame==11 || sampleFrame==14)
                {
                    bool expectOld=sampleFrame==5;
                    bool ok=playback.Current.tick==1594 && expectOld==legacy &&
                        (legacy ? original.Image!=null : stage.gameObject.activeSelf && (sampleFrame<10?stage.CloseWeight>.99f:stage.CloseWeight==0));
                    Debug.Log($"P1_SMOKE frame={sampleFrame} tick={playback.Current.tick} old={legacy} passed={ok}");
                    if(!ok) Application.Quit(2);
                }
                if (++sampleFrame==17) Application.Quit();
            }
            else if(report!=null) Measure();
        }

        void Measure()
        {
            sampleFrame++;
            if(sampleFrame==40)
                File.WriteAllText(report,"frame,mode,tick,width,height,draw_calls,triangles,texture_memory,active_texture_bytes,mesh_triangles\n");
            if(sampleFrame>40 && sampleFrame<=100)
            {
                var renderers=GetComponentsInChildren<Renderer>().Where(r=>r.enabled).ToArray();
                long bytes=renderers.SelectMany(r=>r.sharedMaterials).Where(m=>m!=null && m.HasProperty("_MainTex"))
                    .Select(m=>m.mainTexture).Where(t=>t!=null).Distinct().Sum(t=>Profiler.GetRuntimeMemorySizeLong(t));
                long tris=GetComponentsInChildren<MeshFilter>().Where(m=>m.sharedMesh!=null).Sum(m=>(long)m.sharedMesh.triangles.Length/3);
                tris+=GetComponentsInChildren<SkinnedMeshRenderer>().Where(m=>m.enabled && m.sharedMesh!=null).Sum(m=>(long)m.sharedMesh.triangles.Length/3);
                File.AppendAllText(report,$"{sampleFrame},{(legacy?"original":"diorama")},{playback.Current.tick},{Screen.width},{Screen.height},"+
                    $"{(calls.Valid?calls.LastValue:-1)},{(triangles.Valid?triangles.LastValue:-1)},{(textures.Valid?textures.LastValue:-1)},{bytes},{tris}\n");
            }
            if(sampleFrame==101) Application.Quit();
        }

        void OnGUI()
        {
            var image=legacy ? original.Image : target;
            if(image==null) return;
            GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),image,ScaleMode.StretchToFill,false);
            if(!controls) return;
            if(caption==null)
            {
                caption=new GUIStyle(GUI.skin.label){font=font,fontSize=17,alignment=TextAnchor.MiddleLeft};
                timeStyle=new GUIStyle(caption){alignment=TextAnchor.MiddleRight};
            }
            GUI.color=new Color(.06f,.105f,.108f,.91f);
            GUI.DrawTexture(new Rect(0,Screen.height-84,Screen.width,84),Texture2D.whiteTexture);
            GUI.color=Color.white;
            string state=legacy?"旧模型":stage.Interference?"链路中断  /  等待恢复":stage.Linked?"局部链路已接通":stage.Pose=="Tune"?"单膝架台":"桥头机动";
            GUI.Label(new Rect(32,Screen.height-79,420,42),"04    河桥中继     /     "+state,caption);
            GUI.Label(new Rect(Screen.width-600,Screen.height-79,568,42),
                $"F6  对照    H  隐藏    空格  暂停     {playback.Speed:0}×     T {playback.Current.tick}",timeStyle);
            GUI.color=new Color(.67f,.73f,.68f,.4f);
            GUI.DrawTexture(new Rect(32,Screen.height-24,Screen.width-64,4),Texture2D.whiteTexture);
            GUI.color=new Color(.29f,.84f,.7f);
            GUI.DrawTexture(new Rect(32,Screen.height-24,(Screen.width-64)*playback.Index/(float)(playback.Frames.Count-1),4),Texture2D.whiteTexture);
            GUI.color=Color.white;
        }

        void ReleaseTarget()
        {
            if(!target) return;
            if(stage && stage.Lens) stage.Lens.targetTexture=null;
            target.Release(); Destroy(target);
        }

        void OnDestroy()
        {
            if(calls.Valid) calls.Dispose();
            if(triangles.Valid) triangles.Dispose();
            if(textures.Valid) textures.Dispose();
            ReleaseTarget();
        }
    }
}
