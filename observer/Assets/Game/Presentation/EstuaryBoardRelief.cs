using System.Collections.Generic;
using UnityEngine;

namespace TuringSignalRelay
{
    // A removable, presentation-only layer. The original terrain, routes and entities
    // are never regenerated or moved; rock meshes are not physical objects.
    internal static class EstuaryBoardRelief
    {
        private const int Grass = 0, Road = 1, Water = 2, Mountain = 3;
        private const int MaxBanks = 18, MaxOutcrops = 7;
        private static readonly Vector2Int[] BankDirections = {
            new Vector2Int(1,0), new Vector2Int(0,1), new Vector2Int(-1,0), new Vector2Int(0,-1)
        };
        private static readonly Color Chalk = C(157, 147, 113), Granite = C(99, 113, 102);
        private static Color C(byte r, byte g, byte b) => new Color32(r,g,b,255);
        private static bool IsOriginalTree(int x, int z) => (x*17+z*31)%139==0;

        internal static Vector2Int RetiredTree(ObserverFrame frame)
        {
            // Remove at most one original roadside tree: it is the grass-tile candidate
            // next to a road with the busiest two-tile corridor. Nearby water breaks ties.
            // Do not remove a tree in sparse regions where no such corridor exists.
            var best=new Vector2Int(-1,-1); int score=0;
            for (int z=1; z<frame.height-1; z++) for (int x=1; x<frame.width-1; x++)
            {
                if (Tile(frame,x,z)!=Grass || !IsOriginalTree(x,z)) continue;
                bool edge=false; int roads=0, water=0;
                for (int dz=-3; dz<=3; dz++) for (int dx=-3; dx<=3; dx++)
                {
                    int d=Mathf.Abs(dx)+Mathf.Abs(dz);
                    if(d==0 || d>3) continue;
                    int tile=Tile(frame,x+dx,z+dz);
                    if(tile==Road && d<=2) { roads++; edge|=d==1; }
                    if(tile==Water) water++;
                }
                int value=roads*32+water;
                if(edge && roads>=2 && value>score) { score=value; best=new Vector2Int(x,z); }
            }
            return best;
        }

        private struct Bank
        {
            internal int x,z,dir,key;
            internal Bank(int x,int z,int dir)
            {
                this.x=x; this.z=z; this.dir=dir; key=Hash(x,z,dir);
            }
        }

        private static int Hash(int x,int z,int salt)
        {
            unchecked {
                uint a=(uint)(x*1619+z*31337+salt*6971);
                a=(a^(a>>16))*0x7feb352du; a=(a^(a>>15))*0x846ca68bu; return (int)((a^(a>>16))&0x7fffffffu);
            }
        }
        private static float Unit(int key,int index) => (Hash(key,index,71)&65535)/65535f;
        private static int Tile(ObserverFrame f,int x,int z) =>
            x<0 || z<0 || x>=f.width || z>=f.height ? -1 : f.terrain[z*f.width+x];

        private static bool ClearOfRoad(ObserverFrame f,int x,int z,int radius)
        {
            for(int j=-radius;j<=radius;j++) for(int i=-radius;i<=radius;i++)
                if(Tile(f,x+i,z+j)==Road) return false;
            return true;
        }

        private static bool OpenBank(ObserverFrame f,int x,int z,Vector2Int n)
        {
            // The full stretch must be existing water on one side and grass on the
            // other. A road, bridge-shaped break or border ends the decorative run.
            for(int i=-2;i<=2;i++)
            {
                int u=x-n.y*i,v=z+n.x*i;
                if(Tile(f,u,v)!=Water || Tile(f,u+n.x,v+n.y)!=Grass || !ClearOfRoad(f,u+n.x,v+n.y,1))
                    return false;
            }
            return true;
        }

        private static Vector3 Point(Vector3 p,Vector2Int n,float along,float across,float y) =>
            new Vector3(p.x-n.y*along+n.x*across,y,p.z+n.x*along+n.y*across);

