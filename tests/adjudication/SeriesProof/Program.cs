using System.Text.Json;
using TuringSignalRelay;
using Tsr.NextAdjudication;

if(args.Length!=3)throw new ArgumentException("Pass a synthetic series.result.json, pinned full configuration and map.");
var serializer=new JsonSerializerOptions{IncludeFields=true};
var fixture=JsonSerializer.Deserialize<RelaySeriesResult>(File.ReadAllBytes(args[0]),serializer)!;
var full=JsonSerializer.Deserialize<RelayConfig>(File.ReadAllBytes(args[1]),serializer)!;
var map=JsonSerializer.Deserialize<RelayMapData>(File.ReadAllBytes(args[2]),serializer)!;
if(fixture.games.Length!=2||fixture.seriesRulesVersion!="signal-relay-series-1")throw new ArgumentException("Expected synthetic R3 baseline.");
Settings ToSettings(RelayResult r)=>new(r.config.seed,r.config.protocolVersion,r.mapHash,
    r.config.rulesHash,string.IsNullOrEmpty(r.config.parametersHash)?RelayStateHash.Parameters(new RelayRuleParameters()):r.config.parametersHash,
    r.config.durationTicks,r.config.featureSet,r.config.supplementalRulesHash);
Pair Count(RelayGameOutcome r,Func<string,bool> accept)=>new(
    r.result.finalSnapshot.ledger.Count(x=>x.side==0&&accept(x.reason)),
    r.result.finalSnapshot.ledger.Count(x=>x.side==1&&accept(x.reason)));
GameEnd ToEnd(RelayGameOutcome g)=>new(ToSettings(g.result),g.teamBySide[0],
    new(g.result.finalSnapshot.scoreHalfPoints[0],g.result.finalSnapshot.scoreHalfPoints[1]),
    Count(g,r=>r is "urgent-delivery" or "assault-delivery"),Count(g,r=>r=="frontline-control"),
    g.result.finalSnapshot.completed,g.forfeit?g.faultSide:null);
DuelEnd ToDuel(RelayGameOutcome g)=>new(ToSettings(g.result),g.teamBySide[0],g.result.finalSnapshot.tick,
    g.result.finalSnapshot.duel.heldTicks,g.result.finalSnapshot.duel.attackerPresent,g.result.finalSnapshot.duel.attackerConnected,
    g.result.finalSnapshot.duel.defenderConnected,g.result.finalSnapshot.duel.winnerSide,g.result.finalSnapshot.completed,
    g.forfeit?g.faultSide:null);
string State(Judgment a)=>a.State switch {
    SeriesState.WaitingForDuel=>"needs-decisive-stage",SeriesState.OneFault=>"forfeit",SeriesState.TwoFaults=>"both-forfeit",_=>"completed"
};
string Decision(Reason r,SeriesVersion format)=>r switch {
    Reason.TotalHalfPoints=>"total-score",Reason.BestIndividualHalfPoints=>"best-game-score",
    Reason.Objectives=>format==SeriesVersion.Frontline3?"frontline-captures":"urgent-deliveries",
    Reason.Draw=>"draw",Reason.Fault=>"participant-fault",Reason.ExactTie=>"awaiting-decisive",
    Reason.DuelAttack=>"decisive-attack",Reason.DuelDefense=>"decisive-defense",_=>throw new ArgumentException()
};
string expectedMap=new RelayMap(RelayDuelDefinition.Map()).Hash;
int checks=0, negatives=0;
var reasons=new HashSet<(SeriesVersion,Reason)>();
bool EqualsPair(Pair a,int[] b)=>b is {Length:2} && a.A==b[0]&&a.B==b[1];
void Same(SeriesVersion mode,RelayGameOutcome a,RelayGameOutcome b,int attack,RelayGameOutcome? extra=null,bool shouldReject=false)
{
    RelaySeriesResult? old=null;Judgment? next=null;
    try{old=RelaySeries.Aggregate(a,b,attack,extra,decisiveRequired:mode!=SeriesVersion.Legacy1);}
    catch(ArgumentException){if(!shouldReject)throw;}
    try{next=Adjudicator.Decide(mode,ToEnd(a),ToEnd(b),attack,extra==null?null:ToDuel(extra),expectedMap);}
    catch(ArgumentException){if(!shouldReject)throw;}
    if(shouldReject){if(old!=null||next!=null)throw new InvalidDataException("Expected both to reject.");negatives++;return;}
    if(old==null||next==null||old.status!=State(next)||old.decision!=Decision(next.Reason,mode)||old.winnerTeam!=(next.Winner??-1)||
       !EqualsPair(next.Totals,old.totalScoreHalfPoints)||!EqualsPair(next.Best,old.bestGameScoreHalfPoints)||
       !EqualsPair(next.Urgents,old.urgentDeliveredCounts)||(next.Frontlines.HasValue?!EqualsPair(next.Frontlines.Value,old.frontlineCaptures):old.frontlineCaptures!=null))
        throw new InvalidDataException("Unexpected decision differential on test "+checks);
    reasons.Add((mode,next.Reason));checks++;
}
Same(SeriesVersion.Legacy1,fixture.games[0],fixture.games[1],0);

