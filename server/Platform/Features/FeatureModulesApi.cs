using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform.Features;

public sealed record DossierApiRequest(
    string Email,
    string? GitHubPr,
    bool AllowPublicHighlightAttribution,
    bool AllowDossierEmailDelivery);

public sealed record ArchiveSeasonRequest(string? SeasonLabel);

/// <summary>
/// Decoupled Minimal API endpoints for the 4 Milestone-3 platform feature modules.
/// Mapped cleanly from Program.cs without modifying existing ContestApi routes.
/// </summary>
public static class FeatureModulesApi
{
    public static void Map(WebApplication app)
    {
        // Module 1: Submission Activity Heatmap (date x hour only, zero map coordinates)
        app.MapGet("/api/submissions/activity-heatmap", async (
            string? teamId,
            ClaimsPrincipal user,
            UserManager<ContestUser> users,
            ContestDb db,
            SubmissionHeatmapService heatmap,
            CancellationToken ct) =>
        {
            var account = await users.GetUserAsync(user);
            bool isJudge = user.IsInRole("Judge");
            string? scopeTeamId = isJudge ? (string.IsNullOrWhiteSpace(teamId) ? null : teamId) : account?.TeamId;
            if (!isJudge && string.IsNullOrWhiteSpace(scopeTeamId)) return Results.Forbid();

            string scopeLabel = scopeTeamId == null
                ? "全赛池提交活跃度"
                : (await db.Teams.AsNoTracking().Where(x => x.Id == scopeTeamId).Select(x => x.Name).FirstOrDefaultAsync(ct) ?? scopeTeamId);

            return Results.Ok(await heatmap.BuildAsync(scopeTeamId, scopeLabel, maxDays: 14, ct));
        }).RequireAuthorization();

        // Module 2: Season Dossier Email & PR# Registration (strictly auth-bound to current team)
        app.MapGet("/api/dossier", async (
            ClaimsPrincipal user,
            UserManager<ContestUser> users,
            DossierRegistrationService dossier,
            CancellationToken ct) =>
        {
            var account = await users.GetUserAsync(user);
            if (string.IsNullOrWhiteSpace(account?.TeamId)) return Results.Forbid();
            var rec = await dossier.GetForTeamAsync(account.TeamId, ct);
            return Results.Ok(new { registered = rec != null, registration = rec });
        }).RequireAuthorization();

        app.MapPost("/api/dossier", async (
            DossierApiRequest request,
            HttpContext context,
            UserManager<ContestUser> users,
            ContestDb db,
            IAntiforgery antiforgery,
            DossierRegistrationService dossier) =>
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
                var account = await users.GetUserAsync(context.User);
                if (string.IsNullOrWhiteSpace(account?.TeamId)) return Results.Forbid();
                string teamName = await db.Teams.AsNoTracking()
                    .Where(x => x.Id == account.TeamId)
                    .Select(x => x.Name)
                    .FirstOrDefaultAsync(context.RequestAborted) ?? account.TeamId;
                var saved = await dossier.SaveForTeamAsync(
                    account.TeamId,
                    teamName,
                    account.Id,
                    new DossierUpdateInput(
                        request.Email,
                        request.GitHubPr,
                        request.AllowPublicHighlightAttribution,
                        request.AllowDossierEmailDelivery),
                    context.RequestAborted);
                return Results.Ok(saved);
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "请刷新页面后重试。" }); }
            catch (ArgumentException error) { return Results.BadRequest(new { error = error.Message }); }
        }).RequireAuthorization();

        app.MapGet("/api/judge/dossier-export", async (
            DossierRegistrationService dossier,
            CancellationToken ct) =>
        {
            return Results.Ok(await dossier.ListAllForJudgeAsync(ct));
        }).RequireAuthorization(policy => policy.RequireRole("Judge"));

        // Module 3: One-Click Rematch & Pending Invitations
        app.MapGet("/api/invitations", async (
            ClaimsPrincipal user,
            UserManager<ContestUser> users,
            RematchService rematch,
            CancellationToken ct) =>
        {
            var account = await users.GetUserAsync(user);
            return Results.Ok(await rematch.ListPendingForTeamAsync(account?.TeamId, user.IsInRole("Judge"), ct));
        }).RequireAuthorization();

        app.MapPost("/api/matches/{id}/rematch", async (
            string id,
            HttpContext context,
            UserManager<ContestUser> users,
            IAntiforgery antiforgery,
            RematchService rematch) =>
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
                var account = await users.GetUserAsync(context.User);
                var outcome = await rematch.RematchFromMatchAsync(
                    id, account?.TeamId, context.User.IsInRole("Judge"), context.RequestAborted);
                return Results.Accepted(
                    outcome.MatchId != null ? "/api/matches/" + outcome.MatchId : "/api/invitations",
                    outcome);
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "请刷新页面后重试。" }); }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
            catch (ArgumentException error) { return Results.BadRequest(new { error = error.Message }); }
        }).RequireAuthorization();

        // Module 4: Official 6x3 Trial Matrix + Strictly Sanitized Anonymous Breakers Board
        app.MapGet("/api/trials/overview", async (
            ClaimsPrincipal user,
            UserManager<ContestUser> users,
            OfficialTrialService trials,
            CancellationToken ct) =>
        {
            var account = await users.GetUserAsync(user);
            // Public DTO strictly strips other teams' TeamId / TeamName / SubmissionId / MatchId!
            return Results.Ok(await trials.GetOverviewAsync(account?.TeamId, ct));
        }).RequireAuthorization();

        app.MapPost("/api/trials/challenge/{botKey}", async (
            string botKey,
            HttpContext context,
            UserManager<ContestUser> users,
            IAntiforgery antiforgery,
            OfficialTrialService trials) =>
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
                var account = await users.GetUserAsync(context.User);
                if (string.IsNullOrWhiteSpace(account?.TeamId)) return Results.Forbid();
                var match = await trials.ChallengeBotAsync(botKey, account.TeamId, context.RequestAborted);
                return Results.Accepted("/api/matches/" + match.Id, match);
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "请刷新页面后重试。" }); }
            catch (ArgumentException error) { return Results.BadRequest(new { error = error.Message }); }
        }).RequireAuthorization();

        app.MapGet("/api/judge/trials/breakers", async (
            OfficialTrialService trials,
            CancellationToken ct) =>
        {
            var (overview, judgeBreakers) = await trials.GetJudgeOverviewAsync(null, ct);
            return Results.Ok(new
            {
                seasonId = overview.SeasonId,
                seasonTitle = overview.SeasonTitle,
                boss = overview.Boss.Bot,
                breakers = judgeBreakers,
                archivedSeasons = overview.ArchivedSeasons
            });
        }).RequireAuthorization(policy => policy.RequireRole("Judge"));

        app.MapPost("/api/judge/trials/archive-season", async (
            ArchiveSeasonRequest? request,
            HttpContext context,
            IAntiforgery antiforgery,
            OfficialTrialService trials) =>
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
                string judgeId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "judge";
                var summary = await trials.ArchiveSeasonSnapshotAsync(request?.SeasonLabel, judgeId, context.RequestAborted);
                return Results.Ok(summary);
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "请刷新页面后重试。" }); }
        }).RequireAuthorization(policy => policy.RequireRole("Judge"));
    }
}
