using System;
using UnityEngine;
using static TuringSignalRelay.BenchMesh;

namespace TuringSignalRelay
{
    internal static class FieldWorks
    {
        static readonly Color wood=C(0x72442c), oak=C(0xa77342), rope=C(0xe9c78b), iron=C(0x354545), brass=C(0xd7a354);
        public static readonly Color Mint=C(0x4ad6b2), Violet=C(0xb565d9);
        public static Color Team(int side) => C(side==0?0xc84b31:side==1?0x2d6e9e:0xd29b51);
        public static Vector3 At(ObserverEntity e) => V(e.x+.5f,0,e.y+.5f);
        public static bool Open(string activity) => activity!=null && activity.EndsWith(":available",StringComparison.Ordinal);
        public static bool Crossing(string a) => a!=null && (a.StartsWith("BuiltBridge:",StringComparison.Ordinal) ||
            a.StartsWith("Ferry:",StringComparison.Ordinal) || a.StartsWith("RopeBridge:",StringComparison.Ordinal) ||
            a.StartsWith("ChainBridge:",StringComparison.Ordinal));

        public static void Building(BenchMesh m,BenchMesh shade,ObserverEntity e,bool across,bool compact)
        {
            string a=e.activity;
            if(string.IsNullOrEmpty(a) && e.label=="HQ") a="headquarters";
            if(string.IsNullOrEmpty(a) && e.label!=null && e.label.StartsWith("Depot",StringComparison.Ordinal)) a="depot";
            Vector3 p=At(e);
            Color team=Team(e.side);
            if(Crossing(a))
            {
                Span(m,p,a,across);
                for(int k=-1;k<=1;k+=2)
                {
                    var bank=p+(across?V(k*.932f,0,0):V(0,0,k*.932f));
                    shade.Shadow(bank+Vector3.up*.016f,across?.53f:.839f,across?.839f:.53f,.67f);
                }
                if(Open(a) && !a.StartsWith("Ferry:",StringComparison.Ordinal))
                    shade.Shadow(p+V(.055f,.013f,-.095f),across?1.52f:.91f,across?.91f:1.52f,.67f);
                return;
            }
            if(a=="relay")
            {
                RiverBench.Tower(m,shade,p,team);
                shade.Shadow(p+V(.16f,.021f,-.17f),1.37f,1.14f,.48f);
                m.Box(p+V(0,2.194f,0),V(1.53f,.044f,.187f),C(0xf0ca85),2);
                return;
            }
            if(a=="headquarters" || a=="report")
            {
                float s=(a=="headquarters"?1.52f:.89f)*(compact?.71f:1);
                Vector3 P(float x,float y,float z)=>p+V(x,y,z)*s;
                shade.Shadow(p+Vector3.up*.012f,2.1f*s,1.58f*s,.58f);
                m.Box(P(0,.054f,0),V(2.21f,.149f,1.77f)*s,wood,3);
                for(int i=-3;i<=3;i++) m.Box(P(i*.302f,.144f,0),V(.29f,.062f,1.73f)*s,oak,3);
                m.Box(P(0,.421f,0),V(1.78f,.53f,1.343f)*s,C(0xb69b68),0);
                for(int k=-1;k<=1;k+=2)
                {
                    m.Face(P(-.91f,.675f,k*.68f),P(.91f,.675f,k*.68f),P(0,1.41f,k*.68f),rope,0);
                    m.Quad(P(0,1.42f,-.794f),P(0,1.42f,.794f),P(1.018f*k,.611f,.794f),P(1.018f*k,.611f,-.794f),C(0xe6cd98),0);
                    m.Quad(P(0,1.435f,-.167f),P(0,1.435f,.167f),P(1.025f*k,.622f,.167f),P(1.025f*k,.622f,-.167f),team,2);
                    m.Beam(P(0,1.44f,k*.794f),P(-1.027f,.622f,k*.794f),.043f*s,.052f*s,wood);
                    m.Beam(P(0,1.44f,k*.794f),P(1.027f,.622f,k*.794f),.043f*s,.052f*s,wood);
                    m.Beam(P(.26f*k,1.235f,-.68f),P(.26f*k,.166f,-.713f),.061f*s,.062f*s,wood);
                    m.Beam(P(.988f*k,.615f,-.685f),P(1.3f*k,.018f,-.94f),.027f*s,.027f*s,rope,0);
                }
                m.Box(P(0,.525f,-.695f),V(.463f,.719f,.021f)*s,iron,2);
                m.Beam(P(-.882f,.083f,.55f),P(-.882f,2.256f,.55f),.057f*s,.057f*s,brass,1);
                m.Beam(P(-1.323f,2.05f,.55f),P(-.46f,2.05f,.55f),.055f*s,.055f*s,wood);
                m.Box(P(-1.126f,1.454f,.55f),V(.445f,.985f,.045f)*s,team,2);
                m.Box(P(-1.126f,1.124f,.55f),V(.45f,.093f,.051f)*s,rope,0);
                m.Oval(P(-.882f,2.265f,.55f),Vector3.one*.076f*s,rope,6,3,6);
                return;
            }
            if(a!="depot" && a!="central-depot" && a!="airdrop") return;
            float scale=a=="airdrop"?.72f:compact?.64f:1;
            // Leave the approach to an adjacent crossing clear.
            m.Box(p+V(0,.06f,0),V(1.27f,.127f,.93f)*scale,wood,3);
            for(int i=-2;i<=2;i++) m.Box(p+V(i*.245f,.142f,0)*scale,V(.217f,.053f,.91f)*scale,oak,3);
            for(int i=0;i<3;i++)
            {
                Vector3 q=p+V(i==2?0:i*.572f-.286f,i==2?.83f:.39f,0)*scale;
                m.Box(q,V(.543f,.426f,.721f)*scale,i==2?C(0xbb8b55):C(0x986036),3);
                for(int k=-1;k<=1;k+=2) m.Box(q+V(k*.172f,0,0)*scale,V(.053f,.439f,.742f)*scale,brass,1);
                m.Box(q+V(0,.076f,-.37f)*scale,V(.142f,.103f,.021f)*scale,iron,2);
            }
            m.Box(p+V(0,1.061f,0)*scale,V(.551f,.05f,.245f)*scale,team,2);
            if(a=="airdrop") for(int k=-1;k<=1;k+=2)
                m.Beam(p+V(k*.51f,.21f,-.39f)*scale,p+V(-k*.24f,1.14f,-.39f)*scale,.047f,.043f,rope,0);
            shade.Shadow(p+Vector3.up*.014f,scale*1.23f,scale*.89f,.5f);
        }

