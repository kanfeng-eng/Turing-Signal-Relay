#nullable enable
using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed record OpenChallengeConfigRequest(
    bool Enabled,
    string? SubmissionId,
    bool AnonymousTeam,
    bool AnonymousVersion,
    string? Tagline);

public sealed record PlaygroundFightRequest(string OwnSubmissionId, string RequestKey);

public sealed record PlayerNpcConsentRequest(
    bool Enabled,
    string? BattleCry,
    bool ConfirmPreFinalsRisk = false);

internal static class PlaygroundApi
{
    private const long MinHistoricalBytesForNPool = 12 * 1024;

    internal static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/playground").RequireAuthorization();

        // 1. Open Auto-Challenge (自动约战)
        api.MapGet("/open-challenges", async (HttpContext http, UserManager<ContestUser> users, ContestDb db, PlaygroundService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var ctx = await LoadTeamContextAsync(http, users, db, http.RequestAborted);
            if (ctx is null) return Results.Unauthorized();
            var ct = http.RequestAborted;

            var snapshot = svc.GetOpenChallengesSnapshot();
            var activeEntries = snapshot.Values.Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.SubmissionId)).ToList();
            var subIds = activeEntries.Select(x => x.SubmissionId).Distinct().ToArray();
            var teamIds = activeEntries.Select(x => x.TeamId).Distinct().ToArray();

            var validSubs = subIds.Length == 0
                ? new Dictionary<string, Submission>(StringComparer.Ordinal)
                : await db.Submissions.AsNoTracking()
                    .Where(s => subIds.Contains(s.Id) && s.Status == "ready" && s.ArchivedUtc == null)
                    .ToDictionaryAsync(s => s.Id, ct);

            var validTeams = teamIds.Length == 0
                ? new Dictionary<string, Team>(StringComparer.Ordinal)
                : await db.Teams.AsNoTracking()
                    .Where(t => teamIds.Contains(t.Id) && !t.Disqualified && t.Id != OfficialAiOperations.TeamId)
                    .ToDictionaryAsync(t => t.Id, ct);

            var catalogById = svc.GetNpcCatalog().Teams.ToDictionary(t => t.TeamId, StringComparer.Ordinal);

            var listings = activeEntries
                .Where(e => validTeams.ContainsKey(e.TeamId) && validSubs.TryGetValue(e.SubmissionId, out var s) && s.TeamId == e.TeamId)
                .OrderByDescending(e => e.UpdatedUtc)
                .Select(e =>
                {
                    var team = validTeams[e.TeamId];
                    var sub = validSubs[e.SubmissionId];
                    bool isSelf = string.Equals(e.TeamId, ctx.Value.TeamId, StringComparison.Ordinal);
                    bool hideTeam = e.AnonymousTeam && !isSelf && !ctx.Value.IsJudge;
                    bool hideVer = (e.AnonymousTeam || e.AnonymousVersion) && !isSelf && !ctx.Value.IsJudge;
                    catalogById.TryGetValue(e.TeamId, out var cat);

                    return new
                    {
                        listingId = e.ListingId,
                        isSelf,
                        anonymousTeam = e.AnonymousTeam,
                        anonymousVersion = e.AnonymousTeam || e.AnonymousVersion,
                        displayName = hideTeam ? PlaygroundKinds.FormatAnonName(e.AliasCode) : team.Name,
                        versionLabel = hideVer ? "匿名版本" : $"{sub.DisplayName} v{sub.Version}",
                        prelimRank = hideTeam || cat == null || cat.PrelimRank <= 0 ? (int?)null : cat.PrelimRank,
                        tagline = e.Tagline,
                        updatedUtc = DateTime.SpecifyKind(e.UpdatedUtc, DateTimeKind.Utc)
                    };
                }).ToArray();

