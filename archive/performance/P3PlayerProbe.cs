#if UNITY_STANDALONE_WIN && DEVELOPMENT_BUILD
using System;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
namespace TuringSignalRelay
{
    [DefaultExecutionOrder(10000)]
    internal class P3PlayerProbe:MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            string[] args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"-p3-bench");
            if(i<0) return;
            Application.runInBackground=true;
            var c=FindAnyObjectByType<ObserverController>();
            var p=c.gameObject.AddComponent<P3PlayerProbe>();
            p.c=c;p.path=args[i+1];p.sustain=Array.IndexOf(args,"-sustain")>=0;
            p.draws=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
            p.triangles=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Triangles Count");
            p.memory=ProfilerRecorder.StartNew(ProfilerCategory.Memory,"Texture Memory");
        }
        ObserverController c;
        ObserverWorld3D world;
        string path;
        bool sustain;
        double start;
        int count;
        ProfilerRecorder draws,triangles,memory;
        StringBuilder rows=new StringBuilder("seconds,tick,draws,triangles,textureBytes,frameMs,rtWidth,rtHeight,msaa,step,low\n");
        void LateUpdate()
        {
            if(c.Playback.Frames.Count!=9001) return;
            if(!world) world=c.GetComponentInChildren<ObserverWorld3D>();
            if(!world || !world.Image || !world.Image.IsCreated() || world.Field==null) return;
            double now=Time.realtimeSinceStartupAsDouble;
            if(++count==2)
            {
                double ms=(DateTime.UtcNow-System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime()).TotalMilliseconds;
                File.WriteAllText(path+".txt",FormattableString.Invariant($"{ms:F1}\n{SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceVersion} {Screen.width}x{Screen.height} {world.Quality.Finals} {QualitySettings.vSyncCount} {Application.targetFrameRate}"));
                if(!sustain) {enabled=false;Application.Quit();return;}
                c.Playback.Seek(1690); c.Playback.Playing=true;
                start=now+2;
            }
            if(count<=2 || now<start) return;
            rows.AppendLine(FormattableString.Invariant($"{now-start:F4},{c.Frame.tick},{draws.LastValue},{triangles.LastValue},{memory.LastValue},{Time.unscaledDeltaTime*1000:F4},{world.Image.width},{world.Image.height},{world.Image.antiAliasing},{world.Quality.Step},{world.Field.Low}"));
            if(now-start<60) return;
            File.WriteAllText(path+".csv",rows.ToString());
            enabled=false;Application.Quit();
        }
        void OnDestroy(){draws.Dispose();triangles.Dispose();memory.Dispose();}
    }
}
#endif