var rand=new Random(20261217);
foreach(var format in Enum.GetValues<SeriesVersion>())
{
    // Clone the real round-result format and retain valid original map, rules and projection.
    var first=JsonSerializer.Deserialize<RelayGameOutcome>(JsonSerializer.SerializeToUtf8Bytes(fixture.games[0],serializer),serializer)!;
    var second=JsonSerializer.Deserialize<RelayGameOutcome>(JsonSerializer.SerializeToUtf8Bytes(fixture.games[1],serializer),serializer)!;
    if(format!=SeriesVersion.Legacy1) {
        var basis=full.Copy();
        basis.seed=first.result.config.seed;
        first.result.config=basis;
        second.result.config=basis.Copy();
    }
    if(format==SeriesVersion.Frontline3) {
        first.result.config=RelayFrontlineDefinition.Configuration(first.result.config);
        second.result.config=RelayFrontlineDefinition.Configuration(second.result.config);
    }
    var ledger=first.result.finalSnapshot.ledger;
    if(ledger.Count==0)throw new InvalidDataException("Fixture score ledger expected.");
    foreach(int turn in Enumerable.Range(0,3000))
    {
        var x=rand.Next(0,301);var y=rand.Next(0,301);
        int band=turn%6;
        first.result.finalSnapshot.scoreHalfPoints=new[]{x,y};
        second.result.finalSnapshot.scoreHalfPoints=band switch {
            0 => new[]{x,y},                 // exactly tied by totals and max
            1 => new[]{x+1,y},               // half-point total margin
            2 => new[]{x+1,y+1},             // equal totals, potentially unequal max
            _ => new[]{rand.Next(301),rand.Next(301)}
        };
        first.forfeit=band==5; first.faultSide=first.forfeit?turn%3:-1;
        second.forfeit=turn%18==17; second.faultSide=second.forfeit?(turn/18)%3:-1;
        if(band==0&&turn%12==0) {
            first.result.finalSnapshot.ledger=[ledger[0]];
            first.result.finalSnapshot.ledger[0].side=0;
            first.result.finalSnapshot.ledger[0].reason=format==SeriesVersion.Frontline3?"frontline-control":"urgent-delivery";
        } else first.result.finalSnapshot.ledger=[];
        second.result.finalSnapshot.ledger=[];
        Same(format,first,second,turn%2);
    }
    first.forfeit=second.forfeit=false;
    first.result.finalSnapshot.ledger=second.result.finalSnapshot.ledger=[];
    first.result.finalSnapshot.scoreHalfPoints=[123,123];second.result.finalSnapshot.scoreHalfPoints=[123,123];
    Same(format,first,second,0); // Legacy draw or waiting-for-duel
    if(format!=SeriesVersion.Legacy1)
    {
        var engine=new RelayMatchEngine(RelayDuelDefinition.Configuration(first.result.config),RelayDuelDefinition.Map());
        while(!engine.Completed)engine.Step(null,null);
        var game=new RelayGameOutcome {result=RelayScenario.Result(engine),teamBySide=[0,1]};
        var state=game.result.finalSnapshot;state.completed=true;
        // Test both decision branches including final-tick attack and pre-limit defence (invalid).
        var d=state.duel;
        d.attackerPresent=d.attackerConnected=true;d.defenderConnected=false;d.heldTicks=100;d.winnerSide=0;
        state.tick=1800;Same(format,first,second,0,game);
        game.teamBySide=[1,0];Same(format,first,second,1,game);
        d.heldTicks=99;Same(format,first,second,1,game,true);d.heldTicks=100;
        d.winnerSide=1;Same(format,first,second,1,game);
        state.tick=1799;Same(format,first,second,1,game,true);state.tick=1800;
        game.forfeit=true;game.faultSide=0;Same(format,first,second,1,game);
        game.faultSide=2;Same(format,first,second,1,game);
        game.forfeit=false;
        first.result.finalSnapshot.scoreHalfPoints=[124,123];Same(format,first,second,1,game,true);
    }
    second.teamBySide=[0,1];Same(format,first,second,0,shouldReject:true);
}
if(reasons.Count<16||negatives!=9)throw new InvalidDataException("Expected decision branches were not exercised: "+reasons.Count+"/"+negatives);
Console.WriteLine($"R4_ADJUDICATION_PASS judgments={checks} negative={negatives} branches={reasons.Count}; isolated decision module only");

SpatialProof.Run(map,full);

PathProof.Run(map);
ObjectiveProof.Run(map,full);