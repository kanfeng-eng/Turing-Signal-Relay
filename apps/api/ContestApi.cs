using TuringSignalRelay.Contest;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed record MatchRequest(string TeamASubmissionId, string TeamBSubmissionId, int Seed, string RequestKey);

public static class ContestApi
{
    private static bool CanView(ClaimsPrincipal user, ContestUser? account, ContestMatch match, bool allowPublicOfficial = false) =>
        MatchPrivacy.CanView(user, account?.TeamId, match, allowPublicOfficial);

    public static void Map(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api/matches") ||
                context.Request.Path.StartsWithSegments("/Results"))
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers.CacheControl = "private, no-store";
                    return Task.CompletedTask;
                });
            await next(context);
        });
        app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "relay-contest" }));
        app.MapGet("/api/csrf", (HttpContext context, IAntiforgery antiforgery) =>
            Results.Ok(new { token = antiforgery.GetAndStoreTokens(context).RequestToken })).RequireAuthorization();
        app.MapGet("/api/submissions/activity-heatmap", async (string? teamId, HttpContext context,
            UserManager<ContestUser> users, ContestDb db) =>
        {
            context.Response.Headers.CacheControl = "private, no-store";
            var account = await users.GetUserAsync(context.User);
            if (account == null) return Results.Forbid();
            string scope;
            if (context.User.IsInRole("Judge"))
            {
                if (string.IsNullOrWhiteSpace(teamId)) return Results.BadRequest(new { error = "请选择要查看的队伍。" });
                if (teamId.Length > 128 || !await db.Teams.AsNoTracking().AnyAsync(x => x.Id == teamId, context.RequestAborted))
                    return Results.NotFound();
                scope = teamId;
            }
            else
            {
                if (account.TeamId is not { Length: > 0 } own || (!string.IsNullOrEmpty(teamId) && teamId != own))
                    return Results.Forbid();
                scope = own;
            }
            return Results.Ok(await SubmissionActivity.ReadAsync(db, scope, DateTime.UtcNow, context.RequestAborted));
        }).RequireAuthorization();
        app.MapGet("/api/submissions", async (ClaimsPrincipal user, UserManager<ContestUser> users, ContestDb db) => {
            var account = await users.GetUserAsync(user);
            return Results.Ok(await db.Submissions.AsNoTracking().Where(x => user.IsInRole("Judge") || x.TeamId == account!.TeamId).OrderByDescending(x => x.CreatedUtc).Take(100).ToListAsync());
        }).RequireAuthorization();
        app.MapPost("/api/submissions", async (HttpContext context, UserManager<ContestUser> users, IAntiforgery antiforgery, ContestDb db, ContestOperations operations) => {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
                var account = await users.GetUserAsync(context.User);
                if (account?.TeamId == null) return Results.Forbid();
                if (PracticeQuotaGuard.CheckSubmissionFreeze(context) is { } frozen)
                    return frozen;
                if (await PracticeQuotaGuard.CheckSubmissionQuotaAsync(context, db, account.TeamId, context.RequestAborted) is { } throttled)
                    return throttled;
                var form = await context.Request.ReadFormAsync(context.RequestAborted);
                var file = form.Files.GetFile("source");
                if (form.Files.Count != 1 || file == null || file.FileName != "ai.cpp") return Results.BadRequest(new { error = "请上传一个名为ai.cpp的源文件。" });
                await using var input = file.OpenReadStream();
                var result = await operations.SubmitAsync(account.TeamId, form["note"].ToString(), input, context.RequestAborted, uploaderUserId: account.Id);
                return Results.Accepted("/api/submissions/" + result.Id, result);
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "请刷新页面后重试。" }); }
            catch (ArgumentException error) { return Results.BadRequest(new { error = error.Message }); }
        }).RequireAuthorization().DisableAntiforgery();
        app.MapGet("/api/submissions/{id}", async (string id, ClaimsPrincipal user, UserManager<ContestUser> users, ContestDb db) => {
            var item = await db.Submissions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
            var account = await users.GetUserAsync(user);
            return item == null || (!user.IsInRole("Judge") && item.TeamId != account?.TeamId) ? Results.NotFound() : Results.Ok(item);
        }).RequireAuthorization();
        app.MapGet("/api/submissions/{id}/source", async (string id, ClaimsPrincipal user, UserManager<ContestUser> users, ContestDb db, ContestPaths paths, CancellationToken cancellation) => {
            var item = await db.Submissions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
            var account = await users.GetUserAsync(user);
            if (item == null || (!user.IsInRole("Judge") && item.TeamId != account?.TeamId)) return Results.NotFound();
            try
            {
                byte[] bytes = await SourceScanner.ReadSourceAsync(paths, item, cancellation);
                return Results.File(bytes, "text/plain; charset=utf-8", "ai.cpp");
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return Results.NotFound(); }
            catch (InvalidDataException) { return Results.Problem("源码校验失败。"); }
            catch (IOException) { return Results.Problem("源码文件暂时不可用。", statusCode: StatusCodes.Status503ServiceUnavailable); }
        }).RequireAuthorization();
        app.MapPost("/api/matches", async (MatchRequest request, HttpContext context, IAntiforgery antiforgery, ContestOperations operations) => {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
                var match = await operations.CreateMatchAsync(request.TeamASubmissionId, request.TeamBSubmissionId, request.Seed, request.RequestKey, context.RequestAborted);
                return Results.Accepted("/api/matches/" + match.Id, match);
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "请刷新页面后重试。" }); }
            catch (ArgumentException error) { return Results.BadRequest(new { error = error.Message }); }
        }).RequireAuthorization(policy => policy.RequireRole("Judge"));
        app.MapGet("/api/matches", async (ClaimsPrincipal user, UserManager<ContestUser> users, ContestDb db, ContestPaths paths) => {
            var account = await users.GetUserAsync(user);
            bool isJudge = user.IsInRole("Judge");
            string? ownTeamId = account?.TeamId;
            if (!isJudge && string.IsNullOrEmpty(ownTeamId)) return Results.Ok(Array.Empty<object>());
            var allowed = db.Matches.AsNoTracking().Where(x =>
                isJudge ||
                x.TeamAId == ownTeamId ||
                (x.TeamBId == ownTeamId &&
                    x.Kind != PlaygroundKinds.MysteryBox &&
                    x.Kind != PlaygroundKinds.PlayerNpc &&
                    x.Kind != PlaygroundKinds.OpenChallenge));
            List<ContestMatch> matches;
            if (isJudge)
            {
                matches = await allowed.OrderByDescending(x => x.CreatedUtc).Take(100).ToListAsync();
            }
            else
            {
                // Cap autonomous evo-hunt entries at <=10 so user-initiated matches are never evicted from the 100-row list!
                var userMatches = await allowed.Where(x => x.EventName != OfficialAiOperations.EvoHuntEvent)
                    .OrderByDescending(x => x.CreatedUtc).Take(90).ToListAsync();
                var huntMatches = await allowed.Where(x => x.EventName == OfficialAiOperations.EvoHuntEvent)
                    .OrderByDescending(x => x.CreatedUtc).Take(10).ToListAsync();
                matches = userMatches.Concat(huntMatches).OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id).Take(100).ToList();
            }
            var labels = await MatchVersionLabels.LoadAsync(db, matches.SelectMany(x => new[] { x.TeamASubmissionId, x.TeamBSubmissionId }));
            var teamIds = matches.SelectMany(x => new[] { x.TeamAId, x.TeamBId }).Distinct().ToArray();
            var teamNames = teamIds.Length == 0
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : await db.Teams.AsNoTracking().Where(x => teamIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name);
            return Results.Ok(matches.Select(x => MatchReadView(x, labels, teamNames,
                outcome: ReadListOutcomeCached(paths, x), isJudge: isJudge, viewerTeamId: ownTeamId)));
        }).RequireAuthorization();
        app.MapGet("/api/matches/{id}", async (string id, ClaimsPrincipal user, UserManager<ContestUser> users, ContestDb db, ContestPaths paths, IConfiguration config, CancellationToken cancellation) => {
            var match = await db.Matches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
            var account = await users.GetUserAsync(user);
            bool isJudge = user.IsInRole("Judge");
            string? viewerTeam = account?.TeamId;
            bool publicOfficial = PreliminaryApi.IsPublicEnabled(config);
            if (match == null || !CanView(user, account, match, publicOfficial)) return Results.NotFound();
            bool redactMystery = !isJudge && PlaygroundKinds.IsMysteryBox(match.Kind);
            bool redactAnonOpen = !isJudge && PlaygroundKinds.IsOpenChallenge(match.Kind) &&
                PlaygroundKinds.TryParseOpenChallengeAnonAlias(match.RoundName, out _) &&
                viewerTeam != match.TeamBId;
            object? result = null;
            MysteryCommentaryRecord? mysteryCommentary = null;
            bool hasDecisiveRound = false;
            if (match.Status == "completed")
            {
                if (redactMystery)
                {
                    try
                    {
                        string commPath = paths.File(match.ResultDirectory, "mystery-commentary.json");
                        if (File.Exists(commPath))
                            mysteryCommentary = await ContestJson.ReadAsync<MysteryCommentaryRecord>(commPath, cancellation);
                    }
                    catch (Exception error) when (error is IOException or InvalidDataException or JsonException)
                    {
                        mysteryCommentary = null;
                    }
                }
                else
                {
                    try
                    {
                        var raw = await ContestJson.ReadAsync<TuringSignalRelay.RelaySeriesResult>(paths.File(match.ResultDirectory, "series.result.json"), cancellation);
                        if (raw == null) throw new InvalidDataException("Invalid match result.");
                        hasDecisiveRound = raw.decisiveGame != null;
                        result = MatchPrivacy.CanReadFull(user, viewerTeam, match) ? raw : MatchPrivacy.ScoreSummary(raw);
                    }
                    catch (Exception error) when (error is IOException or InvalidDataException or JsonException)
                    {
                        return Results.Problem("比赛结果文件暂时不可用。", statusCode: StatusCodes.Status503ServiceUnavailable);
                    }
                }
            }
            var labels = await MatchVersionLabels.LoadAsync(db, [match.TeamASubmissionId, match.TeamBSubmissionId], cancellation);
            var detailTeamIds = new[] { match.TeamAId, match.TeamBId }.Distinct().ToArray();
            var teamNames = await db.Teams.AsNoTracking().Where(x => detailTeamIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, cancellation);
            object[] rounds = redactMystery
                ? []
                : Enumerable.Range(1, 3).Where(game => MatchPrivacy.ValidGame(match, game) && (game < 3 || hasDecisiveRound)).Select(game =>
                {
                    int red = RoundSeats.RedSeat(match, game);
                    int? ownSide = MatchPrivacy.OwnSide(match, viewerTeam, game);
                    string? downloadRoot = ownSide.HasValue && match.Status == "completed" ? "/api/matches/" + Uri.EscapeDataString(match.Id) : null;
                    string redLabel = red == 0
                        ? MatchVersionLabels.Get(labels, match.TeamASubmissionId)
                        : (redactAnonOpen ? "匿名版本" : MatchVersionLabels.Get(labels, match.TeamBSubmissionId));
                    string blueLabel = red == 0
                        ? (redactAnonOpen ? "匿名版本" : MatchVersionLabels.Get(labels, match.TeamBSubmissionId))
                        : MatchVersionLabels.Get(labels, match.TeamASubmissionId);
                    return (object)new
                    {
                        game, ownSide, redSeat = red == 0 ? "A" : "B", blueSeat = red == 0 ? "B" : "A",
                        redVersionLabel = redLabel,
                        blueVersionLabel = blueLabel,
                        viewReplayUrl = match.Status == "completed" ? $"/api/matches/{Uri.EscapeDataString(match.Id)}/view-replay/{game}" : null,
                        ownLogUrl = downloadRoot == null ? null : $"{downloadRoot}/logs/{game}/download",
                        ownReplayUrl = downloadRoot == null ? null : $"{downloadRoot}/own-replay/{game}/download"
                    };
                }).ToArray();
            bool isParticipantOrJudge = isJudge ||
                (viewerTeam is { Length: > 0 } && (viewerTeam == match.TeamAId || viewerTeam == match.TeamBId));
            return Results.Ok(new
            {
                match = MatchReadView(match, labels, teamNames, redactPrivateMeta: !isParticipantOrJudge,
                    outcome: redactMystery ? ReadListOutcomeCached(paths, match) : null, isJudge: isJudge, viewerTeamId: viewerTeam),
                result,
                rounds,
                mysteryCommentary
            });
        }).RequireAuthorization();
        app.MapGet("/api/matches/{id}/view-replay/{game:int}", async (string id, int game, HttpContext context,
            UserManager<ContestUser> users, ContestDb db, ContestPaths paths, IConfiguration config, bool? download) => {
                var match = await db.Matches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, context.RequestAborted);
                var account = await users.GetUserAsync(context.User);
                bool publicOfficial = PreliminaryApi.IsPublicEnabled(config);
                if (match == null || !CanView(context.User, account, match, publicOfficial)) return Results.NotFound();
                if (!MatchPrivacy.CanAccessReplayOrLogs(context.User, match)) return Results.Forbid();
                if (!MatchPrivacy.ValidGame(match, game)) return Results.BadRequest();
                bool canFull = MatchPrivacy.CanReadFull(context.User, account?.TeamId, match);
                bool canPublic = MatchPrivacy.CanSpectateOfficial(context.User, match, publicOfficial);
                int? side = canFull ? null : MatchPrivacy.OwnSide(match, account?.TeamId, game);
                if (side == null && !canFull && !canPublic) return Results.Forbid();
                if (download == true && side == null) return Results.Forbid();
                context.Response.Headers.CacheControl = "private, no-store";
                return await ViewReplay.ReadAsync(paths, match, game, side, context.RequestAborted, download == true);
        }).RequireAuthorization();
        app.MapGet("/api/matches/{id}/public-replay/{game:int}", async (string id, int game, HttpContext context,
            UserManager<ContestUser> users, ContestDb db, ContestPaths paths, IConfiguration config) => {
                var match = await db.Matches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, context.RequestAborted);
                var account = await users.GetUserAsync(context.User);
                bool publicOfficial = PreliminaryApi.IsPublicEnabled(config);
                if (match == null || !CanView(context.User, account, match, publicOfficial)) return Results.NotFound();
                if (!MatchPrivacy.CanAccessReplayOrLogs(context.User, match)) return Results.Forbid();
                if (!MatchPrivacy.ValidGame(match, game)) return Results.BadRequest();
                if (!MatchPrivacy.CanReadFull(context.User, account?.TeamId, match) && !MatchPrivacy.CanSpectateOfficial(context.User, match, publicOfficial))
                    return Results.Forbid();
                context.Response.Headers.CacheControl = "private, no-store";
                return await ViewReplay.ReadPublic3dAsync(paths, match, game, context.RequestAborted);
        }).RequireAuthorization();
        app.MapGet("/api/matches/{id}/own-replay/{game:int}/download", async (string id, int game, HttpContext context,
            UserManager<ContestUser> users, ContestDb db, ContestPaths paths) => {
                var match = await db.Matches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, context.RequestAborted);
                var account = await users.GetUserAsync(context.User);
                if (match == null || !CanView(context.User, account, match)) return Results.NotFound();
                if (!MatchPrivacy.CanAccessReplayOrLogs(context.User, match)) return Results.Forbid();
                if (!MatchPrivacy.ValidGame(match, game)) return Results.BadRequest();
                if (MatchPrivacy.OwnSide(match, account?.TeamId, game) is not int side) return Results.Forbid();
                context.Response.Headers.CacheControl = "private, no-store";
                return await ViewReplay.ReadAsync(paths, match, game, side, context.RequestAborted, download: true);
        }).RequireAuthorization();
        app.MapGet("/api/matches/{id}/artifacts", async (string id, ClaimsPrincipal user, UserManager<ContestUser> users, ContestDb db) => {
            var match = await db.Matches.SingleOrDefaultAsync(x => x.Id == id);
            if (match == null || !CanView(user, await users.GetUserAsync(user), match)) return Results.NotFound();
            if (!MatchPrivacy.CanAccessReplayOrLogs(user, match)) return Results.Forbid();
            if (!MatchPrivacy.CanReadFull(user, (await users.GetUserAsync(user))?.TeamId, match)) return Results.Forbid();
            return Results.Ok(await db.Artifacts.Where(x => x.MatchId == id).Select(x => new { x.Name, x.Sha256, x.Bytes }).ToListAsync());
        }).RequireAuthorization();
        app.MapGet("/api/matches/{id}/artifacts/{name}", async (string id, string name, ClaimsPrincipal user, UserManager<ContestUser> users, ContestDb db, ContestPaths paths, CancellationToken cancellation) => {
            var match = await db.Matches.SingleOrDefaultAsync(x => x.Id == id);
            if (match == null || !CanView(user, await users.GetUserAsync(user), match)) return Results.NotFound();
            if (!MatchPrivacy.CanAccessReplayOrLogs(user, match)) return Results.Forbid();
            if (!MatchPrivacy.CanReadFull(user, (await users.GetUserAsync(user))?.TeamId, match)) return Results.Forbid();
            var artifact = await db.Artifacts.SingleOrDefaultAsync(x => x.MatchId == id && x.Name == name);
            if (artifact == null) return Results.NotFound();
            FileStream? stream = null;
            try
            {
                stream = new FileStream(paths.File(artifact.RelativePath), FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
                if (stream.Length != artifact.Bytes || Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellation)) != artifact.Sha256)
                    return Results.Problem("比赛产物校验失败。");
                stream.Position = 0;
                var download = Results.File(stream, "application/json", name + ".json");
                stream = null; // ASP.NET closes the stream after writing the response.
                return download;
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return Results.NotFound(); }
            catch (IOException) { return Results.Problem("比赛产物暂时不可用。", statusCode: StatusCodes.Status503ServiceUnavailable); }
            finally { if (stream != null) await stream.DisposeAsync(); }
        }).RequireAuthorization();
        app.MapPost("/api/matches/{id}/spectator-token", async (string id, HttpContext context, UserManager<ContestUser> users, ContestDb db, IAntiforgery antiforgery, IDataProtectionProvider protection) => {
            try { await antiforgery.ValidateRequestAsync(context); }
            catch (AntiforgeryValidationException) { return Results.BadRequest(); }
            var match = await db.Matches.SingleOrDefaultAsync(x => x.Id == id);
            if (match == null || !CanView(context.User, await users.GetUserAsync(context.User), match)) return Results.NotFound();
            if (!MatchPrivacy.CanAccessReplayOrLogs(context.User, match)) return Results.Forbid();
            if (!MatchPrivacy.CanReadFull(context.User, (await users.GetUserAsync(context.User))?.TeamId, match)) return Results.Forbid();
            string token = protection.CreateProtector(MatchPrivacy.SnapshotProtector).ToTimeLimitedDataProtector().Protect(id, TimeSpan.FromHours(1));
            return Results.Ok(new { token, expiresInSeconds = 3600 });
        }).RequireAuthorization();
        app.MapGet("/api/matches/{id}/logs/{game:int}/own", (string id, int game, HttpContext context,
            UserManager<ContestUser> users, ContestDb db, ContestPaths paths) =>
            ReadLogsAsync(id, game, null, context, users, db, paths)).RequireAuthorization();
        app.MapGet("/api/matches/{id}/logs/{game:int}/{side:int}", (string id, int game, int side, HttpContext context,
            UserManager<ContestUser> users, ContestDb db, ContestPaths paths) =>
            ReadLogsAsync(id, game, side, context, users, db, paths)).RequireAuthorization();
        app.MapGet("/api/matches/{id}/logs/{game:int}/download", (string id, int game, HttpContext context,
            UserManager<ContestUser> users, ContestDb db, ContestPaths paths) =>
            ReadLogsAsync(id, game, null, context, users, db, paths, download: true)).RequireAuthorization();
        app.MapGet("/api/matches/{id}/snapshot", async (string id, int? game, HttpContext context, UserManager<ContestUser> users, ContestDb db, ContestPaths paths, IDataProtectionProvider protection) => {
            var match = await db.Matches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
            if (match == null) return Results.NotFound();
            if (!MatchPrivacy.CanAccessReplayOrLogs(context.User, match)) return Results.Forbid();
            bool allowed = MatchPrivacy.CanReadFull(context.User, (await users.GetUserAsync(context.User))?.TeamId, match);
            string bearer = context.Request.Headers.Authorization.ToString();
            if (!allowed && bearer.StartsWith("Bearer ", StringComparison.Ordinal))
            {
                try { allowed = protection.CreateProtector(MatchPrivacy.SnapshotProtector).ToTimeLimitedDataProtector().Unprotect(bearer[7..]) == id; }
                catch (System.Security.Cryptography.CryptographicException) { }
            }
            if (!allowed) return Results.Unauthorized();
            if (match.Status == "disqualified") return Results.StatusCode(StatusCodes.Status410Gone);
            if (game is < 1 or > 3 || (game == 3 && !TuringSignalRelay.RelayDuelDefinition.UsesDecisiveGame(match.SeriesRulesVersion))) return Results.BadRequest();
            if (match.ResultDirectory.Length == 0) return Results.Accepted();
            for (int pass=0; pass<2; pass++)
            {
                string file=EvaluationAttemptPaths.SnapshotReadPath(paths,match,game??1);
                try
                {
                    var snap=await ContestJson.ReadAsync<TuringSignalRelay.ObserverSnapshotResponse>(file,context.RequestAborted);
                    return Results.Json(snap,ContestJson.Options);
                }
                catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
                {
                    // A valid staged snapshot can move between selection and read.
                    if (match.Status!="running") break;
                }
            }
            return Results.Accepted();
        });
    }

    private sealed record MatchListOutcome(int? WinnerTeam, int[] TotalScoreHalfPoints, string Decision);
    private static readonly ConcurrentDictionary<string, MatchListOutcome> ListOutcomeCache = new(StringComparer.Ordinal);

    private static MatchListOutcome? ReadListOutcomeCached(ContestPaths paths, ContestMatch match)
    {
        if (match.Status != "completed" || string.IsNullOrEmpty(match.ResultDirectory)) return null;
        string key = match.Id + "|" + match.ResultDirectory;
        if (ListOutcomeCache.TryGetValue(key, out var cached)) return cached;
        try
        {
            string file = paths.File(match.ResultDirectory, "series.result.json");
            if (!File.Exists(file)) return null;
            var raw = ContestJson.Read<TuringSignalRelay.RelaySeriesResult>(file);
            if (raw?.totalScoreHalfPoints is not { Length: 2 }) return null;
            int? winner = raw.winnerTeam is 0 or 1 ? raw.winnerTeam : null;
            var outcome = new MatchListOutcome(winner, raw.totalScoreHalfPoints, raw.decision ?? "");
            ListOutcomeCache[key] = outcome;
            return outcome;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException)
        {
            return null;
        }
    }

    // Practice RequestKey is the invitation ID; no reader needs it to show a match.
    private static object MatchReadView(ContestMatch item, IReadOnlyDictionary<string, string> labels,
        IReadOnlyDictionary<string, string> teamNames, bool redactPrivateMeta = false, MatchListOutcome? outcome = null,
        bool isJudge = false, string? viewerTeamId = null)
    {
        bool redactMystery = !isJudge && PlaygroundKinds.IsMysteryBox(item.Kind);
        string anonAlias = "";
        bool redactAnonOpen = !isJudge && PlaygroundKinds.IsOpenChallenge(item.Kind) &&
            PlaygroundKinds.TryParseOpenChallengeAnonAlias(item.RoundName, out anonAlias) &&
            viewerTeamId != item.TeamBId;
        string rarity = redactMystery ? PlaygroundKinds.ParseMysteryRarity(item.RoundName) : "";

        string teamBId = redactMystery ? "" : (redactAnonOpen ? "anon:" + anonAlias : item.TeamBId);
        string teamBSubId = redactMystery || redactAnonOpen ? "" : item.TeamBSubmissionId;
        string teamBName = redactMystery
            ? $"盲盒对手 [{rarity}]"
            : (redactAnonOpen ? PlaygroundKinds.FormatAnonName(anonAlias!) : teamNames.GetValueOrDefault(item.TeamBId, ""));
        string teamBLabel = redactMystery
            ? "加密频段"
            : (redactAnonOpen ? "匿名版本" : MatchVersionLabels.Get(labels, item.TeamBSubmissionId));

        return new
        {
            item.Id,
            item.TeamASubmissionId,
            TeamBSubmissionId = teamBSubId,
            item.TeamAId,
            TeamBId = teamBId,
            Seed = redactMystery ? 0 : item.Seed,
            teamAName = teamNames.GetValueOrDefault(item.TeamAId, ""),
            teamBName,
            teamAVersionLabel = MatchVersionLabels.Get(labels, item.TeamASubmissionId),
            teamBVersionLabel = teamBLabel,
            item.SeriesRulesVersion,
            DecisiveAttackerTeam = redactMystery ? 0 : item.DecisiveAttackerTeam,
            requestKey = redactPrivateMeta || redactMystery || item.Kind == "practice" ? null : item.RequestKey,
            item.Status,
            diagnostic = redactPrivateMeta ? "" : (redactMystery && item.Status == "completed" ? "加密盲盒结算完成。" : item.Diagnostic),
            resultDirectory = redactPrivateMeta || redactMystery ? "" : item.ResultDirectory,
            item.Kind,
            item.ScheduledUtc,
            item.EventName,
            item.RoundName,
            item.CreatedUtc,
            item.Attempts,
            winnerTeam = outcome?.WinnerTeam,
            totalScoreHalfPoints = redactMystery ? null : outcome?.TotalScoreHalfPoints,
            decision = redactMystery ? "" : outcome?.Decision
        };
    }

    private static async Task<IResult> ReadLogsAsync(string id, int game, int? side, HttpContext context,
        UserManager<ContestUser> users, ContestDb db, ContestPaths paths, bool download = false)
    {
        var match = await db.Matches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, context.RequestAborted);
        var user = await users.GetUserAsync(context.User);
        if (match == null || !MatchPrivacy.CanView(context.User, user?.TeamId, match)) return Results.NotFound();
        if (!MatchPrivacy.CanAccessReplayOrLogs(context.User, match)) return Results.Forbid();
        if (!MatchPrivacy.ValidGame(match, game) || side is < 0 or > 1) return Results.BadRequest();
        int? own = MatchPrivacy.OwnSide(match, user?.TeamId, game);
        int? selected = side ?? own;
        if (selected == null || (!MatchPrivacy.CanReadFull(context.User, user?.TeamId, match) && selected != own))
            return Results.Forbid();
        // An atomic attempt can already be in its final directory before the result is registered.
        // Only a completed match (including contestant forfeits) publishes per-side logs.
        if (match.Status != "completed" || match.ResultDirectory.Length == 0) return Results.NotFound();
        string file = paths.File(match.ResultDirectory, "game-" + game, "ai-" + selected + ".stderr.txt");
        if (!File.Exists(file)) return Results.NotFound();
        context.Response.Headers.CacheControl = "private, no-store";
        return Results.File(await File.ReadAllBytesAsync(file, context.RequestAborted), "text/plain; charset=utf-8",
            fileDownloadName: download ? $"game-{game}-own-ai.stderr.txt" : null);
    }
}
