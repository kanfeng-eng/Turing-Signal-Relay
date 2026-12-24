using UnityEngine;

namespace TuringSignalRelay
{
    // Display samples only. Never reconstruct a route, action or encounter behind fog.
    internal static class ObserverMotion
    {
        static float Limit(UnitRole role) => Mathf.Max(1f/GridPathfinder.EnterTicks(TerrainKind.Road,role),
            2f/GridPathfinder.CrossingTicks(CrossingKind.BuiltBridge,role));
        static readonly float[] speeds={Limit(UnitRole.Communicator),Limit(UnitRole.Engineer),Limit(UnitRole.Transporter)};

        public static bool Connected(ObserverFrame a,ObserverEntity x,ObserverFrame b,ObserverEntity y,int side)
        {
            if(a==null || b==null || x==null || y==null || x.id!=y.id || x.kind!=y.kind || x.kind>2 ||
                x.side!=y.side || !a.Visible(x,side) || !b.Visible(y,side) || a.width!=b.width || a.height!=b.height) return false;
            int ticks=b.tick-a.tick;
            float dx=Mathf.Abs(y.x-x.x),dy=Mathf.Abs(y.y-x.y);
            if(ticks<1 || ticks>10 || dx+dy>speeds[x.kind]*ticks+.00002f) return false;
            if(dx+dy==0) return true;
            // Include both sides of a diagonal corner. A sparse record cannot prove which way round it went.
            int left=Mathf.RoundToInt(Mathf.Min(x.x,y.x)),right=Mathf.RoundToInt(Mathf.Max(x.x,y.x));
            int top=Mathf.RoundToInt(Mathf.Min(x.y,y.y)),bottom=Mathf.RoundToInt(Mathf.Max(x.y,y.y));
            if(right>=a.width || bottom>=a.height) return false;
            for(int row=top;row<=bottom;row++)
                for(int col=left;col<=right;col++)
                {
                    int k=row*a.width+col;
                    if(a.terrain[k]!=(int)TerrainKind.River && b.terrain[k]!=(int)TerrainKind.River) continue;
                    if(dx*dy!=0 || (dx==0?x.x!=col:x.y!=row)) return false;
                    int step=dx==0?a.width:1;
                    if((dx==0?row==0 || row+1>=a.height:col==0 || col+1>=a.width) ||
                        a.terrain[k-step]==(int)TerrainKind.River || a.terrain[k+step]==(int)TerrainKind.River) return false;
                    foreach(var point in a.entities)
                        if(point.kind==4 && point.x==col && point.y==row && a.Visible(point,side))
                            return point.activity=="BuiltBridge:available" || point.activity=="RopeBridge:available" ||
                                point.activity=="Ferry:available";
                    // Slim views omit bridges. Require a visible moving sample already partway across, never infer a crossing from two banks.
                    bool OnSpan(ObserverEntity unit)=>unit.activity=="move" && Mathf.Abs(dx==0?unit.y-row:unit.x-col)<1;
                    return a.rulesVersion=="observer-fixture" && (OnSpan(x) || OnSpan(y)) &&
                        (dx==0?x.y!=Mathf.Round(x.y) || y.y!=Mathf.Round(y.y):x.x!=Mathf.Round(x.x) || y.x!=Mathf.Round(y.x));
                }
            return true;
        }

        public static ObserverFrame Between(ObserverFrame from,ObserverFrame to,int tick,int side)
        {
            float t=(tick-from.tick)/(float)(to.tick-from.tick);
            var entities=(ObserverEntity[])from.entities.Clone();
            for(int i=0;i<entities.Length;i++)
            {
                var x=entities[i];
                if(x.kind>2) continue;
                var y=TableField.Lookup(to,x.id);
                if(!Connected(from,x,to,y,side) || (x.x==y.x && x.y==y.y)) continue;
                entities[i]=new ObserverEntity { id=x.id,side=x.side,kind=x.kind,visibleToMask=x.visibleToMask,
                    label=x.label,shortLabel=x.shortLabel,activity=x.activity,suppressed=x.suppressed,
                    x=Mathf.Lerp(x.x,y.x,t),y=Mathf.Lerp(x.y,y.y,t) };
            }
            return new ObserverFrame { type=from.type,protocolVersion=from.protocolVersion,tick=tick,
                durationTicks=from.durationTicks,staticTerrainKnown=true,terrain=from.terrain,visibleToMask=from.visibleToMask,
                entities=entities,scoreHalfPoints=from.scoreHalfPoints };
        }
    }
}
