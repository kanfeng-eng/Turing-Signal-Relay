#nullable enable
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace TuringSignalRelay.Evaluation;

public sealed record BossDispatchPlan(
    string MatchId,
    string ChallengerSubmissionId,
    string ChallengerBinaryHash,
    string BossSubmissionId,
    int BossSeat,
    double[] Weights,
    double U01Red,
    double U01Blue,
    ulong[] GameSalts,
    string TierSummary);

public sealed class BossAwareSeedAiJson(
    IRelayAiJson inner,
    Submission[] ordered,
    BossDispatchPlan? plan,
    int gameNumber) : IRelayAiJson
{
    private readonly MaskedSeedAiJson fallback = new(inner);

    public string Initialization(RelayAiInit value)
    {
        if (plan == null || value.side < 0 || value.side >= ordered.Length || !BossPreBattleDispatcher.IsPoetEvo(ordered[value.side]))
            return fallback.Initialization(value);

        // Hard safety assertion: NEVER emit evoDispatch unless recipient is verified OfficialTeam!
        if (ordered[value.side].TeamId != OfficialAiOperations.TeamId)
            return fallback.Initialization(value);

        string baseJson = fallback.Initialization(value);
        var root = JsonNode.Parse(baseJson)?.AsObject();
        if (root == null) return baseJson;

        double u01 = value.side == 0 ? plan.U01Red : plan.U01Blue;
        ulong salt = gameNumber >= 0 && gameNumber < plan.GameSalts.Length ? plan.GameSalts[gameNumber] : plan.GameSalts[0];
        var weightsArr = new JsonArray();
        foreach (double w in plan.Weights) weightsArr.Add(Math.Round(w, 4));
        root["evoDispatch"] = new JsonObject
        {
            ["v"] = 2,
            ["w"] = weightsArr,
            ["u01"] = Math.Round(u01, 6),
            ["salt"] = salt
        };
        return root.ToJsonString();
    }

    public string Frame(RelayObservation value) => fallback.Frame(value);
    public RelayAiReady Ready(string text) => fallback.Ready(text);
    public RelayCommandBatch Commands(string text) => fallback.Commands(text);
}

public static class BossPreBattleDispatcher
{
    private sealed record CachedSeriesMetrics(
        double EwInterdiction,
        double CenterDominance,
        double FlankAsymmetry,
        double PostalEconomy,
        double ChallengerNetPoints);

    private sealed record BinaryAggregate(
        string BinaryHash,
        string TeamId,
        int BossMatches,
        double WeightSum,
        double Ew,
        double Center,
        double Flank,
        double Postal,
        double AvgNetVsBoss,
        DateTime LastUtc);

    private sealed record ArmHistoryRow(
        string MatchId,
        string ChallengerBinaryHash,
        int ArmRed,
        int ArmBlue,
        double BossNetRed,
        double BossNetBlue,
        string TierSummary,
        DateTime AtUtc);

    private static readonly int[] BlindReservedSeeds = [20261217, 998244353];
    private static readonly double[] DefaultNashWeights = [0.1800, 0.1200, 0.2200, 0.4800];
    private static readonly ConcurrentDictionary<string, CachedSeriesMetrics?> SeriesCache = new(StringComparer.Ordinal);
    private static readonly object KeyLock = new();
    private static readonly object HuntGateLock = new();
    private static byte[]? cachedSecretKey;
    private static DateTime lastHuntAttemptUtc = DateTime.MinValue;

