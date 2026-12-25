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

        public static void Build(BenchMesh m,ObserverFrame frame,Rect area,int side,bool lean,bool stageMode=false)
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
            for(int z=z0;z<z1;z++)
            for(int x=x0;x<x1;)
            {
                int k=Cell(x,z),end=x+1;
                while(end<x1 && Cell(end,z)==k) end++;
                float w=end-x;
                if(k==2)
                {
                    // Separate finishes carry the direction of the shore into the shared atlas shader.
                    Slab(m,x,z,w,1,-.017f,C(0x317580),island?12:11);
                }
                else if(k!=1)
                {
                    if(k<0) Slab(m,x,z,w,1,.001f,C(0x535951));
                    else
                    {
                        float t=.5f+.22f*Mathf.Sin(x*.32f+z*.21f)+.21f*Mathf.Cos(z*.14f-x*.19f)+.065f*Mathf.Sin(z*4.87f+x*2.41f);
                        Color ground=k==3?C(0x7c8966):Color.Lerp(C(0x66805c),C(0xb1b97f),t);
                        m.Meadow(x,z,end-x,ground,Cell(x,z-1)==1,Cell(x,z+1)==1);
                        if(!lean)
                        {
                            m.Quad(V(x,0,z),V(x,0,z+1),V(x,-.031f,z+1),V(x,-.031f,z),honey,4);
                            m.Quad(V(end,0,z),V(end,0,z+1),V(end,-.031f,z+1),V(end,-.031f,z),honey,4);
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
                    var b=a+normal*(i%8==0?.47f:.186f)*scale;
                    var t=dir*(i%8==0?.044f:.021f);
                    m.Quad(a-t,a+t,b+t,b-t,gold,1);
                }
                var corner=origin+dir*(half+.58f*scale)+normal*.58f*scale;
                m.Rod(corner,corner+Vector3.up*.289f*scale,.55f*scale,gold,8,1);
                m.Rod(corner+Vector3.up*.29f*scale,corner+Vector3.up*.323f*scale,.29f*scale,dark,8,2);
                m.Beam(corner+V(-.165f,.33f,0)*scale,corner+V(.165f,.33f,0)*scale,.053f,.024f,honey,1);
            }
            // A brass compass outside the map, keeping north fixed to the board.
            var brassCenter=center+V(-area.width*.709f,-1.375f,area.height*.137f);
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
            if(stageMode && !island)
            {
                BuildCornerPlaque(m,V(x0-.58f*scale,0,z0-.58f*scale),1f,1f,C(0xc84b31),scale);
                BuildCornerPlaque(m,V(x1+.58f*scale,0,z1+.58f*scale),-1f,-1f,C(0x2d6e9e),scale);
            }
        }

        // Pure geometric brass-rimmed enamel faction corner plaques at SW (0,0) and NE (96,96) walnut miters.
        static void BuildCornerPlaque(BenchMesh m,Vector3 corner,float sx,float sz,Color enamel,float scale)
        {
            float y=.292f*scale;
            m.Rod(corner+Vector3.up*y,corner+Vector3.up*(y+.038f*scale),.70f*scale,gold,6,1,.66f*scale);
            m.Rod(corner+Vector3.up*(y+.038f*scale),corner+Vector3.up*(y+.056f*scale),.54f*scale,enamel,6,2,.52f*scale);
            // Flush inlaid top plates along the two meeting walnut rails
            float w=.20f*scale, len=1.42f*scale, yPlate=y+.034f*scale, yInlay=y+.040f*scale;
            m.Quad(corner+V(0,yPlate,-w),corner+V(0,yPlate,w),corner+V(sx*len,yPlate,w),corner+V(sx*len,yPlate,-w),gold,1);
            m.Quad(corner+V(-w,yPlate,0),corner+V(w,yPlate,0),corner+V(w,yPlate,sz*len),corner+V(-w,yPlate,sz*len),gold,1);
            float wi=.13f*scale;
            m.Quad(corner+V(sx*.28f*scale,yInlay,-wi),corner+V(sx*.28f*scale,yInlay,wi),corner+V(sx*(len-.14f*scale),yInlay,wi),corner+V(sx*(len-.14f*scale),yInlay,-wi),enamel,2);
            m.Quad(corner+V(-wi,yInlay,sz*.28f*scale),corner+V(wi,yInlay,sz*.28f*scale),corner+V(wi,yInlay,sz*(len-.14f*scale)),corner+V(-wi,yInlay,sz*(len-.14f*scale)),enamel,2);
            // Geometric brass chevron arrow pointing diagonally into the faction's home quadrant
            Vector3 dir=new Vector3(sx,0,sz).normalized;
            Vector3 perp=new Vector3(-dir.z,0,dir.x);
            Vector3 tip=corner+dir*(.36f*scale)+Vector3.up*(y+.062f*scale);
            Vector3 tail=corner-dir*(.16f*scale)+Vector3.up*(y+.062f*scale);
            m.Face(tail,tip,corner+perp*(.22f*scale)+Vector3.up*(y+.060f*scale),C(0xf3d48c),1);
            m.Face(tail,corner-perp*(.22f*scale)+Vector3.up*(y+.060f*scale),tip,gold,1);
            m.Rod(corner+V(sx*(len-.14f*scale),y+.038f*scale,0),corner+V(sx*(len-.14f*scale),y+.058f*scale,0),.058f*scale,gold,4,1);
            m.Rod(corner+V(0,y+.038f*scale,sz*(len-.14f*scale)),corner+V(0,y+.058f*scale,sz*(len-.14f*scale)),.058f*scale,gold,4,1);
        }
    }
}
