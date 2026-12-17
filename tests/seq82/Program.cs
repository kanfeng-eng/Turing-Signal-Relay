using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TuringSignalRelay;

if (args.Length != 1) throw new ArgumentException("Use the project fixture root, not live inputs.");
var root = Path.GetFullPath(args[0]);
var json = new JsonSerializerOptions { IncludeFields = true };
T Read<T>(string relative) => JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(root, relative)), json)!;
var baseConfig = Read<RelayConfig>("fixtures/protocol/relay-full-config.json");
var originalMap = Read<RelayMapData>("fixtures/world/map-v1.json");
var map = new RelayMap(originalMap);
var timer = Stopwatch.StartNew();

var fixedFirst = Pair(5, idle: false, trace: true);
Report("fixed-initial", 5, fixedFirst);
var seeds = new[] {3, 12, 1, 0, 2, 7, 13, 17};
var ordinary = new List<(int Seed, string Decision, int SignedMargin)> ();
foreach (int seed in seeds)
{
    var result = Pair(seed, idle: false, trace: false);
    Report("different-seed", seed, result);
    if (result.Summary.decision == "total-score")
        ordinary.Add((seed, result.Summary.decision, result.Summary.totalScoreHalfPoints[0] - result.Summary.totalScoreHalfPoints[1]));
}
var fixedAfter = Pair(5, idle: false, trace: true);
Report("fixed-after-interleaving", 5, fixedAfter);
if (!fixedFirst.FinalHashes.SequenceEqual(fixedAfter.FinalHashes) ||
    !fixedFirst.TrajectoryHashes.SequenceEqual(fixedAfter.TrajectoryHashes) ||
    !fixedFirst.Summary.totalScoreHalfPoints.SequenceEqual(fixedAfter.Summary.totalScoreHalfPoints) ||
    fixedFirst.Summary.winnerTeam != fixedAfter.Summary.winnerTeam)
    throw new InvalidDataException("FIXED_INPUT_REPRODUCIBILITY_FAILED");

if (!ordinary.Any(r => r.SignedMargin > 0) || !ordinary.Any(r => r.SignedMargin < 0))
    throw new InvalidDataException("Synthetic fixed-policy seeds did not realize both margin directions.");

var noCommands = Pair(10, idle: true, trace: false);
if (noCommands.Summary.status != "needs-decisive-stage")
    throw new InvalidDataException("Idle mirror pair should tie exactly.");
var g1 = noCommands.Summary.games[0];
var g2 = noCommands.Summary.games[1];
var duelEngine = new RelayMatchEngine(RelayDuelDefinition.Configuration(g1.result.config), RelayDuelDefinition.Map());
while (!duelEngine.Completed) duelEngine.Step(null, null);
var duelResult = RelayScenario.Result(duelEngine);
var aRed = RelaySeries.Aggregate(g1, g2, 0, new RelayGameOutcome { result = duelResult, teamBySide = new[] {0,1} });
var bRed = RelaySeries.Aggregate(g1, g2, 1, new RelayGameOutcome { result = duelResult, teamBySide = new[] {1,0} });
if (aRed.decision != "decisive-defense" || bRed.decision != "decisive-defense" ||
    aRed.winnerTeam != 1 || bRed.winnerTeam != 0 || !aRed.totalScoreHalfPoints.SequenceEqual(bRed.totalScoreHalfPoints))
    throw new InvalidDataException("Exact-tie assignment control did not keep the same regulatory score.");
Console.WriteLine(JsonSerializer.Serialize(new { kind = "exact-tie-role-control", seed = 10,
    openerA = aRed.winnerTeam, openerB = bRed.winnerTeam, regularHalf = aRed.totalScoreHalfPoints,
    decision = aRed.decision, decidingTick = duelEngine.Tick }, json));
Console.WriteLine($"SEQ82_ENGINE_CONTROLS_PASS elapsedSec={timer.Elapsed.TotalSeconds:F2}");

