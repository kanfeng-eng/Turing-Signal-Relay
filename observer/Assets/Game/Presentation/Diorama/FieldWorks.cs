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
        public const float HqDipoleApex = 1.52f * 2.76f;

        public static void Building(BenchMesh m,BenchMesh shade,ObserverEntity e,bool across,bool compact,bool stageMode=false,bool constructing=false)
        {
            string a=e.activity;
            if(string.IsNullOrEmpty(a) && e.label=="HQ") a="headquarters";
            if(string.IsNullOrEmpty(a) && e.label!=null && e.label.StartsWith("Depot",StringComparison.Ordinal)) a="depot";
            Vector3 p=At(e);
            Color team=Team(e.side);
            if(Crossing(a))
            {
                Span(m,p,a,across,stageMode,constructing);
                for(int k=-1;k<=1;k+=2)
                {
                    var bank=p+(across?V(k*.932f,0,0):V(0,0,k*.932f));
                    shade.Shadow(bank+Vector3.up*.016f,across?.53f:.839f,across?.839f:.53f,.67f);
                }
                if((Open(a) || (stageMode && constructing)) && !a.StartsWith("Ferry:",StringComparison.Ordinal))
                    shade.Shadow(p+V(.055f,.013f,-.095f),across?1.52f:.91f,across?.91f:1.52f,Open(a)?.67f:.42f);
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
                bool isHq=a=="headquarters";
                float s=(isHq?1.52f:.89f)*(compact?.71f:1);
                Vector3 P(float x,float y,float z)=>p+V(x,y,z)*s;
                shade.Shadow(p+Vector3.up*.012f,(stageMode && isHq?2.25f:2.1f)*s,(stageMode && isHq?1.76f:1.58f)*s,.58f);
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
                if(stageMode && isHq)
                {
                    // Model 5: Main HQ Wooden Communications Porch + Roof Crossed Dipole Array + 25-deg Wide Battle Banner
                    m.Box(P(0,.078f,-1.04f),V(1.16f,.13f,.42f)*s,oak,3);
                    for(int k=-1;k<=1;k+=2)
                        m.Beam(P(k*.48f,.14f,-1.18f),P(k*.48f,.92f,-1.18f),.068f*s,.068f*s,wood,3);
                    m.Quad(P(-.58f,1.06f,-.68f),P(.58f,1.06f,-.68f),P(.58f,.89f,-1.24f),P(-.58f,.89f,-1.24f),oak,3);
                    m.Box(P(0,.95f,-1.22f),V(.52f,.10f,.045f)*s,team,2);

                    // Roof Crossed Directional Dipole Radio Antenna Array (anchor at y = 2.76f * s)
                    m.Box(P(0,1.46f,0),V(.28f,.10f,.28f)*s,iron,2);
                    m.Rod(P(0,1.48f,0),P(0,2.76f,0),.042f*s,brass,4,1,.026f*s);
                    m.Beam(P(-0.76f,2.58f,0),P(0.76f,2.58f,0),.034f*s,.034f*s,brass,1);
                    m.Beam(P(0,2.42f,-0.68f),P(0,2.42f,0.68f),.032f*s,.032f*s,brass,1);
                    for(int k=-1;k<=1;k+=2)
                    {
                        m.Oval(P(k*.76f,2.58f,0),Vector3.one*.056f*s,C(0xf4ecd2),4,2,6);
                        m.Oval(P(0,2.42f,k*.68f),Vector3.one*.052f*s,C(0xf4ecd2),4,2,6);
                    }
                    m.Oval(P(0,2.78f,0),Vector3.one*.076f*s,Mint,4,2,6);

                    // 25-degree tilted wide wind-swept battle banner
                    Vector3 mastBase=P(-.98f,.085f,.58f);
                    float tilt=25f*Mathf.Deg2Rad;
                    float dirX=e.side==1?1f:-1f;
                    Vector3 mastAxis=new Vector3(dirX*Mathf.Sin(tilt),Mathf.Cos(tilt),.12f).normalized;
                    Vector3 mastTop=mastBase+mastAxis*(2.65f*s);
                    m.Rod(mastBase,mastTop,.050f*s,brass,4,1,.034f*s);
                    m.Oval(mastTop+mastAxis*(.05f*s),Vector3.one*.082f*s,C(0xf5d78e),4,2,6);
                    Vector3 flagRootUpper=mastBase+mastAxis*(2.48f*s);
                    Vector3 flagRootLower=mastBase+mastAxis*(1.74f*s);
                    Vector3 windMid=new Vector3(-dirX*.54f,.06f,.11f)*s;
                    Vector3 windTip=new Vector3(-dirX*1.08f,-.04f,.03f)*s;
                    m.Quad(flagRootUpper,flagRootLower,flagRootLower+windMid,flagRootUpper+windMid,team,2);
                    m.Quad(flagRootUpper+windMid,flagRootLower+windMid,flagRootLower+windTip+Vector3.up*(.07f*s),flagRootUpper+windTip-Vector3.up*(.05f*s),Color.Lerp(team,C(0xf6ecd2),.14f),2);
                    m.Beam(flagRootUpper,flagRootUpper+windTip-Vector3.up*(.05f*s),.030f*s,.030f*s,brass,1);
                    return;
                }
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

        static void Span(BenchMesh m,Vector3 p,string a,bool across,bool stageMode=false,bool constructing=false)
        {
            Vector3 P(float x,float y,float z)=>p+(across?V(z,y,-x):V(x,y,z));
            void Beam(Vector3 v,Vector3 w,float width,float depth,Color c,int f=3)=>m.Beam(v,w,width,depth,c,f);
            bool ferry=a.StartsWith("Ferry:",StringComparison.Ordinal);
            bool chain=a.StartsWith("RopeBridge:",StringComparison.Ordinal) || a.StartsWith("ChainBridge:",StringComparison.Ordinal);
            bool open=Open(a);
            if(!open && !ferry)
            {
                if(stageMode)
                {
                    // Upgraded masonry-and-oak abutments + active cantilever construction timber truss during buildBridge
                    for(int s=-1;s<=1;s+=2)
                    {
                        m.Box(P(0,.055f,s*.85f),V(1.12f,.14f,.26f),C(0x6d6b63),4);
                        for(int k=-1;k<=1;k+=2)
                        {
                            m.Rod(P(k*.49f,0,s*.78f),P(k*.49f,.48f,s*.78f),.072f,wood,5,3);
                            m.Rod(P(k*.49f,.32f,s*.78f),P(k*.49f,.46f,s*.78f),.084f,brass,5,1);
                        }
                        Beam(P(-.49f,.34f,s*.78f),P(.49f,.34f,s*.78f),.044f,.038f,rope,0);
                        if(constructing)
                        {
                            for(int k=-1;k<=1;k+=2)
                            {
                                Beam(P(k*.44f,.065f,s*.84f),P(k*.44f,.088f,s*.18f),.086f,.092f,wood,3);
                                Beam(P(k*.44f,.45f,s*.78f),P(k*.44f,.09f,s*.21f),.046f,.046f,brass,1);
                            }
                            for(int i=0;i<3;i++)
                            {
                                float z=s*(.68f-i*.21f);
                                Beam(P(-.48f,.095f,z),P(.48f,.095f,z),.135f,.060f,i==2?C(0xe6be7a):oak,3);
                            }
                            m.Oval(P(0,.21f,s*.18f),Vector3.one*.062f,C(0xffd269),4,2,6);
                        }
                    }
                    return;
                }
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

        // Model 1: Central Joint Communication Hub (walkable inlaid brass-and-slate compass disc <= 0.12f + 4 corner binding posts + Red/Blue triple porcelain lamps)
        public static void JointHub(BenchMesh m,Vector3 p,float redProgress,float blueProgress,bool openForMaterials,float ticks,bool motion)
        {
            // Low-profile walkable octagonal slate-and-brass compass plinth (strictly height <= 0.12f)
            m.Rod(p+Vector3.up*.008f,p+Vector3.up*.044f,1.48f,C(0x4a524e),8,4,1.42f);
            m.Rod(p+Vector3.up*.044f,p+Vector3.up*.068f,1.38f,brass,8,1,1.33f);
            m.Rod(p+Vector3.up*.068f,p+Vector3.up*.084f,1.26f,C(0x2f3a39),8,4,1.23f);
            for(int j=0;j<8;j++)
            {
                float a=j*Mathf.PI*.25f;
                Vector3 dir=Rad(a), perp=Rad(a+Mathf.PI*.5f)*.105f;
                Vector3 tip=p+Vector3.up*.094f+dir*(j%2==0?1.16f:.76f);
                Vector3 center=p+Vector3.up*.098f;
                m.Face(center,center+perp,tip,j==2?C(0xc84b31):C(0xf2d188),1);
                m.Face(center,tip,center-perp,brass,1);
            }
            m.Rod(p+Vector3.up*.084f,p+Vector3.up*.114f,.18f,brass,6,1,.14f);

            // Center guide ring lit once hub opens for material delivery at tick >= 5400
            if(openForMaterials)
            {
                float pulse=motion?.86f+.14f*Mathf.Sin(ticks*.28f):1f;
                Color ringCol=Color.Lerp(C(0x8a7545),C(0xffe08a),pulse);
                for(int i=0;i<8;i++)
                {
                    Vector3 d0=Rad(i*Mathf.PI*.25f), d1=Rad((i+1)*Mathf.PI*.25f);
                    m.Quad(p+Vector3.up*.090f+d0*1.02f,p+Vector3.up*.090f+d0*1.12f,
                           p+Vector3.up*.090f+d1*1.12f,p+Vector3.up*.090f+d1*1.02f,ringCol,6);
                }
            }

            // Outer 4 corners low brass binding posts at (46.8..49.2) => p + (±1.2, 0, ±1.2)
            for(int sx=-1;sx<=1;sx+=2)
            for(int sz=-1;sz<=1;sz+=2)
            {
                Vector3 post=p+V(sx*1.20f,0,sz*1.20f);
                m.Rod(post,post+Vector3.up*.36f,.105f,brass,4,1,.080f);
                m.Oval(post+Vector3.up*.40f,Vector3.one*.082f,openForMaterials?C(0xfff0ba):C(0x9da59e),4,2,openForMaterials?6:2);
                Vector3 rimAnchor=p+V(sx*.88f,.055f,sz*.88f);
                Vector3 perp=new Vector3(-sz,0,sx).normalized*.035f;
                m.Quad(post+Vector3.up*.055f-perp,post+Vector3.up*.055f+perp,rimAnchor+perp,rimAnchor-perp,brass,1);
            }

            // West (Red side 0) and East (Blue side 1) triple self-illuminated porcelain progress lamps (1/3, 2/3, 3/3)
            for(int side=0;side<2;side++)
            {
                float prog=Mathf.Clamp01(side==0?redProgress:blueProgress);
                float sx=side==0?-1.34f:1.34f;
                Color activeCol=side==0?C(0xff785a):C(0x64c8ff);
                if(prog>=.96f) activeCol=Color.Lerp(activeCol,C(0xffe484),.45f);
                m.Box(p+V(sx,.035f,0),V(.18f,.055f,1.28f),iron,2);
                for(int tier=0;tier<3;tier++)
                {
                    float threshold=(tier+1)/3f-.04f;
                    bool lit=prog>=threshold;
                    Vector3 lamp=p+V(sx,0,(tier-1)*.46f);
                    m.Rod(lamp+Vector3.up*.06f,lamp+Vector3.up*.21f,.105f,brass,4,1,.088f);
                    m.Oval(lamp+Vector3.up*.26f,V(.086f,.102f,.086f),lit?activeCol:C(0x2e393a),4,2,lit?6:2);
                }
            }
        }

        // Model 2: Signalman Field Tripod Whip Antenna + Walnut Transmitter Box + Status Porcelain Bead + Decode Golden Cipher Tape
        public static void FieldRadioStation(BenchMesh m,Vector3 unitPos,float yaw,bool suppressed,bool decoding,int side,float ticks,bool motion)
        {
            Quaternion rot=Quaternion.Euler(0,yaw,0);
            Vector3 p=unitPos+rot*V(.36f,0,.06f);
            Vector3 apex=p+Vector3.up*.43f;
            for(int k=0;k<3;k++)
            {
                Vector3 foot=p+rot*Rad(k*Mathf.PI*2f/3f+.25f)*.21f;
                m.Rod(foot,apex,.018f,brass,3,1,.014f);
            }
            m.Box(apex+Vector3.up*.065f,V(.25f,.135f,.19f),wood,3,rot);
            m.Box(apex+rot*V(0,.072f,.098f),V(.20f,.095f,.018f),iron,2,rot);
            m.Box(apex+rot*V(-.065f,.142f,0),V(.085f,.022f,.14f),Team(side),2,rot);
            Vector3 whipBase=apex+rot*V(.075f,.13f,-.03f);
            Vector3 whipTop=whipBase+rot*V(.04f,.86f,-.05f);
            m.Rod(whipBase,whipTop,.016f,brass,4,1,.008f);
            float pulse=motion?.85f+.15f*Mathf.Sin(ticks*.5f):1f;
            Color bead=suppressed?Violet:decoding?Color.Lerp(C(0xffc94d),C(0xfff4b8),pulse):Mint;
            m.Oval(whipTop,Vector3.one*(decoding?.068f:.054f),bead,4,2,6);

            if(decoding)
            {
                Vector3 s0=apex+rot*V(.02f,.06f,.10f);
                Vector3 s1=apex+rot*V(.03f,.02f,.22f);
                Vector3 s2=apex+rot*V(.05f,-.09f,.32f);
                Vector3 s3=apex+rot*V(.04f,-.22f,.39f);
                Vector3 w=rot*V(.055f,0,0);
                Color tapeGlow=Color.Lerp(C(0xf7d26a),C(0xfff3be),pulse);
                m.Quad(s0-w,s0+w,s1+w,s1-w,tapeGlow,6);
                m.Quad(s1-w,s1+w,s2+w,s2-w,C(0xffe082),6);
                m.Quad(s2-w,s2+w,s3+w,s3-w,tapeGlow,6);
            }
        }

        // Zero-GC ReadOnlySpan parsers for message carrier/decoded state and unit carried materials
        public static void ParseMessageLabel(string label,out int carrierId,out bool decoded)
        {
            carrierId=-1;
            decoded=false;
            if(string.IsNullOrEmpty(label)) return;
            ReadOnlySpan<char> span=label.AsSpan();
            int cIdx=span.IndexOf("携带者 ".AsSpan(),StringComparison.Ordinal);
            if(cIdx>=0)
            {
                ReadOnlySpan<char> rest=span.Slice(cIdx+4);
                int end=0;
                while(end<rest.Length && (rest[end]=='-' || (rest[end]>='0' && rest[end]<='9'))) end++;
                if(end>0) int.TryParse(rest.Slice(0,end),out carrierId);
            }
            int dIdx=span.IndexOf("已译电 ".AsSpan(),StringComparison.Ordinal);
            if(dIdx>=0)
            {
                ReadOnlySpan<char> rest=span.Slice(dIdx+4);
                decoded=rest.StartsWith("True".AsSpan(),StringComparison.OrdinalIgnoreCase);
            }
        }

        public static int ParseUnitMaterials(string label)
        {
            if(string.IsNullOrEmpty(label)) return 0;
            ReadOnlySpan<char> span=label.AsSpan();
            int idx=span.IndexOf("器材 ".AsSpan(),StringComparison.Ordinal);
            if(idx<0) return 0;
            ReadOnlySpan<char> rest=span.Slice(idx+3);
            int end=0;
            while(end<rest.Length && rest[end]>='0' && rest[end]<='9') end++;
            return end>0 && int.TryParse(rest.Slice(0,end),out int count)?count:0;
        }

        // Model 3A: Three-Tier Ground Dispatches (37.5pt Secret Cipher Chest + Beacon, 20pt Twin-Horn Broadcast Column, 15pt Canvas Mail Pouch)
        public static void GroundDispatch(BenchMesh m,ObserverEntity e,Vector3 p,float ticks,bool motion)
        {
            Color team=Team(e.side);
            string kind=e.shortLabel;
            bool secondTarget=string.IsNullOrEmpty(kind) && e.label!=null && e.label.StartsWith("broadcast",StringComparison.Ordinal);
            if(kind=="密报")
            {
                // 37.5-point Secret Cipher Case: brass-cornered walnut chest + gold wax seal + beacon mast
                m.Box(p+V(0,.14f,0),V(.56f,.22f,.39f),C(0x5b3726),3);
                m.Box(p+V(0,.145f,0),V(.58f,.06f,.41f),brass,1);
                m.Box(p+V(0,.15f,0),V(.14f,.238f,.405f),team,2);
                m.Rod(p+V(0,.252f,0),p+V(0,.278f,0),.095f,C(0xffcf56),6,6);
                Vector3 mast=p+V(.22f,.24f,.13f);
                m.Rod(mast,mast+Vector3.up*.84f,.024f,brass,4,1,.016f);
                float pulse=motion?.84f+.16f*Mathf.Sin(ticks*.38f):1f;
                m.Oval(mast+Vector3.up*.88f,V(.088f,.115f,.088f),Color.Lerp(C(0xffb83d),C(0xfff0ad),pulse),4,2,6);
                return;
            }
            if(kind=="通播" || secondTarget)
            {
                // 20-point Broadcast Pillar: brass plinth + vertical column + twin flared acoustic horns
                float s=secondTarget?.82f:1f;
                m.Rod(p,p+Vector3.up*(.11f*s),.26f*s,iron,6,2,.21f*s);
                m.Rod(p+Vector3.up*(.11f*s),p+Vector3.up*(.92f*s),.052f*s,brass,4,1,.042f*s);
                m.Rod(p+Vector3.up*(.38f*s),p+Vector3.up*(.52f*s),.078f*s,team,4,2);
                for(int dir=-1;dir<=1;dir+=2)
                {
                    Vector3 throat=p+V(dir*.04f,.76f*s,0);
                    Vector3 bell=p+V(dir*.28f,.83f*s,0);
                    m.Rod(throat,bell,.038f*s,brass,5,1,.145f*s);
                }
                m.Oval(p+Vector3.up*(.98f*s),Vector3.one*(.076f*s),Mint,4,2,6);
                return;
            }
            // 15-point Plain Dispatch: tailored canvas mail pouch with leather flap & brass buckle
            m.Box(p+V(0,.115f,0),V(.45f,.165f,.31f),C(0xdfc496),0);
            m.Box(p+V(0,.185f,-.01f),V(.465f,.045f,.29f),C(0x7c4f35),3);
            m.Box(p+V(0,.125f,0),V(.095f,.182f,.326f),team,2);
            m.Box(p+V(0,.135f,.165f),V(.068f,.062f,.022f),brass,1);
        }

        // Model 3B: Smoothly Mounted Carried Dispatch Beacon (eliminates ground integer-tile jumping box!)
        public static void CarriedDispatch(BenchMesh m,Vector3 carrierPos,float yaw,float figureScale,int side,bool isSecret,bool decoded,int slot,float ticks,bool motion)
        {
            Quaternion rot=Quaternion.Euler(0,yaw,0);
            Vector3 anchor=carrierPos+rot*V((slot%2==0?1:-1)*(slot>0?.11f:0f)*figureScale,.84f*figureScale,-.23f*figureScale);
            if(isSecret)
            {
                m.Box(anchor,V(.24f,.12f,.15f)*figureScale,C(0x5b3726),3,rot);
                m.Box(anchor,V(.08f,.13f,.16f)*figureScale,brass,1,rot);
                Vector3 tubeBase=anchor+rot*V(.08f,.06f,0)*figureScale;
                Vector3 tubeTop=tubeBase+Vector3.up*(.36f*figureScale);
                m.Rod(tubeBase,tubeTop,.022f*figureScale,brass,4,1);
                float pulse=motion?.82f+.18f*Mathf.Sin(ticks*.45f):1f;
                if(decoded)
                {
                    // Decoded 37.5pt Secret Dispatch: Emerald-Gold Dual Radiance!
                    m.Oval(tubeTop,Vector3.one*(.082f*figureScale),Color.Lerp(Mint,C(0xb9ffe9),pulse),4,2,6);
                    m.Rod(tubeTop-Vector3.up*(.09f*figureScale),tubeTop-Vector3.up*(.05f*figureScale),.095f*figureScale,C(0xffe078),6,6);
                }
                else
                {
                    m.Oval(tubeTop,Vector3.one*(.074f*figureScale),Color.Lerp(C(0xffbe42),C(0xfff0aa),pulse),4,2,6);
                }
            }
            else
            {
                m.Rod(anchor-rot*Vector3.right*(.13f*figureScale),anchor+rot*Vector3.right*(.13f*figureScale),.052f*figureScale,C(0xe6cfa3),0);
                m.Rod(anchor-rot*Vector3.right*(.03f*figureScale),anchor+rot*Vector3.right*(.03f*figureScale),.058f*figureScale,Team(side),2);
            }
        }

        // Model 3C: Brass-Hooped Timber Supply Crate stacked atop Engineer/Porter backpack when materials > 0
        public static void CarriedCrate(BenchMesh m,Vector3 carrierPos,float yaw,float figureScale,int role,int materials)
        {
            Quaternion rot=Quaternion.Euler(0,yaw,0);
            float y=(role==2?.82f:.75f)*figureScale;
            Vector3 basePos=carrierPos+rot*V(0,y,-.24f*figureScale);
            int layers=materials>=4?2:1;
            for(int i=0;i<layers;i++)
            {
                Vector3 c=basePos+Vector3.up*(i*.135f*figureScale);
                float s=(i==1?.84f:1f)*figureScale;
                m.Box(c,V(.26f,.13f,.18f)*s,C(0xa97442),3,rot);
                for(int k=-1;k<=1;k+=2)
                    m.Box(c+rot*V(k*.085f*s,0,0),V(.028f,.136f,.188f)*s,brass,1,rot);
            }
        }

        // Model 4A: Frontline Contest Stage (4 x 1.20f Brass-Porcelain Survey Bollards + Wave-7 Double Crown + ZoneOverlay + 0.34f 3D Charge Fence)
        public static void StageZone(BenchMesh m,BenchMesh overlay,Vector3 p,float w,float h,float progress,int owner,
            bool captured,bool contested,bool ultimate120,float interruptPulse,float ticks,bool motion)
        {
            Color team=Team(owner);
            float breathe=motion?.5f+.5f*Mathf.Sin(ticks*.55f):.75f;
            float urgentPulse=motion?.5f+.5f*Mathf.Sin(ticks*1.25f):1f;

            // 1. Semi-transparent ZoneOverlay liner (Queue = Transparent-20 = 2980, underneath unit foot shadows!)
            if(overlay!=null)
            {
                Color tint;
                float alpha;
                if(interruptPulse>0.01f)
                {
                    tint=C(0xe03b2a);
                    alpha=.30f*interruptPulse;
                }
                else if(captured)
                {
                    tint=Color.Lerp(team,C(0xc99f4a),.55f);
                    alpha=.08f;
                }
                else if(contested)
                {
                    tint=Color.Lerp(C(0xe8a838),C(0xd96b38),breathe);
                    alpha=.17f+.07f*breathe;
                }
                else if(owner>=0 && progress>0)
                {
                    tint=progress>=.625f?Color.Lerp(team,C(0xffd66b),.35f*urgentPulse):team;
                    alpha=.13f+.15f*progress;
                }
                else
                {
                    tint=ultimate120?C(0xdcb05c):C(0x9da696);
                    alpha=ultimate120?.11f:.075f;
                }
                tint.a=alpha;
                float hw=w*.5f, hh=h*.5f;
                int vi=overlay.VertexCount;
                overlay.Quad(p+V(-hw,.022f,-hh),p+V(-hw,.022f,hh),p+V(hw,.022f,hh),p+V(hw,.022f,-hh),tint,6);
                overlay.SetLastQuadUV();
            }

            // 2. Perimeter survey rail + 0.34f tall 3D 8-second charge fence + 4 corner 1.20f brass-porcelain bollards
            var q=p+V(-w*.5f,.035f,-h*.5f);
            Color lanternColor;
            if(interruptPulse>0.01f) lanternColor=C(0xff4d38);
            else if(captured) lanternColor=Color.Lerp(team,C(0xc89e4c),.45f);
            else if(contested) lanternColor=Color.Lerp(C(0xffbf47),C(0xff7847),breathe);
            else if(owner>=0 && progress>0) lanternColor=progress>=.625f?Color.Lerp(team,C(0xffe17d),.5f*urgentPulse):team;
            else lanternColor=ultimate120?C(0xf2cf7c):rope;

            for(int k=0;k<4;k++)
            {
                Vector3 delta=k==0?Vector3.right*w:k==1?Vector3.forward*h:k==2?Vector3.left*w:Vector3.back*h;
                Vector3 outward=Vector3.Cross(delta.normalized,Vector3.up);
                // Crisp flush inlaid iron & brass survey threshold (no buried underside faces)
                m.Quad(q-outward*.10f,q+outward*.10f,q+delta+outward*.10f,q+delta-outward*.10f,iron,2);
                Vector3 qBrass=q+Vector3.up*.012f;
                m.Quad(qBrass-outward*.065f,qBrass+outward*.065f,qBrass+delta+outward*.065f,qBrass+delta-outward*.065f,brass,1);

                // 0.34f tall 3D stereo charge fence
                float seg=captured?0f:Mathf.Clamp01(progress*4f-k);
                if(seg>0.001f)
                {
                    Vector3 end=q+delta*seg;
                    float fenceH=.14f+.20f*progress;
                    Color fenceCol=progress>=.625f?Color.Lerp(team,C(0xffdc73),.45f+.35f*urgentPulse):team;
                    m.Beam(q+Vector3.up*(fenceH*.5f+.02f),end+Vector3.up*(fenceH*.5f+.02f),.10f,fenceH,fenceCol,6);
                    Vector3 capA=q+Vector3.up*(fenceH+.028f), capB=end+Vector3.up*(fenceH+.028f);
                    m.Quad(capA-outward*.07f,capA+outward*.07f,capB+outward*.07f,capB-outward*.07f,C(0xffe28a),1);
                }
                else if(contested)
                {
                    // 2v2 contested amber corner tension brackets
                    m.Beam(q+Vector3.up*.14f,q+delta*.22f+Vector3.up*.14f,.12f,.09f,lanternColor,6);
                    m.Beam(q+delta*.78f+Vector3.up*.14f,q+delta+Vector3.up*.14f,.12f,.09f,lanternColor,6);
                }
                else if(interruptPulse>0.01f)
                {
                    m.Beam(q+Vector3.up*(.16f*interruptPulse),q+delta+Vector3.up*(.16f*interruptPulse),.14f,.08f*interruptPulse,C(0xff4a36),6);
                }

                // Corner 1.20f Brass-Porcelain Survey Bollard
                m.Rod(q,q+Vector3.up*.18f,.185f,iron,4,2,.145f);
                m.Rod(q+Vector3.up*.18f,q+Vector3.up*.88f,.082f,brass,4,1,.064f);
                // Self-illuminated porcelain lantern (y = 0.88 .. 1.12)
                Color cornerGlow=contested && (k%2==1)?Color.Lerp(C(0x5ec2ff),C(0xffbe47),1f-breathe):lanternColor;
                m.Rod(q+Vector3.up*.88f,q+Vector3.up*1.12f,.118f,cornerGlow,4,captured?2:6,.105f);
                m.Rod(q+Vector3.up*1.12f,q+Vector3.up*1.20f,.135f,brass,4,1,.010f);

                if(ultimate120)
                {
                    // Wave-7 120-pt Ultimate Central Zone: Double-Tier Brass Astrolabe Crown
                    m.Rod(q+Vector3.up*1.18f,q+Vector3.up*1.24f,.20f,brass,5,1,.18f);
                    m.Rod(q+Vector3.up*1.25f,q+Vector3.up*1.38f,.14f,C(0xffe083),5,6,.01f);
                }

                if(captured)
                {
                    // Static dignified dark-gold & faction corner pennant once captured
                    Vector3 inward=((p-q).normalized+Vector3.up*.05f).normalized*.46f;
                    m.Face(q+Vector3.up*.86f,q+Vector3.up*.62f,q+Vector3.up*.74f+inward,C(0x9e7b3b),1);
                    m.Beam(q+Vector3.up*.86f,q+Vector3.up*.74f+inward,.028f,.028f,team,2);
                }

                q+=delta;
            }
        }
    }
}
