using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TuringSignalRelay;
using TuringSignalRelay.Evaluation;

const string R3Migration = "20261216111000_PilotTeamDossierConsent";
const string FixturePassword = "Synthetic_R4!NotARealPassword_2026";
const int Seed = 17;
var time = new DateTime(2026, 12, 15, 7, 11, 00, DateTimeKind.Utc);

if (args.Length != 2) throw new ArgumentException("LegacyFixture <new-directory-under-tests/acceptance/work> <repo-fixtures>");
var root = Path.GetFullPath(args[0]);
var fixtures = Path.GetFullPath(args[1]);
if (Directory.Exists(root) || File.Exists(root)) throw new IOException("Refusing to reuse a fixture directory.");
if (Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(root))) != "work" ||
    Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(root)))) != "acceptance" ||
    Path.GetFileName(root) != "legacy")
    throw new ArgumentException("The target must be tests/acceptance/work/<run>/legacy.");
Directory.CreateDirectory(root);
string data = Path.Combine(root, "data"), sandbox = Path.Combine(root, "sandbox");
Environment.SetEnvironmentVariable("TSR_DATA", data);
var paths = new ContestPaths();
paths.Initialize();
var options = new DbContextOptionsBuilder<ContestDb>().UseSqlite(paths.ConnectionString).Options;
await using var db = new ContestDb(options);
await db.Database.OpenConnectionAsync();
await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=ON;");
await db.GetService<IMigrator>().MigrateAsync(R3Migration);
if ((await db.Database.GetAppliedMigrationsAsync()).Count() != 8) throw new InvalidDataException("Expected the eight R3 migrations.");

static string Key(int n) => n.ToString("x32");
static void TextFile(string path, string text) => File.WriteAllText(path, text, new UTF8Encoding(false));
var teamA = new Team { Id = Key(1), Name = "合成北岸队" };
var teamB = new Team { Id = Key(2), Name = "合成南岸队" };
var teamC = new Team { Id = Key(3), Name = "合成旁观队" };
db.Teams.AddRange(teamA, teamB, teamC);
await db.SaveChangesAsync();

ContestUser User(int n, string name, Team? team)
{
    var u = new ContestUser {
        Id = Key(n), TeamId = team?.Id, UserName = name, NormalizedUserName = name.ToUpperInvariant(),
        SecurityStamp = Key(n+500), ConcurrencyStamp = Key(n+1000), LockoutEnabled = true
    };
    u.PasswordHash = new PasswordHasher<ContestUser>().HashPassword(u, FixturePassword);
    db.Users.Add(u);
    return u;
}
var userA = User(11, "fixture-r4-north", teamA);
var userB = User(12, "fixture-r4-south", teamB);
var userC = User(13, "fixture-r4-other", teamC);
var judge = User(14, "fixture-r4-judge", null);
var judgeRole = new IdentityRole { Id = Key(21), Name = "Judge", NormalizedName = "JUDGE", ConcurrencyStamp = Key(1021) };
db.Roles.Add(judgeRole);
await db.SaveChangesAsync();
teamA.CaptainUserId = userA.Id;
teamB.CaptainUserId = userB.Id;
teamC.CaptainUserId = userC.Id;
db.UserRoles.Add(new IdentityUserRole<string> { UserId = judge.Id, RoleId = judgeRole.Id });
await db.SaveChangesAsync();

