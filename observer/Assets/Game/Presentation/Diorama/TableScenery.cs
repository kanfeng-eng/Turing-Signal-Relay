using System.Collections.Generic;
using UnityEngine;
using static TuringSignalRelay.BenchMesh;

namespace TuringSignalRelay
{
    // Two immutable vertex buffers. A passing figure removes only the affected index ranges.
    internal sealed class TableScenery
    {
        struct Patch
        {
            public int cell,from,to,shadeFrom,shadeTo;
            public bool hidden;
        }
        readonly List<Patch> patches=new List<Patch>();
        readonly List<int> indices=new List<int>();
        readonly BenchMesh land=new BenchMesh(), shade=new BenchMesh(), rim=new BenchMesh(), rimShade=new BenchMesh();
        readonly bool[] blocked=new bool[96*96];
        int[] surface,shadows;
        int width,height;
        bool island,lean;
        Rect area;
        public int Trees {get;private set;}
        public int Rocks {get;private set;}
        public int Props {get;private set;}
        public int Banks {get;private set;}
        public int Hidden {get;private set;}
        public int Updates {get;private set;}
        public int Count=>patches.Count;
        public int InteriorVertices=>land.VertexCount;
        public bool DrawnAt(int x,int z)
        {
            foreach(var p in patches) if(p.cell==x+width*z) return !p.hidden;
            return false;
        }

        // Coordinate noise has no mutable state. Culling or viewing a different team never reseeds a grove.
        static float Noise(int x,int z,int salt)
        {
            unchecked
            {
                uint h=(uint)(x*374761393+z*668265263+salt*144269);
                h=(h^(h>>13))*1274126177u;
                return ((h^(h>>16))&65535)/65536f;
            }
        }

        static int[] Combine(Mesh output,params BenchMesh[] parts)
        {
            var chunks=new CombineInstance[parts.Length];
            for(int i=0;i<parts.Length;i++)
            {
                var source=new Mesh();
                parts[i].Upload(source);
                chunks[i]=new CombineInstance{mesh=source,transform=Matrix4x4.identity};
            }
            output.Clear();
            output.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
            output.CombineMeshes(chunks,true,false);
            foreach(var c in chunks)
                if(Application.isPlaying) Object.Destroy(c.mesh); else Object.DestroyImmediate(c.mesh);
            return output.triangles;
        }