            OpenChallengeEntry? own = ctx.Value.TeamId != null && snapshot.TryGetValue(ctx.Value.TeamId, out var mine) ? mine : null;
            return Results.Ok(new
            {
                eligible = ctx.Value.Eligible,
                ownConfig = own == null
                    ? new { enabled = false, submissionId = "", anonymousTeam = false, anonymousVersion = false, aliasCode = "", tagline = "" }
                    : new
                    {
                        enabled = own.Enabled,
                        submissionId = own.SubmissionId,
                        anonymousTeam = own.AnonymousTeam,
                        anonymousVersion = own.AnonymousTeam || own.AnonymousVersion,
                        aliasCode = own.AliasCode,
                        tagline = own.Tagline
                    },
                listings
            });
        });

        api.MapPost("/open-challenges/config", async (OpenChallengeConfigRequest body, HttpContext http, IAntiforgery csrf,
            UserManager<ContestUser> users, ContestDb db, PlaygroundService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest(new { error = "请刷新页面后重试。" });
            var ctx = await LoadTeamContextAsync(http, users, db, http.RequestAborted);
            if (ctx is null || !ctx.Value.Eligible || ctx.Value.TeamId is null) return Results.Forbid();

            string subId = (body.SubmissionId ?? "").Trim();
            if (body.Enabled)
            {
                bool valid = await db.Submissions.AsNoTracking().AnyAsync(
                    s => s.Id == subId && s.TeamId == ctx.Value.TeamId && s.Status == "ready" && s.ArchivedUtc == null,
                    http.RequestAborted);
                if (!valid) return Results.BadRequest(new { error = "请选择本队一个已编译通过且未归档的 AI 版本。" });
            }
            try
            {
                var saved = svc.SaveOpenChallenge(ctx.Value.TeamId, body.Enabled, subId, body.AnonymousTeam, body.AnonymousVersion, body.Tagline);
                return Results.Ok(new
                {
                    enabled = saved.Enabled,
                    submissionId = saved.SubmissionId,
                    anonymousTeam = saved.AnonymousTeam,
                    anonymousVersion = saved.AnonymousVersion,
                    aliasCode = saved.AliasCode,
                    tagline = saved.Tagline
                });
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        api.MapGet("/open-challenges/incoming", async (HttpContext http, UserManager<ContestUser> users, ContestDb db, ContestPaths paths) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var ctx = await LoadTeamContextAsync(http, users, db, http.RequestAborted);
            if (ctx is null || ctx.Value.TeamId is null) return Results.Ok(new { matches = Array.Empty<object>() });
            var ct = http.RequestAborted;

            var rows = await db.Matches.AsNoTracking()
                .Where(m => m.Kind == PlaygroundKinds.OpenChallenge && m.TeamBId == ctx.Value.TeamId)
                .OrderByDescending(m => m.CreatedUtc).ThenByDescending(m => m.Id)
                .Take(50).ToListAsync(ct);

            var teamIds = rows.Select(m => m.TeamAId).Distinct().ToArray();
            var teamNames = teamIds.Length == 0
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : await db.Teams.AsNoTracking().Where(t => teamIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
            var labels = await MatchVersionLabels.LoadAsync(db, rows.SelectMany(m => new[] { m.TeamASubmissionId, m.TeamBSubmissionId }), ct);

            var matches = rows.Select(m =>
            {
                var outcome = ReadSimpleOutcome(paths, m);
                string hostVerdict = outcome == null ? "" : (outcome.Value.WinnerTeam == 1 ? "win" : outcome.Value.WinnerTeam == 0 ? "loss" : "draw");
                return new
                {
                    id = m.Id,
                    challengerName = teamNames.GetValueOrDefault(m.TeamAId, "未知队伍"),
                    challengerVersion = MatchVersionLabels.Get(labels, m.TeamASubmissionId),
                    ownVersion = MatchVersionLabels.Get(labels, m.TeamBSubmissionId),
                    status = m.Status,
                    verdict = hostVerdict,
                    createdUtc = DateTime.SpecifyKind(m.CreatedUtc, DateTimeKind.Utc)
                };
            }).ToArray();

            return Results.Ok(new { matches });
        });

        api.MapPost("/open-challenges/{listingId}/fight", async (string listingId, PlaygroundFightRequest body, HttpContext http,
            IAntiforgery csrf, UserManager<ContestUser> users, IServiceScopeFactory scopes, PlaygroundService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest(new { error = "请刷新页面后重试。" });
            if (PracticeQuotaGuard.CheckPracticeMatchFreeze(http) is { } frozen) return frozen;

            string? userId = users.GetUserId(http.User);
            if (userId is null || http.User.IsInRole("Judge")) return Results.Forbid();

            var target = svc.FindOpenChallengeByListing(listingId);
            if (target is null || !target.Enabled || string.IsNullOrWhiteSpace(target.SubmissionId))
                return Results.BadRequest(new { error = "该自动约战通道已关闭或已更换，请刷新列表。" });

            return await RunSerializableAsync(scopes, http.RequestAborted, async Task<object> (db, contests, ct) =>
            {
                var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
                if (user?.TeamId is not { Length: > 0 } myTeamId) throw new UnauthorizedAccessException();
                if (myTeamId == target.TeamId) throw new ArgumentException("不能挑战本队开启的自动约战。");
                await EnforceHourlyPlaygroundQuotaAsync(db, myTeamId, svc.HourlyPlaygroundLimit, ct);

                bool targetReady = await db.Submissions.AsNoTracking().AnyAsync(
                    s => s.Id == target.SubmissionId && s.TeamId == target.TeamId && s.Status == "ready" && s.ArchivedUtc == null, ct);
                if (!targetReady) throw new ArgumentException("对方开放的版本当前不可用，请刷新列表。");

                string roundTag = target.AnonymousTeam ? $"oc:anon:{target.AliasCode}" : "oc:open";
                var match = await contests.CreateMatchAsync(
                    body.OwnSubmissionId.Trim(),
                    target.SubmissionId,
                    null,
                    body.RequestKey,
                    PlaygroundKinds.OpenChallenge,
                    ct,
                    initiatorUserId: userId,
                    eventName: PlaygroundKinds.OpenChallenge,
                    roundName: roundTag,
                    allowArchivedSecond: false);

                return new { matchId = match.Id, status = match.Status };
            });
        });

        // 2. Player Ghost NPC Pokédex (初赛影子图鉴)
        api.MapGet("/npcs", async (HttpContext http, UserManager<ContestUser> users, ContestDb db, ContestPaths paths, PlaygroundService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var ctx = await LoadTeamContextAsync(http, users, db, http.RequestAborted);
            if (ctx is null) return Results.Unauthorized();
            var ct = http.RequestAborted;

            var catalog = svc.GetNpcCatalog();
            var consents = svc.GetNpcConsentsSnapshot();
            var disqualifiedIds = await db.Teams.AsNoTracking()
                .Where(t => t.Disqualified)
                .Select(t => t.Id).ToHashSetAsync(ct);

            var enabledCatalog = catalog.Teams
                .Where(t => !disqualifiedIds.Contains(t.TeamId) && consents.TryGetValue(t.TeamId, out var c) && c.Enabled)
                .ToList();

            var npcMatches = await db.Matches.AsNoTracking()
                .Where(m => m.Kind == PlaygroundKinds.PlayerNpc && m.Status == "completed")
                .Select(m => new { m.Id, m.TeamAId, m.TeamBId, m.ResultDirectory, m.Status })
                .ToListAsync(ct);

            var defenseStats = new Dictionary<string, (int Total, int Wins)>(StringComparer.Ordinal);
            var viewerStatus = new Dictionary<string, string>(StringComparer.Ordinal); // unplayed | attempted | defeated

            foreach (var m in npcMatches)
            {
                var outcome = ReadSimpleOutcome(paths, m.Id, m.ResultDirectory, m.Status);
                if (outcome == null) continue;
                int w = outcome.Value.WinnerTeam;
                var cur = defenseStats.TryGetValue(m.TeamBId, out var existingStat) ? existingStat : (Total: 0, Wins: 0);
                defenseStats[m.TeamBId] = (cur.Total + 1, cur.Wins + (w == 1 ? 1 : 0));

                if (ctx.Value.TeamId != null && string.Equals(m.TeamAId, ctx.Value.TeamId, StringComparison.Ordinal))
                {
                    string prev = viewerStatus.GetValueOrDefault(m.TeamBId, "unplayed");
                    if (w == 0) viewerStatus[m.TeamBId] = "defeated";
                    else if (prev != "defeated") viewerStatus[m.TeamBId] = "attempted";
                }
            }

            var npcs = enabledCatalog.Select(t =>
            {
                var consent = consents[t.TeamId];
                var st = defenseStats.TryGetValue(t.TeamId, out var foundStat) ? foundStat : (Total: 0, Wins: 0);
                bool isSelf = string.Equals(t.TeamId, ctx.Value.TeamId, StringComparison.Ordinal);
                return new
                {
                    teamId = t.TeamId,
                    teamName = t.TeamName,
                    prelimRank = t.PrelimRank,
                    tier = t.Tier,
                    styleLabel = t.StyleLabel,
                    seriesWins = t.SeriesWins,
                    seriesLosses = t.SeriesLosses,
                    battleCry = consent.BattleCry,
                    emblemUrl = $"/api/playground/npcs/{Uri.EscapeDataString(t.TeamId)}/emblem.svg",
                    totalChallenges = st.Total,
                    defenseWinRate = st.Total > 0 ? Math.Round(100.0 * st.Wins / st.Total, 1) : (double?)null,
                    viewerStatus = isSelf ? "self" : viewerStatus.GetValueOrDefault(t.TeamId, "unplayed"),
                    isSelf
                };
            }).ToArray();

            var ownCatalog = ctx.Value.TeamId != null ? svc.FindCatalogTeam(ctx.Value.TeamId) : null;
            PlayerNpcConsentEntry? ownConsent = ctx.Value.TeamId != null && consents.TryGetValue(ctx.Value.TeamId, out var oc) ? oc : null;
            int defeatedCount = npcs.Count(n => n.viewerStatus == "defeated");
            int challengeableTotal = npcs.Count(n => !n.isSelf);

            return Results.Ok(new
            {
                eligible = ctx.Value.Eligible,
                isCaptain = ctx.Value.IsCaptain,
                catalogTotal = catalog.Teams.Count,
                enabledTotal = npcs.Length,
                defeatedCount,
                challengeableTotal,
                ownNpc = ownCatalog == null ? null : new
                {
                    teamId = ownCatalog.TeamId,
                    teamName = ownCatalog.TeamName,
                    prelimRank = ownCatalog.PrelimRank,
                    tier = ownCatalog.Tier,
                    isTop8 = ownCatalog.Tier == "top8",
                    styleLabel = ownCatalog.StyleLabel,
                    enabled = ownConsent?.Enabled ?? false,
                    battleCry = ownConsent?.BattleCry ?? "",
                    emblemUrl = $"/api/playground/npcs/{Uri.EscapeDataString(ownCatalog.TeamId)}/emblem.svg"
                },
                npcs
            });
        });

        api.MapPost("/npcs/consent", async (PlayerNpcConsentRequest body, HttpContext http, IAntiforgery csrf,
            UserManager<ContestUser> users, ContestDb db, PlaygroundService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest(new { error = "请刷新页面后重试。" });
            var ctx = await LoadTeamContextAsync(http, users, db, http.RequestAborted);
            if (ctx is null || !ctx.Value.Eligible || ctx.Value.TeamId is null) return Results.Forbid();
            if (!ctx.Value.IsCaptain) return Results.Json(new { error = "仅队长可开启或关闭本队的初赛影子授权。" }, statusCode: 403);

            var cat = svc.FindCatalogTeam(ctx.Value.TeamId);
            if (cat is null) return Results.BadRequest(new { error = "本队未在初赛完赛图鉴名单中，暂不可生成初赛影子。" });
            if (body.Enabled && cat.Tier == "top8" && !body.ConfirmPreFinalsRisk)
                return Results.BadRequest(new { error = "晋级线下决赛的八强队伍开启影子前，请先勾选确认赛前防剧透风险提示。" });

            try
            {
                var saved = svc.SaveNpcConsent(ctx.Value.TeamId, body.Enabled, body.BattleCry, body.ConfirmPreFinalsRisk);
                return Results.Ok(new { enabled = saved.Enabled, battleCry = saved.BattleCry });
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        api.MapGet("/npcs/{teamId}/emblem.svg", async (string teamId, HttpContext http, UserManager<ContestUser> users,
            ContestDb db, PlaygroundService svc) =>
        {
            var cat = svc.FindCatalogTeam(teamId);
            if (cat is null) return Results.NotFound();
            var ct = http.RequestAborted;
            if (await db.Teams.AsNoTracking().AnyAsync(t => t.Id == cat.TeamId && t.Disqualified, ct))
                return Results.NotFound();

            var ctx = await LoadTeamContextAsync(http, users, db, ct);
            if (ctx is null) return Results.Unauthorized();

            var consents = svc.GetNpcConsentsSnapshot();
            bool isEnabled = consents.TryGetValue(cat.TeamId, out var c) && c.Enabled;
            bool isOwn = string.Equals(ctx.Value.TeamId, cat.TeamId, StringComparison.Ordinal);
            if (!isEnabled && !isOwn && !ctx.Value.IsJudge) return Results.Forbid();

            string svgPath = svc.ResolveEmblemPath(cat.TeamId);
            if (!File.Exists(svgPath)) return Results.NotFound();

            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            http.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
            http.Response.Headers.CacheControl = "private, max-age=300";
            return Results.File(await File.ReadAllBytesAsync(svgPath, ct), "image/svg+xml; charset=utf-8");
        });

        api.MapPost("/npcs/{teamId}/fight", async (string teamId, PlaygroundFightRequest body, HttpContext http,
            IAntiforgery csrf, UserManager<ContestUser> users, IServiceScopeFactory scopes, PlaygroundService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest(new { error = "请刷新页面后重试。" });
            if (PracticeQuotaGuard.CheckPracticeMatchFreeze(http) is { } frozen) return frozen;

            string? userId = users.GetUserId(http.User);
            if (userId is null || http.User.IsInRole("Judge")) return Results.Forbid();

            var cat = svc.FindCatalogTeam(teamId);
            if (cat is null) return Results.NotFound(new { error = "未找到该初赛影子。" });
            var consents = svc.GetNpcConsentsSnapshot();
            if (!consents.TryGetValue(cat.TeamId, out var consent) || !consent.Enabled)
                return Results.BadRequest(new { error = "该队伍尚未开放或已关闭初赛影子切磋。" });

            return await RunSerializableAsync(scopes, http.RequestAborted, async Task<object> (db, contests, ct) =>
            {
                var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
                if (user?.TeamId is not { Length: > 0 } myTeamId) throw new UnauthorizedAccessException();
                if (myTeamId == cat.TeamId) throw new ArgumentException("不能挑战本队自己的初赛影子。");
                await EnforceHourlyPlaygroundQuotaAsync(db, myTeamId, svc.HourlyPlaygroundLimit, ct);

                var match = await contests.CreateMatchAsync(
                    body.OwnSubmissionId.Trim(),
                    cat.FrozenSubmissionId,
                    null,
                    body.RequestKey,
                    PlaygroundKinds.PlayerNpc,
                    ct,
                    initiatorUserId: userId,
                    eventName: PlaygroundKinds.PlayerNpc,
                    roundName: cat.Tier == "exhibition" ? "npc:ex" : $"npc:{cat.PrelimRank}",
                    allowArchivedSecond: true);

                return new { matchId = match.Id, status = match.Status };
            });
        });

        // 3. Mystery Box Gacha (信号盲盒)
        api.MapGet("/mystery-box", async (HttpContext http, UserManager<ContestUser> users, ContestDb db, ContestPaths paths, PlaygroundService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var ctx = await LoadTeamContextAsync(http, users, db, http.RequestAborted);
            if (ctx is null) return Results.Unauthorized();
            var ct = http.RequestAborted;

            if (ctx.Value.TeamId is null)
            {
                return Results.Ok(new
                {
                    eligible = false,
                    dailyLimit = svc.DailyMysteryDrawLimit,
                    todayUsed = 0,
                    remainingToday = 0,
                    inFlight = false,
                    pitySrRemaining = svc.DailyMysteryDrawLimit,
                    pitySsrRemaining = svc.SsrHardPityThreshold,
                    rates = new { ssr = 8, sr = 22, r = 40, n = 30 },
                    stats = new { total = 0, wins = 0, draws = 0, losses = 0, currentStreak = 0, bestStreak = 0, ssrHits = 0 },
                    collection = new
                    {
                        unlockedTiers = 0,
                        totalTiers = 4,
                        unlockedStamps = 0,
                        totalStamps = MysteryStampCatalog.All.Length,
                        tiers = new[] { "SSR", "SR", "R", "N" }.Select(t => new { tier = t, hits = 0, wins = 0, unlocked = false }).ToArray(),
                        stamps = MysteryStampCatalog.All.Select(s => new { code = s.Code, name = s.Name, description = s.Description, count = 0, unlocked = false }).ToArray()
                    },
                    history = Array.Empty<object>()
                });
            }

            string myTeamId = ctx.Value.TeamId;
            DateTime dayStartUtc = PlaygroundService.GetCstDayStartUtc(DateTime.UtcNow);

            var allMystery = await db.Matches.AsNoTracking()
                .Where(m => m.Kind == PlaygroundKinds.MysteryBox && m.TeamAId == myTeamId)
                .OrderByDescending(m => m.CreatedUtc).ThenByDescending(m => m.Id)
                .Take(200).ToListAsync(ct);

            var ownLabels = await MatchVersionLabels.LoadAsync(db, allMystery.Select(m => m.TeamASubmissionId), ct);

            int todayUsed = 0;
            bool todayHasSrPlus = false;
            bool inFlight = false;
            int wins = 0, draws = 0, losses = 0, bestStreak = 0, runningStreak = 0, ssrHits = 0;

            var tierHits = new Dictionary<string, int>(StringComparer.Ordinal) { ["SSR"] = 0, ["SR"] = 0, ["R"] = 0, ["N"] = 0 };
            var tierWins = new Dictionary<string, int>(StringComparer.Ordinal) { ["SSR"] = 0, ["SR"] = 0, ["R"] = 0, ["N"] = 0 };
            var stampCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var def in MysteryStampCatalog.All) stampCounts[def.Code] = 0;

            var commentaryCache = new Dictionary<string, MysteryCommentaryRecord?>(StringComparer.Ordinal);
            foreach (var m in allMystery)
            {
                if (m.Status is "queued" or "running") inFlight = true;
                MysteryCommentaryRecord? comm = m.Status == "completed" ? ReadMysteryCommentary(paths, m) : null;
                commentaryCache[m.Id] = comm;

                if (m.CreatedUtc >= dayStartUtc && m.Status != "failed")
                {
                    bool refunded = comm?.OpponentFaultRefund == true;
                    if (!refunded)
                    {
                        todayUsed++;
                        string r = PlaygroundKinds.ParseMysteryRarity(m.RoundName);
                        if (r is "SR" or "SSR") todayHasSrPlus = true;
                    }
                }
            }

            // Compute streak & collection codex chronologically on completed matches
            foreach (var m in allMystery.AsEnumerable().Reverse())
            {
                if (m.Status != "completed") continue;
                var comm = commentaryCache[m.Id];
                string rarity = PlaygroundKinds.ParseMysteryRarity(m.RoundName);
                bool refunded = comm?.OpponentFaultRefund == true;
                if (rarity == "SSR") ssrHits++;
                if (!refunded && tierHits.ContainsKey(rarity)) tierHits[rarity]++;

                string? outcome = comm?.Outcome;
                if (outcome == null)
                {
                    var simple = ReadSimpleOutcome(paths, m);
                    outcome = simple == null ? null : (simple.Value.WinnerTeam == 0 ? "win" : simple.Value.WinnerTeam == 1 ? "loss" : "draw");
                }
                if (outcome == "win")
                {
                    wins++;
                    runningStreak++;
                    if (runningStreak > bestStreak) bestStreak = runningStreak;
                    if (!refunded && tierWins.ContainsKey(rarity)) tierWins[rarity]++;
                    if (!refunded && rarity == "SSR" && (comm?.Stamps == null || !comm.Stamps.Contains("giant_slayer")))
                        stampCounts["giant_slayer"]++;
                }
                else if (outcome == "loss")
                {
                    losses++;
                    runningStreak = 0;
                }
                else if (outcome == "draw")
                {
                    draws++;
                }

                if (!refunded && comm?.Stamps != null)
                {
                    foreach (string code in comm.Stamps)
                    {
                        if (stampCounts.ContainsKey(code)) stampCounts[code]++;
                    }
                }
            }

            // Cross-match meta stamp: collected all 4 frequency tiers (SSR, SR, R, N)
            if (tierHits["SSR"] > 0 && tierHits["SR"] > 0 && tierHits["R"] > 0 && tierHits["N"] > 0)
                stampCounts["full_spectrum"] = Math.Max(1, stampCounts["full_spectrum"]);

            var tierCollection = new[] { "SSR", "SR", "R", "N" }
                .Select(t => new { tier = t, hits = tierHits[t], wins = tierWins[t], unlocked = tierHits[t] > 0 })
                .ToArray();
            var stampCollection = MysteryStampCatalog.All
                .Select(s => new
                {
                    code = s.Code,
                    name = s.Name,
                    description = s.Description,
                    count = stampCounts[s.Code],
                    unlocked = stampCounts[s.Code] > 0
                })
                .ToArray();

            int teamDailyLimit = svc.GetDailyMysteryDrawLimit(myTeamId);
            int srPityWindow = Math.Min(svc.DailyMysteryDrawLimit, teamDailyLimit);
            int sinceSsr = svc.GetDrawsSinceLastSsr(myTeamId);
            int remainingToday = Math.Max(0, teamDailyLimit - todayUsed);
            int pitySrRemaining = todayHasSrPlus ? 0 : Math.Max(1, srPityWindow - (todayUsed % srPityWindow));
            int pitySsrRemaining = Math.Max(1, svc.SsrHardPityThreshold - sinceSsr);

            var history = allMystery.Take(30).Select(m =>
            {
                var comm = commentaryCache[m.Id];
                string rarity = PlaygroundKinds.ParseMysteryRarity(m.RoundName);
                string outcome = comm?.Outcome ?? "";
                if (string.IsNullOrEmpty(outcome) && m.Status == "completed")
                {
                    var simple = ReadSimpleOutcome(paths, m);
                    if (simple != null) outcome = simple.Value.WinnerTeam == 0 ? "win" : simple.Value.WinnerTeam == 1 ? "loss" : "draw";
                }
                return new
                {
                    id = m.Id,
                    status = m.Status,
                    rarityTier = rarity,
                    outcome,
                    archetype = comm?.Archetype ?? "",
                    refunded = comm?.OpponentFaultRefund ?? false,
                    ownVersionLabel = MatchVersionLabels.Get(ownLabels, m.TeamASubmissionId),
                    metrics = comm?.Metrics ?? [],
                    stamps = (comm?.Stamps ?? []).Select(code => new
                    {
                        code,
                        name = MysteryStampCatalog.ByCode.TryGetValue(code, out var def) ? def.Name : code
                    }).ToArray(),
                    beats = comm?.Beats ?? [],
                    createdUtc = DateTime.SpecifyKind(m.CreatedUtc, DateTimeKind.Utc)
                };
            }).ToArray();

            return Results.Ok(new
            {
                eligible = ctx.Value.Eligible,
                dailyLimit = teamDailyLimit,
                todayUsed,
                remainingToday,
                inFlight,
                pitySrRemaining,
                pitySsrRemaining,
                rates = new { ssr = 8, sr = 22, r = 40, n = 30 },
                stats = new { total = wins + draws + losses, wins, draws, losses, currentStreak = runningStreak, bestStreak, ssrHits },
                collection = new
                {
                    unlockedTiers = tierCollection.Count(x => x.unlocked),
                    totalTiers = tierCollection.Length,
                    unlockedStamps = stampCollection.Count(x => x.unlocked),
                    totalStamps = stampCollection.Length,
                    tiers = tierCollection,
                    stamps = stampCollection
                },
                history
            });
        });

        api.MapPost("/mystery-box/draw", async (PlaygroundFightRequest body, HttpContext http, IAntiforgery csrf,
            UserManager<ContestUser> users, IServiceScopeFactory scopes, ContestPaths paths, PlaygroundService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest(new { error = "请刷新页面后重试。" });
            if (PracticeQuotaGuard.CheckPracticeMatchFreeze(http) is { } frozen) return frozen;

            string? userId = users.GetUserId(http.User);
            if (userId is null || http.User.IsInRole("Judge")) return Results.Forbid();

            var catalog = svc.GetNpcCatalog();
            if (catalog.Teams.Count < 2)
                return Results.BadRequest(new { error = "盲盒对手池尚未初始化，请联系裁判。" });

            return await RunSerializableAsync(scopes, http.RequestAborted, async Task<object> (db, contests, ct) =>
            {
                var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
                if (user?.TeamId is not { Length: > 0 } myTeamId) throw new UnauthorizedAccessException();

                // Verify own submission + read SdkHash
                string ownSubId = body.OwnSubmissionId.Trim();
                var ownSub = await db.Submissions.AsNoTracking()
                    .SingleOrDefaultAsync(s => s.Id == ownSubId && s.TeamId == myTeamId && s.Status == "ready" && s.ArchivedUtc == null, ct)
                    ?? throw new ArgumentException("请选择本队一个已编译通过且未归档的 AI 版本。");

                string? ownSdkHash = TryReadSdkHash(paths, ownSub.Id);

                // In-flight limit <= 1 mystery box at a time
                bool hasInFlight = await db.Matches.AsNoTracking().AnyAsync(
                    m => m.Kind == PlaygroundKinds.MysteryBox && m.TeamAId == myTeamId && (m.Status == "queued" || m.Status == "running"), ct);
                if (hasInFlight)
                    throw new ArgumentException("当前已有正在进行的信号盲盒对局，请等待本局结算后再开启下一个。");

                // Daily draw limit (CST 00:00 reset, excluding failed & opponentFaultRefund)
                DateTime dayStartUtc = PlaygroundService.GetCstDayStartUtc(DateTime.UtcNow);
                var todayRows = await db.Matches.AsNoTracking()
                    .Where(m => m.Kind == PlaygroundKinds.MysteryBox && m.TeamAId == myTeamId && m.CreatedUtc >= dayStartUtc && m.Status != "failed")
                    .Select(m => new { m.Id, m.RoundName, m.Status, m.ResultDirectory })
                    .ToListAsync(ct);

                int todayValid = 0;
                bool todayHasSrPlus = false;
                foreach (var row in todayRows)
                {
                    if (row.Status == "completed")
                    {
                        var c = ReadMysteryCommentary(paths, row.ResultDirectory);
                        if (c?.OpponentFaultRefund == true) continue;
                    }
                    todayValid++;
                    if (PlaygroundKinds.ParseMysteryRarity(row.RoundName) is "SR" or "SSR")
                        todayHasSrPlus = true;
                }
                int teamDailyLimit = svc.GetDailyMysteryDrawLimit(myTeamId);
                int srPityWindow = Math.Min(svc.DailyMysteryDrawLimit, teamDailyLimit);
                if (todayValid >= teamDailyLimit)
                    throw new ArgumentException($"今日信号盲盒次数已用完（每日上限 {teamDailyLimit} 次，明日 00:00 刷新）。");

                // Exclude disqualified teams, exhibition teams (keep formal 61 blind-box pool pure), and self
                var disqIds = await db.Teams.AsNoTracking().Where(t => t.Disqualified).Select(t => t.Id).ToHashSetAsync(ct);
                var eligibleCatalog = catalog.Teams
                    .Where(t => t.TeamId != myTeamId && t.Tier != "exhibition" && !disqIds.Contains(t.TeamId))
                    .ToList();
                if (eligibleCatalog.Count == 0)
                    throw new ArgumentException("盲盒对手池暂无可匹配的对手。");

                // Determine rarity tier with daily 6th-draw SR+ pity & 18-draw SSR pity
                int sinceSsr = svc.GetDrawsSinceLastSsr(myTeamId);
                string chosenRarity;
                if (sinceSsr >= svc.SsrHardPityThreshold - 1)
                {
                    chosenRarity = "SSR";
                }
                else if (todayValid == srPityWindow - 1 && !todayHasSrPlus)
                {
                    chosenRarity = RandomNumberGenerator.GetInt32(0, 100) < 25 ? "SSR" : "SR";
                }
                else
                {
                    int roll = RandomNumberGenerator.GetInt32(0, 100);
                    chosenRarity = roll < 8 ? "SSR" : roll < 30 ? "SR" : roll < 70 ? "R" : "N";
                }

                // Resolve target submission with 2-stage equal-team sampling + SDK parity check
                var (actualRarity, targetSubId) = await PickMysteryOpponentAsync(
                    db, paths, eligibleCatalog, chosenRarity, ownSdkHash, ct);

                var match = await contests.CreateMatchAsync(
                    ownSub.Id,
                    targetSubId,
                    null,
                    body.RequestKey,
                    PlaygroundKinds.MysteryBox,
                    ct,
                    initiatorUserId: userId,
                    eventName: PlaygroundKinds.MysteryBox,
                    roundName: $"mb:{actualRarity}",
                    allowArchivedSecond: true);

                svc.RecordMysteryDrawPity(myTeamId, actualRarity);
                return new { matchId = match.Id, status = match.Status, rarityTier = actualRarity };
            });
        });
    }

    private static async Task<(string Rarity, string SubmissionId)> PickMysteryOpponentAsync(
        ContestDb db,
        ContestPaths paths,
        List<NpcCatalogTeam> eligibleCatalog,
        string requestedRarity,
        string? ownSdkHash,
        CancellationToken ct)
    {
        var eligibleIds = eligibleCatalog.Select(t => t.TeamId).ToHashSet(StringComparer.Ordinal);
        var frozenIds = eligibleCatalog.Select(t => t.FrozenSubmissionId).ToHashSet(StringComparer.Ordinal);

        // Pre-verify ready frozen submissions exist in DB
        var readyFrozenSet = (await db.Submissions.AsNoTracking()
            .Where(s => frozenIds.Contains(s.Id) && s.Status == "ready")
            .Select(s => s.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        bool SdkOk(string subId) => string.IsNullOrEmpty(ownSdkHash) ||
            string.Equals(TryReadSdkHash(paths, subId), ownSdkHash, StringComparison.Ordinal);

        string? TryPickTierFrozen(Func<NpcCatalogTeam, bool> pred)
        {
            var pool = eligibleCatalog
                .Where(t => pred(t) && readyFrozenSet.Contains(t.FrozenSubmissionId) && SdkOk(t.FrozenSubmissionId))
                .ToList();
            if (pool.Count == 0) return null;
            return pool[RandomNumberGenerator.GetInt32(0, pool.Count)].FrozenSubmissionId;
        }

        if (requestedRarity == "N")
        {
            // 2-stage equal-team sampling over distinct mid/late non-frozen ready builds (filtering tiny starter builds)
            var histSubs = await db.Submissions.AsNoTracking()
                .Where(s => eligibleIds.Contains(s.TeamId) && s.Status == "ready" && !frozenIds.Contains(s.Id))
                .OrderByDescending(s => s.CreatedUtc)
                .Select(s => new { s.Id, s.TeamId, s.BinaryHash })
                .ToListAsync(ct);

            var byTeam = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var grp in histSubs.GroupBy(s => s.TeamId))
            {
                var seenBin = new HashSet<string>(StringComparer.Ordinal);
                var distinct = new List<string>();
                foreach (var item in grp)
                {
                    if (!SdkOk(item.Id)) continue;
                    string bKey = string.IsNullOrEmpty(item.BinaryHash) ? item.Id : item.BinaryHash;
                    if (!seenBin.Add(bKey)) continue;
                    string srcFile = paths.File("submissions", item.Id, "ai.cpp");
                    if (File.Exists(srcFile) && new FileInfo(srcFile).Length < MinHistoricalBytesForNPool)
                        continue;
                    distinct.Add(item.Id);
                    if (distinct.Count >= 5) break;
                }
                if (distinct.Count > 0) byTeam[grp.Key] = distinct;
            }
            if (byTeam.Count > 0)
            {
                var teams = byTeam.Keys.ToList();
                string pickedTeam = teams[RandomNumberGenerator.GetInt32(0, teams.Count)];
                var slices = byTeam[pickedTeam];
                return ("N", slices[RandomNumberGenerator.GetInt32(0, slices.Count)]);
            }
            requestedRarity = "R"; // Graceful fallback if no historical N builds exist
        }

        string? sub = requestedRarity switch
        {
            "SSR" => TryPickTierFrozen(t => t.Tier == "top8"),
            "SR" => TryPickTierFrozen(t => t.Tier == "rank_9_20"),
            _ => TryPickTierFrozen(t => t.Tier is "rank_21_40" or "rank_41_61")
        };
        if (sub != null) return (requestedRarity, sub);

        // Final fallback across all formal teams
        string? any = TryPickTierFrozen(_ => true);
        if (any != null) return ("R", any);
        throw new ArgumentException("盲盒对手池暂无可兼容当前 SDK 的编译版本。");
    }

    private static string? TryReadSdkHash(ContestPaths paths, string submissionId)
    {
        try
        {
            string file = paths.File("submissions", submissionId, "compilation.json");
            if (!File.Exists(file)) return null;
            return ContestJson.Read<CompilationResult>(file)?.SdkHash;
        }
        catch { return null; }
    }

    private static async Task EnforceHourlyPlaygroundQuotaAsync(ContestDb db, string teamId, int hourlyLimit, CancellationToken ct)
    {
        DateTime sinceUtc = DateTime.UtcNow.AddHours(-1);
        int recent = await db.Matches.AsNoTracking().CountAsync(
            m => m.TeamAId == teamId &&
                 (m.Kind == PlaygroundKinds.OpenChallenge || m.Kind == PlaygroundKinds.PlayerNpc) &&
                 m.CreatedUtc >= sinceUtc &&
                 m.Status != "failed", ct);
        if (recent >= hourlyLimit)
            throw new ArgumentException($"本队近 1 小时游乐场切磋已达上限（{hourlyLimit} 场/小时），请稍后再试。");
    }

    private static (int WinnerTeam, int[] TotalHalf)? ReadSimpleOutcome(ContestPaths paths, ContestMatch match) =>
        ReadSimpleOutcome(paths, match.Id, match.ResultDirectory, match.Status);

    private static (int WinnerTeam, int[] TotalHalf)? ReadSimpleOutcome(ContestPaths paths, string matchId, string resultDir, string status)
    {
        if (status != "completed" || string.IsNullOrEmpty(resultDir)) return null;
        try
        {
            string file = paths.File(resultDir, "series.result.json");
            if (!File.Exists(file)) return null;
            var raw = ContestJson.Read<TuringSignalRelay.RelaySeriesResult>(file);
            if (raw?.totalScoreHalfPoints is not { Length: 2 }) return null;
            return (raw.winnerTeam, raw.totalScoreHalfPoints);
        }
        catch { return null; }
    }

    private static MysteryCommentaryRecord? ReadMysteryCommentary(ContestPaths paths, ContestMatch match) =>
        ReadMysteryCommentary(paths, match.ResultDirectory);

    private static MysteryCommentaryRecord? ReadMysteryCommentary(ContestPaths paths, string resultDir)
    {
        if (string.IsNullOrEmpty(resultDir)) return null;
        try
        {
            string file = paths.File(resultDir, "mystery-commentary.json");
            if (!File.Exists(file)) return null;
            return ContestJson.Read<MysteryCommentaryRecord>(file);
        }
        catch { return null; }
    }

    private readonly record struct TeamCtx(string UserId, string? TeamId, bool IsJudge, bool Eligible, bool IsCaptain);

    private static async Task<TeamCtx?> LoadTeamContextAsync(HttpContext http, UserManager<ContestUser> users, ContestDb db, CancellationToken ct)
    {
        var account = await users.GetUserAsync(http.User);
        if (account is null) return null;
        bool isJudge = http.User.IsInRole("Judge");
        if (isJudge || string.IsNullOrEmpty(account.TeamId) || account.TeamId == OfficialAiOperations.TeamId)
            return new(account.Id, account.TeamId, isJudge, false, false);

        var team = await db.Teams.AsNoTracking().SingleOrDefaultAsync(t => t.Id == account.TeamId, ct);
        if (team is null || team.Disqualified)
            return new(account.Id, account.TeamId, false, false, false);

        bool isCaptain = string.Equals(team.CaptainUserId, account.Id, StringComparison.Ordinal);
        return new(account.Id, team.Id, false, true, isCaptain);
    }

    private static async Task<IResult> RunSerializableAsync(
        IServiceScopeFactory scopes,
        CancellationToken ct,
        Func<ContestDb, ContestOperations, CancellationToken, Task<object>> action)
    {
        for (int attempt = 0; ; attempt++)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ContestDb>();
            var contests = scope.ServiceProvider.GetRequiredService<ContestOperations>();
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                object result = await action(db, contests, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(result);
            }
            catch (Exception ex) when (IsTxConflict(ex))
            {
                if (attempt >= 2) return Results.Conflict(new { error = "并发请求冲突，请稍后重试。" });
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
            catch (UnauthorizedAccessException) { return Results.Json(new { error = "当前账号无权执行此操作。" }, statusCode: 403); }
            catch (KeyNotFoundException) { return Results.NotFound(new { error = "记录不存在。" }); }
            catch (DbUpdateException) { return Results.Conflict(new { error = "请求发生冲突，请刷新后重试。" }); }
            await Task.Delay(30 * (attempt + 1), ct);
        }
    }

    private static bool IsTxConflict(Exception ex)
    {
        for (Exception? cur = ex; cur != null; cur = cur.InnerException)
            if (cur is Npgsql.PostgresException { SqlState: "40001" or "40P01" } ||
                cur is Microsoft.Data.Sqlite.SqliteException { SqliteErrorCode: 5 or 6 })
                return true;
        return false;
    }
}
