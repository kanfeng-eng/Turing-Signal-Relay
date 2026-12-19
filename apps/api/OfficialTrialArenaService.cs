#nullable enable
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed record TrialPrivacyPreference(bool ShowTeamName = false, bool ShowVersion = false, bool? OptInLeaderboard = null);
public sealed record TrialPrivacyUpdateRequest(bool ShowTeamName, bool ShowVersion, bool? OptInLeaderboard);
public sealed record BossBoardResetRecord(
    string TeamId,
    string TeamName,
    string BossKey,
    string BossLabel,
    DateTime ResetUtc,
    string Reason);
public sealed record EvoCutoverBanner(
    string NextVersion,
    DateTime ScheduledCutoverUtc,
    string? BehavioralBadge,
    int Generation);
public sealed record EvoHallOfFameScoreRow(
    string TeamId,
    string SubmissionId,
    string VersionLabel,
    int SumNetHalf,
    int SampleCount);
public sealed record EvoHallOfFameScoreCache(
    string SubmissionId,
    string Version,
    DateTime ReleasedUtc,
    DateTime RetiredUtc,
    List<EvoHallOfFameScoreRow> ClearedRows);
public sealed record EvoHallOfFameWinner(
    int Rank,
    string DisplayName,
    bool IsAnonymousName,
    string VersionLabel,
    string NetScoreText,
    int SampleCount);
public sealed record EvoHallOfFameSnapshot(
    string SubmissionId,
    string Version,
    DateTime ReleasedUtc,
    DateTime RetiredUtc,
    int TotalCleared,
    List<EvoHallOfFameWinner> Top3);

public sealed class OfficialTrialArenaService(ContestPaths paths)
{
    private sealed record DimensionSpec(string Code, string Name, string Tagline, string Summary, string EnKey);
    private sealed record TierSpec(int Tier, string Label, string RankTag);
    private sealed record CachedMatchScore(int OwnHalf, int OppHalf, int WinnerTeam);

    private static readonly DimensionSpec[] Dimensions =
    [
        new("DIM.01", "破阵", "正面攻坚", "围绕中路前线高强度推进与阵型抗衡，检验正面兵力集结、续占节奏与增援调度。", "vanguard"),
        new("DIM.02", "星驿", "极速信网", "高频报点与广域中继铺设，检验全图无线链路覆盖效率、平报取送与广播同步响应。", "relay"),
        new("DIM.03", "铁脊", "断链抗压", "针对中继关键节点实施高频电子压制，检验网络冗余拓扑与断链后的容错自愈。", "backbone"),
        new("DIM.04", "逆风", "雷暴突围", "在雷暴与电磁干扰大幅压缩通信半径的窗口抢占先机，检验恶劣天气适应力。", "tempest"),
        new("DIM.05", "奇正", "双翼博弈", "两翼声东击西与跨河机动牵制，检验多线分兵判断与关键窗口转场效率。", "gambit"),
        new("DIM.06", "孤锋", "决战单挑", "高密度资源争夺与低容错收官压力，检验极限微操、枢纽控制与残局稳定性。", "duelist")
    ];

    private static readonly TierSpec[] Tiers =
    [
        new(1, "砥砺", "一阶"),
        new(2, "精锐", "二阶"),
        new(3, "宗师", "三阶")
    ];

    private static readonly string[] ClassicOrder = ["乐色", "NPC", "人上人", "顶级", "夯爆了"];

    private readonly object prefLock = new();
    private readonly ConcurrentDictionary<string, CachedMatchScore?> scoreCache = new(StringComparer.Ordinal);
    private byte[]? cachedSalt;

    private string PrivacyDir => paths.File("trials-privacy");
    private string PrefsFile => Path.Combine(PrivacyDir, "leaderboard-prefs.json");
    private string ResetsFile => Path.Combine(PrivacyDir, "boss-resets.json");
    private string EvoCutoverFile => Path.Combine(PrivacyDir, "evo-cutover.json");
    private string EvoHofFile => Path.Combine(PrivacyDir, "evo-hall-of-fame-v2.json");
    private string SaltFile => Path.Combine(PrivacyDir, "callsign-salt.bin");

    public async Task<object> GetOverviewAsync(ContestDb db, string userId, bool isJudge, CancellationToken ct)
    {
        var account = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, ct);
        string? viewerTeamId = !isJudge && account?.TeamId is { Length: > 0 } tid && tid != OfficialAiOperations.TeamId ? tid : null;
        if (viewerTeamId != null && !await db.Teams.AsNoTracking().AnyAsync(x => x.Id == viewerTeamId && !x.Disqualified, ct))
            viewerTeamId = null;

        bool officialTeamReady = await db.Teams.AsNoTracking().AnyAsync(x => x.Id == OfficialAiOperations.TeamId && !x.Disqualified, ct);
        var officialReady = officialTeamReady
            ? await db.Submissions.AsNoTracking()
                .Where(x => x.TeamId == OfficialAiOperations.TeamId && x.Status == "ready" && x.ArchivedUtc == null)
                .OrderByDescending(x => x.CreatedUtc).ThenBy(x => x.Id)
                .ToListAsync(ct)
            : [];