        public void Build(ObserverFrame frame,Rect bounds,int side,bool web,BenchMesh table,Mesh geometry,Mesh contact)
        {
            width=frame.width; height=frame.height; area=bounds; lean=web; island=area.width<=36;
            land.Clear();shade.Clear();rim.Clear();rimShade.Clear();patches.Clear();
            Trees=Rocks=Props=Banks=Hidden=0;
            int x0=(int)area.xMin,x1=(int)area.xMax,z0=(int)area.yMin,z1=(int)area.yMax;
            int Cell(int x,int z)
            {
                if(x<x0 || z<z0 || x>=x1 || z>=z1) return -1;
                int i=x+z*width;
                return side<0 || frame.staticTerrainKnown || (frame.visibleToMask[i]&(1<<side))!=0?frame.terrain[i]:-1;
            }
            // Leave the whole scheduled area free even between windows.
            var lanes=frame.rulesVersion.Contains(RelayFrontlineDefinition.FeatureSet)?RelayFrontlineDefinition.Schedule():null;
            bool Lane(int x,int z)
            {
                if(lanes!=null) foreach(var l in lanes)
                    if(x>=l.minX-1 && x<=l.maxX+1 && z>=l.minY-1 && z<=l.maxY+1) return true;
                return false;
            }
            for(int z=z0;z<z1;z++)
            for(int x=x0;x<x1;x++)
            {
                int k=Cell(x,z);
                if(k<0 || k==1 || Lane(x,z)) continue;
                float N(int salt)=>Noise(x,z,salt);
                int start=land.Triangles*3, dark=shade.Triangles*3;
                var p=V(x+.5f,0,z+.5f);
                if(k==2)
                {
                    if(island)
                    {
                        // All land on the duel map is a road. Put the entire foreshore on the water side.
                        int a=Mathf.Min(x-x0,x1-1-x), b=Mathf.Min(z-z0,z1-1-z);
                        if(a>=2 && b>=2) continue;
                        bool vertical=a<b;
                        int tangent=vertical?z:x;
                        float sign=vertical?(x<area.center.x?-1:1):(z<area.center.y?-1:1);
                        Vector3 inland=vertical?V(-sign,0,0):V(0,0,-sign);
                        if(Mathf.Min(a,b)==1 && tangent%13==4) Moor(p,inland);
                        else if(N(3)<.61f)
                        {
                            float h=.108f+.325f*N(4);
                            var reef=p+V(.28f*(N(34)-.5f),0,.31f*(N(29)-.5f));
                            Stone(reef,.217f+.233f*N(2),h,N(5),true);
                            if(N(7)>.53f && (inland.z<=0 || b==0))
                            {
                                Pine(land,shade,reef+Vector3.up*h*.74f,.64f+.53f*N(6),N(2),false);
                                Trees++;
                            }
                        }
                    }
                    else
                    {
                        for(int d=-1;d<=1;d+=2)
                        {
                            float n=N(d+8);
                            if(n>.72f) continue;
                            Vector3 foot=p+V((N(d+19)-.5f)*.43f,0,d*.374f);
                            Pebble(foot,.092f+.125f*n,.082f,n);
                            if(n<.33f) Pebble(foot+V(.139f,0,-d*.076f),.083f,.05f,N(17));
                            if(n<.25f)
                                for(int j=0;j<(lean?5:9);j++)
                                {
                                    Vector3 q=foot+V((N(23+j)-.5f)*.24f,0,-d*N(31+j)*.076f);
                                    land.Face(q,q+V(N(46+j)*.112f,.17f+N(57+j)*.213f,-d*.078f),q+V(.041f,0,.012f),
                                        j%3==0?C(0xe2cc87):C(0x839051),13);
                                }
                            Banks++;
                        }
                    }
                }
                else if(k==3)
                {
                    bool inner=Cell(x+1,z)==3 && Cell(x-1,z)==3 && Cell(x,z-1)==3 && Cell(x,z+1)==3;
                    float h=(inner?1.08f:.235f)+N(6)*(inner?.77f:.59f);
                    if(Cell(x,z+1)==1) h=Mathf.Min(.57f,h);
                    Vector3 crag=p+V((N(4)-.5f)*.23f,0,(N(9)-.5f)*.25f);
                    if(!inner && N(5)<.285f) Pine(land,shade,crag,h,N(2),false);
                    else Stone(crag,.39f+.24f*N(3),h,N(8),false);
                    Pebble(p+V(-.281f,0,-.32f),.136f,.127f,N(6));
                }
                else
                {
                    bool across=Cell(x+1,z)==1 || Cell(x-1,z)==1;
                    bool along=Cell(x,z+1)==1 || Cell(x,z-1)==1;
                    bool fringe=Cell(x,z+1)==2 || Cell(x,z-1)==2 || Cell(x+1,z)==3 || Cell(x-1,z)==3;
                    float grove=.5f+.23f*Mathf.Sin(.39f*x+.25f*z+1.3f*Mathf.Sin(.47f*z))
                        +.21f*Mathf.Cos(.51f*z-.194f*x)+.16f*Mathf.Sin(.81f*x+.66f*z);
                    if(across && along && N(7)<.126f && Props<(lean?34:52)) Sign(p,N(3));
                    else if(grove>.64f && N(3)<(fringe?.81f:across||along?.415f:.327f))
                    {
                        float h=.87f+N(6)*.79f;
                        // The 55 degree camera projects elevated tips slightly north. Keep them off road pixels.
                        if(Cell(x,z+1)==1 || Cell(x,z+1)==2) h=.51f+.12f*N(6);
                        if(Cell(x,z+1)<0) h=.54f;
                        Pine(land,shade,p+V((N(7)-.5f)*.137f,0,-.083f),h,N(2),false);
                        Trees++;
                    }
                    else if((fringe || grove>.53f) && N(11)<(lean?.112f:.18f))
                    {
                        for(int j=-1;j<=1;j+=2)
                        {
                            var q=p+V(j*.145f,0,j*.064f);
                            Pebble(q,.16f+N(j+13)*.114f,.121f+N(j+6)*.18f,N(1),true);
                        }
                    }
                }
                if(land.Triangles*3>start)
                {
                    bool north=Cell(x,z+1)==1;
                    land.FitPatch(start,p,north);
                    shade.FitPatch(dark,p,north);
                    patches.Add(new Patch{cell=z*width+x,from=start,to=land.Triangles*3,shadeFrom=dark,shadeTo=shade.Triangles*3});
                }
            }
            Relief();
            // Local patches come first so their ranges stay valid when the table and skyline are appended.
            surface=Combine(geometry,land,table,rim);
            shadows=Combine(contact,shade,rimShade);
        }

