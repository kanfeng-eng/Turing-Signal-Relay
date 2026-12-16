using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform.Features;

public sealed record OfficialBotEntry(
    string BotKey,
    string Role,          // "examiner" | "boss"
    int Dimension,        // 1..6 for examiner, 0 for boss
    int Tier,             // 1..3 for examiner, 0 for boss
    string DimensionCode, // "DIM.01".."DIM.06" | "BOSS"
    string DimensionName,
    string Slug,
    string TierName,
    string TargetBand,
    string Summary,
    string? TeamId,
    string? SubmissionId,
    int DefaultSeed);

public sealed record OfficialBotManifest(
    string SeasonId,
    string SeasonTitle,
    string ReservedOfficialTeamId,
    List<OfficialBotEntry> Bots);

public sealed record TrialCellView(
    OfficialBotEntry Bot,
    bool Provisioned,
    bool ClearedByViewer,
    decimal? ViewerBestMargin,
    string? ViewerLastMatchId,
    int TotalChallengerTeams,
    int ClearedTeams);

public sealed record TrialDimensionRow(
    int Dimension,
    string Code,
    string Name,
    string Slug,
    string Description,
    IReadOnlyList<TrialCellView> Tiers);

/// <summary>
/// Strictly sanitized public DTO for the Anonymous Benchmark Breakers board.
/// Contains ZERO TeamId, TeamName, SubmissionId, or MatchId of other teams (F12-safe).
/// </summary>
public sealed record AnonymousBreakerDto(
    int Rank,
    string Callsign,
    bool IsSelf,
    decimal BestMargin,
    decimal BestChallengerScore,
    decimal BestBossScore,
    int ClearedMatrixCells,
    int TotalMatrixCells,
    string SeasonId,
    DateTime CompletedUtc);

/// <summary>
/// Judge-only DTO retaining real team identity and one-click source/replay download links.
/// </summary>
public sealed record JudgeBreakerDto(
    int Rank,
    string Callsign,
    string TeamId,
    string TeamName,
    string SubmissionId,
    string MatchId,
    decimal BestMargin,
    decimal BestChallengerScore,
    decimal BestBossScore,
    int ClearedMatrixCells,
    DateTime CompletedUtc,
    string SourceDownloadUrl,
    string ResultDownloadUrl,
    string Replay1DownloadUrl,
    string Replay2DownloadUrl);

public sealed record SeasonArchiveSummary(
    string FileName,
    string SeasonId,
    string SeasonTitle,
    string BossKey,
    int BreakerCount,
    DateTime ArchivedUtc);

public sealed record TrialOverviewView(
    string SeasonId,
    string SeasonTitle,
    TrialCellView Boss,
    IReadOnlyList<TrialDimensionRow> Dimensions,
    IReadOnlyList<AnonymousBreakerDto> AnonymousBreakers,
    IReadOnlyList<SeasonArchiveSummary> ArchivedSeasons,
    int ViewerClearedCells,
    bool ViewerHasReadySubmission);

