#nullable enable
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public static class FinalEntryApi
{
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/final-entry", async (HttpContext ctx, ContestDb db, FinalEntryService svc) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            string uid = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
            bool isJudge = ctx.User.IsInRole("Judge");
            return Results.Ok(await svc.GetTeamViewAsync(db, uid, isJudge, ctx.RequestAborted));
        });

        api.MapPost("/final-entry", async (FinalEntrySelectRequest req, HttpContext ctx, IAntiforgery csrf,
            ContestDb db, FinalEntryService svc) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            if (ctx.User.IsInRole("Judge"))
                return Results.Forbid();
            string uid = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
            try
            {
                var updated = await svc.SelectTeamFinalAsync(db, uid, req.SubmissionId, ctx.RequestAborted);
                return Results.Ok(updated);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        var judge = app.MapGroup("/api/judge/final-entry")
            .RequireAuthorization(policy => policy.RequireRole("Judge"));

        judge.MapGet("/overview", async (HttpContext ctx, ContestDb db, FinalEntryService svc) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await svc.GetJudgeOverviewAsync(db, ctx.RequestAborted));
        });

        judge.MapPost("/config", async (FinalEntryConfigRequest req, HttpContext ctx, IAntiforgery csrf,
            ContestDb db, FinalEntryService svc) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            svc.UpdateConfig(req);
            return Results.Ok(await svc.GetJudgeOverviewAsync(db, ctx.RequestAborted));
        });

        judge.MapPost("/teams/{teamId}/override", async (string teamId, FinalEntryTeamOverrideRequest req,
            HttpContext ctx, IAntiforgery csrf, ContestDb db, FinalEntryService svc) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            string uid = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
            string uname = ctx.User.Identity?.Name ?? uid;
            try
            {
                return Results.Ok(await svc.JudgeOverrideTeamAsync(db, uid, uname, teamId, req, ctx.RequestAborted));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        judge.MapGet("/export.csv", async (HttpContext ctx, ContestDb db, FinalEntryService svc) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var (_, _, rows) = await svc.BuildJudgeRosterAsync(db, ctx.RequestAborted);
            string csv = FinalEntryService.BuildRosterCsv(rows);
            return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", "final-contest-roster.csv");
        });

        judge.MapGet("/export.json", async (HttpContext ctx, ContestDb db, FinalEntryService svc) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var (store, effFrozen, rows) = await svc.BuildJudgeRosterAsync(db, ctx.RequestAborted);
            var payload = new
            {
                exportedUtc = DateTime.UtcNow,
                deadlineUtc = store.DeadlineUtc,
                isFrozen = store.IsFrozen,
                effectivelyFrozen = effFrozen,
                totalActiveTeams = rows.Count,
                readyEntries = rows.Where(r => r.EffectiveSubmissionId != null).Select(r => new
                {
                    teamId = r.TeamId,
                    teamName = r.TeamName,
                    lockStatus = r.Status,
                    submissionId = r.EffectiveSubmissionId,
                    displayName = r.EffectiveDisplayName,
                    version = r.EffectiveVersion,
                    sourceHash = r.EffectiveSourceHash,
                    binaryHash = r.EffectiveBinaryHash
                }).ToArray()
            };
            return Results.Ok(payload);
        });
    }
}
