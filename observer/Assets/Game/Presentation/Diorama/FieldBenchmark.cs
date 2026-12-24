#if UNITY_STANDALONE_WIN && DEVELOPMENT_BUILD
using System;
using System.IO;
using System.Text;
using UnityEngine;
using Unity.Profiling;

namespace TuringSignalRelay
{
    // Isolated development player only. Measure both styles in fresh processes at identical replay indices.
    public sealed class FieldBenchmark : MonoBehaviour
    {
        readonly ObserverPlayback playback=new ObserverPlayback();
        readonly StringBuilder rows=new StringBuilder("frame,tick,draw_calls,triangles,texture_bytes,frame_ms,actors,lines\n");
        ObserverWorld3D world;
        ProfilerRecorder draws,triangles,memory;
        bool old;
        string file;
        int count;
        const int Warm=60, Samples=150;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Begin()
        {
            var args=Environment.GetCommandLineArgs();
            if(Array.IndexOf(args,"-field-bench")<0) return;
            var c=FindAnyObjectByType<ObserverController>();
            c.enabled=false;
            c.gameObject.AddComponent<FieldBenchmark>().StartProbe(Array.IndexOf(args,"-old")>=0);
        }

        void StartProbe(bool legacy)
        {
            old=legacy;
            Application.runInBackground=true;
            QualitySettings.vSyncCount=0;
            Application.targetFrameRate=-1;
            var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../p2"));
            file=Path.Combine(folder,old?"old.csv":"p2.csv");
            var recording=JsonUtility.FromJson<RelayRecording>(File.ReadAllText(Path.Combine(folder,"regular.replay.json")));
            var builder=new ObserverSnapshotBuilder(recording.config,recording.map);
            foreach(var engine in RelayReplay.VerifiedSteps(recording))
            {
                if(engine.Tick<1640) continue;
                var f=builder.Create(engine.GetSnapshot());
                f.ReuseUnchangedMap(playback.Frames.Count==0?null:playback.Frames[playback.Frames.Count-1]);
                playback.Frames.Add(f);
                if(engine.Tick>=1860) break;
            }
            var back=new GameObject("Background").AddComponent<Camera>();
            back.cullingMask=0;back.clearFlags=CameraClearFlags.SolidColor;
            world=gameObject.AddComponent<ObserverWorld3D>();
            world.Initialize();
            var pixels=new Vector2(Screen.width,Screen.height);
            world.SetViewport(pixels,pixels);
            draws=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
            triangles=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Triangles Count");
            memory=ProfilerRecorder.StartNew(ProfilerCategory.Memory,"Texture Memory");
            Debug.Log($"P2_BENCH_BEGIN {Application.unityVersion} {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType} {pixels} {SystemInfo.processorType}");
        }

        void LateUpdate()
        {
            if(count>Warm && count<=Warm+Samples)
                rows.AppendLine(FormattableString.Invariant($"{count},{playback.Current.tick},{draws.LastValue},{triangles.LastValue},{memory.LastValue},{Time.unscaledDeltaTime*1000:F4},{world.Field?.Allocated??0},{world.Field?.signals.Allocated??0}"));
            if(count==Warm+Samples)
            {
                File.WriteAllText(file,rows.ToString());
                Debug.Log("P2_BENCH_DONE "+file);
                draws.Dispose();triangles.Dispose();memory.Dispose();
                enabled=false;Application.Quit();return;
            }
            if(count>0) playback.Advance(.1);
            var f=playback.Current;
            var next=playback.Frames[playback.Index+1];
            if(old) world.UpdateScene(f,next,-1,0,1,false,false);
            else world.DrawField(f,next,-1,0,1,1,playback,true,true,false,false,0);
            world.RenderCamera();
            playback.Playing=true;
            count++;
        }
        void OnGUI()
        {
            if(world!=null && world.Image!=null) GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),world.Image,ScaleMode.StretchToFill,false);
        }
    }
}
#endif