        var distinctReady = officialReady
            .GroupBy(x => x.DisplayName, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();

        var claimedIds = new HashSet<string>(StringComparer.Ordinal);

        var viewerBestByOpponent = new Dictionary<string, (int NetHalf, string MatchId)>(StringComparer.Ordinal);
        if (viewerTeamId != null)
        {
            var viewerMatches = await db.Matches.AsNoTracking()
                .Where(x => x.Kind == OfficialAiOperations.Kind && x.Status == "completed" &&
                    x.TeamAId == viewerTeamId && x.TeamBId == OfficialAiOperations.TeamId && x.ResultDirectory != "")
                .OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id)
                .ToListAsync(ct);

            foreach (var match in viewerMatches)
            {
                if (OfficialAiOperations.IsNonLeaderboardEvent(match.EventName)) continue;
                var score = ReadScoreCached(match.Id, match.ResultDirectory);
                if (score is null) continue;
                int net = score.OwnHalf - score.OppHalf;
                if (!viewerBestByOpponent.TryGetValue(match.TeamBSubmissionId, out var prev) || net > prev.NetHalf)
                    viewerBestByOpponent[match.TeamBSubmissionId] = (net, match.Id);
            }
        }

        var dimensionCards = Dimensions.Select(dim =>
        {
            var tiers = Tiers.Select(tier =>
            {
                var matched = distinctReady.FirstOrDefault(s => MatchesDimensionTier(s, dim, tier));
                if (matched != null) claimedIds.Add(matched.Id);
                (int NetHalf, string MatchId) best = default;
                bool hasBest = matched != null && viewerBestByOpponent.TryGetValue(matched.Id, out best);
                return new
                {
                    tier = tier.Tier,
                    rankTag = tier.RankTag,
                    label = tier.Label,
                    available = matched != null,
                    submissionId = matched?.Id,
                    displayName = matched?.DisplayName ?? $"{dim.Name} · {tier.Label}",
                    version = matched?.Version ?? "",
                    description = matched?.Note ?? "",
                    ownBestNetHalfPoints = hasBest ? best.NetHalf : (int?)null,
                    ownBestNetText = hasBest ? FormatNet(best.NetHalf) : null,
                    ownCleared = hasBest && best.NetHalf > 0,
                    ownBestMatchId = hasBest ? best.MatchId : null
                };
            }).ToArray();

            return new
            {
                code = dim.Code,
                name = dim.Name,
                tagline = dim.Tagline,
                summary = dim.Summary,
                availableCount = tiers.Count(t => t.available),
                clearedCount = tiers.Count(t => t.ownCleared),
                tiers
            };
        }).ToArray();

        var bossPoetEvo = officialReady.FirstOrDefault(IsPoetEvoBoss);
        var bossPoet = officialReady.FirstOrDefault(IsPoetBoss);
        var bossV5 = officialReady.FirstOrDefault(s => IsPoemMajor(s, 5));
        var bossV4 = officialReady.FirstOrDefault(s => IsPoemMajor(s, 4));
        var bossSpecs = new List<(string Key, string Badge, string Tagline, string FallbackVersion, string DefaultSummary, Submission? Sub, int Major, bool IsPoet, bool IsPoetEvo)>();
        if (bossPoetEvo != null)
        {
            bossSpecs.Add((
                "poet-evo",
                "LIVE EVO BOSS",
                "自主进化活体总关主",
                "2.0.0",
                "按固定窗口持续自主进化并具备跨场实战记忆与空闲主动巡猎能力的活体总关主；每次换代自动清零本期破关榜重赛，上代正净分破关前 3 永久载入历代荣誉殿堂。",
                bossPoetEvo,
                1,
                false,
                true));
        }
        if (bossPoet != null)
        {
            bossSpecs.Add((
                "poet-1",
                "NEXT-GEN BOSS",
                "次世代基准总关主（静止）",
                "1.0.0",
                "次世代官方终极总关主（永久静止基准），独立维护近 3 场随机种子动态净胜分破关榜。",
                bossPoet,
                1,
                true,
                false));
        }
        if (bossV5 != null)
        {
            bossSpecs.Add((
                "poem-5",
                "SEASON 3 BOSS",
                "第三赛季均衡总关主",
                "5.0.0",
                "防雷暴双链梯形骨干、错峰反压与波次间高速协同调度，全面升级后的均衡综合试炼。",
                bossV5,
                5,
                false,
                false));
        }
        if (bossV4 != null || bossSpecs.Count == 0)
        {
            bossSpecs.Add((
                "poem-4",
                "SEASON 2 BOSS",
                "第二赛季经典总关主",
                "4.0.0",
                "六维均衡压制与全图节奏统筹基准，保留经典版本独立破关榜，便于跨版本横向对照。",
                bossV4 ?? distinctReady.FirstOrDefault(s => IsPoemBoss(s, requireV4: false)),
                4,
                false,
                false));
        }

        foreach (var b in bossSpecs)
            if (b.Sub != null) claimedIds.Add(b.Sub.Id);

        var classics = distinctReady
            .Where(s => !claimedIds.Contains(s.Id) && !IsAnyBoss(s))
            .OrderBy(s => ClassicRank(s.DisplayName))
            .ThenBy(s => s.DisplayName, StringComparer.Ordinal)
            .Select(s =>
            {
                (int NetHalf, string MatchId) best = default;
                bool hasBest = viewerBestByOpponent.TryGetValue(s.Id, out best);
                return new
                {
                    submissionId = s.Id,
                    displayName = s.DisplayName,
                    version = s.Version,
                    description = s.Note,
                    ownBestNetHalfPoints = hasBest ? best.NetHalf : (int?)null,
                    ownBestNetText = hasBest ? FormatNet(best.NetHalf) : null,
                    ownCleared = hasBest && best.NetHalf > 0,
                    ownBestMatchId = hasBest ? best.MatchId : null
                };
            }).ToArray();

