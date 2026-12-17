using System;
using System.Collections.Generic;
using System.Linq;
namespace TuringSignalRelay
{
    public enum UnitRole { Communicator, Engineer, Transporter }
    public enum TerrainKind { Grass, Road, River, Mountain }
    public enum CrossingKind { RopeBridge, Ferry, BuiltBridge }
    public struct GridPosition : IEquatable<GridPosition>
    {
        public readonly int X, Y;
        public GridPosition(int x,int y)=>(X,Y)=(x,y);
        public bool Equals(GridPosition p)=>(X,Y).Equals((p.X,p.Y));
        public override bool Equals(object obj)=>obj is GridPosition p && Equals(p);
        public override int GetHashCode()=>unchecked(101*X+Y);
    }
    [Serializable] public sealed class CrossingDefinition
    {
        public int id,fromX,fromY,toX,toY;
        public CrossingKind kind;
        public bool enabled;
        public CrossingDefinition Copy()=>new CrossingDefinition{id=id,fromX=fromX,fromY=fromY,toX=toX,toY=toY,kind=kind,enabled=enabled};
    }
    public static class RelayGeometry
    {
        public static bool Within(int ax,int ay,int bx,int by,int radius)
        {
            long dx=(long)ax-bx,dy=(long)ay-by;
            if(dx>radius||dx<-(long)radius||dy>radius||dy<-(long)radius)return false;
            return dx*dx <= (long)radius*radius-dy*dy;
        }
    }
    [Serializable] public sealed class RelayResult
    {
        public string type="relay-result";
        public int resultVersion=1;
        public string status="movement-plain-report-completed";
        public RelayConfig config;
        public string mapHash,stateHash;
        public RelayState finalSnapshot;
    }
    public static class RelayScenario
    {
        public static RelayRecording Run(RelayConfig config,RelayMapData mapData)
        {
            var engine=new RelayMatchEngine(config,mapData);
            var map=new RelayMap(mapData);
            var trace=new RelayRecording{config=engine.Config,map=engine.MapData,mapHash=engine.MapHash,initialStateHash=engine.StateHash()};
            var frames=new List<RelayRecordedTick>();
            while(!engine.Completed)
            {
                var plans=Enumerable.Range(0,2).Select(side=>Plan(engine.GetObservation(side),map)).ToArray();
                engine.Step(plans[0],plans[1]);
                frames.Add(new RelayRecordedTick{tick=engine.Tick,batches=plans.Where(p=>p!=null).ToArray(),stateHash=engine.StateHash()});
            }
            trace.frames=frames.ToArray();
            return trace;
        }
        static RelayCommandBatch Plan(RelayObservation frame,RelayMap map)
        {
            var unit=frame.units.First(u=>u.id==frame.side*100);
            if(unit.task!="idle")return null;
            var cmd=new RelayCommand{unitId=unit.id};
            if(unit.messageIds.Count!=0)
            {
                var home=map.Headquarters(frame.side);
                if(unit.x==home.x&&unit.y==home.y) cmd.action="deliverMsg";
                else Move(cmd,home.x,home.y);
            }
            else
            {
                var message=frame.messages.FirstOrDefault(m=>m.kind=="plain"&&!m.expired&&m.carrierId==-1&&m.deliveredTick<0);
                var report=map.Reports(frame.side)[0];
                int x=message?.x??report.x,y=message?.y??report.y;
                if(unit.x!=x||unit.y!=y) Move(cmd,x,y);
                else if(message==null)return null;
                else {cmd.action="loadMsg";cmd.messageId=message.id;}
            }
            return new RelayCommandBatch{protocolVersion=2,type="relay-commands",tick=frame.tick,side=frame.side,actions=new[]{cmd}};
        }
        static void Move(RelayCommand cmd,int x,int y) {cmd.action="moveTo";cmd.x=x;cmd.y=y;}
        public static RelayResult Result(RelayMatchEngine engine)
        {
            if(!engine.Completed)throw new InvalidOperationException("Cannot finalize a running scenario.");
            var r=new RelayResult{config=engine.Config,mapHash=engine.MapHash,stateHash=engine.StateHash(),finalSnapshot=engine.GetSnapshot()};
            if(r.config.FullRules())r.status="full-rules-completed";
            return r;
        }
    }
}

