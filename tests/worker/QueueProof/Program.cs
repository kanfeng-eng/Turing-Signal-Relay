using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TuringSignalRelay;
using TuringSignalRelay.Evaluation;
using TuringSignalRelay.Worker;

static void Check(bool b,string s) { if(!b)throw new InvalidDataException(s);Console.WriteLine("PASS: "+s); }
if(args.Length is < 2 or > 5)throw new InvalidOperationException("QueueProof <generated fixture root> <isolated data root> [--postgres] [--crash phase]");
var extra=args.Skip(2).ToArray();
bool pg=extra.Length!=0 && extra[0]=="--postgres";
if(pg)extra=extra[1..];
if(extra.Length!=0 && (extra.Length!=2 || extra[0]!="--crash"))throw new ArgumentException("Unknown QueueProof mode.");
string? crashPhase=extra.Length==0?null:extra[1];
var legacy=new DirectoryInfo(Path.GetFullPath(args[0]));var data=new DirectoryInfo(Path.GetFullPath(args[1]));
if (data.Name!="data"||data.Parent?.Name!="r4"||legacy.Name!="legacy"||legacy.Parent?.FullName!=data.Parent.Parent?.FullName||
    legacy.Parent?.Name.StartsWith("worker-proof-")!=true||legacy.Parent.Parent?.Name!="work"||legacy.Parent.Parent.Parent?.Name!="acceptance")
    throw new InvalidOperationException("Isolated synthetic directories are required.");
using var fixture=JsonDocument.Parse(File.ReadAllText(Path.Combine(legacy.FullName,"fixture.json")));
if (fixture.RootElement.GetProperty("fakeFixture").GetBoolean()!=true)
    throw new InvalidDataException("Fixture flag required.");
Environment.SetEnvironmentVariable("TSR_DATA",data.FullName);
Environment.SetEnvironmentVariable("TSR_POSTGRES",pg?Environment.GetEnvironmentVariable("TSR_QUEUE_PROOF_PG"):null);
var paths=new ContestPaths();
if(pg)
{
    var parameters=new NpgsqlConnectionStringBuilder(ContestProvider.PostgresConnection());
    if(parameters.Host!="127.0.0.1"||parameters.Database!="r4_fixture")throw new InvalidOperationException("Only disposable loopback fixture accepted.");
    await using var pgConn=new NpgsqlConnection(parameters.ConnectionString);await pgConn.OpenAsync();
    await using var test=new NpgsqlCommand("SELECT count(*) FROM public.\"R4Migration\" WHERE \"Verdict\"='fixture'",pgConn);
    if((long)(await test.ExecuteScalarAsync())! != 1)throw new InvalidOperationException("Only fixture databases can be tested.");
}
using var ledger=JsonDocument.Parse(File.ReadAllText(Path.Combine(data.Parent!.FullName,"migration-ledger.json")));
if(ledger.RootElement.GetProperty("verdict").GetString()!="fixture")throw new InvalidDataException("Synthetic migration required.");
var options=new DbContextOptionsBuilder<ContestDb>();ContestProvider.Configure(options,paths);
await using var db=new ContestDb(options.Options);
if(crashPhase!=null) { await CrashQueueProof.RunAsync(db,paths,legacy,pg,crashPhase); return; }
var queue=new EvaluationQueue(db);var publish=new AttemptPublication(paths);var ct=CancellationToken.None;
var sample=await db.Matches.AsNoTracking().SingleAsync();
var sampleDir=Path.Combine(legacy.FullName,"data",sample.ResultDirectory);
var now=new DateTime(2026,12,17,10,0,0,DateTimeKind.Utc);
var build=new Submission{Id="new-build",TeamId=sample.TeamAId,CreatedUtc=now.AddDays(-1),SourceHash=new string('a',64)};
ContestMatch Add(string id,string kind,DateTime? scheduled=null) => new() {
    Id=id,Kind=kind,Seed=sample.Seed,TeamAId=sample.TeamAId,TeamBId=sample.TeamBId,TeamASubmissionId=sample.TeamASubmissionId,
    TeamBSubmissionId=sample.TeamBSubmissionId,RequestKey=id,CreatedUtc=now.AddDays(-2),ScheduledUtc=scheduled,
    SeriesRulesVersion=sample.SeriesRulesVersion,DecisiveAttackerTeam=sample.DecisiveAttackerTeam
};
db.Matches.AddRange(Add("a-ordinary","challenge"),Add("official-due","official",now.AddMinutes(-1)),Add("official-future","official",now.AddMinutes(3)));
db.Submissions.Add(build);
await db.SaveChangesAsync();db.ChangeTracker.Clear();
var scheduled=await queue.ClaimAsync(now,ct);
Check(scheduled?.Match?.Id=="official-due","due official before oldest build and practice");
var claim=scheduled!.Match!;
Check(claim.Status=="running"&&claim.Attempts==1,"official has one running attempt");
var stage=publish.OpenStage(claim);
foreach(var game in new[]{"game-1","game-2"})
{
    Directory.CreateDirectory(Path.Combine(stage,game));
    foreach(var f in new[]{"relay.replay.json","relay.result.json","snapshot.json","ai-0.stderr.txt","ai-1.stderr.txt"})
        File.Copy(Path.Combine(sampleDir,game,f),Path.Combine(stage,game,f));
    File.WriteAllText(Path.Combine(stage,game,"sandbox.audit.json"),"{\"testOnly\":true}");
    File.WriteAllText(Path.Combine(stage,game,"ai.report.json"),"{\"testOnly\":true}");
}
File.Copy(Path.Combine(sampleDir,"series.result.json"),Path.Combine(stage,"series.result.json"));
Check(EvaluationAttemptPaths.SnapshotReadPath(paths,claim,2)==Path.Combine(stage,"game-2","snapshot.json"),"live authorized snapshot locates only the current staged round");
Check(await publish.RecoverAsync(claim,ct)==null && !Directory.Exists(publish.Final(claim)),"no seal means no publish or implicit completion");
var series=ContestJson.Read<RelaySeriesResult>(Path.Combine(stage,"series.result.json"));
await publish.SealAsync(claim,series,ct);
Check(!Directory.Exists(publish.Final(claim)),"simulated restart after seal, before rename");
var moved=await publish.RecoverAsync(claim,ct);
Check(moved?.Artifacts.Count==3&&!Directory.Exists(stage)&&Directory.Exists(publish.Final(claim)),"sealed pending result atomically moved to legacy path");
Check((await db.Matches.AsNoTracking().SingleAsync(m=>m.Id==claim.Id)).Status=="running"&&
      !await db.Artifacts.AnyAsync(a=>a.MatchId==claim.Id),"simulated crash has published bytes but no registration");
