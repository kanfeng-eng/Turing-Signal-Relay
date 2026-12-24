using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace TuringSignalRelay.Editor
{
    // Local QA inputs only. Drive the same command envelope and hash verification as an imported match.
    internal static class FieldRecordings
    {
        static RelayCommandBatch Orders(RelayState state,int team,bool duel,bool defend)
        {
            var actions=new List<RelayCommand>();
            foreach(var u in state.units)
            {
                if(u.side!=team || u.edgeCompleteTick>state.tick || u.task=="buildRelay" || u.task=="setupStation") continue;
                int n=u.id%100;
                void Act(string action,int x=0,int y=0)=>actions.Add(new RelayCommand{unitId=u.id,action=action,x=x,y=y});
                void Go(int x,int y,string arrival=null)
                {
                    if(team==1) {x=95-x; y=95-y;}
                    if(u.x!=x || u.y!=y)
                    {
                        if(u.targetX!=x || u.targetY!=y || u.task=="idle") Act("moveTo",x,y);
                    }
                    else if(arrival!=null && !u.stationActive) Act(arrival,x,y);
                }
                if(duel)
                {
                    if(n<2 && (team==0 || defend)) Go(n==0?42:47,n==0?42:47,"setupStation");
                    else if(n>=2) Go(34+n*2,36+n);
                    continue;
                }
                if(n<=2) Go(14+n*6,14+n*6,"setupStation");
                else if(n==3 || n==4)
                {
                    int pos=n==3?32:40;
                    if(state.stations.Exists(s=>s.side==team && s.x==(team==0?pos:95-pos) && s.y==s.x))
                        Go(n==3?33:39,n==3?37:44);
                    else if(u.materials<2)
                    {
                        if(state.tick<500) Go(n==3?20:32,n==3?29:24);
                        else Go(n==3?20:32,n==3?29:24,"pickup");
                    }
                    else if((team==0?u.y:95-u.y)<31) Go(20,31);
                    else Go(pos,pos,"buildRelay");
                }
                else if((team==0?u.y:95-u.y)<31) Go(20,31);
                else if(team==1) Go(n==5?42:38,n==5?39:48);
                else if(n==5) Go(45,46);
                else Go(state.tick>=1821 && state.tick<1910?43:45,49);
            }
            return actions.Count==0?null:new RelayCommandBatch{tick=state.tick,side=team,type="relay-commands",protocolVersion=2,actions=actions.ToArray()};
        }

        public static RelayRecording Make(string root,string folder,bool duel,bool defend=false)
        {
            var origin=JsonUtility.FromJson<RelayConfig>(File.ReadAllText(Path.Combine(root,"fixtures/protocol/relay-full-config.json")));
            var cfg=duel?RelayDuelDefinition.Configuration(origin):RelayFrontlineDefinition.Configuration(origin);
            var map=duel?RelayDuelDefinition.Map():JsonUtility.FromJson<RelayMapData>(File.ReadAllText(Path.Combine(root,"fixtures/world/map-v1.json")));
            var engine=new RelayMatchEngine(cfg,map);
            var record=new RelayRecording {config=cfg,map=map,initialStateHash=engine.StateHash(),mapHash=engine.MapHash};
            var series=new List<RelayRecordedTick>();
            var batches=new List<RelayCommandBatch>();
            int rejects=0;
            var report=new System.Text.StringBuilder("tick,red,blue,links,stations,progress,winner,hash\n");
            while(!engine.Completed)
            {
                var s=engine.GetSnapshot();
                var red=Orders(s,0,duel,defend);
                var blue=Orders(s,1,duel,defend);
                if(s.tick==1800 && !duel)
                    Debug.Log("P2_FORMATION "+string.Join(" ",s.units.Select(u=>$"{u.id}@{u.x},{u.y}/{u.task}"))+" stations="+s.stations.Count+" links="+s.links.Count);
                if(s.commandResults!=null) foreach(var r in s.commandResults)
                    if(!r.accepted && ++rejects<=4) Debug.Log($"P2_ORDER {s.tick} {r.unitId} {r.action} {r.reason}");
                engine.Step(red,blue);
                batches.Clear();
                if(red!=null) batches.Add(red);
                if(blue!=null) batches.Add(blue);
                var hash=engine.StateHash();
                series.Add(new RelayRecordedTick{tick=engine.Tick,batches=batches.ToArray(),stateHash=hash});
                if(s.tick%100==0 || duel || s.tick>=1799 && s.tick<2150)
                    report.AppendLine($"{s.tick},{s.scoreHalfPoints[0]},{s.scoreHalfPoints[1]},{s.links.Count},{s.stations.Count},{(duel?s.duel.heldTicks:s.frontline[0].heldTicks)},{(duel?s.duel.winnerSide:s.frontline[0].winnerSide)},{(s.tick==0?record.initialStateHash:series[s.tick-1].stateHash)}");
            }
            record.frames=series.ToArray();
            string name=duel?(defend?"defense":"attack"):"regular";
            File.WriteAllText(Path.Combine(folder,name+".replay.json"),JsonUtility.ToJson(record));
            var final=engine.GetSnapshot();
            report.AppendLine($"{final.tick},{final.scoreHalfPoints[0]},{final.scoreHalfPoints[1]},{final.links.Count},{final.stations.Count},{(duel?final.duel.heldTicks:final.frontline[0].heldTicks)},{(duel?final.duel.winnerSide:final.frontline[0].winnerSide)},{engine.StateHash()}");
            File.WriteAllText(Path.Combine(folder,name+".csv"),report.ToString());
            Debug.Log($"P2_RECORD {name} ticks={final.tick} rejected={rejects} winner={(duel?final.duel.winnerSide:final.frontline[0].winnerSide)} hash={engine.StateHash()}");
            return record;
        }

        public static void Generate()
        {
            string root=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
            string folder=Directory.CreateDirectory(Path.Combine(root,"artifacts/p2")).FullName;
            Make(root,folder,false);
            Make(root,folder,true);
            Make(root,folder,true,true);
        }
    }
}
