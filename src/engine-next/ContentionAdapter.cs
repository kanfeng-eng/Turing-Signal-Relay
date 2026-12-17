using Next = Tsr.NextAdjudication;

namespace TuringSignalRelay;

public static class RelayFrontlineSystem
{
    public static void Step(RelayState state,List<string> events)
    {
        foreach(var objective in state.frontline)
        {
            if(objective.winnerSide>=0 || state.tick<objective.opensTick || state.tick>objective.closesTick)continue;
            int red=0,blue=0;
            if(state.tick<objective.closesTick)
                foreach(var unit in state.units)
                {
                    if(!objective.Contains(unit.x,unit.y)||RadioNetwork.Covering(state,unit.side,unit.x,unit.y)==null)continue;
                    if(unit.side==0)red++;else blue++;
                }
            Next.ControlProgress old=new(objective.progressSide,objective.holdStartedTick,objective.heldTicks,
                objective.winnerSide,objective.capturedTick,objective.redStrength,objective.blueStrength);
            var result=Next.Contention.Advance(new(objective.opensTick,objective.closesTick,objective.rewardHalfPoints,objective.lane),
                old,state.tick,red,blue);
            var p=result.Progress;
            objective.progressSide=p.Lead;objective.holdStartedTick=p.Began;objective.heldTicks=p.Held;
            objective.winnerSide=p.Winner;objective.capturedTick=p.Captured;objective.redStrength=p.Red;objective.blueStrength=p.Blue;
            if(p.Winner>=0)FullMessageSystem.Award(state,p.Winner,"frontline-control",result.AwardedHalfPoints,objective.id);
            events.AddRange(result.Events);
        }
    }
}

public static class RelayDuelSystem
{
    public static void Step(RelayState state, RelayMapData map)
    {
        var duel=state.duel??throw new InvalidOperationException("Missing decisive state.");
        var prior=new Next.DuelProgress(duel.holdStartedTick,duel.heldTicks,duel.winnerSide,duel.attackerPresent,duel.attackerConnected,duel.defenderConnected);
        bool onHub=state.units.Exists(u=>u.side==0&&u.x is >=47 and <=48&&u.y is >=47 and <=48);
        bool Linked(int side)=>Array.Exists(map.sites,s=>s.kind=="hub"&&RadioNetwork.Covering(state,side,s.x,s.y)!=null);
        var next=Next.Contention.DecideDuel(prior,state.tick,onHub,Linked(0),Linked(1));
        duel.holdStartedTick=next.Began;duel.heldTicks=next.Held;duel.winnerSide=next.Winner;
        duel.attackerPresent=next.AttackerOnHub;duel.attackerConnected=next.Connected;duel.defenderConnected=next.Defending;
        state.completed=duel.winnerSide>=0;
    }
}