Submission Version(int n, string name, string version, Team team, ContestUser? uploader, bool archived = false)
{
    string id = Key(n);
    byte[] source = Encoding.UTF8.GetBytes("// Synthetic migration fixture only. Never compile or schedule. " + name + "\n");
    byte[] binary = Encoding.UTF8.GetBytes("TSR-FIXTURE-INERT-NOT-EXECUTABLE " + id + "\n");
    var submission = new Submission {
        Id = id, DisplayName = name, Version = version, TeamId = team.Id, UploaderUserId = uploader?.Id,
        ArchivedUtc = archived ? time.AddHours(2) : null, CreatedUtc = time.AddMinutes(n),
        SourceHash = ContestJson.Hash(source), BinaryHash = ContestJson.Hash(binary), Compiler = "synthetic fixture",
        Status = "ready", Attempts = 1, Note = "Migration fixture only."
    };
    string sourceDir = paths.File("submissions", id);
    string binaryDir = Path.Combine(sandbox, "submissions", id);
    Directory.CreateDirectory(sourceDir);
    Directory.CreateDirectory(binaryDir);
    File.WriteAllBytes(Path.Combine(sourceDir, "ai.cpp"), source);
    File.WriteAllBytes(Path.Combine(binaryDir, "ai"), binary);
    ContestJson.Write(Path.Combine(sourceDir, "source-scan.json"), SourceScanner.Scan(source));
    ContestJson.Write(Path.Combine(sourceDir, "compilation.json"),
        new CompilationResult(true, submission.SourceHash, submission.BinaryHash, submission.Compiler, "", 0, false, new string('e', 64)));
    db.Submissions.Add(submission);
    return submission;
}
var archivedA = Version(101, "旧北岸灯塔", "0.7.2", teamA, null, archived: true);
var selectableA = Version(102, "新北岸电台", "1.3.0", teamA, userA);
var hiddenA = Version(103, "个人隐藏北岸", "0.9.0", teamA, null);
var bookedB = Version(104, "旧南岸木桥", "0.8.1", teamB, userB);
var unrelatedC = Version(105, "旁观队版本", "4.0.0", teamC, userC);
await db.SaveChangesAsync();
db.PersonalHiddenAiVersions.Add(new PersonalHiddenAiVersion { UserId = userA.Id, SubmissionId = hiddenA.Id });

string mid = Key(300);
var match = new ContestMatch {
    Id = mid, TeamAId = teamA.Id, TeamBId = teamB.Id, TeamASubmissionId = archivedA.Id,
    TeamBSubmissionId = bookedB.Id, InitiatorUserId = userA.Id, Kind = "practice", CreatedUtc = time.AddHours(1),
    Seed = Seed, ResultDirectory = $"matches/{mid}/attempt-1", Status = "completed", Attempts = 1,
    SeriesRulesVersion = "signal-relay-series-1", RequestKey = Key(301)
};
db.Matches.Add(match);
var invitation = new MatchInvitation {
    Id = match.RequestKey, FromTeamId = teamA.Id, ToTeamId = teamB.Id, FromSubmissionId = archivedA.Id,
    ToSubmissionId = bookedB.Id, SenderUserId = userA.Id, RecipientUserId = userB.Id, ResponderUserId = userB.Id,
    MatchId = mid, Status = "accepted", CreatedUtc = time, ExpiresUtc = time.AddDays(1)
};
db.MatchInvitations.Add(invitation);
await db.SaveChangesAsync();

var mapData = ContestJson.Read<RelayMapData>(Path.Combine(fixtures, "world", "map-v1.json"));
var map = new RelayMap(mapData);
var config = new RelayConfig { rulesHash = RelayConfig.ApprovedRulesHash, seed = Seed, durationTicks = 1600 };
var resultDir = paths.File(match.ResultDirectory);
Directory.CreateDirectory(resultDir);
var scores = new List<int[]>();
var outcomes = new RelayGameOutcome[2];
for (int game = 1; game <= 2; game++)
{
    int aSide = game - 1;
    var engine = new RelayMatchEngine(config, mapData);
    var ordered = aSide == 0 ? new[]{ archivedA, bookedB } : new[]{ bookedB, archivedA };
    var recording = new RelayRecording {
        config = engine.Config, map = engine.MapData, mapHash = engine.MapHash, initialStateHash = engine.StateHash(),
        aiSourceHashes = ordered.Select(s => s.SourceHash).ToArray(), aiBinaryHashes = ordered.Select(s => s.BinaryHash).ToArray(),
        sdkSourceHash = new string('e', 64)
    };
    var frames = new List<RelayRecordedTick>(config.durationTicks);
    while (!engine.Completed)
    {
        var batch = ScriptedGameCommands(engine.GetObservation(aSide), map);
        engine.Step(aSide == 0 ? batch : null, aSide == 1 ? batch : null);
        frames.Add(new RelayRecordedTick { tick = engine.Tick, stateHash = engine.StateHash(),
            batches = batch == null ? Array.Empty<RelayCommandBatch>() : new[] { batch } });
    }
    recording.frames = frames.ToArray();
    var next = RelayScenario.Result(engine);
    if (RelayReplay.Verify(recording).StateHash() != next.stateHash)
        throw new InvalidDataException("Generated replay is not reproducible.");
    var gdir = Path.Combine(resultDir, $"game-{game}");
    Directory.CreateDirectory(gdir);
    ContestJson.Write(Path.Combine(gdir, "relay.replay.json"), recording);
    ContestJson.Write(Path.Combine(gdir, "relay.result.json"), next);
    ContestJson.Write(Path.Combine(gdir, "snapshot.json"), new ObserverSnapshotResponse {
        protocolVersion = 1, tick = next.finalSnapshot.tick, status = "completed",
        snapshot = new ObserverSnapshotBuilder(config, mapData).Create(next.finalSnapshot)
    });
    TextFile(Path.Combine(gdir, "ai-0.stderr.txt"), $"FIXTURE game={game} side=red team={(aSide == 0 ? "A" : "B")}\n");
    TextFile(Path.Combine(gdir, "ai-1.stderr.txt"), $"FIXTURE game={game} side=blue team={(aSide == 1 ? "A" : "B")}\n");
    outcomes[game-1] = new RelayGameOutcome { teamBySide = new[] { aSide, 1-aSide }, result = next };
    scores.Add(next.finalSnapshot.scoreHalfPoints);
}
var series = RelaySeries.Aggregate(outcomes[0], outcomes[1], decisiveRequired: false);
if (series.status != "completed" || series.winnerTeam != 0 || scores[0][0] <= scores[0][1] || scores[1][1] <= scores[1][0])
    throw new InvalidDataException("Fixture must have a non-tied score and team A winning with distinct sides.");