        private static void Run(EstuaryBackdrop.Batch b,Bank bank)
        {
            Vector2Int n=BankDirections[bank.dir];
            Vector3 pivot=new Vector3(bank.x+.5f+n.x*.5f,0,bank.z+.5f+n.y*.5f);
            Color foam=C(179,210,193), glass=C(115,174,166), shoal=C(145,187,168), clay=C(153,146,108), dried=C(188,177,132);
            float length=Mathf.Lerp(1.44f,2.05f,Unit(bank.key,1));
            // Tapered sand-colored shelves, then nested offset ripple contours on the
            // water side. Nothing spans the river or changes the road/river boundary.
            Vector3 s0=Point(pivot,n,-length,.085f,.027f), s1=Point(pivot,n,-length*.51f,.34f,.052f);
            Vector3 s2=Point(pivot,n,length*.43f,.29f,.046f), s3=Point(pivot,n,length*.88f,.082f,.025f);
            Vector3 lip=Point(pivot,n,-length*.47f,.065f,.038f), toe=Point(pivot,n,length*.46f,.065f,.038f);
            b.Tri(s0,s1,lip,clay,dried,clay);
            b.Quad(lip,toe,s2,s1,clay,dried);
            b.Tri(toe,s2,s3,clay,dried,clay);
            for(int band=0;band<3;band++)
            {
                float center=.18f+band*.237f;
                float extent=length*(1f-.14f*band);
                Color col=band==0?shoal:band==1?glass:foam;
                float bend=(Unit(bank.key,band+2)-.5f)*.068f;
                Vector3 a=Point(pivot,n,-extent,-center,-.076f);
                Vector3 d=Point(pivot,n,-extent*.34f,-center-bend,-.076f);
                Vector3 e=Point(pivot,n,extent*.36f,-center+bend,-.076f);
                Vector3 h=Point(pivot,n,extent*.84f,-center,-.076f);
                float thickness=band==0?.092f:band==1?.062f:.040f;
                var d1=d+new Vector3(-n.x*thickness,0,-n.y*thickness);
                var e1=e+new Vector3(-n.x*thickness*.8f,0,-n.y*thickness*.8f);
                // Keep value variation at ends rather than a solid lane-like line.
                var end=Color.Lerp(glass,col,.35f);
                b.Tri(a,d,d1,end,col,col);
                b.Quad(d,e,e1,d1,col,col);
                b.Tri(e,h,e1,col,end,col);
            }
        }

        private static bool Fits(ObserverFrame f,Vector3 p,float r,int k,Vector2Int retired)
        {
            // Circumscribed footprint for any orientation; also keep away from
            // the legacy tree canopy and taller mountain model.
            int x0=Mathf.FloorToInt(p.x-r), x1=Mathf.FloorToInt(p.x+r);
            int z0=Mathf.FloorToInt(p.z-r), z1=Mathf.FloorToInt(p.z+r);
            for(int z=z0;z<=z1;z++) for(int x=x0;x<=x1;x++)
                if(Tile(f,x,z)!=k || !ClearOfRoad(f,x,z,1)) return false;
            for(int z=z0-1;z<=z1+1;z++) for(int x=x0-1;x<=x1+1;x++)
            {
                int tile=Tile(f,x,z);
                if((tile==Grass && IsOriginalTree(x,z) && (x!=retired.x || z!=retired.y)) ||
                   (tile==Mountain && (x*17+z*31)%37==0)) return false;
            }
            return true;
        }

        private static bool Rock(EstuaryBackdrop.Batch b,ObserverFrame f,Vector3 p,float rx,float rz,float high,int k,int key,Vector2Int retired)
        {
            if(!Fits(f,p,Mathf.Max(rx,rz)*1.08f,k,retired)) return false;
            float azimuth=Unit(key,7)*6.2831853f;
            Color moss=Color.Lerp(Chalk,C(128,141,103),Unit(key,8)*.72f);
            const int Sides=7; var rim=new Vector3[Sides*4];
            float[] rad={1,.99f,.87f,.59f}, level={0,.27f,.43f,.86f};
            for(int i=0;i<Sides;i++)
            {
                float a=azimuth+i*6.2831853f/Sides, n=.77f+.27f*Unit(key,i+9);
                for(int ring=0;ring<4;ring++)
                    rim[ring*Sides+i]=p+new Vector3(Mathf.Cos(a)*rx*n*rad[ring],
                        high*(level[ring]+(ring==0?0:.10f*Mathf.Cos(a+1.2f))),Mathf.Sin(a)*rz*n*rad[ring]);
            }
            Vector3 crown=p+new Vector3(rx*.14f,high,rz*.06f);
            for(int i=0;i<Sides;i++)
            {
                int j=(i+1)%Sides;
                float light=.85f+.25f*Mathf.Cos(azimuth+(i+.5f)*6.2831853f/Sides+.55f);
                b.Quad(rim[i],rim[j],rim[Sides+j],rim[Sides+i],Granite*light,Granite*light);
                b.Quad(rim[Sides+i],rim[Sides+j],rim[2*Sides+j],rim[2*Sides+i],Chalk*light,Chalk*light);
                b.Quad(rim[2*Sides+i],rim[2*Sides+j],rim[3*Sides+j],rim[3*Sides+i],Granite*light,moss*light);
                b.Tri(rim[3*Sides+i],rim[3*Sides+j],crown,moss*light,moss*light,moss*1.14f);
            }
            return true;
        }