(RelaySeriesResult Summary, string[] FinalHashes, string[] TrajectoryHashes) Pair(int seed, bool idle, bool trace)
{
    var cfg = RelayFrontlineDefinition.Configuration(baseConfig);
    cfg.seed = seed;
    // Mirror reference worker: both legs execute independently but can overlap, share only input definitions.
    var tasks = new[] { Task.Run(() => Round(cfg, new[] { 0, 1 }, idle, trace)),
        Task.Run(() => Round(cfg, new[] { 1, 0 }, idle, trace)) };
    Task.WaitAll(tasks);
    var rounds = tasks.Select(t => t.Result).ToArray();
    var summary = RelaySeries.Aggregate(rounds[0].Outcome, rounds[1].Outcome);
    return (summary, rounds.Select(x => x.Outcome.result.stateHash).ToArray(), rounds.Select(x => x.Digest).ToArray());
}

(RelayGameOutcome Outcome, string Digest) Round(RelayConfig cfg, int[] policyBySide, bool idle, bool trace)
{
    var e = new RelayMatchEngine(cfg, originalMap);
    using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    if (trace) digest.AppendData(Encoding.ASCII.GetBytes(e.StateHash()));
    while (!e.Completed)
    {
        e.Step(idle ? null : Commands(e.GetObservation(0), policyBySide[0]),
            idle ? null : Commands(e.GetObservation(1), policyBySide[1]));
        if (trace) digest.AppendData(Encoding.ASCII.GetBytes(e.StateHash()));
    }
    var result = RelayScenario.Result(e);
    return (new RelayGameOutcome { teamBySide = policyBySide, result = result }, trace ? Convert.ToHexStringLower(digest.GetHashAndReset()) : "");
}

RelayCommandBatch Commands(RelayObservation obs, int policy)
{
    // Identical transport loop and mirrored distance tables. Two fixed policies differ only in which timetable cohort they serve (even/odd dispatch index).
    var u = Array.Find(obs.units, v => v.side == obs.side && v.role == UnitRole.Transporter);
    if (u == null || u.task != "idle") return null;
    var home = map.Headquarters(obs.side);
    var site = map.Reports(obs.side)[0];
    RelayCommand command;
    if (u.messageIds.Count > 0)
        command = u.x == home.x && u.y == home.y ? new RelayCommand { unitId = u.id, action = "deliverMsg" } :
            new RelayCommand { unitId = u.id, action = "moveTo", x = home.x, y = home.y };
    else
    {
        var m = Array.Find(obs.messages, v => v.kind == "plain" && v.side == obs.side && !v.expired && v.carrierId == -1 &&
            v.deliveredTick < 0 && v.x == site.x && v.y == site.y && ((v.id / 2) & 1) == policy);
        if (m == null) return null;
        command = u.x == m.x && u.y == m.y ? new RelayCommand { unitId = u.id, action = "loadMsg", messageId = m.id } :
            new RelayCommand { unitId = u.id, action = "moveTo", x = m.x, y = m.y };
    }
    return new RelayCommandBatch { protocolVersion = 2, type = "relay-commands", tick = obs.tick, side = obs.side, actions = new[] { command } };
}

void Report(string kind, int seed, (RelaySeriesResult Summary, string[] FinalHashes, string[] TrajectoryHashes) result)
{
    var s = result.Summary;
    Console.WriteLine(JsonSerializer.Serialize(new { kind, seed, rules = s.seriesRulesVersion,
        regularHalf = s.totalScoreHalfPoints, gapHalf = s.totalScoreHalfPoints[0] - s.totalScoreHalfPoints[1],
        seats = s.games.Select(g => g.teamBySide), gamesHalf = s.games.Select(g => g.result.finalSnapshot.scoreHalfPoints),
        winner = s.winnerTeam, s.status, s.decision, result.FinalHashes, result.TrajectoryHashes }, json));
}