using UnityEngine;
using static TuringSignalRelay.BenchMesh;

namespace TuringSignalRelay
{
    internal sealed class RiverBench
    {
        readonly BenchMesh field=new BenchMesh(), shadows=new BenchMesh(), water=new BenchMesh(), span=new BenchMesh(), pegs=new BenchMesh(), tower=new BenchMesh();
        readonly System.Random rng=new System.Random(4179);
        readonly Color gold=C(0xc89351), walnut=C(0x69412d), pine=C(0x4a5a52), moss=C(0x9ba16e), iron=C(0x37504b), rope=C(0xe2be80);
        public readonly GameObject Built, Unbuilt, Relay;
        public readonly Transform FootShadow;
        public static readonly Vector3 Emitter=V(-2,2.65f,-2);
        float R(float min,float max) => Mathf.Lerp(min,max,(float)rng.NextDouble());
        Color T(Color color,float delta=.12f) => color*R(1-delta,1+delta);
        public RiverBench(Transform root,Material paint,Material shade)
        {
            Table();
            Valley();
            Bridge();
            Tower(tower,shadows,V(-2,0,-2),C(0xc84b31));
            field.Bake(root,"Carved valley · walnut and felt",paint);
            shadows.Bake(root,"Soft contact",shade);
            water.Bake(root,"Enamel river",paint);
            Built=span.Bake(root,"Built",paint);
            Unbuilt=pegs.Bake(root,"Unbuilt",paint);
            Relay=tower.Bake(root,"Fixed truss",paint);
            var contact = new BenchMesh();
            contact.Shadow(Vector3.zero,.4f,.29f,.63f);
            contact.Shadow(V(.115f,0,-.085f),.61f,.35f,.33f);
            FootShadow=contact.Bake(root,"Foot shadow",shade).transform;
        }

        void Table()
        {
            field.Box(V(0,-1.02f,0),V(90,.1f,90),C(0xe6dfd3),7);
            shadows.Shadow(V(.5f,-.964f,-.58f),12.7f,9.1f,.55f);
            field.Box(V(0,-.71f,0),V(14.44f,.51f,10.44f),C(0x472c25),3);
            field.Box(V(0,-.61f,0),V(14.52f,.064f,10.52f),gold,1);
            field.Box(V(0,-.39f,0),V(14.38f,.4f,10.38f),walnut,3);
            for(int s=-1;s<=1;s+=2)
            {
                field.Box(V(0,-.245f,s*5.04f),V(14.51f,.39f,.39f),C(0x875739),3);
                field.Box(V(0,-.04f,s*4.91f),V(14.41f,.019f,.023f),gold,1);
                field.Box(V(s*7.05f,-.245f,0),V(.39f,.39f,9.72f),walnut,3);
                field.Box(V(s*6.89f,-.04f,0),V(.025f,.019f,9.7f),gold,1);
                for(int x=-33;x<=33;x++)
                    field.Box(V(x*.2f,-.044f,s*5.06f),V(.014f,.012f,x%5==0?.17f:.066f),gold,1);
                for(int end=-1;end<=1;end+=2)
                {
                    field.Box(V(s*6.97f,-.035f,end*5.04f),V(.53f,.033f,.39f),gold,1);
                    foreach(float dx in new[]{-.17f,.17f})
                        field.Rod(V(s*6.97f+dx,-.018f,end*5.04f),V(s*6.97f+dx,.003f,end*5.04f),.039f,iron,8,1);
                }
            }
            // Inlaid compass rose on the lower bezel.
            var p=V(4.72f,.016f,-4.06f);
            field.Rod(p-Vector3.up*.08f,p,.61f,walnut,36,3);
            field.Rod(p,p+Vector3.up*.022f,.55f,gold,36,1);
            field.Rod(p+Vector3.up*.022f,p+Vector3.up*.029f,.514f,iron,36,2);
            p.y+=.031f;
            for(int j=0;j<8;j++)
            {
                float angle=j*Mathf.PI/4;
                Vector3 point=p+Rad(angle)*(j%2==0?.46f:.25f);
                var left=Rad(angle+Mathf.PI/2)*.069f;
                field.Face(p,p+left,point,j==2?C(0xc84b31):C(0xffdc93),1);
                field.Face(p,point,p-left,gold,1);
            }
        }