ContestJson.Write(Path.Combine(resultDir, "series.result.json"), series);
foreach (var (name, suffix) in new[] { ("result", "series.result.json"), ("replay-1", "game-1/relay.replay.json"),
    ("replay-2", "game-2/relay.replay.json") })
{
    string relative = match.ResultDirectory + "/" + suffix;
    var bytes = File.ReadAllBytes(paths.File(relative));
    db.Artifacts.Add(new MatchArtifact { MatchId = mid, Name = name, RelativePath = relative,
        Sha256 = ContestJson.Hash(bytes), Bytes = bytes.Length });
}
await db.SaveChangesAsync();
ContestJson.Write(Path.Combine(root, "fixture.json"), new {
    fakeFixture = true, matchId = mid, resultDirectory = match.ResultDirectory, seriesRulesVersion = match.SeriesRulesVersion,
    a = new { user = userA.UserName, team = teamA.Id, teamName = teamA.Name },
    b = new { user = userB.UserName, team = teamB.Id, teamName = teamB.Name },
    c = new { user = userC.UserName, team = teamC.Id, teamName = teamC.Name },
    judge = judge.UserName, scores, total = series.totalScoreHalfPoints,
    archived = new { id = archivedA.Id, name = archivedA.DisplayName, version = archivedA.Version },
    opponent = new { id = bookedB.Id, name = bookedB.DisplayName, version = bookedB.Version },
    selectable = new { id = selectableA.Id, name = selectableA.DisplayName, version = selectableA.Version },
    hidden = new { id = hiddenA.Id, name = hiddenA.DisplayName, version = hiddenA.Version },
    other = new { id = unrelatedC.Id, name = unrelatedC.DisplayName, version = unrelatedC.Version }
});
Console.WriteLine($"R3_FIXTURE_CREATED teams=3 users=4 matches=1 artifacts=3 games=2 winner=A scores={string.Join('/', scores.Select(x => string.Join(':', x)))}");

static RelayCommandBatch? ScriptedGameCommands(RelayObservation frame, RelayMap map)
{
    var courier = Array.Find(frame.units, unit => unit.id == frame.side * 100);
    if (courier == null || courier.task != "idle") return null;
    var home = map.Headquarters(frame.side);
    RelayCommand command;
    if (courier.messageIds.Count > 0)
    {
        command = courier.x == home.x && courier.y == home.y
            ? new RelayCommand { unitId = courier.id, action = "deliverMsg" }
            : new RelayCommand { unitId = courier.id, action = "moveTo", x = home.x, y = home.y };
    }
    else
    {
        var message = Array.Find(frame.messages, m => m.kind == "plain" && !m.expired && m.carrierId == -1 && m.deliveredTick < 0);
        if (message == null) return null;
        command = courier.x == message.x && courier.y == message.y
            ? new RelayCommand { unitId = courier.id, action = "loadMsg", messageId = message.id }
            : new RelayCommand { unitId = courier.id, action = "moveTo", x = message.x, y = message.y };
    }
    return new RelayCommandBatch { protocolVersion = 2, type = "relay-commands", tick = frame.tick,
        side = frame.side, actions = new[] { command } };
}