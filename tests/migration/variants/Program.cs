using Microsoft.EntityFrameworkCore;
using TuringSignalRelay;
using TuringSignalRelay.Evaluation;

if(args.Length!=2) throw new ArgumentException("Variants <generated legacy> <new full-check output>");
var old = new DirectoryInfo(Path.GetFullPath(args[0]));
var replays = Path.GetFullPath(args[1]);
if(old.Name!="legacy" || !old.Parent!.Name.StartsWith("variants-")
 || old.Parent.Parent!.Name!="work" || old.Parent.Parent.Parent!.Name!="acceptance"
 || replays!=Path.Combine(old.Parent.FullName,"full-check")
 || !System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(old.FullName,"fixture.json"))).RootElement.GetProperty("fakeFixture").GetBoolean())
 throw new IOException("Only dedicated generated synthetic paths allowed.");
Environment.SetEnvironmentVariable("TSR_DATA",Path.Combine(old.FullName,"data"));
var paths=new ContestPaths();
using var db=new ContestDb(new DbContextOptionsBuilder<ContestDb>().UseSqlite(paths.ConnectionString).Options);
var oldMatch=db.Matches.Single();
var user=db.Users.OrderBy(x=>x.Id).First();
var users=new Microsoft.AspNetCore.Identity.PasswordHasher<ContestUser>();
var account=new ContestUser{Id=Key(19),UserName="fixture-teamless",NormalizedUserName="FIXTURE-TEAMLESS",SecurityStamp=Key(44),ConcurrencyStamp=Key(45),LockoutEnabled=true};
account.PasswordHash=users.HashPassword(account,"Synthetic_R4!NotARealPassword_2026");
db.Users.Add(account);
var now=new DateTime(2026,12,17,0,0,0,DateTimeKind.Utc);
db.MatchInvitations.Add(new MatchInvitation {Id=Key(401),FromTeamId=oldMatch.TeamAId,ToTeamId=oldMatch.TeamBId,
 FromSubmissionId=oldMatch.TeamASubmissionId,Status="pending",CreatedUtc=now,ExpiresUtc=now.AddYears(2)});
var failed=Match(402,"failed");
failed.Attempts=2;failed.ResultDirectory=$"matches/{failed.Id}/attempt-2";
foreach(var n in new[]{1,2}){
 var directory=paths.File("matches",failed.Id,$"attempt-{n}","game-1");
 Directory.CreateDirectory(directory);
 File.WriteAllText(Path.Combine(directory,"ai-0.stderr.txt"),$"synthetic interrupted attempt {n}\n");
}
var decisive=Match(403,"completed");decisive.Attempts=1;decisive.DecisiveAttackerTeam=1;
var normal=Path.Combine(replays,"frontline-idle.replay.json");
var duel=Path.Combine(replays,"duel-defense.replay.json");
decisive.ResultDirectory=$"matches/{decisive.Id}/attempt-1";
var outcomes = new RelayGameOutcome[3];
for(int i=0;i<3;i++){
 var record=ContestJson.Read<RelayRecording>(i<2 ? normal : duel);
 decisive.Seed=record.config.seed;
 int red=i==0?0:1;
 var versions=new[]{db.Submissions.Single(x=>x.Id==oldMatch.TeamASubmissionId),db.Submissions.Single(x=>x.Id==oldMatch.TeamBSubmissionId)};
 record.aiSourceHashes=new[]{versions[red].SourceHash,versions[1-red].SourceHash};
 record.aiBinaryHashes=new[]{versions[red].BinaryHash,versions[1-red].BinaryHash};
 record.sdkSourceHash=new string('e',64);
 var state=RelayReplay.Verify(record);
 var result=RelayScenario.Result(state);
 if(result.stateHash!=record.frames.Last().stateHash) throw new InvalidDataException("Replay failed.");
 outcomes[i]=new RelayGameOutcome{teamBySide=new[]{red,1-red},result=result};
 var directory=paths.File(decisive.ResultDirectory,$"game-{i+1}");
 Directory.CreateDirectory(directory);
 ContestJson.Write(Path.Combine(directory,"relay.replay.json"),record);
 ContestJson.Write(Path.Combine(directory,"relay.result.json"),result);
 File.WriteAllText(Path.Combine(directory,"ai-0.stderr.txt"),$"variant game={i+1} team={(red==0?"A":"B")}\n");
 File.WriteAllText(Path.Combine(directory,"ai-1.stderr.txt"),$"variant game={i+1} team={(red==1?"A":"B")}\n");
 Artifact("replay-"+(i+1),$"game-{i+1}/relay.replay.json");
}
var series=RelaySeries.Aggregate(outcomes[0],outcomes[1],decisiveAttackerTeam:1,decisive:outcomes[2]);
if(series.decision!="decisive-defense" || series.winnerTeam!=0 || series.games.Length!=2 || series.decisiveGame==null)
 throw new InvalidDataException("Not an actual three-game decider.");
decisive.SeriesRulesVersion=series.seriesRulesVersion;
ContestJson.Write(paths.File(decisive.ResultDirectory,"series.result.json"),series);
Artifact("result","series.result.json");
db.Matches.AddRange(failed,decisive);db.SaveChanges();
Console.WriteLine($"VARIANTS_CREATED teamless, legacy invitation, interrupted attempt, decisive ticks={outcomes[2].result.finalSnapshot.tick}");
ContestMatch Match(int k,string status)=>new(){Id=Key(k),TeamAId=oldMatch.TeamAId,TeamBId=oldMatch.TeamBId,
 TeamASubmissionId=oldMatch.TeamASubmissionId,TeamBSubmissionId=oldMatch.TeamBSubmissionId,InitiatorUserId=user.Id,
 Kind=oldMatch.Kind,CreatedUtc=now,Seed=oldMatch.Seed,Status=status,SeriesRulesVersion=oldMatch.SeriesRulesVersion,RequestKey=Key(k+100)};
void Artifact(string name,string suffix){
 string relative=decisive.ResultDirectory+"/"+suffix;
 var bytes=File.ReadAllBytes(paths.File(relative));
 db.Artifacts.Add(new MatchArtifact{MatchId=decisive.Id,Name=name,RelativePath=relative,Bytes=bytes.Length,Sha256=ContestJson.Hash(bytes)});
}
static string Key(int n)=>n.ToString("x32");