        static float Mid(float x) => .14f*Mathf.Sin(1.25f*x)+.016f*x*x*Mathf.Sin(.68f*x);
        static float Coast(float x,int s) => Mid(x)+s*(.79f+.091f*Mathf.Sin(2.24f*x+s)+.094f*Mathf.Sin(x*3.2f));
        static float Road(float z) => z>1?Mathf.Min(2.55f,(z-1)*.78f):z< -1?.23f*Mathf.Sin((z+1)*1.32f):0;
        static float Terrain(float x,float z)
        {
            float side=Mathf.SmoothStep(0,1,(Mathf.Abs(x)-2.7f)/3.8f);
            float river=Mathf.SmoothStep(0,1,(Mathf.Abs(z-Mid(x))-.85f)/2.7f);
            float h=(.55f+.38f*Mathf.Sin(2.14f*x+z)+.19f*Mathf.Sin(3*z-x)+.33f*Mathf.PerlinNoise(x+10,z+5));
            float bezel = Mathf.SmoothStep(0,1,(Vector2.Distance(new Vector2(x,z),new Vector2(4.72f,-4.06f))-.62f)/.52f);
            return side*river*h*(z>0?2.1f:.84f)*bezel;
        }

        void Valley()
        {
            const int nx=76,nz=26;
            for(int s=-1;s<=1;s+=2)
            {
                Vector3 Grid(int i,int j)
                {
                    float x=Mathf.Lerp(-6.87f,6.87f,i/(float)nx);
                    float z=Mathf.Lerp(Coast(x,s),4.88f*s,j/(float)nz);
                    return V(x,Terrain(x,z),z);
                }
                for(int i=0;i<nx;i++)
                {
                    var a=Grid(i,0); var b=Grid(i+1,0);
                    var down=V(0,-.36f,-s*.094f);
                    field.Quad(a,b,b+down,a+down,T(C(0x85694c)),4);
                    var d=Grid(i,nz); var e=Grid(i+1,nz);
                    field.Quad(d,e,V(e.x,-.2f,e.z),V(d.x,-.2f,d.z),pine,4);
                    for(int j=0;j<nz;j++)
                    {
                        var u=Grid(i,j); var v=Grid(i,j+1); var w=Grid(i+1,j+1); var q=Grid(i+1,j);
                        float noise=Mathf.PerlinNoise(u.x*1.2f+53,u.z+15);
                        Color c=Color.Lerp(C(0x828e59),C(0xc2b879),noise);
                        c=Color.Lerp(c,C(0x547662),Mathf.Clamp01(u.y*1.28f));
                        if(j==0) c=C(0xc4a36e);
                        field.Face(u,v,w,T(c,.036f),7);
                        field.Face(u,w,q,T(c,.036f),7);
                        if(i==0 || i==nx-1)
                        {
                            var l=i==0?u:q; var r=i==0?v:w;
                            field.Quad(l,r,V(r.x,-.2f,r.z),V(l.x,-.2f,l.z),pine,4);
                        }
                    }
                }
                for(int i=0;i<40;i++)
                {
                    float z=s*(.89f+i*.099f), z1=z+s*.101f;
                    float a=Road(z), b=Road(z1);
                    field.Quad(V(a-.428f,.012f,z),V(a+.428f,.012f,z),V(b+.428f,.012f,z1),V(b-.428f,.012f,z1),T(C(0xd6b788),.028f),7);
                    for(int j=0;j<5;j++)
                    {
                        float x=R(-.55f,.55f)+a;
                        field.Oval(V(x,.016f,z),V(R(.018f,.081f),.006f,.027f),T(C(0xbda073)),5,2,7);
                    }
                }
                for(int i=0;i<128;i++)
                {
                    float x=R(-6.79f,6.79f); if(Mathf.Abs(x)<.76f) continue;
                    float z=Coast(x,s)+s*R(-.18f,.14f);
                    float r=R(.047f,.246f);
                    field.Oval(V(x,-.062f,z),V(r,r*R(.61f,1.03f),r*.8f),T(C(0x8f8870),.23f),6,3,4,R(0,3));
                    if(i%4==1) Grass(x,z+s*.21f,.23f);
                    if(i%6==0) Bush(x,z+s*.24f,.22f);
                }
                for(int i=0;i<350;i++)
                {
                    float x=R(-6.72f,6.72f), z=R(1.19f,4.79f)*s;
                    if((x>4 && x<5.55f && z< -3.3f) || Mathf.Abs(x-Road(z))<.58f || Mathf.Abs(x-1)<.38f && Mathf.Abs(z-2)<.44f) continue;
                    if(i%11==0) Bush(x,z,R(.1f,.37f));
                    else if(i%8==0) field.Oval(V(x,Terrain(x,z),z),V(.12f,.088f,.15f),T(C(0x969480)),6,3,4);
                    else Grass(x,z,R(.036f,.14f));
                }
                for(int i=0;i<42;i++)
                {
                    float x=R(-6.5f,6.5f), z=s*R(1.55f,4.61f);
                    if(Mathf.Abs(x)<(s>0?2.32f:3.8f) || Mathf.Abs(x-Road(z))<.97f || s<0 && x>3.8f && z< -3) continue;
                    Fir(x,z,R(.63f,1.85f));
                }
            }
            Fir(-3.21f,2.53f,1.75f); Fir(-2.52f,3.24f,1.08f); Fir(3.74f,3.45f,1.84f);
            Fir(-3.36f,-2.56f,1.08f); Fir(-3.04f,-2.96f,.73f);
            for(int i=0;i<4;i++) Bush(-1.39f-.28f*i,1.78f+.18f*i,.22f);
            for(int i=0;i<18;i++)
            {
                float x=R(1.68f,2.43f), z=R(1.21f,2.33f);
                float h=R(.085f,.22f);
                field.Rod(V(x,0,z),V(x,h,z),.012f,pine,4,7);
                field.Oval(V(x,h,z),V(.046f,.033f,.042f),i%3==0?C(0xfaf0ce):C(0xe1a238),5,3,2);
            }
            for(int i=0;i<84;i++)
            {
                float x=-6.87f+i*13.74f/84, xx=x+13.74f/84;
                Vector3 Water(float a,float u)=>V(a,-.176f,Mathf.Lerp(Coast(a,-1)-.05f,Coast(a,1)+.05f,u));
                for(int j=0;j<12;j++)
                {
                    float u=j/12f,v=(j+1)/12f;
                    float edge=Mathf.Abs(2*u-.91f);
                    Color c=Color.Lerp(C(0x34777a),C(0x85c2a9),edge);
                    water.Quad(Water(x,u),Water(x,v),Water(xx,v),Water(xx,u),T(c,.052f),5);
                }
            }
            for(int i=0;i<176;i++)
            {
                float x=R(-6.65f,6.65f), z=Mathf.Lerp(Coast(x,-1),Coast(x,1),R(.05f,.94f));
                field.Oval(V(x,-.172f,z),V(R(.041f,.29f),.003f,R(.006f,.019f)),T(C(0xa9d1ba)),5,2,2);
            }
        }