        internal static Mesh Build(Transform scenery,ObserverFrame f,Vector2Int retired,Material palette)
        {
            var candidates=new List<Bank>();
            for(int z=2;z<f.height-2;z++) for(int x=2;x<f.width-2;x++)
            {
                if(Tile(f,x,z)!=Water) continue;
                for(int dir=0;dir<BankDirections.Length;dir++)
                    if(OpenBank(f,x,z,BankDirections[dir])) candidates.Add(new Bank(x,z,dir));
            }
            candidates.Sort((a,b)=>a.key!=b.key?a.key.CompareTo(b.key):a.z!=b.z?a.z.CompareTo(b.z):a.x!=b.x?a.x.CompareTo(b.x):a.dir.CompareTo(b.dir));
            var batch=new EstuaryBackdrop.Batch();
            var banks=new List<Bank>(MaxBanks);
            foreach(var bank in candidates)
            {
                bool overlap=false;
                foreach(var p in banks)
                {
                    int dx=bank.x-p.x,dz=bank.z-p.z;
                    if(dx*dx+dz*dz<(bank.dir==p.dir?91:40)) { overlap=true; break; }
                }
                if(overlap) continue;
                banks.Add(bank); Run(batch,bank);
                if(banks.Count==MaxBanks) break;
            }
            foreach(var bank in banks)
            {
                Vector2Int n=BankDirections[bank.dir];
                Vector3 pivot=new Vector3(bank.x+.5f+n.x*.5f,0,bank.z+.5f+n.y*.5f);
                // A three-piece, asymmetric layered rock cluster just outside the
                // water, with feet wholly inside already existing grass cells.
                Rock(batch,f,Point(pivot,n,-.43f,1.08f,.015f),.72f,.57f,.69f,Grass,bank.key,retired);
                Rock(batch,f,Point(pivot,n,-1.33f,.83f,.015f),.44f,.51f,.39f,Grass,bank.key+1,retired);
                Rock(batch,f,Point(pivot,n,.48f,.77f,.015f),.41f,.33f,.28f,Grass,bank.key+2,retired);
            }
            // In compact duel/single-cell rivers there may be no suitable shore.
            // Existing broad rocky ground can still receive restrained low caps.
            var outcrops=new List<Vector2Int>(MaxOutcrops);
            for(int z=1;z<f.height-1 && outcrops.Count<MaxOutcrops;z++)
                for(int x=1;x<f.width-1 && outcrops.Count<MaxOutcrops;x++)
                {
                    if(Tile(f,x,z)!=Mountain || Hash(x,z,11)%7!=0) continue;
                    bool nearby=false;
                    foreach(var p in outcrops) if((new Vector2Int(x,z)-p).sqrMagnitude<36) { nearby=true; break; }
                    if(!nearby && Rock(batch,f,new Vector3(x+.5f,.123f,z+.5f),.44f,.36f,.37f,Mountain,Hash(x,z,13),retired))
                        outcrops.Add(new Vector2Int(x,z));
                }
            if(banks.Count==0 && outcrops.Count==0) return null;
            var mesh=batch.Mesh("Board relief | sediment shelves, tidal rills and layered rocks");
            var root=new GameObject("Board relief (non-interactive)").transform;
            root.SetParent(scenery,false);
            EstuaryBackdrop.Mount(root,mesh,palette);
            return mesh;
        }
    }
}
