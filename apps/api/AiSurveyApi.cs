#nullable enable
using System.Globalization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed record AiSurveySubmitRequest(
    string WorkflowLevel,
    string AiCodeShare,
    string RewriteDepth,
    List<string>? PrimaryModels,
    Dictionary<string, string>? ModuleDivision,
    string LocalHarness,
    string CodePacking,
    string? BestHelpVsPitfall,
    string? TrueDifferentiator,
    bool CalibrationOptIn);

public sealed record AiSurveyConfigRequest(
    string Mode,
    DateTime? OpenAtUtc,
    DateTime? CloseAtUtc,
    string? TeaserNote);

internal static class AiSurveyApi
{
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/survey").RequireAuthorization();

        api.MapGet("/status", async (HttpContext http, UserManager<ContestUser> users, ContestDb db, AiSurveyService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var ct = http.RequestAborted;
            var cfg = svc.GetConfig();
            var nowUtc = DateTime.UtcNow;
            string effectiveState = AiSurveyService.ComputeEffectiveState(cfg, nowUtc);
            bool isJudge = http.User.IsInRole("Judge");

            string? userId = users.GetUserId(http.User);
            ContestUser? user = userId is null ? null : await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
            Team? team = user?.TeamId is { Length: > 0 } tid
                ? await db.Teams.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tid, ct)
                : null;

            bool eligible = !isJudge
                && team is not null
                && !team.Disqualified
                && !string.Equals(team.Id, OfficialAiOperations.TeamId, StringComparison.Ordinal);

            AiSurveyResponseEntry? myResponse = eligible && team is not null ? svc.GetTeamResponse(team.Id) : null;

            return Results.Ok(new
            {
                effectiveState,
                mode = cfg.Mode,
                openAtUtc = cfg.OpenAtUtc.HasValue ? DateTime.SpecifyKind(cfg.OpenAtUtc.Value, DateTimeKind.Utc) : (DateTime?)null,
                closeAtUtc = cfg.CloseAtUtc.HasValue ? DateTime.SpecifyKind(cfg.CloseAtUtc.Value, DateTimeKind.Utc) : (DateTime?)null,
                serverNowUtc = nowUtc,
                teaserNote = cfg.TeaserNote,
                eligible,
                isJudge,
                teamName = team?.Name ?? "",
                myResponse = myResponse is null ? null : new
                {
                    workflowLevel = myResponse.WorkflowLevel,
                    aiCodeShare = myResponse.AiCodeShare,
                    rewriteDepth = myResponse.RewriteDepth,
                    primaryModels = myResponse.PrimaryModels,
                    moduleDivision = myResponse.ModuleDivision,
                    localHarness = myResponse.LocalHarness,
                    codePacking = myResponse.CodePacking,
                    bestHelpVsPitfall = myResponse.BestHelpVsPitfall,
                    trueDifferentiator = myResponse.TrueDifferentiator,
                    calibrationOptIn = myResponse.CalibrationOptIn,
                    updatedByUsername = myResponse.UpdatedByUsername,
                    updatedUtc = DateTime.SpecifyKind(myResponse.UpdatedUtc, DateTimeKind.Utc)
                }
            });
        });

        api.MapPost("/submit", async (AiSurveySubmitRequest body, HttpContext http, IAntiforgery csrf,
            UserManager<ContestUser> users, ContestDb db, AiSurveyService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await csrf.IsRequestValidAsync(http))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            if (http.User.IsInRole("Judge"))
                return Results.Json(new { error = "裁判账号仅支持预览调研页面，不计入选手样本。" }, statusCode: 403);

            var ct = http.RequestAborted;
            string? userId = users.GetUserId(http.User);
            if (userId is null) return Results.Unauthorized();

            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
            if (user?.TeamId is not { Length: > 0 } teamId)
                return Results.Json(new { error = "当前账号未绑定参赛队伍，暂不可填写调研。" }, statusCode: 403);

            var team = await db.Teams.AsNoTracking().SingleOrDefaultAsync(t => t.Id == teamId, ct);
            if (team is null || team.Disqualified || string.Equals(team.Id, OfficialAiOperations.TeamId, StringComparison.Ordinal))
                return Results.Json(new { error = "当前队伍无权提交本调研。" }, statusCode: 403);

            var cfg = svc.GetConfig();
            string state = AiSurveyService.ComputeEffectiveState(cfg, DateTime.UtcNow);
            if (!string.Equals(state, "open", StringComparison.Ordinal))
            {
                string msg = state switch
                {
                    "upcoming" => "调研尚未到达开放时间，请稍后再来。",
                    "ended" => "本次协作调研已截止，感谢关注。",
                    _ => "调研暂未开放，请等待组委会开启通知。"
                };
                return Results.Json(new { error = msg, effectiveState = state }, statusCode: 409);
            }

            try
            {
                var saved = svc.UpsertResponse(
                    team.Id,
                    team.Name,
                    user.UserName ?? "",
                    body.WorkflowLevel,
                    body.AiCodeShare,
                    body.RewriteDepth,
                    body.PrimaryModels,
                    body.ModuleDivision,
                    body.LocalHarness,
                    body.CodePacking,
                    body.BestHelpVsPitfall,
                    body.TrueDifferentiator,
                    body.CalibrationOptIn);

                return Results.Ok(new
                {
                    saved = true,
                    updatedByUsername = saved.UpdatedByUsername,
                    updatedUtc = DateTime.SpecifyKind(saved.UpdatedUtc, DateTimeKind.Utc)
                });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).RequireRateLimiting("survey-submit");

        var judge = app.MapGroup("/api/judge/survey").RequireAuthorization(p => p.RequireRole("Judge"));

        judge.MapGet("/overview", async (HttpContext http, ContestDb db, AiSurveyService svc, PlaygroundService playground) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var ct = http.RequestAborted;
            var cfg = svc.GetConfig();
            var nowUtc = DateTime.UtcNow;
            string effectiveState = AiSurveyService.ComputeEffectiveState(cfg, nowUtc);
            var classified = await LoadClassifiedResponsesAsync(db, svc, ct);

            var formal = classified.Where(x => x.Cohort == "formal_61").OrderByDescending(x => x.Entry.UpdatedUtc).ToList();
            int exhibitionCount = classified.Count(x => x.Cohort == "exhibition");
            int otherCount = classified.Count(x => x.Cohort == "other_registered");
            int catalogTotal = playground.GetNpcCatalog().Teams.Count(t => !string.Equals(t.Tier, "exhibition", StringComparison.Ordinal));

            return Results.Ok(new
            {
                effectiveState,
                serverNowUtc = nowUtc,
                config = new
                {
                    mode = cfg.Mode,
                    openAtUtc = cfg.OpenAtUtc.HasValue ? DateTime.SpecifyKind(cfg.OpenAtUtc.Value, DateTimeKind.Utc) : (DateTime?)null,
                    closeAtUtc = cfg.CloseAtUtc.HasValue ? DateTime.SpecifyKind(cfg.CloseAtUtc.Value, DateTimeKind.Utc) : (DateTime?)null,
                    teaserNote = cfg.TeaserNote,
                    updatedUtc = DateTime.SpecifyKind(cfg.UpdatedUtc, DateTimeKind.Utc)
                },
                formalTotal = catalogTotal > 0 ? catalogTotal : 61,
                formalSubmittedCount = formal.Count,
                exhibitionSubmittedCount = exhibitionCount,
                otherSubmittedCount = otherCount,
                calibrationOptInCount = formal.Count(x => x.Entry.CalibrationOptIn),
                formalEntries = formal.Select(x => new
                {
                    teamName = x.Entry.TeamName,
                    rankTier = x.RankTier,
                    workflowLevel = x.Entry.WorkflowLevel,
                    aiCodeShare = x.Entry.AiCodeShare,
                    rewriteDepth = x.Entry.RewriteDepth,
                    calibrationOptIn = x.Entry.CalibrationOptIn,
                    updatedByUsername = x.Entry.UpdatedByUsername,
                    updatedUtc = DateTime.SpecifyKind(x.Entry.UpdatedUtc, DateTimeKind.Utc)
                }).ToArray()
            });
        });

        judge.MapPost("/config", async (AiSurveyConfigRequest body, HttpContext http, IAntiforgery csrf, AiSurveyService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await csrf.IsRequestValidAsync(http))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            try
            {
                var saved = svc.SaveConfig(body.Mode, body.OpenAtUtc, body.CloseAtUtc, body.TeaserNote);
                var nowUtc = DateTime.UtcNow;
                return Results.Ok(new
                {
                    effectiveState = AiSurveyService.ComputeEffectiveState(saved, nowUtc),
                    serverNowUtc = nowUtc,
                    config = new
                    {
                        mode = saved.Mode,
                        openAtUtc = saved.OpenAtUtc.HasValue ? DateTime.SpecifyKind(saved.OpenAtUtc.Value, DateTimeKind.Utc) : (DateTime?)null,
                        closeAtUtc = saved.CloseAtUtc.HasValue ? DateTime.SpecifyKind(saved.CloseAtUtc.Value, DateTimeKind.Utc) : (DateTime?)null,
                        teaserNote = saved.TeaserNote,
                        updatedUtc = DateTime.SpecifyKind(saved.UpdatedUtc, DateTimeKind.Utc)
                    }
                });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        judge.MapGet("/export.csv", async (HttpContext http, ContestDb db, AiSurveyService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            bool includeAll = string.Equals(http.Request.Query["scope"], "all", StringComparison.OrdinalIgnoreCase);
            var rows = await LoadClassifiedResponsesAsync(db, svc, http.RequestAborted);
            var filtered = includeAll
                ? rows.OrderBy(x => x.Entry.UpdatedUtc).ToList()
                : rows.Where(x => x.Cohort == "formal_61").OrderBy(x => x.Entry.UpdatedUtc).ToList();

            string stamp = DateTime.UtcNow.AddHours(8).ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
            string suffix = includeAll ? "all" : "formal61";
            byte[] csvBytes = svc.BuildCsvExport(filtered);
            return Results.File(csvBytes, "text/csv; charset=utf-8", $"tsr2026-ai-survey-{suffix}-{stamp}.csv");
        });

        judge.MapGet("/export.json", async (HttpContext http, ContestDb db, AiSurveyService svc) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            bool includeAll = string.Equals(http.Request.Query["scope"], "all", StringComparison.OrdinalIgnoreCase);
            var rows = await LoadClassifiedResponsesAsync(db, svc, http.RequestAborted);
            var filtered = includeAll
                ? rows.OrderBy(x => x.Entry.UpdatedUtc).ToList()
                : rows.Where(x => x.Cohort == "formal_61").OrderBy(x => x.Entry.UpdatedUtc).ToList();

            string stamp = DateTime.UtcNow.AddHours(8).ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
            string suffix = includeAll ? "all" : "formal61";
            byte[] jsonBytes = svc.BuildCanonicalJsonExport(filtered);
            return Results.File(jsonBytes, "application/json; charset=utf-8", $"tsr2026-ai-survey-{suffix}-{stamp}.json");
        });
    }

    private static async Task<List<(AiSurveyResponseEntry Entry, string Cohort, string RankTier)>> LoadClassifiedResponsesAsync(
        ContestDb db,
        AiSurveyService svc,
        CancellationToken ct)
    {
        var snap = svc.GetResponsesSnapshot();
        if (snap.Count == 0) return [];

        var teamIds = snap.Keys.ToArray();
        var teams = await db.Teams.AsNoTracking()
            .Where(t => teamIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, ct);
        var readyTeamIds = (await db.Submissions.AsNoTracking()
            .Where(s => teamIds.Contains(s.TeamId) && s.Status == "ready")
            .Select(s => s.TeamId)
            .Distinct()
            .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        var list = new List<(AiSurveyResponseEntry Entry, string Cohort, string RankTier)>(snap.Count);
        foreach (var (tid, entry) in snap)
        {
            bool dq = teams.TryGetValue(tid, out var t) && t.Disqualified;
            if (t is not null && !string.IsNullOrWhiteSpace(t.Name))
                entry.TeamName = t.Name;
            var (cohort, rankTier) = svc.ClassifyTeam(tid, readyTeamIds.Contains(tid), dq);
            if (cohort == "excluded") continue;
            list.Add((entry, cohort, rankTier));
        }
        return list;
    }
}