        public void Clearings(Dictionary<int,ObserverEntity> visible,Mesh geometry,Mesh contact,bool stageMode=false)
        {
            System.Array.Clear(blocked,0,width*height);
            foreach(var e in visible.Values)
            {
                bool span=FieldWorks.Crossing(e.activity);
                float radius=span?3.52f:e.kind<3?2.45f:e.kind==3?1.1f:e.activity=="headquarters"?3.2f:2.25f;
                float rx=radius+e.zoneWidth*.5f,rz=radius+e.zoneHeight*.5f;
                float southExtra=stageMode && (e.kind<=3 || e.activity=="frontline")?.0f+1.1f:0f;
                int xmax=Mathf.Min(width-1,Mathf.FloorToInt(e.x+rx)), zmax=Mathf.Min(height-1,Mathf.FloorToInt(e.y+rz));
                for(int z=Mathf.Max(0,Mathf.CeilToInt(e.y-rz-southExtra));z<=zmax;z++)
                for(int x=Mathf.Max(0,Mathf.CeilToInt(e.x-rx));x<=xmax;x++) blocked[z*width+x]=true;
            }
            bool changed=false;
            Hidden=0;
            for(int i=0;i<patches.Count;i++)
            {
                var p=patches[i];
                bool hide=blocked[p.cell];
                if(hide) Hidden++;
                if(hide==p.hidden) continue;
                p.hidden=hide; patches[i]=p;changed=true;
            }
            if(!changed) return;
            Updates++;
            void Mask(Mesh mesh,int[] all,bool dark)
            {
                indices.Clear();
                int first=0;
                foreach(var p in patches)
                {
                    if(!p.hidden) continue;
                    int end=dark?p.shadeFrom:p.from;
                    for(int k=first;k<end;k++) indices.Add(all[k]);
                    first=dark?p.shadeTo:p.to;
                }
                for(int k=first;k<all.Length;k++) indices.Add(all[k]);
                mesh.SetTriangles(indices,0,false);
            }
            Mask(geometry,surface,false);
            Mask(contact,shadows,true);
        }

        void Pine(BenchMesh m,BenchMesh shadow,Vector3 foot,float h,float seed,bool outside)
        {
            h*=outside?1.8f:1.18f;
            var green=Color.Lerp(C(0x3f5b4f),C(0x667d59),seed);
            if(outside) green=Color.Lerp(green,C(0xd8d7b9),.48f);
            int n=lean?5:7;
            float r=Mathf.Min(outside?3.6f:.492f,h*(seed>.77f?.398f:.349f));
            shadow.Shadow(foot+V(.039f,.012f,-.046f),r*1.24f,r*1.19f,.69f);
            if(!lean) m.Rod(foot,foot+Vector3.up*(h*.44f),r*.133f,C(0x705037),4,3);
            else if(seed>.77f || outside) m.Face(foot-Vector3.right*r*.16f,foot+Vector3.up*h*.43f,foot+Vector3.right*r*.16f,C(0x705037),3);
            if(seed>.77f)
            {
                m.Oval(foot+Vector3.up*h*.53f,V(r,h*.42f,r*.96f),green,n,lean?3:4,8,seed);
                return;
            }
            int tiers=seed<.37f?3:2;
            for(int i=0;i<tiers;i++)
            {
                float y=i/(float)tiers;
                var start=foot+Vector3.up*(h*(.12f+.67f*y));
                if(lean && i==0) start.y=foot.y+.009f;
                var top=foot+V(.048f*y,h*(i==tiers-1?1:.59f+.5f*y),.023f);
                var hue=Color.Lerp(green,C(0x91a66b),.06f+i*.13f);
                for(int j=0;j<n;j++)
                {
                    Vector3 Base(int u)=>start+Rad(u*2*Mathf.PI/n+seed*4+i*.44f)*r*(1-y*.61f);
                    m.Face(Base(j),top,Base(j+1),hue,8);
                }
            }
        }

