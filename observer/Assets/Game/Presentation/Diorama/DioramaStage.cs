using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using static TuringSignalRelay.BenchMesh;

namespace TuringSignalRelay
{
    public sealed class DioramaStage : MonoBehaviour
    {
        const string Folder="Relay3D_Diorama/";
        const int MastId=3002726;
        static readonly Color Mint=C(0x4ad6b2), Violet=C(0xb565d9), Amber=C(0xcf9253);
        Camera lens;
        RiverBench river;
        Signalman near, far, current;
        Material paint, shade, optics;
        readonly List<Material> materials=new List<Material>();
        LineRenderer copper, signal, surge, ring;
        Transform beacon, porcelain;
        float[] distance, headings;
        int walkStart, cornerStart, cornerEnd, stop;
        int setupStart=-1, setupEnd=-1, cut=-1, restore=-1, connected=-1;
        public int Lod0 => near.Triangles;
        public int Lod1 => far.Triangles;
        public int Cut => cut;
        public int Restore => restore;
        public int FirstLink => connected;
        public string Pose => current.Pose;
        public Transform Hero => current.Root;
        public bool DeckVisible => river.Built.activeSelf;
        public bool StakesVisible => river.Unbuilt.activeSelf;
        public bool Linked {get;private set;}
        public bool PulseOn => ring.enabled;
        public bool Interference => surge.enabled;
        public Camera Lens => lens;
        public float CloseWeight {get;private set;}
        public float DisplayZoom {get; private set;}
        public bool AutoClose {get;private set;}=true;
        public bool Motion=true;
        public float Zoom=1;
        public Vector2 Pan;

        Material Surface(string name)
        {
            var shader=Resources.Load<Shader>(Folder+name);
            if(!shader || !shader.isSupported) throw new InvalidOperationException("Diorama shader unavailable: "+name);
            var material=new Material(shader){ name="Bench "+name };
            materials.Add(material);
            return material;
        }

        public void Initialize(ObserverFrame[] frames)
        {
            gameObject.layer=29;
            paint=Surface("Enamel");
            paint.mainTexture=Resources.Load<Texture2D>(Folder+"Workshop");
            shade=Surface("Contact");
            var key=new GameObject("Northwest | 38°").AddComponent<Light>();
            key.transform.SetParent(transform,false);
            key.transform.localRotation=Quaternion.Euler(38,135,0);
            key.type=LightType.Directional;
            key.color=new Color(1,.92f,.81f);
            key.intensity=1.08f; key.cullingMask=1<<29;
            key.shadows=LightShadows.Soft;
            key.shadowStrength=.83f; key.shadowBias=.028f; key.shadowNormalBias=.18f;
            lens=new GameObject("Diorama camera").AddComponent<Camera>();
            lens.transform.SetParent(transform,false);
            lens.orthographic=true; lens.enabled=false; lens.cullingMask=1<<29;
            lens.clearFlags=CameraClearFlags.SolidColor; lens.backgroundColor=C(0xe6dfd3);
            lens.nearClipPlane=.1f; lens.farClipPlane=52;
            lens.allowHDR=false;
            lens.depthTextureMode=DepthTextureMode.Depth;
            optics=Surface("Optics");
            lens.gameObject.AddComponent<DioramaOptics>().Lens=optics;
            river=new RiverBench(transform,paint,shade);
            near=new Signalman(transform,paint,false);
            far=new Signalman(transform,paint,true);
            copper=Wire("Suspended copper",.045f,48);
            signal=Wire("Phosphor core",.033f,48);
            ring=Wire("Recovery ring",.036f,81);
            surge=Wire("Suppression",.041f,41);
            var lamp=new BenchMesh();
            lamp.Oval(Vector3.zero,V(.065f,.075f,.065f),Mint,10,5,6);
            beacon=lamp.Bake(transform,"Mast lamp",paint).transform;
            beacon.localPosition=RiverBench.Emitter;
            porcelain=lamp.Bake(transform,"Porcelain lamp",paint).transform;
            porcelain.localScale=Vector3.one*.51f;
            distance=new float[frames.Length]; headings=new float[frames.Length];
            for(int i=0;i<frames.Length;i++)
            {
                var frame=frames[i];
                var u=Courier(frame);
                if(i>0)
                {
                    Vector3 delta=Location(u)-Location(Courier(frames[i-1]));
                    distance[i]=distance[i-1]+delta.magnitude;
                    headings[i]=delta.sqrMagnitude>.000001f?Mathf.Atan2(delta.x,delta.z)*Mathf.Rad2Deg:headings[i-1];
                }
                if(u.activity=="move" && walkStart==0) walkStart=frame.tick;
                if(i>0 && Courier(frames[i-1]).activity=="move" && u.activity=="idle")
                {
                    if(cornerStart==0) cornerStart=frame.tick;
                    stop=frame.tick;
                }
                if(cornerStart!=0 && cornerEnd==0 && u.activity=="move") cornerEnd=frame.tick;
                if(u.activity=="setupStation" && setupStart<0) setupStart=frame.tick;
                if(setupStart>=0 && setupEnd<0 && u.activity!="setupStation") setupEnd=frame.tick;
                bool link=HasLink(frame);
                if(link && connected<0) connected=frame.tick;
                if(!link && connected>=0 && u.suppressed && cut<0) cut=frame.tick;
                if(link && cut>=0 && restore<0) restore=frame.tick;
            }
            if(connected<0 || cut<0 || restore<0 || setupStart<0 || setupEnd<=setupStart)
                throw new InvalidOperationException("The local proof reel has no verified suppression and recovery.");
        }