        var allOfficialSubs = await db.Submissions.AsNoTracking()
            .Where(x => x.TeamId == OfficialAiOperations.TeamId)
            .ToListAsync(ct);

        var allResets = LoadBoardResets();
        var bossViews = new List<object>();
        var leaderboardViews = new List<object>();

        foreach (var spec in bossSpecs)
        {
            HashSet<string> idsForThisBoss = spec.IsPoetEvo
                ? (spec.Sub != null ? new HashSet<string>([spec.Sub.Id], StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal))
                : allOfficialSubs
                    .Where(s => (spec.IsPoet ? IsPoetBoss(s) : IsPoemMajor(s, spec.Major)) || (spec.Sub != null && s.Id == spec.Sub.Id))
                    .Select(s => s.Id)
                    .ToHashSet(StringComparer.Ordinal);

            var resetsForBoss = allResets
                .Where(r => string.Equals(r.BossKey, spec.Key, StringComparison.OrdinalIgnoreCase))
                .GroupBy(r => r.TeamId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Max(x => x.ResetUtc), StringComparer.Ordinal);

            var (publicRows, judgeRows, ownBossEntry, ownPrefs) = await BuildBossLeaderboardAsync(
                db, idsForThisBoss, resetsForBoss, viewerTeamId, isJudge, ct);

            (int NetHalf, string MatchId) bossBest = default;
            bool bossHasBest = spec.Sub != null && viewerBestByOpponent.TryGetValue(spec.Sub.Id, out bossBest);
            string displayName = spec.Sub?.DisplayName ?? (spec.IsPoetEvo ? "poeT-Evo" : spec.IsPoet ? "poeT" : "poeM");
            string version = spec.Sub?.Version is { Length: > 0 } ver ? ver : spec.FallbackVersion;
            string bossLabel = $"{displayName} {version}";

            bossViews.Add(new
            {
                key = spec.Key,
                badge = spec.Badge,
                available = spec.Sub != null,
                submissionId = spec.Sub?.Id,
                displayName,
                version,
                tagline = spec.Tagline,
                summary = string.IsNullOrWhiteSpace(spec.Sub?.Note) ? spec.DefaultSummary : spec.Sub.Note,
                totalListed = publicRows.Count,
                ownBestNetHalfPoints = ownBossEntry?.AvgNetHalfPoints,
                ownBestNetText = ownBossEntry?.AvgNetText,
                ownBestVersionLabel = ownBossEntry?.VersionLabel,
                ownSampleCount = ownBossEntry?.SampleCount ?? 0,
                ownLatestNetText = ownBossEntry != null ? FormatNet(ownBossEntry.LatestNetHalfPoints) : null,
                ownCleared = ownBossEntry != null && ownBossEntry.SumNetHalfPoints > 0,
                ownBestMatchId = ownBossEntry?.MatchId
            });

            leaderboardViews.Add(new
            {
                bossKey = spec.Key,
                bossLabel,
                tagline = spec.Tagline,
                windowSize = BossRollingWindow,
                totalListed = publicRows.Count,
                entries = isJudge ? judgeRows : publicRows,
                own = viewerTeamId == null ? null : new
                {
                    hasPlayed = ownBossEntry != null,
                    netHalfPoints = ownBossEntry?.AvgNetHalfPoints,
                    netScoreText = ownBossEntry?.AvgNetText,
                    sampleCount = ownBossEntry?.SampleCount ?? 0,
                    latestNetHalfPoints = ownBossEntry?.LatestNetHalfPoints,
                    latestNetScoreText = ownBossEntry != null ? FormatNet(ownBossEntry.LatestNetHalfPoints) : null,
                    versionLabel = ownBossEntry?.VersionLabel,
                    callsign = Callsign(viewerTeamId),
                    listedPublicly = ownBossEntry != null && IsListed(ownBossEntry.SampleCount, ownBossEntry.SumNetHalfPoints, ownPrefs),
                    publicRank = ownBossEntry?.PublicRank,
                    preferences = new
                    {
                        showTeamName = ownPrefs.ShowTeamName,
                        showVersion = ownPrefs.ShowVersion,
                        optInLeaderboard = ownPrefs.OptInLeaderboard
                    }
                }
            });
        }

        var visibleResets = isJudge
            ? allResets
            : viewerTeamId != null
                ? allResets.Where(r => string.Equals(r.TeamId, viewerTeamId, StringComparison.Ordinal)).ToList()
                : [];

        var evoHallOfFame = await BuildEvoHallOfFameAsync(db, allOfficialSubs, bossPoetEvo, ct);
        var evoCutover = LoadActiveEvoCutover();
        var recentHunts = await LoadRecentEvoHuntsAsync(db, viewerTeamId, isJudge, ct);

