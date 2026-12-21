using System.Net;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class WorkflowApi
{
    internal sealed record ReviewRequest(string? SubmissionId,string? Decision,string? Reason);
    internal sealed record TeamCreate(string? Name);
    internal static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        var judgeReviews = api.MapGroup("/judge/reviews").RequireAuthorization(policy=>policy.RequireRole("Judge"));
        judgeReviews.MapGet("", async (ContestDb db, CancellationToken ct) =>
        {
            var reviews = await db.SubmissionReviews.AsNoTracking().OrderByDescending(x=>x.CreatedUtc).ThenBy(x=>x.Id).Take(100)
                .Select(x=>new{x.Id,x.SubmissionId,x.Decision,x.Reason,x.CreatedUtc}).ToListAsync(ct);
            var submissions = await (from v in db.Submissions.AsNoTracking() join team in db.Teams.AsNoTracking() on v.TeamId equals team.Id
                orderby v.CreatedUtc descending,v.Id select new{v.Id,teamName=team.Name,name=v.DisplayName,v.Version,v.Status}).Take(100).ToListAsync(ct);
            return Results.Ok(new{reviews,submissions});
        });
        judgeReviews.MapPost("", async (ReviewRequest review, HttpContext http, IAntiforgery csrf, UserManager<ContestUser> users,
            SubmissionReviewService service) =>
        {
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            string? judgeId=users.GetUserId(http.User);
            if (judgeId == null) return Results.Forbid();
            if (review.SubmissionId is not {Length: > 0 and <=128} || review.Decision is not ("approved" or "disqualified") ||
                review.Reason is not {Length: > 0 and <=2000}) return Results.BadRequest(new {error="Invalid review."});
            try { await service.ReviewAsync(review.SubmissionId,judgeId,review.Decision,review.Reason,http.RequestAborted); return Results.NoContent(); }
            catch (ArgumentException e) { return Results.BadRequest(new {error=e.Message}); }
            catch (DbUpdateException) { return Results.Conflict(new {error="Concurrent review. Refresh and retry."}); }
            catch (Npgsql.PostgresException e) when (e.SqlState is "40001" or "40P01") { return Results.Conflict(new {error="Concurrent review. Refresh and retry."}); }
        });

        api.MapPost("/team/create", async (TeamCreate body, HttpContext http, IConfiguration config, IWebHostEnvironment env,
            IAntiforgery csrf, UserManager<ContestUser> users, PlayerRegistration registration) =>
        {
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            string? id = users.GetUserId(http.User);
            if (http.User.IsInRole("Judge") || id == null || !RegistrationTransport.Allows(http, config, env)) return Results.Forbid();
            if (body.Name is not { Length: > 0 and <= 80 }) return Results.BadRequest(new { error = "Invalid team name." });
            var result = await registration.CreateTeamForAccountAsync(id, body.Name, http.RequestAborted);
            if (result.Succeeded) return Results.NoContent();
            var error = result.Errors.FirstOrDefault();
            return Results.Json(new { error = error?.Description }, statusCode: error?.Code == "HasTeam" ? 409 : 400);
        });
        api.MapGet("/me/ai-versions", async (bool? archived, string? q, int? page, HttpContext http, UserManager<ContestUser> users, ContestDb db) =>
        {
            var account = await users.GetUserAsync(http.User);
            if (account?.TeamId == null || http.User.IsInRole("Judge")) return Results.Forbid();
            var ct = http.RequestAborted;
            const int size = 50;
            int index = Math.Clamp(page ?? 1, 1, 10000);
            bool a = archived == true;
            var rows = db.Submissions.AsNoTracking().Where(x => x.TeamId == account.TeamId &&
                (x.UploaderUserId == account.Id ? (x.ArchivedUtc != null) == a :
                    x.UploaderUserId == null && x.ArchivedUtc == null &&
                    db.PersonalHiddenAiVersions.Any(h => h.UserId == account.Id && h.SubmissionId == x.Id) == a));
            if (!string.IsNullOrWhiteSpace(q))
            {
                string term = q.Trim().ToLowerInvariant();
                if (term.Length > 80) return Results.BadRequest(new { error = "Search exceeds 80 characters." });
                rows = rows.Where(x => x.DisplayName.ToLower().Contains(term) || x.Version.ToLower().Contains(term)
                    || x.Note.ToLower().Contains(term) || x.Id.ToLower().Contains(term));
            }
                        bool activeTeam = await db.Teams.AnyAsync(x => x.Id == account.TeamId && !x.Disqualified, ct);
            int ready = await db.Submissions.CountAsync(x => x.TeamId == account.TeamId && x.Status=="ready" && x.ArchivedUtc==null, ct);
            var now = DateTime.UtcNow;
            var versions = await rows.OrderByDescending(x => x.CreatedUtc).ThenBy(x => x.Id).Skip((index-1)*size).Take(size+1)
                .Select(x => new { x.Id, name=x.DisplayName, x.Version, x.Note, x.Status, x.CreatedUtc, legacy=x.UploaderUserId==null, archived=a,
                    hidden = x.UploaderUserId == null && a,
                    canHide = x.UploaderUserId == null && !a,
                    canShow = x.UploaderUserId == null && a,
                    canRestore = activeTeam && x.UploaderUserId != null && a,
                    canArchive = activeTeam && x.UploaderUserId != null && !a && x.Status != "queued" && x.Status != "compiling" &&
                        (x.Status != "ready" || ready > 1) &&
                        !db.Matches.Any(m => (m.Status=="queued" || m.Status=="running") &&
                            (m.TeamASubmissionId == x.Id ||
                                (m.TeamBSubmissionId == x.Id &&
                                    m.Kind != PlaygroundKinds.MysteryBox &&
                                    m.Kind != PlaygroundKinds.PlayerNpc &&
                                    m.Kind != PlaygroundKinds.OpenChallenge))) &&
                        !db.MatchInvitations.Any(i => (i.FromSubmissionId == x.Id || i.ToSubmissionId == x.Id) && i.Status=="pending" && i.ExpiresUtc > now) })
                .ToListAsync(ct);
            return Results.Ok(new { versions=versions.Take(size), page=index, more=versions.Count>size });
        });
        api.MapGet("/lobby/eligibility", async (HttpContext http, UserManager<ContestUser> users, ContestDb db, ContestOperations operations, IConfiguration config) =>
        {
            var account = await users.GetUserAsync(http.User);
            if (account == null) return Results.Unauthorized();
            var ct = http.RequestAborted;
            var teamId = account.TeamId;
            bool judge = http.User.IsInRole("Judge");
            bool eligible = !judge && teamId != null && teamId != OfficialAiOperations.TeamId &&
                await db.Teams.AnyAsync(x => x.Id == teamId && !x.Disqualified, ct);
            var matches = eligible ? await operations.ActivePracticeMatches(teamId!).GroupBy(x=>x.Kind)
                .Select(x => new {kind=x.Key,count=x.Count()}).ToListAsync(ct) : [];
            int Count(string kind) => matches.FirstOrDefault(x=>x.kind==kind)?.count ?? 0;
            int total = matches.Sum(x=>x.count);
            return Results.Ok(new { teamId, eligible, limit=operations.MaxActivePerTeam, active=total,
                available=eligible?Math.Max(0,operations.MaxActivePerTeam-total):0,
                selfTest=Count(ContestMatch.SelfTestKind), practice=Count("practice"), officialAi=Count(OfficialAiOperations.Kind),
                officialAiEnabled=config.GetValue<bool>(OfficialAiOperations.Feature),
                rematchEnabled=config.GetValue<bool>(PlatformUpgradeOperations.RematchFeature),
                dossierEnabled=config.GetValue<bool>("Dossier:Enabled") });
        });
        foreach (string action in new[]{"archive","restore","hide","show"})
        {
            api.MapPost("/me/ai-versions/{id}/" + action, async (string id, HttpContext http, IAntiforgery csrf, VersionManagement management) =>
            {
                if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
                try
                {
                    var r = action is "hide" or "show" ? await management.ChangeLegacyAsync(http.User,id,action=="hide",http.RequestAborted)
                        : await management.ChangeAsync(http.User,id,action=="archive",http.RequestAborted);
                    return r.Status == 204 ? Results.NoContent() : Results.Json(new {error=r.Message},statusCode:r.Status);
                }
                catch (DbUpdateException) { return Results.Conflict(new {error="Concurrent update. Refresh and retry."}); }
                catch (Npgsql.PostgresException e) when (e.SqlState is "40001" or "40P01") { return Results.Conflict(new {error="Concurrent update. Refresh and retry."}); }
            });
        }
    }
}

internal static class RegistrationTransport
{
    internal static bool Allows(HttpContext http, IConfiguration cfg, IWebHostEnvironment env) =>
        http.Request.IsHttps || cfg.GetValue<bool>("Registration:AllowHttp") ||
        (env.IsDevelopment() && http.Connection.RemoteIpAddress is IPAddress address && IPAddress.IsLoopback(address));
}

