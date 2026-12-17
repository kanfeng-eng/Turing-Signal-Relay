namespace Tsr.NextAdjudication;

// These values come from a verified game result, not from a browser or one of the AIs.
// This library is deliberately not registered as the current production rules provider.
public enum SeriesVersion { Legacy1, Duel2, Frontline3 }
public enum SeriesState { Winner, LegacyDraw, WaitingForDuel, OneFault, TwoFaults }
public enum Reason { TotalHalfPoints, BestIndividualHalfPoints, Objectives, Draw, ExactTie, DuelAttack, DuelDefense, Fault }
public readonly record struct Pair(int A,int B)
{
    public int For(int team)=>team switch {0=>A,1=>B,_=>throw new ArgumentOutOfRangeException(nameof(team))};
    public int Compare()=>A.CompareTo(B);
}
public sealed record Settings(int Seed,int Protocol,string MapHash,string BaseRulesHash,string ParametersHash,int PlannedTicks,
    string FeatureSet,string SupplementalRulesHash);
public sealed record GameEnd(Settings Settings,int RedTeam,Pair HalfPoints,Pair UrgentDeliveries,Pair FrontlineCaptures,
    bool Completed,int? FaultSide)
{
    public int TeamFor(int side)=>side==0?RedTeam:1-RedTeam;
    public Pair ByTeam(Pair pair)=>RedTeam==0?pair:new(pair.B,pair.A);
}
public sealed record DuelEnd(Settings Settings,int AttackingTeam,int Tick,int HeldTicks,bool AttackerPresent,bool AttackerConnected,
    bool DefenderConnected,int WinningSide,bool Completed,int? FaultSide);
public sealed record Judgment(SeriesState State,Reason Reason,int? Winner,Pair Totals,Pair Best,Pair Urgents,Pair? Frontlines);

public static class Adjudicator
{
    static bool Fault(int? s)=>s is null or 0 or 1 or 2;
    static Pair Add(Pair a,Pair b)=>new(a.A+b.A,a.B+b.B);
    static Pair Max(Pair a,Pair b)=>new(Math.Max(0,Math.Max(a.A,b.A)),Math.Max(0,Math.Max(a.B,b.B)));
    static bool ErrorFor(GameEnd end,int team)=>end.FaultSide==2||(end.FaultSide is int side&&end.TeamFor(side)==team);
    static bool Valid(GameEnd end)=>end.Settings!=null&&end.Settings.MapHash!=null&&end.RedTeam is 0 or 1&&Fault(end.FaultSide)&&
        (end.Completed||end.FaultSide!=null);

    public static Judgment Decide(SeriesVersion version,GameEnd game1,GameEnd game2,int savedAttacker,
        DuelEnd? duel=null,string? expectedDuelMap=null)
    {
        if(savedAttacker is not (0 or 1))throw new ArgumentOutOfRangeException(nameof(savedAttacker));
        if(!Enum.IsDefined(version)||!Valid(game1)||!Valid(game2)||
           game1.RedTeam==game2.RedTeam||game1.Settings!=game2.Settings)
            throw new ArgumentException("Both games must be corresponding paired results.");
        var h1=game1.ByTeam(game1.HalfPoints);var h2=game2.ByTeam(game2.HalfPoints);
        var totals=Add(h1,h2);
        var best=Max(h1,h2);
        var urgents=Add(game1.ByTeam(game1.UrgentDeliveries),game2.ByTeam(game2.UrgentDeliveries));
        Pair? fronts=version==SeriesVersion.Frontline3?
            Add(game1.ByTeam(game1.FrontlineCaptures),game2.ByTeam(game2.FrontlineCaptures)):null;
        Judgment Output(SeriesState state,Reason reason,int? winner)=>new(state,reason,winner,totals,best,urgents,fronts);
        bool left=ErrorFor(game1,0)||ErrorFor(game2,0),right=ErrorFor(game1,1)||ErrorFor(game2,1);
        if(left||right)return Output(left&&right?SeriesState.TwoFaults:SeriesState.OneFault,Reason.Fault,left&&right?null:left?1:0);

        var tests=new[]{(totals,Reason.TotalHalfPoints),(best,Reason.BestIndividualHalfPoints),(fronts??urgents,Reason.Objectives)};
        foreach(var (scores,reason) in tests)
        {
            int cmp=scores.Compare();
            if(cmp==0)continue;
            if(duel!=null)throw new ArgumentException("A duel is legal only after a complete normal tie.");
            return Output(SeriesState.Winner,reason,cmp>0?0:1);
        }
        if(version==SeriesVersion.Legacy1)
        {
            if(duel!=null)throw new ArgumentException("A legacy series does not use a duel.");
            return Output(SeriesState.LegacyDraw,Reason.Draw,null);
        }
        if(duel==null)return Output(SeriesState.WaitingForDuel,Reason.ExactTie,null);
        if(duel.Settings==null||duel.AttackingTeam!=savedAttacker||expectedDuelMap==null||
            duel.Settings.MapHash!=expectedDuelMap||duel.Settings.Seed!=game1.Settings.Seed||
            duel.Settings.BaseRulesHash!=game1.Settings.BaseRulesHash||duel.Settings.ParametersHash!=game1.Settings.ParametersHash||
            duel.Settings.FeatureSet!="relay-duel-v2"||duel.Settings.PlannedTicks!=1800||!Fault(duel.FaultSide))
            throw new ArgumentException("Invalid stored attack assignment or duel settings.");
        if(duel.FaultSide is int fault)return Output(fault==2?SeriesState.TwoFaults:SeriesState.OneFault,Reason.Fault,
            fault==2?null:fault==0?1-savedAttacker:savedAttacker);
        if(!duel.Completed||duel.Tick is < 1 or > 1800||duel.WinningSide is not (0 or 1)||
            (duel.WinningSide==0&&(!duel.AttackerPresent||!duel.AttackerConnected||duel.DefenderConnected||duel.HeldTicks<100))||
            (duel.WinningSide==1&&duel.Tick!=1800))
            throw new ArgumentException("Duel requires valid objective evidence.");
        return duel.WinningSide==0?Output(SeriesState.Winner,Reason.DuelAttack,savedAttacker)
            :Output(SeriesState.Winner,Reason.DuelDefense,1-savedAttacker);
    }
}
