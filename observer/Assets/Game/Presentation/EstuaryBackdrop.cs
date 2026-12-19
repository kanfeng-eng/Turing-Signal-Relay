using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TuringSignalRelay
{
    // All geometry here is presentation only, outside the authoritative rectangle.
    // A single opaque vertex-colour mesh connects meadow, foothills and distant ridges.
    internal static class EstuaryBackdrop
    {
        private static Color C(byte r, byte g, byte b) => new Color32(r, g, b, 255);
        internal sealed class Batch
        {
            readonly List<Vector3> v = new List<Vector3>(5600);
            readonly List<Color32> c = new List<Color32>(5600);
            readonly List<Vector2> uv = new List<Vector2>(5600);
            readonly List<int> ix = new List<int>(5600);
            public void Tri(Vector3 a, Vector3 b, Vector3 d, Color ca, Color cb, Color cd, float style=0, float edgeA=0, float edgeB=0, float edgeD=0)
            {
                int i=v.Count;
                v.Add(a); v.Add(b); v.Add(d); c.Add(ca); c.Add(cb); c.Add(cd);
                uv.Add(new Vector2(style,edgeA)); uv.Add(new Vector2(style,edgeB)); uv.Add(new Vector2(style,edgeD));
                ix.Add(i); ix.Add(i+1); ix.Add(i+2);
            }
            public void Quad(Vector3 a,Vector3 b,Vector3 d,Vector3 e,Color low,Color high,float style=0,float outerEdge=0)
            {
                Tri(a,b,d,low,low,high,style,0,0,outerEdge); Tri(a,d,e,low,high,high,style,0,outerEdge,outerEdge);
            }
            public Mesh Mesh(string name)
            {
                var m = new Mesh { name=name };
                m.SetVertices(v); m.SetColors(c); m.SetUVs(0,uv); m.SetTriangles(ix,0); m.RecalculateBounds(); return m;
            }
        }
        static float Hash(int i)
        {
            unchecked {
                uint h=(uint)i*747796405u+2891336453u;
                h=((h >> (int)((h>>28)+4))^h)*277803737u;
                return ((h>>22)^h)/4294967295f;
            }
        }
        static Vector3 P(float x, float y,float z) => new Vector3(x,y,z);
        internal static void Mount(Transform tr,Mesh mesh, Material pal)
        {
            tr.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=tr.gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterial=pal; r.shadowCastingMode=ShadowCastingMode.Off; r.receiveShadows=false;
            r.lightProbeUsage=LightProbeUsage.Off; r.reflectionProbeUsage=ReflectionProbeUsage.Off;
        }
        internal static Mesh BuildSky(Transform tr, Material palette)
        {
            var b=new Batch(); b.Quad(P(-1,-1,0),P(1,-1,0),P(1,1,0),P(-1,1,0),C(215,211,178),C(112,169,183),2);
            var mesh=b.Mesh("Long March | dawn over the pass"); Mount(tr,mesh,palette); tr.gameObject.layer=31; return mesh;
        }
        // Seamless rectangular annulus with irregular continuous contours. The
        // relief is deepest to the rear, leaving the foreground as an open meadow
        // around the square. All coordinates, including the lowest tier, are offline art.
        private static readonly float[] RingDistance={0,3,7.5f,15,24,38,56,76};
        private static readonly float[] Crest={0,.85f,2.1f,6.7f,11.4f,18,14.8f,3.1f};
        private static readonly Color[] RingTint={
            C(133,151,111),C(142,149,107),C(121,137,99),C(112,129,99),
            C(105,124,103),C(111,132,116),C(133,153,139),C(158,171,155)
        };
        private const int ContourSides=64;
        private static Vector3 Contour(int side,float w,float h,float d)
        {
            int face=side/(ContourSides/4); float t=side%(ContourSides/4)/(ContourSides/4f);
            switch(face) {
                case 0:return P(Mathf.Lerp(-d,w+d,t),0,-d);
                case 1:return P(w+d,0,Mathf.Lerp(-d,h+d,t));
                case 2:return P(Mathf.Lerp(w+d,-d,t),0,h+d);
                default:return P(-d,0,Mathf.Lerp(h+d,-d,t));
            }
        }
        private static float Height(int ring,Vector3 p,float w,float h,float s)
        {
            float x=(p.x-.5f*w)/s,z=(p.z-.5f*h)/s;
            float az=Mathf.Atan2(z,x), rear=Mathf.SmoothStep(0,1,
                Mathf.InverseLerp(.18f,.73f,(x*.342f+z*.940f)/Mathf.Max(14,Mathf.Abs(x)+Mathf.Abs(z))));
            float knuckle=.65f+.18f*Mathf.Sin(3*az+.32f*ring)+.11f*Mathf.Sin(7*az-.42f*ring)+
                .08f*Mathf.Sin(13*az+.72f*ring);
            // An off-axis saddle breaks the crests where the observer looks into
            // the mountain pass. Clamp projected elevation away from board cells.
            float saddle=1-.66f*Mathf.Exp(-Mathf.Pow((az-1.44f-.026f*ring)/.27f,2));
            float lift=(.13f+.87f*rear)*Crest[ring]*knuckle*saddle;
            return -.073f+Mathf.Min(lift,.56f*RingDistance[ring])*s;
        }
        private static Color ContourTone(int i,int ring,Vector3 p,float w,float h)
        {
            Color pal=RingTint[ring];
            if(ring<3) {
                float patch=Mathf.SmoothStep(0,1,.50f+.29f*Mathf.Sin(p.x*.22f+p.z*.095f)+
                    .20f*Mathf.Sin(p.z*.23f-p.x*.12f));
                pal=Color.Lerp(pal,C(170,157,116),patch*(.21f+.105f*ring));
            } else {
                float mist=Mathf.Clamp01((ring-4)*.17f);
                pal=Color.Lerp(pal,C(163,179,173),mist);
            }
            return pal*(.94f+.095f*Hash(i*33+ring*341));
        }
        internal static Mesh Build(Transform parent,float w,float h,Material palette)
        {
            var batch=new Batch(); float s=Mathf.Clamp(Mathf.Min(w,h)/96f,.28f,1f);
            int rings=RingDistance.Length; var v=new Vector3[rings,ContourSides]; var tint=new Color[rings,ContourSides];
            float Edge(int ring) => ring<6?0:ring==6?.38f:1;
            for(int ring=0;ring<rings;ring++) for(int j=0;j<ContourSides;j++) {
                Vector3 p=Contour(j,w,h,RingDistance[ring]*s); p.y=Height(ring,p,w,h,s);
                v[ring,j]=p; tint[ring,j]=ContourTone(j,ring,p,w,h);
            }
            Vector3 sun=new Vector3(-.42f,.86f,.27f).normalized;
            void Face(Vector3 a,Vector3 b,Vector3 c,Color ca,Color cb,Color cc,float ea,float eb,float ec,int ring) {
                Vector3 up=Vector3.Cross(b-a,c-a).normalized;
                if(up.y<0) up=-up;
                float shade=.88f+.18f*Mathf.Max(0,Vector3.Dot(up,sun));
                // All contours share the same opaque pass. Only the outer rings
                // approach the exact same screen-space color as the sky.
                batch.Tri(a,b,c,ca*shade,cb*shade,cc*shade, ring>=5?1:0,ea,eb,ec);
            }
            for(int ring=0;ring<rings-1;ring++) for(int j=0;j<ContourSides;j++)
            {
                int n=(j+1)%ContourSides;
                Vector3 a=v[ring,j],b=v[ring,n],c=v[ring+1,n],d=v[ring+1,j];
                Color ca=tint[ring,j],cb=tint[ring,n],cc=tint[ring+1,n],cd=tint[ring+1,j];
                float e=Edge(ring),f=Edge(ring+1);
                if((j+ring)%2==0) {
                    Face(a,b,c,ca,cb,cc,e,e,f,ring); Face(a,c,d,ca,cc,cd,e,f,f,ring);
                } else {
                    Face(a,b,d,ca,cb,cd,e,e,f,ring); Face(b,c,d,cb,cc,cd,e,f,f,ring);
                }
            }
            var mesh=batch.Mesh("Long March | continuous mountain-pass shoulders and ridges");
            Mount(parent,mesh,palette);
            AddMountainModels(parent,w,h,s);
            return mesh;
        }

        private static void AddMountainModels(Transform parent,float w,float h,float s)
        {
            // Actual Kay Lousberg KayKit Medieval Hexagon CC0 source mesh,
            // already present under Art/Relay3D and prepared by Relay3DAssets.
            // Build remains visually complete if the optional prepared model is unavailable.
            var prefab=Resources.Load<GameObject>("Relay3D/mountain_A_grass");
            if(prefab==null) return;
            int ordinal=0;
            var tint=new MaterialPropertyBlock();
            void Hide(GameObject item) {
                item.SetActive(false);
                if(Application.isPlaying) Object.Destroy(item); else Object.DestroyImmediate(item);
            }
            void Place(float x,float z,int ring,float span,float peakHeight,float angle,Color tone)
            {
                var item=Object.Instantiate(prefab,parent,false);
                item.name="KayKit mountain_A_grass #" + (++ordinal);
                item.transform.localRotation=Quaternion.Euler(0,angle,0);
                var renderers=item.GetComponentsInChildren<Renderer>();
                if(renderers.Length==0) { Hide(item); return; }
                foreach(var collider in item.GetComponentsInChildren<Collider>()) collider.enabled=false;
                Bounds bounds=renderers[0].bounds;
                foreach(var r in renderers) bounds.Encapsulate(r.bounds);
                float width=Mathf.Max(bounds.size.x,bounds.size.z), height=bounds.size.y;
                if(width<=.001f || height<=.001f) { Hide(item); return; }
                float horizontal=span*s/width, vertical=peakHeight*s/height;
                var oldScale=item.transform.localScale;
                item.transform.localScale=new Vector3(oldScale.x*horizontal,oldScale.y*vertical,oldScale.z*horizontal);
                Vector3 offset=bounds.center-item.transform.position;
                var p=P(x,0,z); p.y=Height(ring,p,w,h,s)-.33f*peakHeight*s;
                item.transform.localPosition=p-new Vector3(offset.x*horizontal,
                    (bounds.min.y-item.transform.position.y)*vertical,offset.z*horizontal);
                foreach(var r in renderers) {
                    r.shadowCastingMode=ShadowCastingMode.Off; r.receiveShadows=false;
                    r.GetPropertyBlock(tint); tint.SetColor("_Color",tone); r.SetPropertyBlock(tint);
                }
            }
            Place(w*.20f,h+24*s,4,23,10.5f,-19,C(194,205,177));
            Place(w*.76f,h+24*s,4,26,11.8f,58,C(182,199,178));
            Place(w+15*s,h*.76f,3,16,6.4f,116,C(193,202,173));
            Place(w*.91f,h+38*s,5,22,10,32,C(177,197,187));
        }


        // Four small, seamless GPU-mipmapped swatches, generated once per observer.
        internal static Texture2D Swatch(int kind)
        {
            const int n=64; const float tau=2*Mathf.PI; var px=new Color32[n*n];
            Color[] dark={C(116,146,102),C(186,164,121),C(69,130,135),C(128,133,119)};
            Color[] light={C(149,169,118),C(210,192,148),C(107,162,158),C(170,166,143)};
            for(int y=0;y<n;y++) for(int x=0;x<n;x++) {
                float u=tau*x/n,v=tau*y/n;
                float strata=Mathf.Sin(2*u+v+.65f*Mathf.Sin(v)), bands=Mathf.Sin(u+4*v+.76f*Mathf.Sin(2*u-v));
                float detail=Hash((kind+1)*91+x+113*y), t;
                if(kind==2){float wave=Mathf.Sin(2*u+7*v+.85f*Mathf.Sin(u-v)); t=.25f+.19f*strata+.40f*Mathf.SmoothStep(0,1,(wave-.55f)*2.3f)*(.4f+.6f*.5f*(1+Mathf.Cos(u+v)));}
                else if(kind==1)t=.47f+.16f*strata+.12f*bands+.25f*(detail-.5f);
                else if(kind==3)t=.43f+.24f*strata+.15f*Mathf.Sin(3*u-2*v)+.17f*(detail-.5f);
                else t=.45f+.23f*strata+.11f*bands+.16f*(detail-.5f);
                px[y*n+x]=Color.Lerp(dark[kind],light[kind],Mathf.Clamp01(t));
            }
            var tex=new Texture2D(n,n,TextureFormat.RGBA32,true) {name="Estuary | terrain swatch "+kind, wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=1};
            tex.SetPixels32(px); tex.Apply(true,true); return tex;
        }
    }
}