        static void Span(BenchMesh m,Vector3 p,string a,bool across)
        {
            Vector3 P(float x,float y,float z)=>p+(across?V(z,y,-x):V(x,y,z));
            void Beam(Vector3 v,Vector3 w,float width,float depth,Color c,int f=3)=>m.Beam(v,w,width,depth,c,f);
            bool ferry=a.StartsWith("Ferry:",StringComparison.Ordinal);
            bool chain=a.StartsWith("RopeBridge:",StringComparison.Ordinal) || a.StartsWith("ChainBridge:",StringComparison.Ordinal);
            bool open=Open(a);
            if(!open && !ferry) {
                for(int s=-1;s<=1;s+=2)
                {
                    for(int k=-1;k<=1;k+=2)
                    {
                        m.Rod(P(k*.49f,0,s*.78f),P(k*.49f,.444f,s*.78f),.069f,wood,6,3);
                        m.Rod(P(k*.49f,.284f,s*.78f),P(k*.49f,.419f,s*.78f),.081f,C(0xd97a43),6,2);
                    }
                    Beam(P(-.49f,.31f,s*.78f),P(.49f,.31f,s*.78f),.041f,.035f,rope,0);
                }
                return;
            }
            if(ferry)
            {
                for(int s=-1;s<=1;s+=2)
                {
                    for(int i=0;i<4;i++) Beam(P(-.524f,.052f,s*(.449f+.136f*i)),P(.524f,.052f,s*(.449f+.136f*i)),.128f,.103f,i==3?C(0xe2b578):oak);
                    for(int k=-1;k<=1;k+=2) m.Rod(P(k*.46f,0,s*.45f),P(k*.46f,.328f,s*.45f),.072f,wood,6,3);
                    Beam(P(-.473f,.24f,s*.45f),P(-.66f,.073f,s*.91f),.037f,.037f,rope,0);
                }
                m.Rod(P(.48f,0,.47f),P(.48f,1.32f,.47f),.043f,wood,6,3);
                float h=open?1.25f:.586f;
                m.Quad(P(.49f,h,.46f),P(.49f,h-.261f,.46f),P(.94f,h-.319f,.46f),P(.94f,h-.05f,.46f),open?Mint:iron,open?6:0);
                if(open) for(int i=-1;i<=1;i++) Beam(P(-.115f,.073f,.215f*i),P(.115f,.073f,.215f*i),.066f,.039f,Mint,6);
                return;
            }
            float r=chain?.315f:.536f;
            for(int i=-6;i<=6;i++)
            {
                float z=i*.156f;
                Beam(P(-r,.057f,z),P(r,.057f,z),chain?.111f:.148f,.087f,i%6==0?C(0xdab274):i%3==0?oak:C(0x825438));
                if(!chain) for(int k=-1;k<=1;k+=2)
                    m.Rod(P(k*.402f,.1f,z),P(k*.402f,.113f,z),.023f,iron,5,1);
            }
            for(int s=-1;s<=1;s+=2)
            {
                float x=s*r;
                Beam(P(x,-.019f,-1),P(x,-.019f,1),.091f,.141f,chain?iron:wood);
                for(int k=-1;k<=1;k+=2)
                {
                    float h=chain?1.04f:.57f;
                    Beam(P(x,-.04f,k*.94f),P(x,h,k*.94f),.12f,.126f,chain?iron:wood);
                    Beam(P(x,h-.047f,k*.94f),P(x,h+.018f,k*.94f),.168f,.167f,C(0xecc789),2);
                }
                Vector3 Wire(float t)=>P(x,chain?.476f+.53f*t*t:.479f-.075f*Mathf.Abs(Mathf.Sin(t*Mathf.PI*2)),.94f*t);
                for(int i=-4;i<4;i++)
                {
                    Beam(Wire(i*.25f),Wire((i+1)*.25f),.041f,.038f,chain?iron:rope,chain?1:0);
                    if(i%2==0) Beam(Wire(i*.25f),P(x,.08f,.235f*i),chain?.032f:.071f,.047f,chain?iron:wood);
                }
            }
        }

