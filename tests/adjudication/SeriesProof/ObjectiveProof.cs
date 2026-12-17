using TuringSignalRelay;
using Tsr.NextAdjudication;

internal static class ObjectiveProof
{
    internal static void Run(RelayMapData map,RelayConfig full)
    {
        int steps=0,captures=0,holds=0;
        foreach(int path in Enumerable.Range(0,7))
        {
            var e=new RelayMatchEngine(RelayFrontlineDefinition.Configuration(full),map);
            var state=e.GetSnapshot();
            var units=state.units.GroupBy(x=>x.side).ToDictionary(g=>g.Key,g=>g.Take(3).ToArray());
            foreach(var unit in state.units){unit.x=0;unit.y=0;}
            var old=new RelayFrontlineObjective {id=701,lane="center",minX=46,maxX=48,minY=46,maxY=48,
                opensTick=10,closesTick=150,rewardHalfPoints=180};
            state.frontline=[old];
            var next=ControlProgress.Empty;
            int awards=0;
            for(int tick=0;tick<=160;tick++)
            {
                state.tick=tick;
                int wantRed=path switch {
                    0=>3,1=>tick<22?0:2,2=>tick<50||tick>=75?3:1,3=>2,4=>0,5=>tick>=70?3:0,_=>3};
                int wantBlue=path switch {
                    0=>0,1=>tick>35&&tick<65?2:0,2=>0,3=>2,4=>3,5=>0,_=>tick<60?0:3};
                foreach(var side in new[]{0,1})
                {
                    for(int i=0;i<units[side].Length;i++)units[side][i].x=units[side][i].y=i<(side==0?wantRed:wantBlue)?47:1;
                }
                state.nodes.Clear();
                if(path!=6||tick%2==0)state.nodes.Add(new RelayRadioNode {x=47,y=47,id=10000,side=0,radius=5,active=true,connectedToHome=true});
                state.nodes.Add(new RelayRadioNode {x=47,y=47,id=10001,side=1,radius=5,active=true,connectedToHome=true});
                int red=path==6&&tick%2==1?0:wantRed;
                var events=new List<string>();
                var res=Contention.Advance(new(10,150,180,"center"),next,tick,red,wantBlue);next=res.Progress;
                RelayFrontlineSystem.Step(state,events);
                if(next!=new ControlProgress(old.progressSide,old.holdStartedTick,old.heldTicks,old.winnerSide,old.capturedTick,old.redStrength,old.blueStrength)||
                   !events.SequenceEqual(res.Events)||state.ledger.Count(v=>v.reason=="frontline-control")!=awards+(res.AwardedHalfPoints>0?1:0))
                    throw new InvalidDataException("Frontline current state, events or score drift at "+path+"/"+tick);
                if(res.AwardedHalfPoints>0)
                {
                    if(state.ledger.Last().awardedHalfPoints!=res.AwardedHalfPoints)throw new InvalidDataException("Wrong frontline award.");
                    awards++;captures++;
                }
                steps++;
            }
        }
        foreach(int path in Enumerable.Range(0,6))
        {
            var m=RelayDuelDefinition.Map();var e=new RelayMatchEngine(RelayDuelDefinition.Configuration(full),m);
            var s=e.GetSnapshot(); var next=DuelProgress.Empty;
            foreach(var u in s.units){u.x=0;u.y=0;}
            var attacker=s.units.First(x=>x.side==0);
            for(int tick=0;tick<=1800;tick++)
            {
                s.tick=tick;
                bool active=path switch {0=>true,1=>tick>=1700,2=>tick>=1701,3=>tick%80<79,4=>tick>=500,_=>true};
                bool link=path!=4||tick%45!=1;
                bool opposition=path==5;
                attacker.x=attacker.y=active?47:0;s.nodes.Clear();
                if(link)s.nodes.Add(new RelayRadioNode {x=47,y=47,id=10000,side=0,radius=0,active=true,connectedToHome=true});
                if(opposition)s.nodes.Add(new RelayRadioNode {x=47,y=47,id=10001,side=1,radius=0,active=true,connectedToHome=true});
                next=Contention.DecideDuel(next,tick,active,link,opposition);
                RelayDuelSystem.Step(s,m);
                var d=s.duel;
                if(next!=new DuelProgress(d.holdStartedTick,d.heldTicks,d.winnerSide,d.attackerPresent,d.attackerConnected,d.defenderConnected)||
                    (next.Winner>=0)!=s.completed)throw new InvalidDataException("Duel differential "+path+"/"+tick);
                holds++;if(s.completed)break;
            }
        }
        Console.WriteLine($"R4_OBJECTIVE_PROOF_PASS frontline_steps={steps} awards={captures} duel_steps={holds}");
    }
}
