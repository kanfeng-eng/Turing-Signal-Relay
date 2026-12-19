using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TuringSignalRelay
{
    // All geometry here is presentation only, outside the authoritative rectangle.
    // A single opaque vertex-colour mesh draws the tide, headlands, pines and chart house.
    internal static class EstuaryBackdrop
    {
        private static Color C(byte r, byte g, byte b) => new Color32(r, g, b, 255);
        static readonly Color Tide = C(66,121,124), Foam = C(179,205,187), Basalt = C(73,92,89);
        static readonly Color Strata = C(140,128,105), Lichen = C(159,162,113), Heath = C(116,143,106);
        static readonly Color Pine = C(55,94,81), PineTip = C(97,128,102);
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
            var mesh=b.Mesh("Estuary | morning inversion"); Mount(tr,mesh,palette); tr.gameObject.layer=31; return mesh;
        }
        static Vector3 Ellipse(Vector3 p,float x,float z,float angle)
        {
            float co=Mathf.Cos(angle),si=Mathf.Sin(angle); return p+P(x*co-z*si,0,x*si+z*co);
        }
        // Faceted layered caps: thin chalk seams, broken bluff edges, flat heath on top.
        static void Islet(Batch b,float cx,float cz,float rx,float rz,float height,float angle,int seed,int trees,bool hut=false)
        {
            const int sides=13; var rim=new Vector3[6,sides];
            float[] spread={1.14f,1.04f,1f,.91f,.88f,.76f}; float[] level={-.96f,-.72f,-.49f,.36f,.47f,.90f};
            var center=P(cx,0,cz); Color[] layers={Foam,C(108,153,142),Basalt,Strata,C(188,168,128),Heath};
            for(int j=0;j<sides;j++)
            {
                float a=j*(Mathf.PI*2/sides), noise=.86f+.22f*Hash(seed+j);
                for(int k=0;k<6;k++){
                    var p=Ellipse(center,rx*noise*spread[k]*Mathf.Cos(a),rz*noise*spread[k]*Mathf.Sin(a),angle);
                    p.y=k<3?level[k]:-.48f+height*(level[k]+.10f*Hash(seed+3*j)); rim[k,j]=p;
                }
            }
            for(int j=0;j<sides;j++)
            {
                int n=(j+1)%sides; float shade=.85f+.15f*Hash(seed+j*5);
                for(int k=0;k<5;k++) b.Quad(rim[k,j],rim[k,n],rim[k+1,n],rim[k+1,j],layers[k]*shade,layers[k+1]*shade);
                b.Tri(rim[5,j],rim[5,n],center+Vector3.up*(height-.43f),Heath*shade,Heath*shade,Color.Lerp(Heath,Lichen,Hash(seed+j)));
            }
            for(int j=0;j<trees;j++) {
                float a=Hash(seed+11*j+8)*6.283185f, r=.65f*Mathf.Sqrt(Hash(seed+19*j+5));
                var p=Ellipse(center,r*rx*Mathf.Cos(a),r*rz*Mathf.Sin(a),angle);
                p.y=height*.94f-.46f; Conifer(b,p,(.15f+.13f*Hash(seed+29*j))*Mathf.Min(rx,rz)+.48f,seed+j);
            }
            if(hut) Hut(b,center+Vector3.up*(height-.35f),Mathf.Min(rx,rz)*.29f);
        }
        static void Conifer(Batch b,Vector3 p,float h,int seed)
        {
            // Three overlapping angular boughs, no transparencies or billboards.
            for(int k=0;k<3;k++)
            {
                float r=h*(.28f-.055f*k), y=h*(.08f+.206f*k);
                for(int j=0;j<5;j++) {
                    float a=(j+.22f*k)*1.256637f+Hash(seed)*2f, d=a+1.256637f;
                    var u=p+P(r*Mathf.Cos(a),y,r*Mathf.Sin(a)); var v=p+P(r*Mathf.Cos(d),y,r*Mathf.Sin(d));
                    Color q=Color.Lerp(Pine,PineTip,.12f+.38f*(1f+Mathf.Cos(a+1f))+.07f*k);
                    b.Tri(u,v,p+Vector3.up*(y+h*(.54f-.03f*k)),q*.91f,q*.91f,q);
                }
            }
        }
        static void Hut(Batch b,Vector3 p,float s)
        {
            Color wall=C(207,178,124),end=C(163,143,109),roof=C(114,92,76);
            Vector3 a=p+P(-s,0,-s*.65f), d=p+P(s,0,-s*.65f), e=p+P(s,0,s*.65f), f=p+P(-s,0,s*.65f), up=Vector3.up*(s*.91f);
            b.Quad(a,d,d+up,a+up,end,wall); b.Quad(d,e,e+up,d+up,end,end); b.Quad(e,f,f+up,e+up,end,wall); b.Quad(f,a,a+up,f+up,end,end);
            Vector3 r=p+P(-s,s*1.43f,0),t=p+P(s,s*1.43f,0);
            b.Quad(a+up,d+up,t,r,roof,roof*1.12f); b.Quad(e+up,f+up,r,t,roof*.78f,roof); b.Tri(f+up,a+up,r,end,end,wall); b.Tri(d+up,e+up,t,end,end,wall);
        }
        internal static Mesh Build(Transform parent,float w,float h,Material palette)
        {
            var b=new Batch(); float s=Mathf.Min(w,h)/96f;
            // Quiet tidal shelf around (never on top of) the board.
            float x=w*.32f+4*s,z=h*.34f+4*s, y=-1.0f;
            Vector3[] a={P(0,y,0),P(w,y,0),P(w,y,h),P(0,y,h)};
            Vector3[] f={P(-x,y,-z),P(w+x,y,-z),P(w+x,y,h+z),P(-x,y,h+z)};
            for(int j=0;j<4;j++){int n=(j+1)%4; b.Quad(a[j],a[n],f[n],f[j],Tide,C(105,151,148),1,1);}
            // Distinct headlands, not a mountain wall. Foreground vegetation is kept short.
            Islet(b,w*.22f,h+13*s,16*s,8*s,8*s,-.12f,83,19);
            Islet(b,w*.61f,h+6.5f*s,10.5f*s,4.8f*s,2.8f*s,.02f,52,8,true);
            Islet(b,w*.90f,h+17*s,17*s,10*s,9*s,.12f,238,18);
            Islet(b,w+9.8f*s,h*.82f,6.5f*s,12*s,4.4f*s,.13f,712,12);
            Islet(b,w+6.8f*s,h*.39f,4.5f*s,8.7f*s,2.5f*s,-.1f,263,7);
            Islet(b,-11*s,h*.74f,7*s,17*s,3.4f*s,-.04f,125,12);
            Islet(b,-5.8f*s,h*.29f,3.6f*s,8.5f*s,1.7f*s,.08f,82,6);
            Islet(b,w*.21f,-7*s,8.5f*s,4.5f*s,1.1f*s,.08f,93,3);
            Islet(b,w*.77f,-5.4f*s,8*s,3.05f*s,.95f*s,0,138,4);
            var m=b.Mesh("Estuary | tidewater, layered granite, conifers and chart house"); Mount(parent,m,palette); return m;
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