        static ObserverEntity Courier(ObserverFrame f) => Array.Find(f.entities,e=>e.id==0 && e.kind==0);
        static bool HasLink(ObserverFrame f) => Array.Exists(f.links,l=>l.connected &&
            ((l.from==0 && l.to==MastId)||(l.to==0 && l.from==MastId)));
        static Vector3 Location(ObserverEntity u) => V(u.x-40,0,u.y-30);
        LineRenderer Wire(string name,float width,int points)
        {
            var line=new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(transform,false); line.gameObject.layer=29;
            line.sharedMaterial=Surface("Wire");
            line.useWorldSpace=false; line.widthMultiplier=width; line.positionCount=points;
            line.numCornerVertices=2; line.numCapVertices=2;
            line.shadowCastingMode=ShadowCastingMode.Off;
            line.receiveShadows=false;
            return line;
        }

        public void Interrupt()
        {
            AutoClose=false;
            CloseWeight=0;
        }

        public void ResetShot()
        {
            AutoClose=true; Zoom=1; Pan=Vector2.zero;
        }

        public void Draw(ObserverFrame frame, ObserverFrame next, int index, float fraction, RenderTexture target)
        {
            var actor=Courier(frame);
            Vector3 p=Vector3.Lerp(Location(actor),Location(Courier(next)),fraction);
            bool built=Array.Exists(frame.entities,e=>e.id==2000004 && e.activity=="BuiltBridge:available");
            river.Built.SetActive(built); river.Unbuilt.SetActive(!built);
            river.Relay.SetActive(Array.Exists(frame.entities,e=>e.id==MastId && e.activity=="relay"));
            if(built && Mathf.Abs(p.x)<.55f) p.y=.08f*Mathf.Clamp01((1.34f-Mathf.Abs(p.z))/.24f);
            p.y+=.014f;
            float tick=frame.tick+fraction;
            int following=Mathf.Min(index+1,distance.Length-1);
            float travel=Mathf.Lerp(distance[index],distance[following],fraction);
            float yaw=Mathf.LerpAngle(headings[index],headings[following],fraction);
            float setup=actor.activity=="setupStation"?Mathf.Clamp01((tick-setupStart)/(setupEnd-setupStart)):-1;
            // Turn on the actual stops instead of twisting a planted foot through a corner.
            if(tick>=cornerStart && tick<cornerEnd+1) yaw=90*Mathf.SmoothStep(0,1,(tick-cornerStart)/(cornerEnd-cornerStart));
            if(tick>=stop) yaw=Mathf.LerpAngle(yaw,-71,Mathf.SmoothStep(0,1,(tick-stop)/(setupStart-stop)));
            float hit=actor.suppressed?Mathf.SmoothStep(0,1,(tick-cut+1)/3):
                tick>=restore && Motion ? 1-Mathf.SmoothStep(0,1,(tick-restore)/4):0;
            float transition=Mathf.Min((tick-setupStart+10)/10,(setupEnd+13-tick)/10);
            CloseWeight=AutoClose && Motion?Mathf.SmoothStep(0,1,transition):0;
            float approach=Mathf.SmoothStep(0,1,(tick-walkStart)/35)*Mathf.SmoothStep(0,1,(restore+58-tick)/34);
            float lensZoom=Mathf.Lerp(AutoClose && Motion ? 1+approach : Zoom,4,CloseWeight);
            DisplayZoom=lensZoom;
            current=lensZoom<1.22f?far:near;
            near.Root.gameObject.SetActive(near==current);
            far.Root.gameObject.SetActive(far==current);
            current.Sample(tick,p,yaw,travel,actor.activity=="move",setup,hit,Motion);
            river.FootShadow.localPosition=p+Vector3.up*.01f;
            Linked=HasLink(frame);
            Radio(tick,actor.suppressed,river.Relay.activeSelf);
            lens.targetTexture=target;
            lens.aspect=target.width/(float)target.height;
            float close=Mathf.SmoothStep(0,1,(lensZoom-2)*.5f);
            float medium=Mathf.SmoothStep(0,1,lensZoom-1);
            float height=Mathf.Max(6.98f,10.2f/lens.aspect)/lensZoom;
            lens.orthographicSize=height*(1-.015f*close);
            optics.SetFloat("_Macro",.12f*medium+.88f*close);
            lens.transform.localRotation=Quaternion.Euler(Mathf.Lerp(37,24,close),Mathf.Lerp(-24,-28,close),0);
            Vector3 focus=Vector3.Lerp(V(0,.36f,0),V(-.31f,.83f,.08f),medium);
            focus=Vector3.Lerp(focus,p+V(0,.74f-(setup>=0?.13f*Mathf.Sin(setup*Mathf.PI):0),0),close);
            lens.transform.localPosition=focus+lens.transform.localRotation*V(Pan.x,Pan.y,-22);
            lens.Render();
        }