        void Grass(float x,float z,float h)
        {
            var p=V(x,Terrain(x,z)+.007f,z);
            for(int i=0;i<4;i++)
            {
                float angle=R(0,6.28f);
                var w=Rad(angle)*h*.16f;
                field.Face(p-w,p+w,p+Rad(angle+.7f)*h*.57f+Vector3.up*h*R(.55f,1.4f),T(i%2==0?C(0xb9ab51):C(0x647544)),7);
            }
            if(h>.105f) field.Oval(p+Vector3.up*h*1.12f,V(.027f,.024f,.028f),R(0,1)>.4f?C(0xf3c059):C(0xffedbb),5,2,2);
        }

        void Bush(float x,float z,float r)
        {
            var p=V(x,Terrain(x,z)+r*.24f,z);
            field.Oval(p,V(r,r*.81f,r*.9f),T(C(0x78894a)),7,4,7);
            field.Oval(p+V(r*.56f,.03f,r*.4f),V(r*.65f,r*.59f,r*.78f),T(moss),6,3,7);
            shadows.Shadow(V(x,Terrain(x,z)+.008f,z),r*1.67f,r*1.45f,.46f);
        }

        void Fir(float x,float z,float height)
        {
            var p=V(x,Terrain(x,z)-.05f,z);
            field.Rod(p,p+Vector3.up*height*.79f,height*.05f,walnut,6,3,height*.024f);
            var col=Color.Lerp(pine,C(0x537863),R(0,1));
            for(int i=0;i<5;i++)
            {
                var baseP=p+Vector3.up*(.21f+i*.142f)*height;
                float r=height*(.245f-.033f*i);
                int n=11;
                Vector3 Point(int j) => baseP+Rad(j*Mathf.PI*2/n+i)*r*(1+.12f*Mathf.Sin(4*j))+
                    Vector3.up*(.027f*height*Mathf.Cos(5*j));
                for(int j=0;j<n;j++)
                {
                    field.Face(Point(j),baseP+Vector3.up*(.38f-.018f*i)*height,Point(j+1),T(col*(.83f+.088f*i)),7);
                    field.Face(Point(j),Point(j+1),baseP-Vector3.up*.044f*height,pine*.65f,7);
                }
            }
            shadows.Shadow(p+V(.06f,.067f,-.06f),height*.44f,height*.42f,.63f);
        }