    private static readonly Regex BlockCommentRe = new(@"/\*.*?\*/", RegexOptions.Singleline | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex LineCommentRe = new(@"//[^\n]*", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex If0BlockRe = new(@"#\s*if\s+0\b.*?#\s*endif\b", RegexOptions.Singleline | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex StringLitRe = new(@"""(?:\\.|[^""\\])*""", RegexOptions.Singleline | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex SuppressTokenRe = new(@"\bsuppress(?:Ready)?\b", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex FloatTokenRe = new(@"[-+]?\d+\.\d+(?:[eE][-+]?\d+)?f?\b", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex PostalTokenRe = new(@"\b(?:pickupMessage|deliverMessage|decode|loadMessage)\b", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    public static bool IsPoetEvo(Submission sub) =>
        sub.TeamId == OfficialAiOperations.TeamId &&
        string.Equals(sub.DisplayName, "poeT-Evo", StringComparison.OrdinalIgnoreCase);

    public static async Task<BossDispatchPlan?> BuildPlanAsync(
        ContestDb db,
        ContestPaths paths,
        ContestMatch match,
        Submission first,
        Submission second,
        CancellationToken ct)
    {
        if (match.Kind != OfficialAiOperations.Kind) return null;
        try
        {
            return await BuildPlanCoreAsync(db, paths, match, first, second, ct);
        }
        catch
        {
            // Fail-safe: if profiling/key I/O ever encounters a transient error, fall back to built-in Nash weights cleanly!
            return null;
        }
    }

    private static async Task<BossDispatchPlan?> BuildPlanCoreAsync(
        ContestDb db,
        ContestPaths paths,
        ContestMatch match,
        Submission first,
        Submission second,
        CancellationToken ct)
    {
        bool firstEvo = IsPoetEvo(first);
        bool secondEvo = IsPoetEvo(second);
        if (firstEvo == secondEvo) return null;

        int bossSeat = secondEvo ? 1 : 0;
        var boss = secondEvo ? second : first;
        var challenger = secondEvo ? first : second;
        if (challenger.TeamId == OfficialAiOperations.TeamId) return null;

        double[] baseNash = LoadNashWeights(paths, boss);
        var (exact, lineage) = await BuildChallengerProfilesAsync(db, paths, challenger, ct);
        var armPayoffs = LoadArmPayoffsForBinary(paths, challenger.BinaryHash);

        double nBin = exact?.WeightSum ?? 0.0;
        double rho1 = 0.0;
        double[] pi1 = (double[])baseNash.Clone();
        if (exact != null && nBin > 0.0)
        {
            rho1 = 0.42 * Math.Min(1.0, 0.35 + 0.325 * nBin);
            double[] logits1 = CounterLogits6D(exact.Ew, exact.Center, exact.Flank, exact.Postal);
            for (int k = 0; k < 4; k++)
            {
                if (armPayoffs[k].Count > 0)
                {
                    double clipped = Math.Clamp(armPayoffs[k].EmaNet, -350.0, 350.0);
                    logits1[k] += 0.014 * clipped;
                }
            }
            pi1 = MaskedSoftmax(logits1, baseNash);
        }

        double rho2 = 0.0;
        double[] pi2 = (double[])baseNash.Clone();
        if (lineage.Count > 0)
        {
            var recent = lineage.Take(4).ToList();
            int m = recent.Count;
            double mEw = recent.Average(x => x.Ew);
            double mCt = recent.Average(x => x.Center);
            double mFl = recent.Average(x => x.Flank);
            double mPs = recent.Average(x => x.Postal);
            double consistency = 0.70;
            if (m >= 2)
            {
                double varMean = (recent.Sum(x => Math.Pow(x.Ew - mEw, 2)) +
                                  recent.Sum(x => Math.Pow(x.Center - mCt, 2)) +
                                  recent.Sum(x => Math.Pow(x.Flank - mFl, 2))) / (3.0 * m);
                consistency = Math.Max(0.0, 1.0 - 4.0 * varMean);
            }
            rho2 = 0.12 * Math.Exp(-0.9 * nBin) * consistency;
            pi2 = MaskedSoftmax(CounterLogits6D(mEw, mCt, mFl, mPs), baseNash);
        }

        double rho3 = 0.0;
        double[] pi3 = (double[])baseNash.Clone();
        if (nBin <= 0.0 && lineage.Count == 0)
        {
            double[]? staticLogits = TryComputeTier3StaticLogits(paths, challenger.Id);
            if (staticLogits != null && staticLogits.Any(x => Math.Abs(x) > 1e-6))
            {
                rho3 = 0.06;
                pi3 = MaskedSoftmax(staticLogits, baseNash);
            }
        }

        double rhoTot = rho1 + rho2 + rho3;
        if (rhoTot > 0.45)
        {
            double sc = 0.45 / rhoTot;
            rho1 *= sc; rho2 *= sc; rho3 *= sc;
            rhoTot = 0.45;
        }
        double nashKeep = Math.Max(0.55, 1.0 - rhoTot);
        var weights = new double[4];
        double sumW = 0.0;
        for (int k = 0; k < 4; k++)
        {
            weights[k] = nashKeep * baseNash[k] + rho1 * pi1[k] + rho2 * pi2[k] + rho3 * pi3[k];
            sumW += weights[k];
        }
        if (sumW <= 1e-9) weights = (double[])baseNash.Clone();
        else for (int k = 0; k < 4; k++) weights[k] /= sumW;

        // Antithetic stratified quantile coupling across Bo2 ([P2-C2-4]): u_blue = frac(u_red + 0.5)!
        byte[] secret = GetOrCreateDispatchSecret(paths);
        byte[] qHash = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes($"tsr-evo-q-v2:{match.Id}:{match.Seed}"));
        ulong q53 = BinaryPrimitives.ReadUInt64LittleEndian(qHash) >> 11;
        double uRed = q53 * (1.0 / 9007199254740992.0);
        double uBlue = uRed + 0.5;
        if (uBlue >= 1.0) uBlue -= 1.0;

        var salts = new ulong[3];
        for (int g = 0; g < 3; g++)
        {
            byte[] sHash = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes($"tsr-evo-salt-v2:{match.Id}:{match.Seed}:{g}"));
            salts[g] = BinaryPrimitives.ReadUInt64LittleEndian(sHash) & 0x7FFFFFFFFFFFFFFFUL;
        }

        string summary = string.Create(CultureInfo.InvariantCulture,
            $"nash={nashKeep:0.000},rho1={rho1:0.000}(n={nBin:0.0}),rho2={rho2:0.000}(L={lineage.Count}),rho3={rho3:0.000}");
        return new BossDispatchPlan(
            MatchId: match.Id,
            ChallengerSubmissionId: challenger.Id,
            ChallengerBinaryHash: challenger.BinaryHash,
            BossSubmissionId: boss.Id,
            BossSeat: bossSeat,
            Weights: weights,
            U01Red: uRed,
            U01Blue: uBlue,
            GameSalts: salts,
            TierSummary: summary);
    }

    public static void RecordCompletedSeries(ContestPaths paths, BossDispatchPlan? plan, RelaySeriesResult series)
    {
        if (plan == null || string.IsNullOrEmpty(plan.ChallengerBinaryHash) || series.games is not { Length: >= 2 }) return;
        try
        {
            int PickArm(double u)
            {
                double acc = 0.0;
                for (int k = 0; k < 4; k++)
                {
                    acc += plan.Weights[k];
                    if (u < acc || k == 3) return k;
                }
                return 3;
            }
            int armRed = PickArm(plan.U01Red);
            int armBlue = PickArm(plan.U01Blue);
            double netRed = 0.0, netBlue = 0.0;
            foreach (var g in series.games)
            {
                if (g?.teamBySide is not { Length: 2 } tbs || g.result?.finalSnapshot?.scoreHalfPoints is not { Length: 2 } sh)
                    continue;
                int bossSide = tbs[0] == plan.BossSeat ? 0 : 1;
                double bossNet = (sh[bossSide] - sh[1 - bossSide]) / 2.0;
                if (bossSide == 0) netRed = bossNet;
                else netBlue = bossNet;
            }

            string dir = paths.File("evo-dispatch");
            Directory.CreateDirectory(dir);
            string logPath = Path.Combine(dir, "evo-arm-history.jsonl");
            var row = new ArmHistoryRow(
                plan.MatchId, plan.ChallengerBinaryHash, armRed, armBlue,
                Math.Round(netRed, 1), Math.Round(netBlue, 1), plan.TierSummary, DateTime.UtcNow);
            string line = JsonSerializer.Serialize(row) + "\n";
            lock (KeyLock)
            {
                File.AppendAllText(logPath, line, new UTF8Encoding(false));
            }
        }
        catch
        {
            // Telemetry logging must never interrupt match completion.
        }
    }

    public static async Task<bool> TryEnqueueProactiveHuntAsync(ContestDb db, ContestPaths paths, CancellationToken ct)
    {
        DateTime now = DateTime.UtcNow;
        lock (HuntGateLock)
        {
            // Quick in-memory check every 45s to avoid hammering DB on every 1s idle worker poll.
            if ((now - lastHuntAttemptUtc).TotalSeconds < 45) return false;
            lastHuntAttemptUtc = now;
        }

        try
        {
            if (IsFinalEntryFrozen(paths, now)) return false;

            // Abort immediately if ANY build or match is active/queued or an official match is due within 30 minutes ([P0-C3-3..4]).
            if (await db.Submissions.AsNoTracking().AnyAsync(s => s.Status == "queued" || s.Status == "compiling", ct))
                return false;
            DateTime officialHorizon = now.AddMinutes(30);
            if (await db.Matches.AsNoTracking().AnyAsync(m =>
                    m.Status == "queued" || m.Status == "running" ||
                    (m.Kind == "official" && m.ScheduledUtc != null && m.ScheduledUtc <= officialHorizon), ct))
                return false;

            // Global >= 15-minute cooldown between autonomous hunts so poet-rsi.service is never starved ([P0-C3-4])!
            DateTime globalCutoff = now.AddMinutes(-15);
            if (await db.Matches.AsNoTracking().AnyAsync(m =>
                    m.EventName == OfficialAiOperations.EvoHuntEvent && m.CreatedUtc >= globalCutoff, ct))
                return false;

            if (!await db.Teams.AsNoTracking().AnyAsync(t => t.Id == OfficialAiOperations.TeamId && !t.Disqualified, ct))
                return false;

            var activeEvo = await db.Submissions.AsNoTracking()
                .Where(s => s.TeamId == OfficialAiOperations.TeamId && s.Status == "ready" && s.ArchivedUtc == null &&
                            s.DisplayName == "poeT-Evo")
                .OrderByDescending(s => s.CreatedUtc).ThenBy(s => s.Id)
                .FirstOrDefaultAsync(ct);
            if (activeEvo == null) return false;

            string bossSdkHash = TryReadSdkHash(paths, activeEvo.Id);
            if (string.IsNullOrEmpty(bossSdkHash)) return false;

            var eligibleTeams = await db.Teams.AsNoTracking()
                .Where(t => !t.Disqualified && t.Id != OfficialAiOperations.TeamId)
                .ToDictionaryAsync(t => t.Id, t => t.Name, ct);
            if (eligibleTeams.Count == 0) return false;

            // [P0-C3-3] Confidentiality Rule: ONLY consider submissions that the team VOLUNTARILY entered into official-ai!
            var officialMatches = await db.Matches.AsNoTracking()
                .Where(m => m.Kind == OfficialAiOperations.Kind && m.Status == "completed" && m.ResultDirectory != "")
                .OrderByDescending(m => m.CreatedUtc)
                .Select(m => new { m.Id, m.TeamAId, m.TeamASubmissionId, m.TeamBSubmissionId, m.EventName, m.ResultDirectory, m.CreatedUtc })
                .ToListAsync(ct);

            var voluntaryBySub = new HashSet<string>(StringComparer.Ordinal);
            var lastTeamHuntUtc = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            var vsActiveEvoBySub = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var m in officialMatches)
            {
                if (!eligibleTeams.ContainsKey(m.TeamAId)) continue;
                bool isHunt = string.Equals(m.EventName, OfficialAiOperations.EvoHuntEvent, StringComparison.OrdinalIgnoreCase);
                if (!isHunt) voluntaryBySub.Add(m.TeamASubmissionId);
                else if (!lastTeamHuntUtc.ContainsKey(m.TeamAId)) lastTeamHuntUtc[m.TeamAId] = m.CreatedUtc;

                if (m.TeamBSubmissionId == activeEvo.Id && !string.Equals(m.EventName, "seed-retest", StringComparison.OrdinalIgnoreCase))
                    vsActiveEvoBySub[m.TeamASubmissionId] = vsActiveEvoBySub.GetValueOrDefault(m.TeamASubmissionId, 0) + 1;
            }
            if (voluntaryBySub.Count == 0) return false;

            var hiddenIds = (await db.PersonalHiddenAiVersions.AsNoTracking()
                .Select(h => h.SubmissionId).Distinct().ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

            // Consider each team's latest ready, non-archived, non-hidden, voluntary Arena Opt-In submission
            var candidateSubs = await db.Submissions.AsNoTracking()
                .Where(s => eligibleTeams.Keys.Contains(s.TeamId) && s.Status == "ready" && s.ArchivedUtc == null &&
                            voluntaryBySub.Contains(s.Id))
                .OrderByDescending(s => s.CreatedUtc).ThenByDescending(s => s.Id)
                .ToListAsync(ct);

            Submission? bestTarget = null;
            double bestIdsScore = -1.0;
            var seenTeams = new HashSet<string>(StringComparer.Ordinal);

            foreach (var sub in candidateSubs)
            {
                if (hiddenIds.Contains(sub.Id) || string.IsNullOrEmpty(sub.BinaryHash)) continue;
                if (!seenTeams.Add(sub.TeamId)) continue; // at most 1 latest active Arena submission per team
                if (lastTeamHuntUtc.TryGetValue(sub.TeamId, out var lastH) && (now - lastH).TotalHours < 3.0) continue;
                int playedVsActive = vsActiveEvoBySub.GetValueOrDefault(sub.Id, 0);
                if (playedVsActive >= 2) continue;
                if (TryReadSdkHash(paths, sub.Id) != bossSdkHash) continue;

                var (exact, _) = await BuildChallengerProfilesAsync(db, paths, sub, ct);
                double nObs = exact?.WeightSum ?? 0.0;
                double uncertainty = 1.0 / Math.Sqrt(1.0 + nObs);
                double threat = exact == null
                    ? 0.0
                    : Math.Clamp((exact.AvgNetVsBoss + 150.0) / 350.0, 0.0, 1.8) + 0.4 * exact.Ew;
                double ageHours = Math.Max(0.0, (now - sub.CreatedUtc).TotalHours);
                double recency = Math.Exp(-ageHours / 18.0);
                double idsScore = uncertainty * (1.0 + 1.25 * threat + 0.45 * recency);
                if (idsScore > bestIdsScore)
                {
                    bestIdsScore = idsScore;
                    bestTarget = sub;
                }
            }

            if (bestTarget == null) return false;

            int seed = SampleNonBlindSeed();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            // Double-check queue emptiness inside serializable transaction!
            if (await db.Matches.AnyAsync(m => m.Status == "queued" || m.Status == "running", ct) ||
                await db.Submissions.AnyAsync(s => s.Status == "queued" || s.Status == "compiling", ct))
                return false;

            var huntMatch = new ContestMatch
            {
                TeamASubmissionId = bestTarget.Id,
                TeamBSubmissionId = activeEvo.Id,
                TeamAId = bestTarget.TeamId,
                TeamBId = OfficialAiOperations.TeamId,
                SeriesRulesVersion = RelayFrontlineDefinition.SeriesVersion,
                DecisiveAttackerTeam = RandomNumberGenerator.GetInt32(0, 2),
                Kind = OfficialAiOperations.Kind,
                EventName = OfficialAiOperations.EvoHuntEvent,
                RoundName = $"poeT-Evo · {activeEvo.Version} · 主动巡猎",
                RequestKey = Guid.NewGuid().ToString("N"),
                Seed = seed
            };
            db.Matches.Add(huntMatch);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static int SampleNonBlindSeed()
    {
        while (true)
        {
            int s = RandomNumberGenerator.GetInt32(1, int.MaxValue);
            if (!BlindReservedSeeds.Contains(s)) return s;
        }
    }

    private static bool IsFinalEntryFrozen(ContestPaths paths, DateTime nowUtc)
    {
        try
        {
            string f = Path.Combine(paths.File("final-entry"), "state.json");
            if (!File.Exists(f)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllText(f, Encoding.UTF8));
            var root = doc.RootElement;
            if (root.TryGetProperty("IsFrozen", out var frz) && frz.ValueKind == JsonValueKind.True) return true;
            if (root.TryGetProperty("isFrozen", out var frz2) && frz2.ValueKind == JsonValueKind.True) return true;
            foreach (string key in new[] { "DeadlineUtc", "deadlineUtc" })
            {
                if (root.TryGetProperty(key, out var dl) && dl.ValueKind == JsonValueKind.String &&
                    DateTime.TryParse(dl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var dt) &&
                    nowUtc >= dt.ToUniversalTime())
                    return true;
            }
            return false;
        }
        catch
        {
            return true; // Fail-closed if freeze state is unreadable!
        }
    }

    private static string TryReadSdkHash(ContestPaths paths, string submissionId)
    {
        try
        {
            return ContestJson.Read<CompilationResult>(paths.File("submissions", submissionId, "compilation.json")).SdkHash;
        }
        catch
        {
            return "";
        }
    }

    private static double[] LoadNashWeights(ContestPaths paths, Submission boss)
    {
        // Always parse compiled-in archWeight0..3 directly from the active poeT-Evo generation's ai.cpp
        // so every future RSI promotion (2.0.1, 2.0.2, ...) updates baseline Nash weights atomically!
        try
        {
            string cppPath = paths.File("submissions", boss.Id, "ai.cpp");
            if (File.Exists(cppPath))
            {
                string src = File.ReadAllText(cppPath, Encoding.UTF8);
                var w = new double[4];
                double s = 0.0;
                int found = 0;
                for (int k = 0; k < 4; k++)
                {
                    var m = Regex.Match(src, $@"\b(?:archWeight|fileWeight){k}\s*=\s*([0-9]+(?:\.[0-9]+)?)");
                    if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double vk))
                    {
                        w[k] = Math.Max(0.0, vk);
                        s += w[k];
                        found++;
                    }
                }
                if (found == 4 && s > 1e-6)
                {
                    for (int k = 0; k < 4; k++) w[k] /= s;
                    return w;
                }
            }
        }
        catch { }

        return (double[])DefaultNashWeights.Clone();
    }

    private static (double Trust, bool IsTrunkBoss) ClassifyOfficialTrust(string displayName, string version)
    {
        string dn = (displayName ?? "").Trim();
        string ver = (version ?? "").Trim();
        if (string.Equals(dn, "poeT-Evo", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(dn, "poeT", StringComparison.OrdinalIgnoreCase))
            return (1.0, true);
        if (dn.Contains("poem", StringComparison.OrdinalIgnoreCase))
        {
            bool v5 = ver.StartsWith("5.", StringComparison.Ordinal) || ver == "5" || dn.Contains("5.0", StringComparison.Ordinal);
            return (v5 ? 1.0 : 0.35, true);
        }
        if (dn.Contains("宗师", StringComparison.Ordinal) || dn.Contains("三阶", StringComparison.Ordinal))
        {
            bool trunk = dn.Contains("铁脊", StringComparison.Ordinal) || dn.Contains("星驿", StringComparison.Ordinal);
            return (0.35, trunk);
        }
        return (0.0, false);
    }

    private static async Task<(BinaryAggregate? Exact, List<BinaryAggregate> Lineage)> BuildChallengerProfilesAsync(
        ContestDb db,
        ContestPaths paths,
        Submission challenger,
        CancellationToken ct)
    {
        var teamSubs = await db.Submissions.AsNoTracking()
            .Where(s => s.TeamId == challenger.TeamId && s.BinaryHash != "")
            .Select(s => new { s.Id, s.BinaryHash })
            .ToListAsync(ct);
        var hashBySub = teamSubs.ToDictionary(x => x.Id, x => x.BinaryHash, StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(challenger.BinaryHash))
            hashBySub[challenger.Id] = challenger.BinaryHash;

        // Also include any matching BinaryHash submissions across DB for exact Tier-1 lookup
        if (!string.IsNullOrEmpty(challenger.BinaryHash))
        {
            var sameBinIds = await db.Submissions.AsNoTracking()
                .Where(s => s.BinaryHash == challenger.BinaryHash)
                .Select(s => s.Id)
                .ToListAsync(ct);
            foreach (string sid in sameBinIds) hashBySub[sid] = challenger.BinaryHash;
        }

        var subIds = hashBySub.Keys.ToList();
        if (subIds.Count == 0) return (null, []);

        var officialSubs = await db.Submissions.AsNoTracking()
            .Where(s => s.TeamId == OfficialAiOperations.TeamId)
            .Select(s => new { s.Id, s.DisplayName, s.Version })
            .ToDictionaryAsync(s => s.Id, s => (s.DisplayName, s.Version), StringComparer.Ordinal, ct);

        var matches = await db.Matches.AsNoTracking()
            .Where(m => m.Kind == OfficialAiOperations.Kind && m.Status == "completed" &&
                        m.TeamBId == OfficialAiOperations.TeamId && subIds.Contains(m.TeamASubmissionId) &&
                        m.ResultDirectory != "")
            .OrderBy(m => m.CreatedUtc).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.TeamASubmissionId, m.TeamBSubmissionId, m.Seed, m.EventName, m.ResultDirectory, m.CreatedUtc })
            .ToListAsync(ct);

        var seenDedup = new HashSet<(string BinHash, string OppSubId, int Seed)>();
        var aggs = new Dictionary<string, (int BossCnt, double WSum, double Ew, double Ct, double Fl, double Ps, double Net, DateTime LastUtc)>(StringComparer.Ordinal);

        foreach (var m in matches)
        {
            if (string.Equals(m.EventName, "seed-retest", StringComparison.OrdinalIgnoreCase)) continue;
            if (!hashBySub.TryGetValue(m.TeamASubmissionId, out string? bHash) || string.IsNullOrEmpty(bHash)) continue;
            if (!officialSubs.TryGetValue(m.TeamBSubmissionId, out var oppInfo)) continue;
            var (trust, isTrunkBoss) = ClassifyOfficialTrust(oppInfo.DisplayName, oppInfo.Version);
            if (trust <= 0.0) continue;
            if (!seenDedup.Add((bHash, m.TeamBSubmissionId, m.Seed))) continue;

            var metrics = ReadSeriesMetricsCached(paths, m.Id, m.ResultDirectory, isTrunkBoss);
            if (metrics == null) continue;

            aggs.TryGetValue(bHash, out var cur);
            double newW = cur.WSum + trust;
            double alpha = cur.WSum <= 1e-9 ? 1.0 : Math.Max(0.18 * trust, trust / newW);
            double ew = (1.0 - alpha) * cur.Ew + alpha * metrics.EwInterdiction;
            double ctVal = (1.0 - alpha) * (cur.WSum <= 1e-9 ? 0.5 : cur.Ct) + alpha * metrics.CenterDominance;
            double flVal = (1.0 - alpha) * (cur.WSum <= 1e-9 ? 0.5 : cur.Fl) + alpha * metrics.FlankAsymmetry;
            double psVal = (1.0 - alpha) * (cur.WSum <= 1e-9 ? 0.5 : cur.Ps) + alpha * metrics.PostalEconomy;
            int bossCnt = cur.BossCnt;
            double net = cur.Net;
            if (trust >= 0.99)
            {
                double aBoss = bossCnt == 0 ? 1.0 : Math.Max(0.20, 1.0 / (bossCnt + 1));
                net = (1.0 - aBoss) * net + aBoss * metrics.ChallengerNetPoints;
                bossCnt++;
            }
            aggs[bHash] = (bossCnt, newW, ew, ctVal, flVal, psVal, net, m.CreatedUtc);
        }

        BinaryAggregate? exact = null;
        var lineage = new List<BinaryAggregate>();
        foreach (var kv in aggs)
        {
            var v = kv.Value;
            var item = new BinaryAggregate(kv.Key, challenger.TeamId, v.BossCnt, v.WSum, v.Ew, v.Ct, v.Fl, v.Ps, v.Net, v.LastUtc);
            if (kv.Key == challenger.BinaryHash) exact = item;
            else if (v.BossCnt >= 1) lineage.Add(item);
        }
        lineage.Sort((a, b) => b.LastUtc.CompareTo(a.LastUtc));
        return (exact, lineage);
    }

    private static CachedSeriesMetrics? ReadSeriesMetricsCached(ContestPaths paths, string matchId, string resultDir, bool isTrunkBoss)
    {
        string key = $"{matchId}|{resultDir}|{(isTrunkBoss ? 1 : 0)}";
        return SeriesCache.GetOrAdd(key, _ =>
        {
            try
            {
                string srFile = paths.File(resultDir, "series.result.json");
                if (!File.Exists(srFile)) return null;
                var sr = ContestJson.Read<RelaySeriesResult>(srFile);
                if (sr.games is not { Length: > 0 }) return null;

                double ewHits = 0.0, plainSum = 0.0, chalNet = 0.0;
                int centerWins = 0, centerTot = 0, flankAsym = 0, flankWaves = 0, validGames = 0;

                for (int gi = 0; gi < sr.games.Length; gi++)
                {
                    var g = sr.games[gi];
                    if (g?.teamBySide is not { Length: 2 } tbs || g.result?.finalSnapshot is not { } fs) continue;
                    int cSide = tbs[0] == 0 ? 0 : (tbs[1] == 0 ? 1 : -1);
                    if (cSide < 0) continue;
                    int bSide = 1 - cSide;
                    validGames++;
                    if (fs.scoreHalfPoints is { Length: >= 2 })
                        chalNet += (fs.scoreHalfPoints[cSide] - fs.scoreHalfPoints[bSide]) / 2.0;

                    double bossHubNet = 0.0, cPlain = 0.0;
                    if (fs.ledger != null)
                    {
                        foreach (var row in fs.ledger)
                        {
                            if (row == null) continue;
                            double pts = row.awardedHalfPoints / 2.0;
                            if (row.side == bSide && row.reason == "hub-network") bossHubNet += pts;
                            else if (row.side == cSide && row.reason == "plain-delivery") cPlain += pts;
                        }
                    }
                    plainSum += cPlain;

                    int? supCnt = TryCountReplaySuppressions(paths.File(resultDir, $"game-{gi + 1}", "relay.replay.json"), cSide);
                    double gameEw = 0.0;
                    if (supCnt.HasValue) gameEw += Math.Min(0.75, supCnt.Value / 14.0);
                    if (isTrunkBoss && bossHubNet < 20.0) gameEw += supCnt.HasValue ? 0.50 : 0.75;
                    ewHits += Math.Min(1.0, gameEw);

                    var flankByOpen = new Dictionary<int, List<int>>();
                    if (fs.frontline != null)
                    {
                        foreach (var z in fs.frontline)
                        {
                            if (z == null) continue;
                            if (z.lane == "center")
                            {
                                centerTot++;
                                if (z.winnerSide == cSide) centerWins++;
                            }
                            else if (z.lane is "west" or "east")
                            {
                                if (!flankByOpen.TryGetValue(z.opensTick, out var list))
                                    flankByOpen[z.opensTick] = list = new List<int>(2);
                                list.Add(z.winnerSide == cSide ? 1 : (z.winnerSide == bSide ? 0 : -1));
                            }
                        }
                    }
                    foreach (var pair in flankByOpen.Values)
                    {
                        if (pair.Count == 2)
                        {
                            flankWaves++;
                            if ((pair[0] == 0 && pair[1] == 1) || (pair[0] == 1 && pair[1] == 0)) flankAsym++;
                        }
                    }
                }
                int ng = Math.Max(1, validGames);
                return new CachedSeriesMetrics(
                    EwInterdiction: Math.Min(1.0, ewHits / ng),
                    CenterDominance: centerWins / (double)Math.Max(1, centerTot),
                    FlankAsymmetry: flankAsym / (double)Math.Max(1, flankWaves),
                    PostalEconomy: Math.Min(1.0, (plainSum / ng) / 420.0),
                    ChallengerNetPoints: chalNet);
            }
            catch
            {
                return null;
            }
        });
    }

    private static int? TryCountReplaySuppressions(string replayPath, int side)
    {
        try
        {
            if (!File.Exists(replayPath)) return null;
            using var stream = File.OpenRead(replayPath);
            using var doc = JsonDocument.Parse(stream);
            if (!doc.RootElement.TryGetProperty("frames", out var frames) || frames.ValueKind != JsonValueKind.Array)
                return null;
            int count = 0;
            foreach (var fr in frames.EnumerateArray())
            {
                if (!fr.TryGetProperty("batches", out var batches) || batches.ValueKind != JsonValueKind.Array) continue;
                foreach (var b in batches.EnumerateArray())
                {
                    if (!b.TryGetProperty("side", out var sd) || sd.GetInt32() != side) continue;
                    if (!b.TryGetProperty("actions", out var acts) || acts.ValueKind != JsonValueKind.Array) continue;
                    foreach (var act in acts.EnumerateArray())
                    {
                        if (act.TryGetProperty("action", out var a) && a.GetString() == "suppress") count++;
                    }
                }
            }
            return count;
        }
        catch
        {
            return null;
        }
    }

    private static (int Count, double EmaNet)[] LoadArmPayoffsForBinary(ContestPaths paths, string binaryHash)
    {
        var res = new (int Count, double EmaNet)[4];
        if (string.IsNullOrEmpty(binaryHash)) return res;
        try
        {
            string logPath = Path.Combine(paths.File("evo-dispatch"), "evo-arm-history.jsonl");
            if (!File.Exists(logPath)) return res;
            foreach (string line in File.ReadLines(logPath, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var row = JsonSerializer.Deserialize<ArmHistoryRow>(line);
                if (row == null || row.ChallengerBinaryHash != binaryHash) continue;
                void Apply(int arm, double net)
                {
                    if (arm is < 0 or >= 4) return;
                    int c = res[arm].Count;
                    double a = c == 0 ? 1.0 : Math.Max(0.25, 1.0 / (c + 1));
                    res[arm] = (c + 1, (1.0 - a) * res[arm].EmaNet + a * net);
                }
                Apply(row.ArmRed, row.BossNetRed);
                Apply(row.ArmBlue, row.BossNetBlue);
            }
        }
        catch { }
        return res;
    }

    private static double[]? TryComputeTier3StaticLogits(ContestPaths paths, string submissionId)
    {
        try
        {
            string cppPath = paths.File("submissions", submissionId, "ai.cpp");
            if (!File.Exists(cppPath)) return null;
            string raw = File.ReadAllText(cppPath, Encoding.UTF8);
            string clean = BlockCommentRe.Replace(raw, " ");
            clean = LineCommentRe.Replace(clean, " ");
            clean = If0BlockRe.Replace(clean, " ");
            clean = StringLitRe.Replace(clean, "\"\"");

            int nonWs = 0;
            foreach (char ch in clean) if (!char.IsWhiteSpace(ch)) nonWs++;
            double nonWsKb = nonWs / 1024.0;
            if (nonWsKb <= 0.05) return null;

            int supCnt = SuppressTokenRe.Matches(clean).Count;
            int fltCnt = FloatTokenRe.Matches(clean).Count;
            int pstCnt = PostalTokenRe.Matches(clean).Count;
            int fixedCoords = 0;
            try
            {
                string scanPath = paths.File("submissions", submissionId, "source-scan.json");
                if (File.Exists(scanPath))
                {
                    var scan = ContestJson.Read<SourceScan>(scanPath);
                    fixedCoords = scan.Findings?.Count(f => f.Category == "fixed-coordinates") ?? 0;
                }
            }
            catch { }

            double zEw = Math.Clamp((supCnt - 8.0) / 16.0, -1.0, 1.0);
            double zHeavy = Math.Clamp((nonWsKb - 35.0) / 45.0 + 0.3 * Math.Min(1.0, fltCnt / 400.0), -1.0, 1.0);
            double zScripted = Math.Clamp((fixedCoords - 4.0) / 10.0 - 0.5 * zHeavy, -1.0, 1.0);
            double zMacro = Math.Clamp((pstCnt - 6.0) / 12.0, -1.0, 1.0);
            const double tau = 1.5;
            return
            [
                (0.85 * Math.Max(0.0, zEw) + 0.35 * Math.Max(0.0, zHeavy)) / tau,
                (0.60 * Math.Max(0.0, zScripted) + 0.30 * Math.Max(0.0, -zEw)) / tau,
                (0.65 * Math.Max(0.0, zHeavy) + 0.40 * Math.Max(0.0, zScripted)) / tau,
                (0.50 * Math.Max(0.0, zMacro)) / tau
            ];
        }
        catch
        {
            return null;
        }
    }

    private static double[] CounterLogits6D(double ew, double center, double flankAsym, double postal)
    {
        double flankPred = Math.Abs(flankAsym - 0.5) * 2.0;
        return
        [
            2.4 * ew,
            2.0 * (center - 0.5) * (1.0 - 0.5 * ew),
            1.4 * flankPred + 0.85 * ew,
            1.0 * (postal - 0.5)
        ];
    }

    private static double[] MaskedSoftmax(double[] logits, double[] baseNash)
    {
        double mx = logits.Max();
        var masked = new double[4];
        double sum = 0.0;
        for (int k = 0; k < 4; k++)
        {
            if (baseNash[k] > 1e-6)
            {
                masked[k] = Math.Exp(logits[k] - mx);
                sum += masked[k];
            }
        }
        if (sum <= 1e-12) return (double[])baseNash.Clone();
        for (int k = 0; k < 4; k++) masked[k] /= sum;
        return masked;
    }

    private static byte[] GetOrCreateDispatchSecret(ContestPaths paths)
    {
        string? envKey = Environment.GetEnvironmentVariable("TSR_BOSS_DISPATCH_SECRET");
        if (!string.IsNullOrWhiteSpace(envKey))
            return SHA256.HashData(Encoding.UTF8.GetBytes(envKey));
        if (cachedSecretKey != null) return cachedSecretKey;
        try
        {
            lock (KeyLock)
            {
                if (cachedSecretKey != null) return cachedSecretKey;
                string dir = paths.File("evo-dispatch");
                Directory.CreateDirectory(dir);
                string keyFile = Path.Combine(dir, "boss-dispatch-key.bin");
                if (File.Exists(keyFile))
                {
                    byte[] existing = File.ReadAllBytes(keyFile);
                    if (existing.Length >= 32) return cachedSecretKey = existing;
                }
                byte[] created = RandomNumberGenerator.GetBytes(32);
                string tmp = keyFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(tmp, created);
                if (OperatingSystem.IsLinux())
                {
                    try { File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead); } catch { }
                }
                File.Move(tmp, keyFile, true);
                return cachedSecretKey = created;
            }
        }
        catch
        {
            lock (KeyLock)
            {
                return cachedSecretKey ??= RandomNumberGenerator.GetBytes(32);
            }
        }
    }
}
