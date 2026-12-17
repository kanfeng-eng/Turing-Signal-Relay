using Next = Tsr.NextAdjudication;

namespace TuringSignalRelay;

[Serializable]
public sealed class RelayGameOutcome
{
    public int[] teamBySide;
    public RelayResult result;
    public bool forfeit;
    public int faultSide = -1;
}

[Serializable]
public sealed class RelaySeriesResult
{
    public string type = "relay-series-result";
    public string status, decision;
    public string seriesRulesVersion = "signal-relay-series-1";
    public int decisiveAttackerTeam;
    public int winnerTeam = -1;
    public int[] totalScoreHalfPoints = new int[2], bestGameScoreHalfPoints = new int[2], urgentDeliveredCounts = new int[2];
    public int[] frontlineCaptures;
    public RelayGameOutcome[] games;
    public RelayGameOutcome decisiveGame;
}

public static class RelaySeries
{
    static Next.Settings Settings(RelayResult result)
    {
        var c=result.config;
        return new(c.seed,c.protocolVersion,result.mapHash,c.rulesHash,string.IsNullOrEmpty(c.parametersHash)
            ? RelayStateHash.DefaultParametersHash:c.parametersHash,c.durationTicks,c.featureSet,c.supplementalRulesHash);
    }
    static Next.GameEnd Game(RelayGameOutcome input)
    {
        ValidateMapping(input);
        var state=input.result.finalSnapshot;
        if(state.scoreHalfPoints is not {Length:2})throw new ArgumentException("Invalid paired game result.");
        int Count(int side,Func<string,bool> reason)=>state.ledger.Count(entry=>entry.side==side&&reason(entry.reason));
        Next.Pair Urgent()=>new(Count(0,r=>r is "urgent-delivery" or "assault-delivery"),Count(1,r=>r is "urgent-delivery" or "assault-delivery"));
        Next.Pair Frontline()=>new(Count(0,r=>r=="frontline-control"),Count(1,r=>r=="frontline-control"));
        return new(Settings(input.result),input.teamBySide[0],new(state.scoreHalfPoints[0],state.scoreHalfPoints[1]),
            Urgent(),Frontline(),state.completed,input.forfeit?input.faultSide:null);
    }
    static void ValidateMapping(RelayGameOutcome game)
    {
        if(game?.result?.config==null||game.result.finalSnapshot==null||game.teamBySide is not {Length:2}||
            game.teamBySide[0] is not (0 or 1)||game.teamBySide[1]!=1-game.teamBySide[0])
            throw new ArgumentException("Invalid paired game result.");
    }
    public static RelaySeriesResult Aggregate(RelayGameOutcome first,RelayGameOutcome second,int decisiveAttackerTeam=0,
        RelayGameOutcome decisive=null,bool decisiveRequired=true)
    {
        if(decisiveAttackerTeam is not (0 or 1))throw new ArgumentOutOfRangeException(nameof(decisiveAttackerTeam));
        var a=Game(first);var b=Game(second);
        bool frontline=first.result.config.IsFrontline();
        if(frontline&&!decisiveRequired)throw new ArgumentException("Frontline series require a decisive game when tied.");
        var version=frontline?Next.SeriesVersion.Frontline3:decisiveRequired?Next.SeriesVersion.Duel2:Next.SeriesVersion.Legacy1;
        var judgment=Next.Adjudicator.Decide(version,a,b,decisiveAttackerTeam);
        RelayGameOutcome included=null;
        if(decisive!=null&&judgment.Reason!=Next.Reason.Fault)
        {
            if(judgment.State!=Next.SeriesState.WaitingForDuel)throw new ArgumentException("A decisive game is only valid after a complete normal tie.");
            ValidateMapping(decisive);
            var s=decisive.result.finalSnapshot;
            decisive.result.config.Validate();
            var decisiveEnd=new Next.DuelEnd(Settings(decisive.result),decisive.teamBySide[0],s.tick,s.duel?.heldTicks??0,
                s.duel?.attackerPresent??false,s.duel?.attackerConnected??false,s.duel?.defenderConnected??false,
                s.duel?.winnerSide??-1,s.completed,decisive.forfeit?decisive.faultSide:null);
            judgment=Next.Adjudicator.Decide(version,a,b,decisiveAttackerTeam,decisiveEnd,new RelayMap(RelayDuelDefinition.Map()).Hash);
            included=decisive;
        }
        string status=judgment.State switch {Next.SeriesState.OneFault=>"forfeit",Next.SeriesState.TwoFaults=>"both-forfeit",
            Next.SeriesState.WaitingForDuel=>"needs-decisive-stage",_=>"completed"};
        string decision=judgment.Reason switch {Next.Reason.TotalHalfPoints=>"total-score",Next.Reason.BestIndividualHalfPoints=>"best-game-score",
            Next.Reason.Objectives=>frontline?"frontline-captures":"urgent-deliveries",Next.Reason.Draw=>"draw",
            Next.Reason.ExactTie=>"awaiting-decisive",Next.Reason.DuelAttack=>"decisive-attack",Next.Reason.DuelDefense=>"decisive-defense",
            Next.Reason.Fault=>"participant-fault",_=>throw new ArgumentOutOfRangeException()};
        static int[] Pair(Next.Pair p)=>[p.A,p.B];
        return new RelaySeriesResult { games=[first,second],decisiveGame=included,status=status,decision=decision,decisiveAttackerTeam=decisiveAttackerTeam,
            seriesRulesVersion=frontline?RelayFrontlineDefinition.SeriesVersion:decisiveRequired?RelayDuelDefinition.SeriesVersion:"signal-relay-series-1",
            winnerTeam=judgment.Winner??-1,totalScoreHalfPoints=Pair(judgment.Totals),bestGameScoreHalfPoints=Pair(judgment.Best),
            urgentDeliveredCounts=Pair(judgment.Urgents),frontlineCaptures=judgment.Frontlines is Next.Pair f?Pair(f):null };
    }
}