var restored=await publish.RecoverAsync(claim,ct);
Check(restored!=null&&restored.Artifacts.Select(a=>a.Sha256).SequenceEqual(moved!.Artifacts.Select(a=>a.Sha256)),
      "restart verifies and reuses same publication");
var log=Path.Combine(publish.Final(claim),"game-2/ai-1.stderr.txt");
var intact=File.ReadAllBytes(log);
File.WriteAllText(log,"tampered synthetic output");
try { _=await publish.RecoverAsync(claim,ct); throw new Exception("Tamper accepted"); }
catch(InvalidDataException) { Console.WriteLine("PASS: damaged sealed log refused"); }
File.WriteAllBytes(log,intact);

var stale=new ContestMatch{Id=claim.Id,Attempts=2,ResultDirectory=claim.ResultDirectory,TeamAId=claim.TeamAId,TeamBId=claim.TeamBId};
Check(!await queue.FinishAsync(stale,restored,"",ct),"changed attempt cannot finalize result");
Check(await queue.FinishAsync(claim,restored,"",ct),"same claim registers verified results");
db.ChangeTracker.Clear();
Check(!await queue.FinishAsync(claim,restored,"",ct),"completed claim cannot finalize twice");
Check(await db.Artifacts.CountAsync(a=>a.MatchId==claim.Id)==3&&
      (await db.Matches.AsNoTracking().SingleAsync(x=>x.Id==claim.Id)).Status=="completed","score and artifact pair is committed once");
Check(EvaluationAttemptPaths.SnapshotReadPath(paths,claim,2)==Path.Combine(publish.Final(claim),"game-2","snapshot.json"),
      "published snapshot retains existing path");
var compiler=(await queue.ClaimAsync(now,ct))?.Submission;
Check(compiler is {Id:"new-build",Attempts:1},"future official does not preempt compile");
var reject=new CompilationResult(false,compiler!.SourceHash,"","fixture","diagnostic",1,false,"");
Check(await queue.FinishCompilationAsync(compiler,reject,"",ct)==1 && await queue.FinishCompilationAsync(compiler,reject,"",ct)==0 &&
    (await db.Submissions.AsNoTracking().SingleAsync(x=>x.Id==compiler.Id)).Status=="failed",
      "participant compile fault stays failed and stale completion cannot alter it");
var ordinary=(await queue.ClaimAsync(now,ct))?.Match;
Check(ordinary is {Id:"a-ordinary",Attempts:1},"practice after compile and before future official");
Check(await queue.FinishAsync(ordinary!,null,"synthetic interrupted",ct),"recover incomplete attempt without result");
ordinary=(await queue.ClaimAsync(now,ct))?.Match;
Check(ordinary is {Id:"a-ordinary",Attempts:2},"new attempt uses distinct result path");
Check(await queue.FinishAsync(ordinary!,null,"synthetic interrupted twice",ct) &&
      (await db.Matches.AsNoTracking().SingleAsync(x=>x.Id==ordinary!.Id)).Status=="failed","infrastructure limited to two attempts");
Check(await queue.ClaimAsync(now,ct)==null,"future official remains queued");
Check((await queue.ClaimAsync(now.AddMinutes(4),ct))?.Match?.Id=="official-future","official claimed once due");
Console.WriteLine("R4_WORKER_DB_PROOF_PASS: "+(pg?"PostgreSQL":"SQLite")+"; not Worker serve or sandbox execution.");
