using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Contest;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class PreliminaryApi
{
    private sealed record CachedGameScore(
        int Game,
        int RedSeat,
        int BlueSeat,
        string RedTeamSeat,
        string BlueTeamSeat,
        int? RedScoreHalfPoints,
        int? BlueScoreHalfPoints,
        int? TeamAScoreHalfPoints,
        int? TeamBScoreHalfPoints,
        bool Forfeit,
        int? FaultSide,
        int? WinnerSide);

    private sealed record CachedOfficialBo2(
        string Status,
        string Decision,
        int? WinnerTeam,
        int TotalAHalfPoints,
        int TotalBHalfPoints,
        int[]? FrontlineCaptures,
        CachedGameScore? Game1,
        CachedGameScore? Game2,
        CachedGameScore? DecisiveGame);

    private sealed record PreliminaryExhibitionPolicy(
        HashSet<string> ExhibitionTeamIds,
        HashSet<string> EventNames);

    private static readonly object PolicyLock = new();
    private static string? _cachedPolicyPath;
    private static DateTime _cachedPolicyMtimeUtc = DateTime.MinValue;
    private static PreliminaryExhibitionPolicy _cachedPolicy = new(
        new HashSet<string>(StringComparer.Ordinal),
        new HashSet<string>(StringComparer.Ordinal));

    private static readonly ConcurrentDictionary<string, CachedOfficialBo2> ScoreCache = new(StringComparer.Ordinal);

    public const string PublicFeature = "Preliminary:PublicEnabled";
    public const string ExhibitionFileConfig = "Preliminary:ExhibitionFile";
    public const string DefaultExhibitionFile = "/etc/tsr-r4/preliminary-exhibition.json";
    public static bool IsPublicEnabled(IConfiguration config) => config.GetValue<bool>(PublicFeature);

    private static PreliminaryExhibitionPolicy LoadExhibitionPolicy(IConfiguration config)
    {
        string path = config[ExhibitionFileConfig]?.Trim() is { Length: > 0 } p ? p : DefaultExhibitionFile;
        lock (PolicyLock)
        {
            try
            {
                if (!File.Exists(path))
                {
                    _cachedPolicyPath = path;
                    _cachedPolicyMtimeUtc = DateTime.MinValue;
                    _cachedPolicy = new(new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
                    return _cachedPolicy;
                }
                var mtime = File.GetLastWriteTimeUtc(path);
                if (string.Equals(_cachedPolicyPath, path, StringComparison.Ordinal) && mtime == _cachedPolicyMtimeUtc)
                    return _cachedPolicy;

                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                var exIds = new HashSet<string>(StringComparer.Ordinal);
                if (root.TryGetProperty("exhibitionTeamIds", out var exArr) && exArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in exArr.EnumerateArray())
                    {
                        var id = el.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(id)) exIds.Add(id);
                    }
                }
                var evNames = new HashSet<string>(StringComparer.Ordinal);
                if (root.TryGetProperty("eventNames", out var evArr) && evArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in evArr.EnumerateArray())
                    {
                        var name = el.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(name)) evNames.Add(name);
                    }
                }
                _cachedPolicyPath = path;
                _cachedPolicyMtimeUtc = mtime;
                _cachedPolicy = new(exIds, evNames);
                return _cachedPolicy;
            }
            catch
            {
                return _cachedPolicy;
            }
        }
    }

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/preliminary/config", (HttpContext http, IConfiguration config) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            bool publicEnabled = IsPublicEnabled(config);
            return Results.Ok(new
            {
                publicEnabled,
                canAccess = publicEnabled || http.User.IsInRole("Judge")
            });
        }).RequireAuthorization();

        app.MapGet("/api/preliminary/overview", async (
            string? eventName,
            string? roundName,
            string? team,
            string? status,
            string? view,
            int? page,
            int? pageSize,
            HttpContext http,
            IConfiguration config,
            ContestDb db,
            ContestPaths paths) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!http.User.IsInRole("Judge") && !IsPublicEnabled(config))
                return Results.Forbid();
            var ct = http.RequestAborted;

            int size = Math.Clamp(pageSize ?? 30, 10, 100);
            int index = Math.Clamp(page ?? 1, 1, 10000);

            var policy = LoadExhibitionPolicy(config);

            var allOfficial = await db.Matches.AsNoTracking()
                .Where(m => m.Kind == "official" && m.Status != "cancelled" && m.Status != "disqualified")
                .OrderByDescending(m => m.CreatedUtc)
                .ThenBy(m => m.Id)
                .ToListAsync(ct);

            var events = allOfficial
                .Select(m => m.EventName)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(s => s, StringComparer.Ordinal)
                .ToArray();

            string? eventFilter = string.IsNullOrWhiteSpace(eventName) ? null : eventName.Trim();
            var rawEventMatches = eventFilter != null
                ? allOfficial.Where(m => string.Equals(m.EventName, eventFilter, StringComparison.Ordinal)).ToList()
                : policy.EventNames.Count > 0
                    ? allOfficial.Where(m => !string.IsNullOrEmpty(m.EventName) && policy.EventNames.Contains(m.EventName)).ToList()
                    : allOfficial;

            var allTeamIds = rawEventMatches
                .SelectMany(m => new[] { m.TeamAId, m.TeamBId })
                .Where(id => !string.IsNullOrEmpty(id))
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            var allTeamRows = allTeamIds.Length == 0
                ? []
                : await db.Teams.AsNoTracking()
                    .Where(t => allTeamIds.Contains(t.Id))
                    .Select(t => new PreliminaryTeamInput(t.Id, t.Name, t.Disqualified))
                    .ToListAsync(ct);

            var excludedIds = new HashSet<string>(policy.ExhibitionTeamIds, StringComparer.Ordinal);
            foreach (var tr in allTeamRows)
            {
                if (tr.Disqualified) excludedIds.Add(tr.TeamId);
            }

            var teamRows = allTeamRows.Where(t => !excludedIds.Contains(t.TeamId)).ToList();
            var eventMatches = excludedIds.Count == 0
                ? rawEventMatches
                : rawEventMatches.Where(m => !excludedIds.Contains(m.TeamAId) && !excludedIds.Contains(m.TeamBId)).ToList();

            var rounds = eventMatches
                .Select(m => m.RoundName)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(s => s, StringComparer.Ordinal)
                .ToArray();

            var teamNames = teamRows.ToDictionary(t => t.TeamId, t => t.TeamName, StringComparer.Ordinal);

            var subIds = eventMatches
                .SelectMany(m => new[] { m.TeamASubmissionId, m.TeamBSubmissionId })
                .Where(id => !string.IsNullOrEmpty(id))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var versionLabels = subIds.Length == 0
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : await MatchVersionLabels.LoadAsync(db, subIds, ct);

            var parsedById = new Dictionary<string, CachedOfficialBo2?>(eventMatches.Count, StringComparer.Ordinal);
            var calcInputs = new List<PreliminaryBo2Input>(eventMatches.Count);

            foreach (var match in eventMatches)
            {
                CachedOfficialBo2? parsed = null;
                if (match.Status == "completed" && !string.IsNullOrEmpty(match.ResultDirectory))
                    parsed = ReadOfficialBo2Cached(paths, match);
                parsedById[match.Id] = parsed;

                calcInputs.Add(new PreliminaryBo2Input(
                    match.Id,
                    match.TeamAId,
                    match.TeamBId,
                    match.Status,
                    parsed != null,
                    parsed?.WinnerTeam,
                    parsed?.TotalAHalfPoints ?? 0,
                    parsed?.TotalBHalfPoints ?? 0));
            }

            var calc = PreliminaryStandingsCalculator.Calculate(teamRows, calcInputs, excludedIds);
            var matchById = eventMatches.ToDictionary(m => m.Id, StringComparer.Ordinal);

            string? roundFilter = string.IsNullOrWhiteSpace(roundName) ? null : roundName.Trim();
            string? statusFilter = string.IsNullOrWhiteSpace(status) ? null : status.Trim();
            string? teamFilter = string.IsNullOrWhiteSpace(team) ? null : team.Trim().ToLowerInvariant();
            if (teamFilter is { Length: > 80 })
                return Results.BadRequest(new { error = "搜索关键词最多 80 个字符。" });

            bool MatchesSearch(ContestMatch m)
            {
                if (teamFilter == null) return true;
                string nameA = teamNames.GetValueOrDefault(m.TeamAId, "");
                string nameB = teamNames.GetValueOrDefault(m.TeamBId, "");
                return nameA.ToLowerInvariant().Contains(teamFilter)
                    || nameB.ToLowerInvariant().Contains(teamFilter)
                    || m.TeamAId.ToLowerInvariant().Contains(teamFilter)
                    || m.TeamBId.ToLowerInvariant().Contains(teamFilter)
                    || m.Id.ToLowerInvariant().Contains(teamFilter)
                    || (m.RoundName ?? "").ToLowerInvariant().Contains(teamFilter);
            }

            object ProjectMatch(ContestMatch m)
            {
                var p = parsedById.GetValueOrDefault(m.Id);
                return new
                {
                    id = m.Id,
                    eventName = m.EventName,
                    roundName = m.RoundName,
                    status = m.Status,
                    seed = m.Seed,
                    seriesRulesVersion = m.SeriesRulesVersion,
                    scheduledUtc = m.ScheduledUtc,
                    createdUtc = m.CreatedUtc,
                    teamAId = m.TeamAId,
                    teamAName = teamNames.GetValueOrDefault(m.TeamAId, m.TeamAId),
                    teamAVersionLabel = MatchVersionLabels.Get(versionLabels, m.TeamASubmissionId),
                    teamBId = m.TeamBId,
                    teamBName = teamNames.GetValueOrDefault(m.TeamBId, m.TeamBId),
                    teamBVersionLabel = MatchVersionLabels.Get(versionLabels, m.TeamBSubmissionId),
                    winnerTeam = p?.WinnerTeam,
                    decision = p?.Decision ?? "",
                    totalScoreHalfPoints = p == null ? null : new[] { p.TotalAHalfPoints, p.TotalBHalfPoints },
                    frontlineCaptures = p?.FrontlineCaptures,
                    game1 = p?.Game1,
                    game2 = p?.Game2,
                    decisiveGame = p?.DecisiveGame,
                    canSpectate = m.Status == "completed"
                };
            }

            var filteredMatches = eventMatches
                .Where(m =>
                    (roundFilter == null || string.Equals(m.RoundName, roundFilter, StringComparison.Ordinal)) &&
                    (statusFilter == null || string.Equals(m.Status, statusFilter, StringComparison.Ordinal)) &&
                    MatchesSearch(m))
                .ToList();

            var filteredMatchups = calc.Matchups
                .Where(mu =>
                {
                    if (teamFilter != null &&
                        !mu.TeamAName.ToLowerInvariant().Contains(teamFilter) &&
                        !mu.TeamBName.ToLowerInvariant().Contains(teamFilter) &&
                        !mu.TeamAId.ToLowerInvariant().Contains(teamFilter) &&
                        !mu.TeamBId.ToLowerInvariant().Contains(teamFilter))
                    {
                        bool anyMatchHit = mu.MatchIds.Any(id => matchById.TryGetValue(id, out var m) && MatchesSearch(m));
                        if (!anyMatchHit) return false;
                    }
                    if (roundFilter != null &&
                        !mu.MatchIds.Any(id => matchById.TryGetValue(id, out var m) && string.Equals(m.RoundName, roundFilter, StringComparison.Ordinal)))
                        return false;
                    if (statusFilter != null)
                    {
                        if (statusFilter == "completed" && !mu.IsDecided) return false;
                        if (statusFilter is "running" or "queued" && mu.IsDecided) return false;
                        if (statusFilter == "failed" && mu.FailedBo2 == 0) return false;
                    }
                    return true;
                })
                .ToList();

            var matchItems = filteredMatches
                .Skip((index - 1) * size)
                .Take(size)
                .Select(ProjectMatch)
                .ToArray();

            var matchupItems = filteredMatchups
                .Skip((index - 1) * size)
                .Take(size)
                .Select(mu => new
                {
                    mu.PairKey,
                    mu.TeamAId,
                    mu.TeamAName,
                    mu.TeamBId,
                    mu.TeamBName,
                    mu.Bo2HalfPointsA,
                    mu.Bo2HalfPointsB,
                    mu.CompletedBo2,
                    mu.PendingBo2,
                    mu.FailedBo2,
                    mu.IsDecided,
                    mu.EarlyStop,
                    mu.WinnerSide,
                    bo2Matches = mu.MatchIds
                        .Select(id => matchById.GetValueOrDefault(id))
                        .Where(m => m != null)
                        .OrderBy(m => m!.CreatedUtc)
                        .ThenBy(m => m!.Id)
                        .Select(m => ProjectMatch(m!))
                        .ToArray()
                })
                .ToArray();

            int completedBo2 = eventMatches.Count(m => m.Status == "completed");
            int runningBo2 = eventMatches.Count(m => m.Status == "running");
            int queuedBo2 = eventMatches.Count(m => m.Status == "queued");
            int failedBo2 = eventMatches.Count(m => m.Status == "failed");

            return Results.Ok(new
            {
                events,
                rounds,
                view = view ?? "standings",
                summary = new
                {
                    teamCount = calc.Standings.Length,
                    totalMatchups = calc.Matchups.Length,
                    decidedMatchups = calc.Matchups.Count(m => m.IsDecided),
                    totalBo2 = eventMatches.Count,
                    completedBo2,
                    runningBo2,
                    queuedBo2,
                    failedBo2
                },
                standings = calc.Standings,
                matches = new
                {
                    total = filteredMatches.Count,
                    page = index,
                    pageSize = size,
                    items = matchItems
                },
                matchups = new
                {
                    total = filteredMatchups.Count,
                    page = index,
                    pageSize = size,
                    items = matchupItems
                }
            });
        }).RequireAuthorization();
    }

    private static CachedOfficialBo2? ReadOfficialBo2Cached(ContestPaths paths, ContestMatch match)
    {
        string key = match.Id + "|" + match.ResultDirectory;
        if (ScoreCache.TryGetValue(key, out var cached)) return cached;
        try
        {
            string file = paths.File(match.ResultDirectory, "series.result.json");
            if (!File.Exists(file)) return null;
            var raw = ContestJson.Read<TuringSignalRelay.RelaySeriesResult>(file);
            if (raw?.totalScoreHalfPoints is not { Length: 2 }) return null;

            static CachedGameScore? ProjectGame(ContestMatch m, int gameNum, TuringSignalRelay.RelayGameOutcome? g)
            {
                if (g == null) return null;
                int redSeat = g.teamBySide is { Length: 2 } && (g.teamBySide[0] is 0 or 1)
                    ? g.teamBySide[0]
                    : RoundSeats.RedSeat(m, gameNum);
                int blueSeat = g.teamBySide is { Length: 2 } && (g.teamBySide[1] is 0 or 1)
                    ? g.teamBySide[1]
                    : 1 - redSeat;
                int[]? scores = g.result?.finalSnapshot?.scoreHalfPoints;
                int? redScore = scores is { Length: 2 } ? scores[0] : null;
                int? blueScore = scores is { Length: 2 } ? scores[1] : null;
                int? teamAScore = redScore.HasValue && blueScore.HasValue ? (redSeat == 0 ? redScore : blueScore) : null;
                int? teamBScore = redScore.HasValue && blueScore.HasValue ? (redSeat == 1 ? redScore : blueScore) : null;
                int? winnerSide = null;
                if (gameNum == 3 && g.result?.finalSnapshot?.duel?.winnerSide is 0 or 1)
                    winnerSide = g.result.finalSnapshot.duel.winnerSide;
                else if (g.forfeit && g.faultSide is 0 or 1)
                    winnerSide = 1 - g.faultSide;
                else if (redScore.HasValue && blueScore.HasValue && redScore != blueScore)
                    winnerSide = redScore > blueScore ? 0 : 1;

                return new CachedGameScore(
                    gameNum,
                    redSeat,
                    blueSeat,
                    redSeat == 0 ? "A" : "B",
                    blueSeat == 0 ? "A" : "B",
                    redScore,
                    blueScore,
                    teamAScore,
                    teamBScore,
                    g.forfeit,
                    g.faultSide,
                    winnerSide);
            }

            var g1 = raw.games is { Length: >= 1 } ? ProjectGame(match, 1, raw.games[0]) : null;
            var g2 = raw.games is { Length: >= 2 } ? ProjectGame(match, 2, raw.games[1]) : null;
            var g3 = ProjectGame(match, 3, raw.decisiveGame);

            int? winnerTeam = raw.winnerTeam is 0 or 1 ? raw.winnerTeam : null;
            var summary = new CachedOfficialBo2(
                raw.status ?? "completed",
                raw.decision ?? "",
                winnerTeam,
                raw.totalScoreHalfPoints[0],
                raw.totalScoreHalfPoints[1],
                raw.frontlineCaptures is { Length: 2 } ? [raw.frontlineCaptures[0], raw.frontlineCaptures[1]] : null,
                g1,
                g2,
                g3);
            ScoreCache.TryAdd(key, summary);
            return summary;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
