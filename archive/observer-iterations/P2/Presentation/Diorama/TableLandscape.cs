using UnityEngine;
using static TuringSignalRelay.BenchMesh;

namespace TuringSignalRelay
{
    // All coordinates are in map tiles. No physics, colliders, random state or edits to the source map.
    internal static class TableLandscape
    {
        static readonly Color walnut=C(0x653d29), honey=C(0xb57c49), gold=C(0xd8aa62), dark=C(0x493024);
        static void Slab(BenchMesh m,float x,float z,float w,float d,float y,Color c,int f=7)
        {
            m.Quad(V(x,y,z),V(x,y,z+d),V(x+w,y,z+d),V(x+w,y,z),c,f);
        }

        public static void Build(BenchMesh m,ObserverFrame frame,Rect area,int side,bool lean)
        {
            m.Clear();
            int x0=(int)area.xMin,x1=(int)area.xMax,z0=(int)area.yMin,z1=(int)area.yMax;
            int Cell(int x,int z)
            {
                if(x<x0 || x>=x1 || z<z0 || z>=z1) return -2;
                int index=z*frame.width+x;
                if(side>=0 && !frame.staticTerrainKnown && (frame.visibleToMask[index]&(1<<side))==0) return -1;
                return frame.terrain[index];
            }
            Vector3 center=V(area.center.x,0,area.center.y);
            bool island=area.width<=36;
            float scale=island?.59f:1;
            Slab(m,-370,-370,840,840,-1.56f,C(0xe6dfd3));
            m.Box(center+Vector3.down*.81f,V(area.width+1.25f*scale,1.42f,area.height+1.25f*scale),walnut,3);
            // Inlaid route bed. A 3 cm lip is cut only where clay meets a road.
            Slab(m,x0,z0,area.width,area.height,-.03f,island?C(0x9cae88):C(0xc6aa79),4);
            var rng=new System.Random(3528);
            float R()=>(float)rng.NextDouble();
            for(int z=z0;z<z1;z++)
            for(int x=x0;x<x1;)
            {
                int k=Cell(x,z),end=x+1;
                while(end<x1 && Cell(end,z)==k) end++;
                float w=end-x;
                if(k==2)
                {
                    Slab(m,x,z,w,1,-.017f,C(0x387b82),5);
                    if(Cell(x,z-1)!=2) Slab(m,x,z,w,.156f,-.012f,C(0x68a795),5);
                    if(Cell(x,z+1)!=2) Slab(m,x,z+.844f,w,.156f,-.012f,C(0x68a795),5);
                    if(!island)
                    for(int b=x;b<end;b++)
                    {
                        // Scalloped shallow banks stay within the water tile, away from roads and bridge landings.
                        for(int s=-1;s<=1;s+=2)
                        {
                            float u=z+(s==1?.95f:.05f);
                            var p=V(b+.17f+R()*.62f,.004f,u);
                            if(R()>.38f)
                            {
                                float span=.1f+.12f*R();
                                m.Oval(p,V(span,.022f+R()*.028f,.049f),R()>.5f?C(0xa69876):C(0x718571),lean?4:6,2,7);
                            }
                            if(!lean && R()>.77f)
                                for(int j=0;j<4;j++)
                                {
                                    var foot=p+V(j*.029f,0,0);
                                    m.Face(foot,foot+V(.043f,.082f+R()*.126f,-s*.032f),foot+V(.038f,0,0),C(0x737b44),4);
                                }
                        }
                    }
                    for(float a=x+.14f;a<end-.3f;a+=.97f+R())
                        Slab(m,a,z+.22f+.55f*R(),.1f+.18f*R(),.025f,-.004f,C(0xa2cabe),6);
                }
                else if(k!=1)
                {
                    if(k<0) Slab(m,x,z,w,1,.001f,C(0x535951));
                    else
                    {
                        float t=.5f+.22f*Mathf.Sin(x*.32f+z*.21f)+.21f*Mathf.Cos(z*.14f-x*.19f)+.07f*R();
                        Color ground=k==3?C(0x798976):Color.Lerp(C(0x66815e),C(0xaab77b),t);
                        Slab(m,x,z,w,1,0,ground,4);
                        if(!lean)
                        {
                            m.Quad(V(x,0,z),V(x,0,z+1),V(x,-.031f,z+1),V(x,-.031f,z),honey,4);
                            m.Quad(V(end,0,z),V(end,0,z+1),V(end,-.031f,z+1),V(end,-.031f,z),honey,4);
                        }
                        for(int j=x;j<end;j++)
                        {
                            var p=V(j+.5f,0,z+.5f);
                            if(k==3)
                            {
                                // All ridge vertices and foliage remain inside this mountain cell.
                                float h=.38f+R()*.49f;
                                m.Rod(p,p+Vector3.up*h,.49f,C(0x758274),6,7,.29f);
                                m.Rod(p+Vector3.up*h,p+Vector3.up*(h+.35f),.298f,C(0x9a9c86),6,7,.126f);
                                if((j+z)%3==0)
                                {
                                    var q=p+V(-.12f,h+.12f,.025f);
                                    for(int i=0;i<3;i++) m.Rod(q+Vector3.up*i*.22f,q+Vector3.up*(i*.22f+.52f),.33f-.053f*i,C(i==0?0x395047:0x4a6654),6,7,0);
                                }
                            }
                            else if((j*31+z*79+j*z)%9==0)
                            {
                                for(int i=0;i<3;i++)
                                {
                                    Vector3 a=p+V((R()-.5f)*.55f,.005f,(R()-.5f)*.55f);
                                    m.Face(a,a+V(.075f,.053f,.127f),a+V(.11f,0,.017f),i==0?C(0xd6cb87):C(0x708753),4);
                                }
                            }
                        }
                    }
                }
                x=end;
            }
            // Fine survey marks on the otherwise continuous duel island.
            if(island) for(int z=z0;z<z1;z+=2) for(int x=x0;x<x1;x+=2)
                if(Cell(x,z)==1) {
                    Slab(m,x+.402f,z+.489f,.196f,.022f,-.026f,C(0x89926d));
                    Slab(m,x+.489f,z+.402f,.022f,.196f,-.026f,C(0x89926d));
                }
            for(int k=0;k<4;k++)
            {
                var dir=Rad(k*Mathf.PI*.5f);
                var normal=Rad((k+1)*Mathf.PI*.5f);
                float half=(k%2==0?area.width:area.height)*.5f;
                Vector3 origin=center+normal*(k%2==0?area.height:area.width)*.5f;
                void Rail(float offset,float y,float breadth,float height,Color hue,int f)
                {
                    var a=origin+normal*offset*scale+Vector3.up*y*scale;
                    m.Beam(a-dir*(half+offset*scale),a+dir*(half+offset*scale),breadth*scale,height*scale,hue,f);
                }
                Rail(.58f,-.37f,1.2f,1.16f,walnut,3);
                Rail(.58f,.177f,1.05f,.165f,C(0x835333),3);
                Rail(.12f,.27f,.084f,.052f,gold,1);
                Rail(1,.226f,.068f,.08f,honey,3);
                Rail(1.18f,-.63f,.074f,.069f,gold,1);
                for(int i=1;i<2*half;i++)
                {
                    var a=origin+dir*(i-half)+normal*.275f*scale+Vector3.up*.27f*scale;
                    m.Beam(a,a+normal*(i%8==0?.47f:.186f)*scale,i%8==0?.088f:.042f,.019f,gold,1);
                }
                var corner=origin+dir*(half+.58f*scale)+normal*.58f*scale;
                m.Rod(corner,corner+Vector3.up*.289f*scale,.55f*scale,gold,8,1);
                m.Rod(corner+Vector3.up*.29f*scale,corner+Vector3.up*.323f*scale,.29f*scale,dark,8,2);
                m.Beam(corner+V(-.165f,.33f,0)*scale,corner+V(.165f,.33f,0)*scale,.053f,.024f,honey,1);
            }
            // A brass compass outside the map, keeping north fixed to the board.
            var brassCenter=center+V(-area.width*.683f,-1.375f,area.height*.281f);
            float radius=area.width*.059f;
            for(int j=0;j<64;j++)
            {
                Vector3 d=Rad(j*Mathf.PI/32),e=Rad((j+1)*Mathf.PI/32);
                m.Quad(brassCenter+d*radius,brassCenter+d*radius*1.024f,brassCenter+e*radius*1.024f,brassCenter+e*radius,C(0x93724e),6);
                m.Quad(brassCenter+d*radius*.82f,brassCenter+d*radius*.837f,brassCenter+e*radius*.837f,brassCenter+e*radius*.82f,C(0xad946d),6);
                if(j%2==0)
                {
                    var a=brassCenter+d*radius*.962f;
                    m.Face(a,a+(e-d)*radius*.27f,brassCenter+d*radius*(j%8==0?.75f:.884f),C(0x9a805d),6);
                }
                if(j%8!=0) continue;
                var tip=brassCenter+d*radius*(j%16==0?1.26f:.71f);
                var v=Vector3.Cross(d,Vector3.up)*radius*.126f;
                m.Face(brassCenter,tip,brassCenter+v,dark,3);
                m.Face(brassCenter,brassCenter-v,tip,j==16?C(0xc84b31):gold,1);
            }
            m.Rod(brassCenter,brassCenter+Vector3.up*.086f,radius*.12f,gold,12,1);
            // A quiet topographic print on the paper outside the playable area.
            for(int s=-1;s<=1;s+=2)
            {
                var c=center+V(s*76*scale,-1.49f,17*scale*s);
                for(int i=0;i<13;i++)
                {
                    Vector3 Point(int j,float r)
                    {
                        float a=j*Mathf.PI/32;
                        return c+Vector3.Scale(Rad(a),V(1.18f,1,.88f))*scale*
                            ((10+1.51f*i+r)*(1+.13f*Mathf.Cos(3*a)+.082f*Mathf.Sin(5*a))+.93f*Mathf.Sin(8*a+i*.09f));
                    }
                    for(int j=0;j<64;j++) m.Quad(Point(j,0),Point(j,.061f),Point(j+1,.061f),Point(j+1,0),C(0xc8c2b3),6);
                }
            }
        }
    }
}
