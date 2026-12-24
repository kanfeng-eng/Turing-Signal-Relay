using System;
using System.IO;
using UnityEngine;

namespace TuringSignalRelay.Editor
{
    public static class AtmosphereTake
    {
        public static void Run()
        {
            var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts/wind"));
            Directory.CreateDirectory(folder);
            var playback=new ObserverPlayback();
            playback.Frames.AddRange(DioramaTake.Load().frames);
            foreach(var f in playback.Frames) if(f.tick>playback.Frames[0].tick)
                f.ReuseUnchangedMap(playback.Frames[f.tick-playback.Frames[0].tick-1]);
            playback.Seek(1600-playback.Frames[0].tick);
            playback.Playing=true;
            var root=new GameObject("P25 capture only");
            try
            {
                var view=root.AddComponent<ObserverWorld3D>();
                view.Initialize();
                var resolution=new Vector2(1440,810);
                view.SetViewport(resolution,resolution);
                var camera=root.GetComponentInChildren<Camera>();
                for(int i=0;i<300;i++)
                {
                    view.DrawField(playback.Current,playback.Frames[playback.Index+1],-1,playback.Fraction,1,4,playback,true,true,false,false,playback.SeekVersion);
                    camera.transform.localRotation=Quaternion.Euler(37,19,0);
                    camera.transform.localPosition=new Vector3(39.1f,.64f,30.5f)+camera.transform.localRotation*Vector3.back*130;
                    camera.orthographicSize=4.32f;
                    view.RenderCamera();
                    Observer3DChecks.Save(view.Image,Path.Combine(folder,i.ToString("D4")+".png"));
                    playback.Advance(1.0/30);
                }
                Debug.Log("P25_CAPTURE 300 frames 30fps 1600..1699");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }
    }
}
