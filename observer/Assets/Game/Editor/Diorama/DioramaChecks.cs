using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace TuringSignalRelay.Editor
{
    public static class DioramaChecks
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        [MenuItem("Turing Signal Relay/Diorama/Capture reel")]
        public static void Run()
        {
            var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts/p1"));
            Directory.CreateDirectory(folder);
            var take=DioramaTake.Load();
            var go=new GameObject("Proof stage");
            var stage=go.AddComponent<DioramaStage>();
            var buffer=new RenderTexture(1920,1080,24){antiAliasing=4};
            try
            {
                stage.Initialize(take.frames);
                Debug.Log($"P1_LODS {stage.Lod0} / {stage.Lod1}");
                void Shot(int tick, float zoom, string file, float sub=0)
                {
                    int i=tick-take.frames[0].tick;
                    stage.Zoom=zoom;
                    stage.Draw(take.frames[i],take.frames[i+1],i,sub,buffer);
                    if(file!=null) Save(buffer,Path.Combine(folder,file+".png"));
                }
                stage.Interrupt();
                stage.Draw(take.unbuilt,take.unbuilt,0,0,buffer);
                Check(!stage.DeckVisible && stage.StakesVisible,"A bridge appeared before construction.");
                Save(buffer,Path.Combine(folder,"unbuilt.png"));
                Shot(1673,1,"01-overview");
                Shot(1538,2,"02-crossing");
                Check(stage.DeckVisible && !stage.StakesVisible,"Completed bridge not switching.");
                Shot(1595,4,"03-tuning");
                Shot(1616,4,"listening");
                Shot(1644,4,"protect");
                Shot(1645,2,"04a-interrupted");
                var pair=new Texture2D(buffer.width*2,buffer.height,TextureFormat.RGB24,false);
                var previousTarget=RenderTexture.active;
                RenderTexture.active=buffer;
                pair.ReadPixels(new Rect(0,0,buffer.width,buffer.height),0,0);
                RenderTexture.active=previousTarget;
                Check(!stage.Linked && stage.Interference && stage.Pose=="Protect","Suppression missing.");
                Shot(1673,2,"04b-restored");
                RenderTexture.active=buffer;
                pair.ReadPixels(new Rect(0,0,buffer.width,buffer.height),buffer.width,0);
                RenderTexture.active=previousTarget;
                File.WriteAllBytes(Path.Combine(folder,"04-link.png"),pair.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(pair);
                Check(stage.Linked && !stage.Interference && stage.PulseOn,"Missing recovery pulse.");
                stage.ResetShot();
                Shot(1594,1,null,.5f);
                Check(stage.CloseWeight>.99f,"Missing automatic close-up.");
                var root=stage.Hero;
                float minY=1,maxY=0;
                foreach(var mf in root.GetComponentsInChildren<MeshFilter>())
                foreach(var vertex in mf.sharedMesh.vertices)
                {
                    float y=stage.Lens.WorldToViewportPoint(mf.transform.TransformPoint(vertex)).y;
                    minY=Mathf.Min(minY,y); maxY=Mathf.Max(maxY,y);
                }
                Debug.Log($"P1_FRAMING {maxY-minY:P2}");
                Check(maxY-minY>=.35f && maxY-minY<=.45f,"Close-up exceeds target framing.");
                Check(root.Find("Jacket/AntennaTip")!=null,"Antenna socket missing.");
                var pose=root.GetComponentsInChildren<Transform>().Select(b=>b.localToWorldMatrix).ToArray();
                Shot(1594,1,null,.5f);
                Check(root.GetComponentsInChildren<Transform>().Select((b,i)=>b.localToWorldMatrix.Equals(pose[i])).All(x=>x),"Paused pose drifted.");
                Shot(1526,1,null);
                Shot(1594,1,null,.5f);
                Check(root.GetComponentsInChildren<Transform>().Select((b,i)=>b.localToWorldMatrix.Equals(pose[i])).All(x=>x),"Seek changed the same pose.");
                var playback=new ObserverPlayback { Speed=3, Playing=true };
                playback.Frames.AddRange(take.frames);
                playback.Seek(1593-take.frames[0].tick);
                playback.Advance(.05);
                Check(playback.Current.tick==1594 && Mathf.Abs(playback.Fraction-.5f)<.0001f,"3x time changed.");
                Shot(playback.Current.tick,1,null,playback.Fraction);
                Check(root.GetComponentsInChildren<Transform>().Select((b,i)=>b.localToWorldMatrix.Equals(pose[i])).All(x=>x),
                    "3x playback changed the pose.");
                playback.Step();
                Check(playback.Current.tick==1595 && !playback.Playing && playback.Fraction==0,"Step advanced incorrectly.");
                stage.Interrupt();
                Shot(1594,1,null);
                Check(stage.CloseWeight==0 && !stage.AutoClose,"Camera failed to yield.");
                stage.ResetShot();
                stage.Motion=false;
                Shot(1594,1,null);
                Check(stage.CloseWeight==0,"Reduced motion retained automatic cut.");
                Shot(1673,2,null);
                Check(!stage.PulseOn && stage.Linked,"Reduced motion changed link or retained ring.");
                // The stance foot must remain planted over consecutive fractions of a road step.
                Shot(1531,4,null,.1f);
                float phase=Mathf.Repeat((take.frames[1531-take.frames[0].tick].entities[0].y-26+.01f)/.82f,1);
                string foot=phase<.5f?"Left boot":"Right boot";
                Vector3 planted=stage.Hero.Find(foot).position;
                Shot(1531,4,null,.2f);
                Check((stage.Hero.Find(foot).position-planted).magnitude<.0001f,"Stance foot slipped.");
                Check(stage.Lod0<=2500 && stage.Lod1<=800,"Triangle budget exceeded.");
                Debug.Log($"DIORAMA_CHECKS_PASSED link={stage.FirstLink} cut={stage.Cut} restored={stage.Restore}");
            }
            finally
            {
                stage.Lens.targetTexture=null;
                UnityEngine.Object.DestroyImmediate(go);
                buffer.Release();
                UnityEngine.Object.DestroyImmediate(buffer);
            }
        }

        [MenuItem("Turing Signal Relay/Diorama/Build isolated Windows reel")]
        public static void Build()
        {
            var root=Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts/diorama-player"));
            Directory.CreateDirectory(root);
            bool profile=Environment.GetCommandLineArgs().Contains("-measure-reel");
            var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes=new[]{"Assets/Game/Scenes/Observer.unity"},
                locationPathName=Path.Combine(root,"TuringDiorama.exe"),
                target=BuildTarget.StandaloneWindows64,
                options=profile?BuildOptions.Development:BuildOptions.None
            });
            if(report.summary.result!=UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new InvalidOperationException("Diorama build failed: "+report.summary.result);
            Debug.Log("DIORAMA_BUILD_OK "+report.summary.totalSize);
        }

        public static void VerifyAndFilm()
        {
            Run();
            Film();
        }

        // Deterministic, HUD-free reel. Each output is sampled from the same local tick series at 30 fps.
        public static void Film()
        {
            string folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts/frames"));
            Directory.CreateDirectory(folder);
            var take=DioramaTake.Load();
            var go=new GameObject("Reel");
            var stage=go.AddComponent<DioramaStage>();
            var buffer=new RenderTexture(1920,1080,24){antiAliasing=4};
            var pixels=new Texture2D(1920,1080,TextureFormat.RGB24,false);
            var previous=RenderTexture.active;
            try
            {
                stage.Initialize(take.frames);
                int frames=(take.frames.Length-1)*3;
                for(int n=0;n<frames;n++)
                {
                    int i=n/3;
                    stage.Draw(take.frames[i],take.frames[i+1],i,(n%3)/3f,buffer);
                    RenderTexture.active=buffer;
                    pixels.ReadPixels(new Rect(0,0,buffer.width,buffer.height),0,0);
                    RenderTexture.active=previous;
                    File.WriteAllBytes(Path.Combine(folder,$"{n:D4}.jpg"),pixels.EncodeToJPG(97));
                    if(n%90==0) Debug.Log($"P1_FILM_FRAME {n}/{frames}");
                }
                Debug.Log($"DIORAMA_FILM_OK {frames}");
            }
            finally
            {
                RenderTexture.active=previous;
                stage.Lens.targetTexture=null;
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(pixels);
                buffer.Release();
                UnityEngine.Object.DestroyImmediate(buffer);
            }
        }

        static void Save(RenderTexture buffer,string path)
        {
            var old=RenderTexture.active;
            var pixels=new Texture2D(buffer.width,buffer.height,TextureFormat.RGB24,false);
            try
            {
                RenderTexture.active=buffer;
                pixels.ReadPixels(new Rect(0,0,buffer.width,buffer.height),0,0);
                File.WriteAllBytes(path,pixels.EncodeToPNG());
            }
            finally {RenderTexture.active=old; UnityEngine.Object.DestroyImmediate(pixels);}
        }
    }
}