        void Pebble(Vector3 p,float r,float h,float seed,bool shrub=false)
        {
            var c=shrub?Color.Lerp(C(0x586d3e),C(0x8c9d54),seed):Color.Lerp(C(0x697773),C(0xbba57d),seed);
            land.Oval(p+Vector3.up*h*.22f,V(r,h*.78f,r*(shrub?.82f:.57f)),c,lean?4:6,2,shrub?8:9,seed*6);
            shade.Shadow(p+Vector3.up*.009f,r*1.23f,r*.83f,.55f);
        }

        void Stone(Vector3 p,float r,float h,float seed,bool reef)
        {
            r*=1.16f;h*=1.16f;
            int n=lean?5:7;
            Color dark=reef?C(0x536967):C(0x716453),light=reef?C(0x889285):C(0xac9879);
            for(int j=0;j<n;j++)
            {
                Vector3 A(int k,float t,float radius)=>p+V(.064f*t*seed,h*t,0)+Rad(k*Mathf.PI*2/n+seed*4+t*.14f)*(r*radius*(.89f+.11f*Mathf.Cos(k*2*Mathf.PI/n*3+seed)));
                var a=A(j,0,1);var b=A(j+1,0,1);
                var c=A(j,.51f,.87f);var d=A(j+1,.51f,.87f);
                var e=A(j,.87f,.59f);var f=A(j+1,.87f,.59f);
                land.Quad(a,b,d,c,dark,9);
                land.Quad(c,d,f,e,Color.Lerp(dark,light,.4f+seed*.55f),9);
                land.Face(e,f,p+V(0,h,0),reef?light:Color.Lerp(C(0x72865a),C(0xb2af73),seed),9);
            }
            shade.Shadow(p+Vector3.up*.012f,r*1.11f,r*1.14f,.63f);
            Rocks++;
        }

        void Sign(Vector3 p,float seed)
        {
            Props++;
            if(seed<.28f)
            {
                for(int j=-1;j<=1;j+=2) land.Box(p+V(.26f*j,.197f,0),V(.072f,.395f,.072f),C(0x745132),3);
                land.Box(p+V(0,.256f,0),V(.69f,.078f,.062f),C(0xb6834b),3);
            }
            else if(seed<.56f)
            {
                for(int i=0;i<3;i++) land.Oval(p+V(i==2?0:.16f-i*.32f,i==2?.22f:.084f,0),V(.19f,.115f,.206f),C(0xb29e75),5,2,0);
            }
            else if(seed<.8f)
            {
                land.Box(p+V(0,.318f,0),V(.077f,.636f,.078f),C(0x66432c),3);
                land.Box(p+V(.061f,.493f,0),V(.416f,.151f,.052f),C(0xd7ae72),3);
            }
            else
            {
                land.Rod(p,p+Vector3.up*.314f,.143f,C(0xbab8a4),5,9,.107f);
                land.Box(p+Vector3.up*.216f,V(.23f,.067f,.221f),C(0x774737),2);
            }
            shade.Shadow(p+V(.021f,.011f,-.02f),.4f,.27f,.54f);
        }