/// <summary>
/// Official 6-dimension x 3-tier Trial Matrix + Season Boss + Anonymous Benchmark Breakers board.
/// Reads manifest from Data/official-bots/bot-manifest.json (with safe built-in canonical fallback),
/// scores completed matches from ContestDb + series.result.json, strips all opponent PII in public DTOs,
/// and provides Judge real-team download views & season snapshot archiving.
/// </summary>
public sealed class OfficialTrialService(ContestDb db, ContestOperations operations, ContestPaths paths)
{
    public const string DefaultOfficialTeamId = "0000000000000000000000000000a1ff";
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };
    private static readonly SemaphoreSlim SaltGate = new(1, 1);

    private string DataManifestPath => paths.File("official-bots", "bot-manifest.json");
    private string RepoManifestPath => Path.Combine(paths.Repository, "fixtures", "official-bots", "bot-manifest.json");
    private string SeasonsDir => paths.File("trials-seasons");

    public OfficialBotManifest LoadManifest()
    {
        foreach (string candidate in new[] { DataManifestPath, RepoManifestPath })
        {
            if (File.Exists(candidate))
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<OfficialBotManifest>(File.ReadAllText(candidate), JsonOpts);
                    if (parsed != null && parsed.Bots is { Count: > 0 }) return parsed;
                }
                catch (JsonException) { }
            }
        }
        return BuildCanonicalFallbackManifest();
    }

    public bool IsOfficialTeam(string teamId, string? submissionId = null)
    {
        var manifest = LoadManifest();
        if (string.Equals(teamId, manifest.ReservedOfficialTeamId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(teamId, DefaultOfficialTeamId, StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var bot in manifest.Bots)
        {
            if (!string.IsNullOrWhiteSpace(bot.TeamId) && string.Equals(bot.TeamId, teamId, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrWhiteSpace(submissionId) && !string.IsNullOrWhiteSpace(bot.SubmissionId) &&
                string.Equals(bot.SubmissionId, submissionId, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public async Task<TrialOverviewView> GetOverviewAsync(string? viewerTeamId, CancellationToken ct = default)
    {
        var (overview, _) = await BuildInternalAsync(viewerTeamId, includeJudgeRows: false, ct);
        return overview;
    }

    public async Task<(TrialOverviewView Overview, IReadOnlyList<JudgeBreakerDto> JudgeBreakers)> GetJudgeOverviewAsync(
        string? viewerTeamId, CancellationToken ct = default)
    {
        return await BuildInternalAsync(viewerTeamId, includeJudgeRows: true, ct);
    }

    public async Task<ContestMatch> ChallengeBotAsync(string botKey, string viewerTeamId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(viewerTeamId))
            throw new ArgumentException("请使用参赛队伍账号发起官方试炼挑战。");

        var manifest = LoadManifest();
        var bot = manifest.Bots.FirstOrDefault(x => string.Equals(x.BotKey, botKey, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException("未找到指定的官方基准体。");

        if (string.IsNullOrWhiteSpace(bot.SubmissionId))
            throw new ArgumentException($"官方基准体「{bot.DimensionName} · {bot.TierName}」尚未在当前环境完成部署。");

        var botSub = await db.Submissions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == bot.SubmissionId && x.Status == "ready", ct)
            ?? throw new ArgumentException("该官方基准体当前未处于可评测状态。");

        var ownLatest = await db.Submissions.AsNoTracking()
            .Where(x => x.TeamId == viewerTeamId && x.Status == "ready")
            .OrderByDescending(x => x.CreatedUtc)
            .FirstOrDefaultAsync(ct)
            ?? throw new ArgumentException("本队暂无已通过编译的可用版本，请先上传 ai.cpp。");

        int activeCount = await db.Matches.CountAsync(
            x => (x.TeamAId == viewerTeamId || x.TeamBId == viewerTeamId) && (x.Status == "queued" || x.Status == "running"),
            ct);
        if (activeCount >= 2)
            throw new ArgumentException("本队当前已有 2 场正在排队或评测中的对局，请稍候再发起新试炼。");

        int seed = bot.DefaultSeed > 0 ? bot.DefaultSeed : RandomNumberGenerator.GetInt32(100_000, int.MaxValue);
        return await operations.CreateMatchAsync(ownLatest.Id, botSub.Id, seed, Guid.NewGuid().ToString("N"), ct);
    }

    public async Task<SeasonArchiveSummary> ArchiveSeasonSnapshotAsync(string? customLabel, string judgeUserId, CancellationToken ct = default)
    {
        var (overview, judgeRows) = await BuildInternalAsync(null, includeJudgeRows: true, ct);
        Directory.CreateDirectory(SeasonsDir);
        string label = string.IsNullOrWhiteSpace(customLabel) ? overview.SeasonId : customLabel.Trim();
        string safe = new string(label.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '-').ToArray()).Trim('-');
        if (safe.Length == 0) safe = "season";
        DateTime now = DateTime.UtcNow;
        string fileName = $"{safe}-{now:yyyyMMddHHmmss}.json";
        string fullPath = Path.Combine(SeasonsDir, fileName);

        var snapshot = new
        {
            seasonId = label,
            seasonTitle = overview.SeasonTitle,
            bossKey = overview.Boss.Bot.BotKey,
            archivedByJudgeId = judgeUserId,
            archivedUtc = now,
            anonymousBreakers = overview.AnonymousBreakers,
            judgeBreakers = judgeRows
        };
        ContestJson.Write(fullPath, snapshot);
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(fullPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        return new SeasonArchiveSummary(fileName, label, overview.SeasonTitle, overview.Boss.Bot.BotKey, judgeRows.Count, now);
    }

    private async Task<(TrialOverviewView Overview, IReadOnlyList<JudgeBreakerDto> JudgeBreakers)> BuildInternalAsync(
        string? viewerTeamId,
        bool includeJudgeRows,
        CancellationToken ct)
    {
        var manifest = LoadManifest();
        var botBySubId = new Dictionary<string, OfficialBotEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in manifest.Bots)
        {
            if (!string.IsNullOrWhiteSpace(b.SubmissionId))
                botBySubId[b.SubmissionId] = b;
        }

        var readySubIds = botBySubId.Count > 0
            ? (await db.Submissions.AsNoTracking()
                .Where(x => botBySubId.Keys.Contains(x.Id) && x.Status == "ready")
                .Select(x => x.Id)
                .ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool viewerHasReady = !string.IsNullOrWhiteSpace(viewerTeamId) &&
            await db.Submissions.AsNoTracking().AnyAsync(x => x.TeamId == viewerTeamId && x.Status == "ready", ct);

        // Fetch completed matches involving any provisioned official bot submission.
        var matches = readySubIds.Count > 0
            ? await db.Matches.AsNoTracking()
                .Where(x => x.Status == "completed" &&
                    (readySubIds.Contains(x.TeamASubmissionId) || readySubIds.Contains(x.TeamBSubmissionId)))
                .OrderByDescending(x => x.CreatedUtc)
                .ToListAsync(ct)
            : new List<ContestMatch>();

        var cellStats = new Dictionary<string, CellAccumulator>(StringComparer.OrdinalIgnoreCase);
        var clearedCellsByTeam = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var bestBossByTeam = new Dictionary<string, BossWinRecord>(StringComparer.Ordinal);

        var bossEntry = manifest.Bots.FirstOrDefault(x => x.Role == "boss") ?? BuildCanonicalFallbackManifest().Bots[0];

        foreach (var m in matches)
        {
            bool botIsA = botBySubId.TryGetValue(m.TeamASubmissionId, out var botA);
            bool botIsB = botBySubId.TryGetValue(m.TeamBSubmissionId, out var botB);
            if (botIsA == botIsB) continue; // skip non-bot or bot-vs-bot matches

            var bot = botIsA ? botA! : botB!;
            string challengerTeamId = botIsA ? m.TeamBId : m.TeamAId;
            string challengerSubId = botIsA ? m.TeamBSubmissionId : m.TeamASubmissionId;
            int challengerIndex = botIsA ? 1 : 0;
            int botIndex = 1 - challengerIndex;

            if (IsOfficialTeam(challengerTeamId, challengerSubId)) continue;

            string resultPath = paths.File(m.ResultDirectory, "series.result.json");
            if (string.IsNullOrWhiteSpace(m.ResultDirectory) || !File.Exists(resultPath)) continue;

            TuringSignalRelay.RelaySeriesResult series;
            try { series = ContestJson.Read<TuringSignalRelay.RelaySeriesResult>(resultPath); }
            catch { continue; }

            decimal usScore = series.totalScoreHalfPoints[challengerIndex] / 2m;
            decimal oppScore = series.totalScoreHalfPoints[botIndex] / 2m;
            decimal margin = usScore - oppScore;
            bool won = series.winnerTeam == challengerIndex;

            if (!cellStats.TryGetValue(bot.BotKey, out var acc))
            {
                acc = new CellAccumulator();
                cellStats[bot.BotKey] = acc;
            }
            acc.ChallengerTeams.Add(challengerTeamId);
            if (won) acc.ClearedTeams.Add(challengerTeamId);

            if (viewerTeamId != null && challengerTeamId == viewerTeamId)
            {
                if (acc.ViewerLastMatchId == null) acc.ViewerLastMatchId = m.Id;
                if (acc.ViewerBestMargin == null || margin > acc.ViewerBestMargin) acc.ViewerBestMargin = margin;
                if (won) acc.ViewerCleared = true;
            }

            if (won && bot.Role == "examiner")
            {
                if (!clearedCellsByTeam.TryGetValue(challengerTeamId, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    clearedCellsByTeam[challengerTeamId] = set;
                }
                set.Add(bot.BotKey);
            }

            if (won && bot.BotKey == bossEntry.BotKey)
            {
                if (!bestBossByTeam.TryGetValue(challengerTeamId, out var cur) ||
                    margin > cur.Margin ||
                    (margin == cur.Margin && usScore > cur.UsScore))
                {
                    bestBossByTeam[challengerTeamId] = new BossWinRecord(
                        challengerTeamId, challengerSubId, m.Id, margin, usScore, oppScore, m.CreatedUtc);
                }
            }
        }

        // Build Boss & 6x3 Matrix views
        var bossCell = ToCellView(bossEntry, readySubIds, cellStats);
        int examinerTotal = manifest.Bots.Count(x => x.Role == "examiner");
        var dimGroups = manifest.Bots
            .Where(x => x.Role == "examiner")
            .GroupBy(x => x.Dimension)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var ordered = g.OrderBy(x => x.Tier).ToList();
                var first = ordered[0];
                return new TrialDimensionRow(
                    Dimension: g.Key,
                    Code: first.DimensionCode,
                    Name: first.DimensionName,
                    Slug: first.Slug,
                    Description: DimensionDescription(g.Key),
                    Tiers: ordered.Select(b => ToCellView(b, readySubIds, cellStats)).ToList());
            })
            .ToList();

        // Build strictly sanitized Anonymous Breakers board (plus Judge board only when authorized)
        var sortedWins = bestBossByTeam.Values
            .OrderByDescending(x => x.Margin)
            .ThenByDescending(x => x.UsScore)
            .ThenBy(x => x.CompletedUtc)
            .ToList();

        byte[] salt = await GetOrCreateSeasonSaltAsync(ct);
        var teamNames = includeJudgeRows && sortedWins.Count > 0
            ? await db.Teams.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct)
            : new Dictionary<string, string>();

        var anonRows = new List<AnonymousBreakerDto>(sortedWins.Count);
        var judgeRows = new List<JudgeBreakerDto>(includeJudgeRows ? sortedWins.Count : 0);

        for (int idx = 0; idx < sortedWins.Count; idx++)
        {
            var w = sortedWins[idx];
            string callsign = ComputeAnonymousCallsign(salt, manifest.SeasonId, w.TeamId);
            int cleared = clearedCellsByTeam.TryGetValue(w.TeamId, out var cset) ? cset.Count : 0;
            bool isSelf = viewerTeamId != null && w.TeamId == viewerTeamId;

            anonRows.Add(new AnonymousBreakerDto(
                Rank: idx + 1,
                Callsign: callsign,
                IsSelf: isSelf,
                BestMargin: w.Margin,
                BestChallengerScore: w.UsScore,
                BestBossScore: w.BossScore,
                ClearedMatrixCells: cleared,
                TotalMatrixCells: examinerTotal,
                SeasonId: manifest.SeasonId,
                CompletedUtc: w.CompletedUtc));

            if (includeJudgeRows)
            {
                string tname = teamNames.TryGetValue(w.TeamId, out var n) ? n : w.TeamId;
                judgeRows.Add(new JudgeBreakerDto(
                    Rank: idx + 1,
                    Callsign: callsign,
                    TeamId: w.TeamId,
                    TeamName: tname,
                    SubmissionId: w.SubmissionId,
                    MatchId: w.MatchId,
                    BestMargin: w.Margin,
                    BestChallengerScore: w.UsScore,
                    BestBossScore: w.BossScore,
                    ClearedMatrixCells: cleared,
                    CompletedUtc: w.CompletedUtc,
                    SourceDownloadUrl: $"/api/submissions/{w.SubmissionId}/source",
                    ResultDownloadUrl: $"/api/matches/{w.MatchId}/artifacts/result",
                    Replay1DownloadUrl: $"/api/matches/{w.MatchId}/artifacts/replay-1",
                    Replay2DownloadUrl: $"/api/matches/{w.MatchId}/artifacts/replay-2"));
            }
        }

        int viewerCleared = viewerTeamId != null && clearedCellsByTeam.TryGetValue(viewerTeamId, out var vc) ? vc.Count : 0;
        var overview = new TrialOverviewView(
            SeasonId: manifest.SeasonId,
            SeasonTitle: manifest.SeasonTitle,
            Boss: bossCell,
            Dimensions: dimGroups,
            AnonymousBreakers: anonRows,
            ArchivedSeasons: ListArchivedSeasons(),
            ViewerClearedCells: viewerCleared,
            ViewerHasReadySubmission: viewerHasReady);

        return (overview, judgeRows);
    }

    private static TrialCellView ToCellView(
        OfficialBotEntry bot,
        HashSet<string> readySubIds,
        Dictionary<string, CellAccumulator> stats)
    {
        bool provisioned = !string.IsNullOrWhiteSpace(bot.SubmissionId) && readySubIds.Contains(bot.SubmissionId);
        stats.TryGetValue(bot.BotKey, out var acc);
        return new TrialCellView(
            Bot: bot,
            Provisioned: provisioned,
            ClearedByViewer: acc?.ViewerCleared == true,
            ViewerBestMargin: acc?.ViewerBestMargin,
            ViewerLastMatchId: acc?.ViewerLastMatchId,
            TotalChallengerTeams: acc?.ChallengerTeams.Count ?? 0,
            ClearedTeams: acc?.ClearedTeams.Count ?? 0);
    }

    private IReadOnlyList<SeasonArchiveSummary> ListArchivedSeasons()
    {
        if (!Directory.Exists(SeasonsDir)) return [];
        var list = new List<SeasonArchiveSummary>();
        foreach (string file in Directory.EnumerateFiles(SeasonsDir, "*.json").OrderByDescending(x => x))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;
                string sid = root.TryGetProperty("seasonId", out var p1) ? (p1.GetString() ?? "") : Path.GetFileNameWithoutExtension(file);
                string title = root.TryGetProperty("seasonTitle", out var p2) ? (p2.GetString() ?? sid) : sid;
                string boss = root.TryGetProperty("bossKey", out var p3) ? (p3.GetString() ?? "") : "";
                int cnt = root.TryGetProperty("anonymousBreakers", out var p4) && p4.ValueKind == JsonValueKind.Array ? p4.GetArrayLength() : 0;
                DateTime utc = root.TryGetProperty("archivedUtc", out var p5) && p5.TryGetDateTime(out var dt) ? dt : File.GetLastWriteTimeUtc(file);
                list.Add(new SeasonArchiveSummary(Path.GetFileName(file), sid, title, boss, cnt, utc));
            }
            catch { }
        }
        return list;
    }

    private async Task<byte[]> GetOrCreateSeasonSaltAsync(CancellationToken ct)
    {
        string saltPath = Path.Combine(SeasonsDir, "anon-salt.key");
        if (File.Exists(saltPath)) return await File.ReadAllBytesAsync(saltPath, ct);

        await SaltGate.WaitAsync(ct);
        try
        {
            if (File.Exists(saltPath)) return await File.ReadAllBytesAsync(saltPath, ct);
            Directory.CreateDirectory(SeasonsDir);
            byte[] salt = RandomNumberGenerator.GetBytes(32);
            await using (var fs = new FileStream(saltPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (OperatingSystem.IsLinux())
                    File.SetUnixFileMode(saltPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                await fs.WriteAsync(salt, ct);
            }
            return salt;
        }
        finally { SaltGate.Release(); }
    }

    private static string ComputeAnonymousCallsign(byte[] salt, string seasonId, string teamId)
    {
        using var hmac = new HMACSHA256(salt);
        byte[] digest = hmac.ComputeHash(Encoding.UTF8.GetBytes($"{seasonId}:{teamId}"));
        return "RUNNER-" + Convert.ToHexString(digest, 0, 3);
    }

    private static string DimensionDescription(int dim) => dim switch
    {
        1 => "检验正面波次准时落位、中路抢点与僵局破防能力。",
        2 => "检验多桥快运、邮差路径优化与高密度经济上限。",
        3 => "检验遭遇中继压制与终盘 8962 断网时的双链韧性。",
        4 => "检验雷暴前窗口突围、中继占位与密信狙击抗压。",
        5 => "检验非对称双翼兵力分配、跨翼支援与假动作反读。",
        6 => "检验平分加赛 relay-duel-v2 下的直连防守与齐射对决。",
        _ => ""
    };

    public static OfficialBotManifest BuildCanonicalFallbackManifest() => new(
        SeasonId: "season-2-poem-4.0.0",
        SeasonTitle: "第二赛季 · poem-4.0.0 基准试炼",
        ReservedOfficialTeamId: DefaultOfficialTeamId,
        Bots:
        [
            new("boss-poem-4.0.0", "boss", 0, 0, "BOSS", "赛季总关主 · poem-4.0.0", "poem-4.0.0", "赛季 Boss", "全池 Top 92%",
                "均衡无偏科官方基模（支持自由挑战，正面击败即记入匿名破关榜）。", DefaultOfficialTeamId, null, 1000000007),

            new("ex-d1-t1-vanguard", "examiner", 1, 1, "DIM.01", "破阵 · 正面攻坚", "vanguard", "一阶 · 砥砺", "~30%", "4 单位常规抢点", DefaultOfficialTeamId, null, 1000000007),
            new("ex-d1-t2-vanguard", "examiner", 1, 2, "DIM.01", "破阵 · 正面攻坚", "vanguard", "二阶 · 精锐", "~65%", "6 单位准时波次压进", DefaultOfficialTeamId, null, 1000000007),
            new("ex-d1-t3-vanguard", "examiner", 1, 3, "DIM.01", "破阵 · 正面攻坚", "vanguard", "三阶 · 宗师", "~90%", "7 单位极速满压 + 1800 破僵", DefaultOfficialTeamId, null, 1000000007),

            new("ex-d2-t1-relay", "examiner", 2, 1, "DIM.02", "星驿 · 极速信网", "relay", "一阶 · 砥砺", "~30%", "单桥基础邮差", DefaultOfficialTeamId, null, 1000000007),
            new("ex-d2-t2-relay", "examiner", 2, 2, "DIM.02", "星驿 · 极速信网", "relay", "二阶 · 精锐", "~65%", "双桥 + 密信 + 单通信员运营", DefaultOfficialTeamId, null, 1000000007),
            new("ex-d2-t3-relay", "examiner", 2, 3, "DIM.02", "星驿 · 极速信网", "relay", "三阶 · 宗师", "~90%", "三桥 + 瞬达中继 + 双通信员扫信", DefaultOfficialTeamId, null, 1000000007),

            new("ex-d3-t1-backbone", "examiner", 3, 1, "DIM.03", "铁脊 · 断链抗压", "backbone", "一阶 · 砥砺", "~30%", "单通信员浅层骚扰", DefaultOfficialTeamId, null, 1000000007),
            new("ex-d3-t2-backbone", "examiner", 3, 2, "DIM.03", "铁脊 · 断链抗压", "backbone", "二阶 · 精锐", "~65%", "波次切链 + k=2 + 8962 断网", DefaultOfficialTeamId, null, 1000000007),
            new("ex-d3-t3-backbone", "examiner", 3, 3, "DIM.03", "铁脊 · 断链抗压", "backbone", "三阶 · 宗师", "~90%", "精准波次切链 + 双链堡垒 + 8962", DefaultOfficialTeamId, null, 1000000007),

            new("ex-d4-t1-tempest", "examiner", 4, 1, "DIM.04", "逆风 · 雷暴突围", "tempest", "一阶 · 砥砺", "~30%", "常规抗风暴布链", DefaultOfficialTeamId, null, 1000000007),
            new("ex-d4-t2-tempest", "examiner", 4, 2, "DIM.04", "逆风 · 雷暴突围", "tempest", "二阶 · 精锐", "~65%", "3600 风暴前窗口压制 + 密信狙击", DefaultOfficialTeamId, null, 1000000007),
            new("ex-d4-t3-tempest", "examiner", 4, 3, "DIM.04", "逆风 · 雷暴突围", "tempest", "三阶 · 宗师", "~90%", "中继占位压制 + 风暴前割链", DefaultOfficialTeamId, null, 1000000007),

            new("ex-d5-t1-gambit", "examiner", 5, 1, "DIM.05", "奇正 · 双翼博弈", "gambit", "一阶 · 砥砺", "~30%", "静态 4+2 偏翼", DefaultOfficialTeamId, null, 1000000007),
            new("ex-d5-t2-gambit", "examiner", 5, 2, "DIM.05", "奇正 · 双翼博弈", "gambit", "二阶 · 精锐", "~65%", "6+0 游击 + 公路转翼", DefaultOfficialTeamId, null, 1000000007),
            new("ex-d5-t3-gambit", "examiner", 5, 3, "DIM.05", "奇正 · 双翼博弈", "gambit", "三阶 · 宗师", "~90%", "非对称 Blotto + 重兵翼反读破僵", DefaultOfficialTeamId, null, 1000000007),

            new("ex-d6-t1-duelist", "examiner", 6, 1, "DIM.06", "孤锋 · 决战单挑", "duelist", "一阶 · 砥砺", "~30%", "单链基础决战", DefaultOfficialTeamId, null, 1000000007),
            new("ex-d6-t2-duelist", "examiner", 6, 2, "DIM.06", "孤锋 · 决战单挑", "duelist", "二阶 · 精锐", "~65%", "k=2 双中继决战", DefaultOfficialTeamId, null, 1000000007),
            new("ex-d6-t3-duelist", "examiner", 6, 3, "DIM.06", "孤锋 · 决战单挑", "duelist", "三阶 · 宗师", "~90%", "7 路独立直连防守 + 同步齐射", DefaultOfficialTeamId, null, 1000000007),
        ]);

    private sealed class CellAccumulator
    {
        public HashSet<string> ChallengerTeams { get; } = new(StringComparer.Ordinal);
        public HashSet<string> ClearedTeams { get; } = new(StringComparer.Ordinal);
        public bool ViewerCleared { get; set; }
        public decimal? ViewerBestMargin { get; set; }
        public string? ViewerLastMatchId { get; set; }
    }

    private sealed record BossWinRecord(
        string TeamId,
        string SubmissionId,
        string MatchId,
        decimal Margin,
        decimal UsScore,
        decimal BossScore,
        DateTime CompletedUtc);
}
