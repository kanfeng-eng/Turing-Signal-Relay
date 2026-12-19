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
        private static readonly float[] RingDistance={0,3,7,12,19,29,45,70};
        private static readonly float[] Crest={0,.8f,2.4f,10.2f,19.5f,28,20,3.7f};
        private static readonly Color[] RingTint={
            C(133,151,111),C(142,149,107),C(121,137,99),C(111,127,95),
            C(101,121,97),C(111,135,116),C(134,155,142),C(158,171,155)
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
        private static float Rear(Vector3 p,float w,float h)
        {
            float x=p.x-.5f*w,z=p.z-.5f*h;
            float bearing=(x*.50f+z*.94f)/Mathf.Max(4,Mathf.Abs(x)+Mathf.Abs(z));
            return Mathf.SmoothStep(0,1,Mathf.InverseLerp(.16f,.56f,bearing));
        }
        private static float Height(int ring,Vector3 p,float w,float h,float s)
        {
            float az=Mathf.Atan2(p.z-.5f*h,p.x-.5f*w), rear=Rear(p,w,h);
            float knuckle=.70f+.23f*Mathf.Sin(3*az+.37f*ring)+.13f*Mathf.Sin(7*az-.36f*ring)+
                .11f*Mathf.Sin(14*az+.65f*ring);
            // An off-axis saddle breaks the crests where the observer looks into
            // the mountain pass. Clamp projected elevation away from board cells.
            float saddle=1-.66f*Mathf.Exp(-Mathf.Pow((az-1.44f-.026f*ring)/.27f,2));
            float lift=(.08f+.92f*rear)*Crest[ring]*knuckle*saddle;
            // At a 55 degree camera tilt the maximum ground projection of this
            // relief is < .65 * ring distance, keeping silhouettes off the board.
            return -.073f+Mathf.Min(lift,.92f*RingDistance[ring])*s;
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
            Vector3 sun=new Vector3(-.49f,.56f,.67f).normalized;
            void Face(Vector3 a,Vector3 b,Vector3 c,Color ca,Color cb,Color cc,float ea,float eb,float ec,int ring) {
                Vector3 up=Vector3.Cross(b-a,c-a).normalized;
                if(up.y<0) up=-up;
                float strength=Rear((a+b+c)/3f,w,h)*Mathf.SmoothStep(0,1,(ring-1)*.68f);
                float sunward=Mathf.Max(0,Vector3.Dot(up,sun));
                float shade=Mathf.Lerp(.88f+.18f*sunward,.63f+.51f*sunward,strength);
                // A muted exposed rock color defines the steeper mountain faces
                // without outlining or artificially banding the foreground.
                float rock=strength*Mathf.SmoothStep(0,.44f,(1-up.y)*1.8f)*.77f;
                Color stone=Color.Lerp(C(89,104,91),C(147,153,134),sunward);
                ca=Color.Lerp(ca,stone,rock); cb=Color.Lerp(cb,stone,rock); cc=Color.Lerp(cc,stone,rock);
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
            var prefab=Resources.Load<GameObject>("Relay3D/mountain_A_grass_cc0");
            if(prefab==null) return;
            int ordinal=0;
            float Bed(int ring,float x,float z)
            {
                float distance=RingDistance[ring]*s;
                int side=x>w?1:2;
                float fraction=side==1?(z+distance)/(h+2*distance):(w+distance-x)/(w+2*distance);
                float placement=(side+Mathf.Clamp(fraction,0,.9999f))*(ContourSides/4);
                int lower=Mathf.FloorToInt(placement);
                // Match the exact piecewise-linear contour used by the mesh, so
                // the FBX base is buried even when its bounding box is uneven.
                return Mathf.Lerp(Height(ring,Contour(lower,w,h,distance),w,h,s),
                    Height(ring,Contour(lower+1,w,h,distance),w,h,s),placement-lower);
            }
            void Hide(GameObject item) {
                item.SetActive(false);
                if(Application.isPlaying) Object.Destroy(item); else Object.DestroyImmediate(item);
            }
            void Place(float x,float z,int ring,float span,float peakHeight,float angle)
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
                var p=P(x,Bed(ring,x,z)-.71f*peakHeight*s,z);
                item.transform.localPosition=p-new Vector3(offset.x*horizontal,
                    (bounds.min.y-item.transform.position.y)*vertical,offset.z*horizontal);
                foreach(var r in renderers) {
                    r.shadowCastingMode=ShadowCastingMode.Off; r.receiveShadows=false;
                    r.lightProbeUsage=LightProbeUsage.Off; r.reflectionProbeUsage=ReflectionProbeUsage.Off;
                }
            }
            Place(w*.19f,h+19*s,4,18,8.9f,-26);
            Place(w*.76f,h+19*s,4,19,10.5f,58);
            Place(w+12*s,h*.74f,3,13,7.3f,116);
            Place(w*.91f,h+29*s,5,17,8.7f,32);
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