        void Bridge()
        {
            for(int s=-1;s<=1;s+=2)
            {
                for(int k=-1;k<=1;k+=2)
                {
                    Vector3 p=V(s*.524f,0,k*1.21f);
                    pegs.Rod(p,p+Vector3.up*.42f,.049f,walnut,7,3);
                    pegs.Rod(p+Vector3.up*.31f,p+Vector3.up*.38f,.056f,C(0xc84b31),7,2);
                }
                pegs.Beam(V(-.52f,.33f,s*1.21f),V(.52f,.33f,s*1.21f),.025f,.025f,rope,0);
                span.Beam(V(.418f*s,-.039f,-1.24f),V(.418f*s,-.039f,1.24f),.159f,.168f,walnut);
                for(int i=0;i<5;i++)
                {
                    float z=-1.12f+i*.56f;
                    var p=V(.531f*s,0,z);
                    span.Box(p+Vector3.up*.127f,V(.09f,.677f,.098f),T(walnut),3);
                    span.Box(p+Vector3.up*.453f,V(.107f,.052f,.115f),gold,1);
                    span.Box(p+Vector3.up*.314f,V(.104f,.064f,.113f),rope,0);
                    if(i==4) continue;
                    for(int row=0;row<2;row++)
                    {
                        Vector3 Cord(float u) => p+V(0,.39f-.158f*row-.068f*Mathf.Sin(u*Mathf.PI),.56f*u);
                        for(int j=0;j<6;j++) span.Rod(Cord(j/6f),Cord((j+1)/6f),.016f,rope,5,0);
                    }
                }
            }
            for(int j=0;j<17;j++)
            {
                float z=(j-8)*.143f;
                span.Box(V(0,.051f,z),V(R(1.08f,1.16f),.082f,.136f),T(C(0xa76d42),.17f),3);
                for(int s=-1;s<=1;s+=2)
                    span.Rod(V(.413f*s,.091f,z),V(.413f*s,.103f,z),.021f,iron,6,1);
            }
        }

        internal static void Tower(BenchMesh tower,BenchMesh shadows,Vector3 p,Color team)
        {
            Color walnut=C(0x69412d), iron=C(0x37504b), gold=C(0xc89351);
            Vector3 Joint(int i,float y) => p+Rad(Mathf.PI*2*i/3+.3f)*Mathf.Lerp(.56f,.094f,y/2.16f)+Vector3.up*y;
            for(int i=0;i<3;i++)
            {
                tower.Beam(Joint(i,0),Joint(i,2.19f),.1f,.105f,walnut);
                tower.Box(Joint(i,.08f),V(.23f,.18f,.22f),iron,2);
                for(int j=0;j<4;j++)
                {
                    float y=.18f+.46f*j;
                    tower.Beam(Joint(i,y),Joint(i+1,y),.058f,.054f,iron,1);
                    tower.Beam(Joint(i,y),Joint(i+1,y+.46f),.041f,.043f,gold,1);
                    tower.Beam(Joint(i+1,y),Joint(i,y+.46f),.04f,.04f,walnut);
                    tower.Box(Joint(i,y),V(.132f,.109f,.127f),gold,1);
                }
            }
            tower.Box(p+V(0,2.16f,0),V(1.51f,.116f,.165f),walnut,3);
            tower.Rod(p+Vector3.up*1.93f,p+Vector3.up*2.65f,.048f,gold,8,1);
            tower.Box(p+V(0,.595f,-.39f),V(.49f,.44f,.205f),iron,2);
            tower.Box(p+V(0,.61f,-.498f),V(.384f,.265f,.03f),team,2);
            for(int j=-2;j<=2;j++) tower.Box(p+V(.05f*j,.617f,-.522f),V(.023f,.168f,.018f),gold,1);
            tower.Box(p+V(0,.595f,.07f),V(.54f,.11f,.39f),C(0x2d6e9e),2);
            for(int j=-2;j<=2;j++)
            {
                Vector3 foot=p+V(j*.322f,2.208f,0);
                tower.Rod(foot,foot+Vector3.up*.245f,.018f,gold,6,1);
                for(int n=0;n<3;n++)
                {
                    var a=foot+Vector3.up*(.046f+.051f*n);
                    tower.Rod(a,a+Vector3.up*.036f,.063f,C(0xe9dfbd),8,2,.04f);
                }
            }
            shadows.Shadow(p+Vector3.up*.025f,.97f,.82f,.53f);
            for(int i=0;i<3;i++) shadows.Shadow(Joint(i,.019f),.29f,.24f,.64f);
        }
    }
}