        public static void Zone(BenchMesh m,Vector3 p,float w,float h,float progress,int owner,bool hub)
        {
            var hue=Team(owner);
            var q=p+V(-w*.5f,.042f,-h*.5f);
            for(int k=0;k<4;k++)
            {
                Vector3 delta=k==0?Vector3.right*w:k==1?Vector3.forward*h:k==2?Vector3.left*w:Vector3.back*h;
                m.Beam(q,q+delta,.179f,.061f,iron,1);
                m.Beam(q+Vector3.up*.038f,q+delta+Vector3.up*.038f,.127f,.026f,brass,1);
                var start=q+Vector3.up*.066f;
                m.Beam(start,start+delta*Mathf.Clamp01(progress*4-k),.145f,.028f,hue,6);
                m.Rod(q,q+Vector3.up*.26f,.138f,iron,6,1,.099f);
                m.Rod(q+Vector3.up*.262f,q+Vector3.up*.399f,.112f,owner>=0?hue:rope,6,6);
                q+=delta;
            }
            if(!hub) return;
            for(int i=0;i<32;i++)
            {
                Vector3 A(float j)=>p+V(0,.113f,0)+Rad(j*Mathf.PI/16)*1.27f;
                m.Beam(A(i),A(i+1),.069f,.023f,brass,1);
                if(progress*32>i) m.Beam(A(i)+Vector3.up*.025f,A(Mathf.Min(i+1,progress*32))+Vector3.up*.025f,.112f,.025f,hue,6);
            }
        }
    }
}