        return new
        {
            isJudge,
            hasTeam = viewerTeamId != null,
            totalOfficialReady = distinctReady.Count + (bossV5 != null && bossV4 != null ? 1 : 0),
            evoCutover = evoCutover == null ? null : new
            {
                nextVersion = evoCutover.NextVersion,
                scheduledCutoverUtc = evoCutover.ScheduledCutoverUtc,
                behavioralBadge = evoCutover.BehavioralBadge,
                generation = evoCutover.Generation
            },
            recentHunts,
            evoHallOfFame = evoHallOfFame.Select(h => new
            {
                submissionId = h.SubmissionId,
                version = h.Version,
                releasedUtc = h.ReleasedUtc,
                retiredUtc = h.RetiredUtc,
                totalCleared = h.TotalCleared,
                top3 = h.Top3.Select(w => new
                {
                    rank = w.Rank,
                    displayName = w.DisplayName,
                    isAnonymousName = w.IsAnonymousName,
                    versionLabel = w.VersionLabel,
                    netScoreText = w.NetScoreText,
                    sampleCount = w.SampleCount
                }).ToArray()
            }).ToArray(),
            boardResetNotices = visibleResets.Select(r => new
            {
                teamId = r.TeamId,
                teamName = r.TeamName,
                bossKey = r.BossKey,
                bossLabel = r.BossLabel,
                resetUtc = r.ResetUtc,
                reason = r.Reason
            }).ToArray(),
            dimensions = dimensionCards,
            classicAndBoss = new
            {
                code = "CARD 07",
                name = "常规基准与赛季总关主",
                tagline = "常规梯度 / 彩蛋 AI · poeT-Evo 活体进化 & poeT / poeM 独立破关榜",
                summary = "常规官方梯度与反套路彩蛋 AI 用于日常摸底；活体进化关主 poeT-Evo 每次换代自动清零本期榜并归档荣誉殿堂，静止关主 poeT 1.0.0 与 poeM 5.0.0 / 4.0.0 各自独立维护近 3 场随机种子动态均分榜。",
                classics,
                boss = bossViews[0],
                bosses = bossViews
            },
            leaderboard = leaderboardViews[0],
            leaderboards = leaderboardViews
        };
    }

    public async Task<object> UpdatePrivacyAsync(ContestDb db, string userId, bool isJudge,
        TrialPrivacyUpdateRequest request, CancellationToken ct)
    {
        if (isJudge) throw new UnauthorizedAccessException();
        var account = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, ct);
        if (account?.TeamId is not { Length: > 0 } teamId || teamId == OfficialAiOperations.TeamId)
            throw new UnauthorizedAccessException();
        if (!await db.Teams.AsNoTracking().AnyAsync(x => x.Id == teamId && !x.Disqualified, ct))
            throw new ArgumentException("本队参赛资格已取消，无法更新榜单偏好。");

        var updated = new TrialPrivacyPreference(request.ShowTeamName, request.ShowVersion, request.OptInLeaderboard);
        SavePreference(teamId, updated);
        return new
        {
            callsign = Callsign(teamId),
            showTeamName = updated.ShowTeamName,
            showVersion = updated.ShowVersion,
            optInLeaderboard = updated.OptInLeaderboard
        };
    }

    private const int BossRollingWindow = 3;

    private sealed record BossTeamRecent(
        string TeamId,
        string TeamName,
        string SubmissionId,
        string VersionLabel,
        string MatchId,
        int SumNetHalfPoints,
        int AvgNetHalfPoints,
        string AvgNetText,
        int LatestNetHalfPoints,
        int SampleCount,
        int? PublicRank);

    private async Task<(List<object> PublicRows, List<object> JudgeRows, BossTeamRecent? Own, TrialPrivacyPreference OwnPrefs)>
        BuildBossLeaderboardAsync(
            ContestDb db,
            HashSet<string> bossSubmissionIds,
            Dictionary<string, DateTime> resetCutoffByTeam,
            string? viewerTeamId,
            bool isJudge,
            CancellationToken ct)
    {
        var prefsMap = LoadAllPreferences();
        var ownPrefs = viewerTeamId != null && prefsMap.TryGetValue(viewerTeamId, out var existingPref)
            ? existingPref
            : new TrialPrivacyPreference();

        if (bossSubmissionIds.Count == 0)
            return ([], [], null, ownPrefs);

        var teams = await db.Teams.AsNoTracking()
            .Where(x => !x.Disqualified && x.Id != OfficialAiOperations.TeamId)
            .ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        var matches = await db.Matches.AsNoTracking()
            .Where(x => x.Kind == OfficialAiOperations.Kind && x.Status == "completed" &&
                x.TeamBId == OfficialAiOperations.TeamId && bossSubmissionIds.Contains(x.TeamBSubmissionId) &&
                x.ResultDirectory != "")
            .OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id)
            .ToListAsync(ct);

        // Identify the earliest valid match per (TeamAId, Seed) so repeated/reused seeds can NEVER be farmed.
        var firstMatchForSeed = new Dictionary<(string TeamId, int Seed), string>();
        for (int i = matches.Count - 1; i >= 0; i--)
        {
            var m = matches[i];
            if (!teams.ContainsKey(m.TeamAId)) continue;
            if (OfficialAiOperations.IsNonLeaderboardEvent(m.EventName)) continue;
            if (resetCutoffByTeam.TryGetValue(m.TeamAId, out var cutoff) && m.CreatedUtc <= cutoff) continue;
            firstMatchForSeed.TryAdd((m.TeamAId, m.Seed), m.Id);
        }

        var recentByTeam = new Dictionary<string, List<(int NetHalf, int OwnHalf, string SubId, string MatchId)>>(StringComparer.Ordinal);
        foreach (var m in matches)
        {
            if (!teams.ContainsKey(m.TeamAId)) continue;
            if (OfficialAiOperations.IsNonLeaderboardEvent(m.EventName)) continue;
            if (resetCutoffByTeam.TryGetValue(m.TeamAId, out var cutoff) && m.CreatedUtc <= cutoff) continue;
            if (!firstMatchForSeed.TryGetValue((m.TeamAId, m.Seed), out var firstId) || firstId != m.Id) continue;
            if (recentByTeam.TryGetValue(m.TeamAId, out var bucket) && bucket.Count >= BossRollingWindow) continue;
            var score = ReadScoreCached(m.Id, m.ResultDirectory);
            if (score is null) continue;
            int net = score.OwnHalf - score.OppHalf;
            if (bucket is null)
            {
                bucket = new List<(int, int, string, string)>(BossRollingWindow);
                recentByTeam[m.TeamAId] = bucket;
            }
            bucket.Add((net, score.OwnHalf, m.TeamASubmissionId, m.Id));
        }

        var versionLabels = await MatchVersionLabels.LoadAsync(db, recentByTeam.Values.Select(x => x[0].SubId), ct);

        var sorted = recentByTeam
            .Select(kv =>
            {
                var list = kv.Value;
                int count = list.Count;
                int sumNet = list.Sum(x => x.NetHalf);
                int sumOwn = list.Sum(x => x.OwnHalf);
                int scaledNet = sumNet * (6 / count); // Exact integer comparison for count in {1, 2, 3}
                int scaledOwn = sumOwn * (6 / count);
                int avgNetHalf = (int)Math.Round(sumNet / (double)count, MidpointRounding.AwayFromZero);
                var latest = list[0];
                return new
                {
                    TeamId = kv.Key,
                    TeamName = teams[kv.Key],
                    latest.SubId,
                    VersionLabel = MatchVersionLabels.Get(versionLabels, latest.SubId),
                    latest.MatchId,
                    SumNetHalf = sumNet,
                    ScaledNet = scaledNet,
                    ScaledOwn = scaledOwn,
                    AvgNetHalf = avgNetHalf,
                    AvgNetText = FormatAvgNet(sumNet, count),
                    LatestNetHalf = latest.NetHalf,
                    SampleCount = count,
                    Prefs = prefsMap.TryGetValue(kv.Key, out var p) ? p : new TrialPrivacyPreference()
                };
            })
            .OrderByDescending(x => x.ScaledNet)
            .ThenByDescending(x => x.LatestNetHalf)
            .ThenByDescending(x => x.ScaledOwn)
            .ThenBy(x => Callsign(x.TeamId), StringComparer.Ordinal)
            .ToList();

        var publicRows = new List<object>();
        var judgeRows = new List<object>();
        BossTeamRecent? own = null;
        int publicRank = 0;

        foreach (var item in sorted)
        {
            bool listed = IsListed(item.SampleCount, item.SumNetHalf, item.Prefs);
            int? assignedRank = listed ? ++publicRank : null;
            bool isOwn = viewerTeamId != null && item.TeamId == viewerTeamId;
            string callsign = Callsign(item.TeamId);

            if (isOwn)
            {
                own = new BossTeamRecent(item.TeamId, item.TeamName, item.SubId, item.VersionLabel,
                    item.MatchId, item.SumNetHalf, item.AvgNetHalf, item.AvgNetText,
                    item.LatestNetHalf, item.SampleCount, assignedRank);
            }

            if (listed)
            {
                publicRows.Add(new
                {
                    rank = assignedRank,
                    displayName = item.Prefs.ShowTeamName ? item.TeamName : callsign,
                    isAnonymousName = !item.Prefs.ShowTeamName,
                    versionLabel = item.Prefs.ShowVersion ? item.VersionLabel : "已隐藏",
                    isVersionHidden = !item.Prefs.ShowVersion,
                    netHalfPoints = item.AvgNetHalf,
                    netScoreText = item.AvgNetText,
                    sampleCount = item.SampleCount,
                    latestNetHalfPoints = item.LatestNetHalf,
                    latestNetScoreText = FormatNet(item.LatestNetHalf),
                    isOwn,
                    isPositive = item.SumNetHalf > 0,
                    isNegativeOptIn = item.SumNetHalf < 0
                });
            }

            if (isJudge)
            {
                string visibilityTag = !listed
                    ? (item.SampleCount < BossRollingWindow
                        ? $"未满 {BossRollingWindow} 场暂不上榜（{item.SampleCount}/{BossRollingWindow}）"
                        : item.SumNetHalf < 0 ? "负分默认未上榜" : "选手隐藏不上榜")
                    : $"{(item.Prefs.ShowTeamName ? "公开队名" : "匿名代号")} · {(item.Prefs.ShowVersion ? "公开版本" : "隐藏版本")}";

                judgeRows.Add(new
                {
                    rank = assignedRank,
                    displayName = item.Prefs.ShowTeamName ? item.TeamName : callsign,
                    isAnonymousName = !item.Prefs.ShowTeamName,
                    versionLabel = item.Prefs.ShowVersion ? item.VersionLabel : "已隐藏",
                    isVersionHidden = !item.Prefs.ShowVersion,
                    netHalfPoints = item.AvgNetHalf,
                    netScoreText = item.AvgNetText,
                    sampleCount = item.SampleCount,
                    latestNetHalfPoints = item.LatestNetHalf,
                    latestNetScoreText = FormatNet(item.LatestNetHalf),
                    isOwn = false,
                    isPositive = item.SumNetHalf > 0,
                    isNegativeOptIn = item.SumNetHalf < 0 && listed,
                    listedPublicly = listed,
                    judgeTeamName = item.TeamName,
                    judgeVersionLabel = item.VersionLabel,
                    judgeMatchId = item.MatchId,
                    privacyNote = visibilityTag
                });
            }
        }

        return (publicRows, judgeRows, own, ownPrefs);
    }

    private static bool IsListed(int sampleCount, int netHalfPoints, TrialPrivacyPreference prefs) =>
        sampleCount >= BossRollingWindow && (prefs.OptInLeaderboard ?? (netHalfPoints >= 0));

    private static bool MatchesDimensionTier(Submission submission, DimensionSpec dim, TierSpec tier)
    {
        string text = $"{submission.DisplayName} {submission.Version} {submission.Note}";
        bool matchDim = submission.DisplayName.Contains(dim.Name, StringComparison.Ordinal) ||
                        text.Contains(dim.EnKey, StringComparison.OrdinalIgnoreCase) ||
                        text.Contains(dim.Code, StringComparison.OrdinalIgnoreCase);
        if (!matchDim) return false;
        return submission.DisplayName.Contains(tier.Label, StringComparison.Ordinal) ||
               submission.DisplayName.Contains(tier.RankTag, StringComparison.Ordinal) ||
               text.Contains($"T{tier.Tier}", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPoetEvoBoss(Submission submission) =>
        string.Equals(submission.DisplayName, "poeT-Evo", StringComparison.OrdinalIgnoreCase);

    private static bool IsPoetBoss(Submission submission) =>
        string.Equals(submission.DisplayName, "poeT", StringComparison.OrdinalIgnoreCase);

    private static bool IsAnyBoss(Submission submission) =>
        IsPoetEvoBoss(submission) || IsPoetBoss(submission) || IsPoemBoss(submission, requireV4: false);

    private static bool IsPoemBoss(Submission submission, bool requireV4)
    {
        bool isPoem = submission.DisplayName.Contains("poem", StringComparison.OrdinalIgnoreCase);
        if (!isPoem) return false;
        if (!requireV4) return true;
        return IsPoemMajor(submission, 4);
    }

    private static bool IsPoemMajor(Submission submission, int major)
    {
        if (!submission.DisplayName.Contains("poem", StringComparison.OrdinalIgnoreCase)) return false;
        string prefix = major.ToString(CultureInfo.InvariantCulture);
        return submission.Version.StartsWith(prefix + ".", StringComparison.Ordinal) ||
               string.Equals(submission.Version, prefix, StringComparison.Ordinal) ||
               submission.DisplayName.Contains(prefix + ".0", StringComparison.Ordinal);
    }

    private static int ClassicRank(string name)
    {
        int idx = Array.IndexOf(ClassicOrder, name);
        return idx >= 0 ? idx : int.MaxValue;
    }

    private static string FormatNet(int netHalfPoints)
    {
        decimal pts = netHalfPoints / 2m;
        string formatted = pts.ToString("0.0", CultureInfo.InvariantCulture);
        return pts > 0 ? "+" + formatted : formatted;
    }

    private static string FormatAvgNet(int sumNetHalfPoints, int count)
    {
        decimal pts = Math.Round(sumNetHalfPoints / (2m * count), 1, MidpointRounding.AwayFromZero);
        if (pts == 0m) return "0.0";
        string formatted = pts.ToString("0.0", CultureInfo.InvariantCulture);
        return pts > 0 ? "+" + formatted : formatted;
    }

    private CachedMatchScore? ReadScoreCached(string matchId, string resultDirectory)
    {
        string key = matchId + "|" + resultDirectory;
        return scoreCache.GetOrAdd(key, _ =>
        {
            try
            {
                string file = paths.File(resultDirectory, "series.result.json");
                if (!File.Exists(file)) return null;
                var raw = ContestJson.Read<TuringSignalRelay.RelaySeriesResult>(file);
                if (raw.totalScoreHalfPoints is not { Length: 2 }) return null;
                return new CachedMatchScore(raw.totalScoreHalfPoints[0], raw.totalScoreHalfPoints[1], raw.winnerTeam);
            }
            catch
            {
                return null;
            }
        });
    }

    private string Callsign(string teamId)
    {
        byte[] salt = GetOrCreateSalt();
        byte[] hash = HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes("tsr-boss-board-v1:" + teamId));
        return "RUNNER-" + Convert.ToHexString(hash.AsSpan(0, 3));
    }

    private byte[] GetOrCreateSalt()
    {
        if (cachedSalt != null) return cachedSalt;
        lock (prefLock)
        {
            if (cachedSalt != null) return cachedSalt;
            EnsurePrivacyDir();
            if (File.Exists(SaltFile))
            {
                byte[] existing = File.ReadAllBytes(SaltFile);
                if (existing.Length >= 32) return cachedSalt = existing;
            }
            byte[] created = RandomNumberGenerator.GetBytes(32);
            WriteSecureBytes(SaltFile, created);
            return cachedSalt = created;
        }
    }

    private async Task<List<EvoHallOfFameSnapshot>> BuildEvoHallOfFameAsync(
        ContestDb db,
        List<Submission> allOfficialSubs,
        Submission? activeEvo,
        CancellationToken ct)
    {
        var evoChain = allOfficialSubs
            .Where(s => IsPoetEvoBoss(s) && s.Status == "ready" && s.ArchivedUtc == null)
            .OrderBy(s => s.CreatedUtc).ThenBy(s => s.Id)
            .ToList();
        if (evoChain.Count <= 1) return [];

        var cached = LoadEvoHofCache();
        bool cacheDirty = false;
        var rawSnapshots = new List<EvoHallOfFameScoreCache>();
        var nowUtc = DateTime.UtcNow;

        var activeTeams = await db.Teams.AsNoTracking()
            .Where(x => !x.Disqualified && x.Id != OfficialAiOperations.TeamId)
            .ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        for (int idx = 0; idx < evoChain.Count; idx++)
        {
            var sub = evoChain[idx];
            if (activeEvo != null && sub.Id == activeEvo.Id) continue;
            DateTime retiredUtc = idx + 1 < evoChain.Count ? evoChain[idx + 1].CreatedUtc : nowUtc;
            if (cached.TryGetValue(sub.Id, out var existing))
            {
                rawSnapshots.Add(existing);
                continue;
            }
            var snap = await ComputeEvoGenerationScoresAsync(db, sub, retiredUtc, activeTeams, ct);
            rawSnapshots.Add(snap);
            if ((nowUtc - retiredUtc).TotalMinutes >= 10)
            {
                cached[sub.Id] = snap;
                cacheDirty = true;
            }
        }
        if (cacheDirty) SaveEvoHofCache(cached);

        // Privacy-by-Design: dynamically apply each team's LATEST privacy preferences at render time!
        var prefsMap = LoadAllPreferences();
        var result = new List<EvoHallOfFameSnapshot>(rawSnapshots.Count);
        foreach (var raw in rawSnapshots)
        {
            var visibleCleared = raw.ClearedRows
                .Where(r => activeTeams.ContainsKey(r.TeamId))
                .Select(r => new
                {
                    Row = r,
                    TeamName = activeTeams[r.TeamId],
                    Prefs = prefsMap.TryGetValue(r.TeamId, out var p) ? p : new TrialPrivacyPreference()
                })
                .Where(x => x.Prefs.OptInLeaderboard ?? true)
                .OrderByDescending(x => x.Row.SumNetHalf)
                .ThenBy(x => Callsign(x.Row.TeamId), StringComparer.Ordinal)
                .ToList();

            var top3 = visibleCleared.Take(3).Select((x, idx) => new EvoHallOfFameWinner(
                Rank: idx + 1,
                DisplayName: x.Prefs.ShowTeamName ? x.TeamName : Callsign(x.Row.TeamId),
                IsAnonymousName: !x.Prefs.ShowTeamName,
                VersionLabel: x.Prefs.ShowVersion ? x.Row.VersionLabel : "已隐藏",
                NetScoreText: FormatAvgNet(x.Row.SumNetHalf, x.Row.SampleCount),
                SampleCount: x.Row.SampleCount)).ToList();

            result.Add(new EvoHallOfFameSnapshot(
                raw.SubmissionId, raw.Version, raw.ReleasedUtc, raw.RetiredUtc, visibleCleared.Count, top3));
        }

        result.Reverse();
        return result;
    }

    private async Task<EvoHallOfFameScoreCache> ComputeEvoGenerationScoresAsync(
        ContestDb db,
        Submission evoSub,
        DateTime retiredUtc,
        Dictionary<string, string> activeTeams,
        CancellationToken ct)
    {
        var matches = await db.Matches.AsNoTracking()
            .Where(x => x.Kind == OfficialAiOperations.Kind && x.Status == "completed" &&
                x.TeamBId == OfficialAiOperations.TeamId && x.TeamBSubmissionId == evoSub.Id &&
                x.ResultDirectory != "")
            .OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id)
            .ToListAsync(ct);

        var firstForSeed = new Dictionary<(string TeamId, int Seed), string>();
        for (int i = matches.Count - 1; i >= 0; i--)
        {
            var m = matches[i];
            if (!activeTeams.ContainsKey(m.TeamAId)) continue;
            if (OfficialAiOperations.IsNonLeaderboardEvent(m.EventName)) continue;
            firstForSeed.TryAdd((m.TeamAId, m.Seed), m.Id);
        }

        var recent = new Dictionary<string, List<(int NetHalf, string SubId)>>(StringComparer.Ordinal);
        foreach (var m in matches)
        {
            if (!activeTeams.ContainsKey(m.TeamAId)) continue;
            if (OfficialAiOperations.IsNonLeaderboardEvent(m.EventName)) continue;
            if (!firstForSeed.TryGetValue((m.TeamAId, m.Seed), out var fid) || fid != m.Id) continue;
            if (recent.TryGetValue(m.TeamAId, out var bucket) && bucket.Count >= BossRollingWindow) continue;
            var sc = ReadScoreCached(m.Id, m.ResultDirectory);
            if (sc is null) continue;
            if (bucket is null)
            {
                bucket = new List<(int, string)>(BossRollingWindow);
                recent[m.TeamAId] = bucket;
            }
            bucket.Add((sc.OwnHalf - sc.OppHalf, m.TeamASubmissionId));
        }

        var clearedRaw = recent
            .Where(kv => kv.Value.Count >= BossRollingWindow && kv.Value.Sum(x => x.NetHalf) > 0)
            .Select(kv => new
            {
                TeamId = kv.Key,
                SubId = kv.Value[0].SubId,
                Count = kv.Value.Count,
                SumNet = kv.Value.Sum(x => x.NetHalf)
            })
            .OrderByDescending(x => x.SumNet)
            .ThenBy(x => Callsign(x.TeamId), StringComparer.Ordinal)
            .ToList();

        var verLabels = await MatchVersionLabels.LoadAsync(db, clearedRaw.Select(x => x.SubId), ct);
        var rows = clearedRaw.Select(x => new EvoHallOfFameScoreRow(
            TeamId: x.TeamId,
            SubmissionId: x.SubId,
            VersionLabel: MatchVersionLabels.Get(verLabels, x.SubId),
            SumNetHalf: x.SumNet,
            SampleCount: x.Count)).ToList();

        return new EvoHallOfFameScoreCache(evoSub.Id, evoSub.Version, evoSub.CreatedUtc, retiredUtc, rows);
    }

    private async Task<object[]> LoadRecentEvoHuntsAsync(ContestDb db, string? viewerTeamId, bool isJudge, CancellationToken ct)
    {
        if (!isJudge && string.IsNullOrEmpty(viewerTeamId)) return [];
        var q = db.Matches.AsNoTracking()
            .Where(m => m.Kind == OfficialAiOperations.Kind && m.EventName == OfficialAiOperations.EvoHuntEvent);
        if (!isJudge)
            q = q.Where(m => m.TeamAId == viewerTeamId &&
                             m.Status != "failed" && m.Status != "cancelled" && m.Status != "disqualified");
        var list = await q.OrderByDescending(m => m.CreatedUtc).Take(isJudge ? 8 : 5).ToListAsync(ct);
        if (list.Count == 0) return [];

        var labels = await MatchVersionLabels.LoadAsync(db, list.SelectMany(m => new[] { m.TeamASubmissionId, m.TeamBSubmissionId }), ct);
        var teamIds = list.Select(m => m.TeamAId).Distinct().ToArray();
        var teams = await db.Teams.AsNoTracking().Where(t => teamIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, ct);

        return list.Select(m =>
        {
            var sc = m.Status == "completed" && m.ResultDirectory != "" ? ReadScoreCached(m.Id, m.ResultDirectory) : null;
            int? netHalf = sc != null ? sc.OwnHalf - sc.OppHalf : null;
            return (object)new
            {
                matchId = m.Id,
                status = m.Status,
                teamName = isJudge ? teams.GetValueOrDefault(m.TeamAId, "") : null,
                ownVersionLabel = MatchVersionLabels.Get(labels, m.TeamASubmissionId),
                bossVersionLabel = MatchVersionLabels.Get(labels, m.TeamBSubmissionId),
                netHalfPoints = netHalf,
                netScoreText = netHalf.HasValue ? FormatNet(netHalf.Value) : null,
                createdUtc = DateTime.SpecifyKind(m.CreatedUtc, DateTimeKind.Utc)
            };
        }).ToArray();
    }

    private EvoCutoverBanner? LoadActiveEvoCutover()
    {
        lock (prefLock)
        {
            try
            {
                if (!File.Exists(EvoCutoverFile)) return null;
                var b = JsonSerializer.Deserialize<EvoCutoverBanner>(
                    File.ReadAllText(EvoCutoverFile, Encoding.UTF8),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (b == null || b.ScheduledCutoverUtc <= DateTime.UtcNow) return null;
                return b;
            }
            catch { return null; }
        }
    }

    private Dictionary<string, EvoHallOfFameScoreCache> LoadEvoHofCache()
    {
        lock (prefLock)
        {
            try
            {
                if (!File.Exists(EvoHofFile)) return new Dictionary<string, EvoHallOfFameScoreCache>(StringComparer.Ordinal);
                return JsonSerializer.Deserialize<Dictionary<string, EvoHallOfFameScoreCache>>(
                    File.ReadAllText(EvoHofFile, Encoding.UTF8),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                    ?? new Dictionary<string, EvoHallOfFameScoreCache>(StringComparer.Ordinal);
            }
            catch { return new Dictionary<string, EvoHallOfFameScoreCache>(StringComparer.Ordinal); }
        }
    }

    private void SaveEvoHofCache(Dictionary<string, EvoHallOfFameScoreCache> cache)
    {
        lock (prefLock)
        {
            try
            {
                EnsurePrivacyDir();
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(cache, new JsonSerializerOptions { WriteIndented = true });
                WriteSecureBytes(EvoHofFile, payload);
            }
            catch { }
        }
    }

    private List<BossBoardResetRecord> LoadBoardResets()
    {
        lock (prefLock)
        {
            try
            {
                if (!File.Exists(ResetsFile)) return [];
                string text = File.ReadAllText(ResetsFile, Encoding.UTF8);
                return JsonSerializer.Deserialize<List<BossBoardResetRecord>>(text,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
            }
            catch
            {
                return [];
            }
        }
    }

    private Dictionary<string, TrialPrivacyPreference> LoadAllPreferences()
    {
        lock (prefLock)
        {
            try
            {
                if (!File.Exists(PrefsFile)) return new Dictionary<string, TrialPrivacyPreference>(StringComparer.Ordinal);
                string text = File.ReadAllText(PrefsFile, Encoding.UTF8);
                return JsonSerializer.Deserialize<Dictionary<string, TrialPrivacyPreference>>(text)
                    ?? new Dictionary<string, TrialPrivacyPreference>(StringComparer.Ordinal);
            }
            catch
            {
                return new Dictionary<string, TrialPrivacyPreference>(StringComparer.Ordinal);
            }
        }
    }

    private void SavePreference(string teamId, TrialPrivacyPreference pref)
    {
        lock (prefLock)
        {
            EnsurePrivacyDir();
            var map = LoadAllPreferences();
            map[teamId] = pref;
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(map, new JsonSerializerOptions { WriteIndented = true });
            WriteSecureBytes(PrefsFile, payload);
        }
    }

    private void EnsurePrivacyDir()
    {
        Directory.CreateDirectory(PrivacyDir);
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(PrivacyDir,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute);
    }

    private static void WriteSecureBytes(string path, byte[] data)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, data);
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temp, path, true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