        void Radio(float tick, bool suppressed, bool mast)
        {
            float lostAge=tick-cut, restoredAge=tick-restore;
            float fade=suppressed && Motion?Mathf.Clamp01(1-lostAge/4):0;
            bool show=mast && (Linked || suppressed && tick>=cut);
            signal.enabled=show && (Linked || fade>0);
            copper.enabled=show;
            surge.enabled=show && suppressed;
            ring.enabled=Motion && Linked && restoredAge>=0 && restoredAge<10;
            beacon.gameObject.SetActive(mast && Linked);
            porcelain.gameObject.SetActive(Linked);
            porcelain.position=current.Tip;
            paint.SetFloat("_ReelTime",Motion?tick*.1f:0);
            paint.SetFloat("_RiverPulse",Motion && Linked && restoredAge>=0 && restoredAge<=6?restoredAge/6:-1);
            if(!show) return;
            Vector3 from=RiverBench.Emitter, to=transform.InverseTransformPoint(current.Tip);
            copper.sharedMaterial.SetColor("_Tint",Linked?Amber:Color.Lerp(C(0x494643),Amber,fade));
            copper.sharedMaterial.SetFloat("_Dash",Linked?0:19);
            signal.sharedMaterial.SetColor("_Tint",Linked?Mint:Color.Lerp(C(0x494643),Mint,fade));
            signal.sharedMaterial.SetFloat("_Sweep",Motion && Linked?
                (restoredAge>=0 && restoredAge<=6?restoredAge/6:Mathf.Repeat(tick/23,1.32f)-.16f):-1);
            for(int k=0;k<48;k++)
            {
                float u=k/47f;
                var a=Vector3.Lerp(from,to,u);
                a.y=Mathf.Lerp(2.65f,2.52f,u)+.273f*Mathf.Sin(Mathf.PI*u);
                a.y=Mathf.Lerp(a.y,to.y,Mathf.SmoothStep(0,1,(u-.73f)/.27f));
                copper.SetPosition(k,a); signal.SetPosition(k,a+Vector3.up*.023f);
            }
            if(surge.enabled)
            {
                surge.sharedMaterial.SetColor("_Tint",Violet); surge.sharedMaterial.SetFloat("_Dash",12);
                for(int i=0;i<=40;i++)
                {
                    float a=i*Mathf.PI*.05f;
                    float r=.41f+.068f*Mathf.Sin(i*16.7f+(Motion?tick*1.25f:0));
                    surge.SetPosition(i,to+Rad(a)*r+Vector3.up*(.17f*Mathf.Sin(3*a)-.13f));
                }
            }
            if(ring.enabled)
            {
                float u=restoredAge/10;
                var tint=Mint; tint.a=1-u;
                ring.sharedMaterial.SetColor("_Tint",tint);
                for(int i=0;i<=80;i++) ring.SetPosition(i,V(-.99f,-.129f,0)+Rad(i*Mathf.PI/40)*(.05f+u*1.06f));
            }
        }

        void OnDestroy()
        {
            foreach(var m in GetComponentsInChildren<MeshFilter>(true)) Dispose(m.sharedMesh);
            foreach(var material in materials) Dispose(material);
            if(near!=null) Dispose(near.Clip);
            if(far!=null) Dispose(far.Clip);
        }
        static void Dispose(UnityEngine.Object value)
        {
            if(Application.isPlaying) Destroy(value); else DestroyImmediate(value);
        }
    }
}