        void Moor(Vector3 p,Vector3 inland)
        {
            var across=Vector3.Cross(inland,Vector3.up);
            for(int i=-2;i<=2;i++)
                land.Beam(p+inland*(i*.15f+.071f)-across*.31f+Vector3.up*.045f,
                    p+inland*(i*.15f+.071f)+across*.31f+Vector3.up*.045f,.139f,.082f,C(0x976644),3);
            for(int j=-1;j<=1;j+=2)
            {
                var q=p+across*(j*.27f)-inland*.319f;
                land.Rod(q,q+Vector3.up*.317f,.061f,C(0x563c2a),5,3);
                land.Rod(q+Vector3.up*.214f,q+Vector3.up*.258f,.072f,C(0xe3c795),5,0);
            }
            Banks++;
        }

        void Relief()
        {
            // One closed family of nested contours around a rounded rectangle. Each side shares the
            // last corner of its neighbour. Raising the north cut never reduces the inner paper gutter.
            var center=V(area.center.x,0,area.center.y);
            float scale=island?.39f:1;
            int steps=lean?96:160, layers=lean?5:7;
            var previous=new Vector3[layers+1];
            var current=new Vector3[layers+1];
            var first=new Vector3[layers+1];
            for(int i=0;i<=steps;i++)
            {
                float a=2*Mathf.PI*i/steps;
                var d=Rad(a);
                float radius=Mathf.Pow(Mathf.Pow(Mathf.Abs(d.x),16)+Mathf.Pow(Mathf.Abs(d.z),16),-1f/16);
                var edge=d*radius;
                float rear=Mathf.InverseLerp(-1,1,edge.z);
                float ridge=.56f+.18f*Mathf.Sin(5*a+.8f)+.142f*Mathf.Cos(9*a-.3f)+.085f*Mathf.Sin(17*a)+.041f*Mathf.Cos(31*a);
                float saddle=Mathf.SmoothStep(.13f,1,Mathf.Clamp01((Mathf.Abs(edge.z-.274f)-.11f)*4.2f));
                if(edge.x<-.92f) ridge*=saddle;
                float flank=Mathf.Pow(Mathf.Abs(edge.x),6);
                float breadth=(2.4f+ridge*(6.5f+flank*9.8f))*(edge.x<-.92f?saddle:1);
                float summit=(.4f+ridge*4.8f)*(.19f+.81f*rear);
                for(int k=0;k<=layers;k++)
                {
                    float u=k/(float)layers;
                    float reach=3.6f+(.36f*Mathf.Cos(11*a)+u*breadth)*scale;
                    float level=-1.48f+summit*scale*(1-Mathf.Abs(u*2-1));
                    current[k]=center+Vector3.Scale(edge,V(area.width*.5f+reach,0,area.height*.5f+reach))+Vector3.up*level;
                }
                if(i==0) System.Array.Copy(current,first,current.Length);
                if(i==steps) System.Array.Copy(first,current,current.Length);
                if(i>0)
                {
                    for(int k=0;k<layers;k++)
                    {
                        var b=previous[k];var c=current[k];
                        var e=previous[k+1];var f=current[k+1];
                        float u=1-Mathf.Abs((2*k+1f)/layers-1);
                        var tint=Color.Lerp(C(0xe2dac7),C(0xa5b6a1),u*(.68f+.32f*rear));
                        var lip=Color.Lerp(tint,C(0x776f55),.2f+.16f*rear);
                        var l=V(b.x,e.y,b.z);var r=V(c.x,f.y,c.z);
                        rim.Quad(b,c,r,l,lip,10);
                        rim.Quad(l,r,f,e,tint,10);
                        if(k==1 && ridge>.46f && Noise(i,k,31)>.67f && rear>.23f)
                            Pine(rim,rimShade,(l+r+e+f)*.25f,scale*(.68f+1.38f*Noise(i,k,23)),Noise(i,k,45),true);
                    }
                    if(i%2==0)
                    {
                        var p=(current[layers/2]+previous[layers/2])*.5f;
                        p.y=-1.523f;
                        float size=scale*(4.4f+ridge*6.1f);
                        rimShade.Shadow(p+V(.64f,0,-.83f)*scale,size,size*.96f,.17f);
                    }
                }
                var swap=previous;previous=current;current=swap;
            }
        }
    }
}
