using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;
internal static class SessionApi
{
    internal sealed record Login(string? Username, string? Password);

    internal static void Map(WebApplication app)
    {
        app.MapGet("/api/session/csrf", (HttpContext context, IAntiforgery antiforgery) =>
            Results.Ok(new { token = antiforgery.GetAndStoreTokens(context).RequestToken })).AllowAnonymous();
        app.MapGet("/api/session", async (HttpContext context, UserManager<ContestUser> users) =>
            await users.GetUserAsync(context.User) is {} account
                ? Results.Ok(View(context, account)) : Results.Unauthorized()).RequireAuthorization();
        app.MapPost("/api/session/login", async (Login input, HttpContext context, IAntiforgery csrf,
            SignInManager<ContestUser> signIn, UserManager<ContestUser> users) =>
        {
            if (!await csrf.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "Invalid request token." });
            if (context.User.Identity?.IsAuthenticated == true) return Results.Conflict(new { error = "Sign out before switching accounts." });
            if (input.Username is not { Length: > 0 and <= 64 } || input.Password is not { Length: > 0 and <= 256 })
                return Results.BadRequest(new { error = "Invalid login input." });
            var result = await signIn.PasswordSignInAsync(input.Username, input.Password, false, true);
            if (!result.Succeeded) return Results.Json(new { error = "Sign-in failed." }, statusCode: result.IsLockedOut ? 429 : 401);
            var account = await users.FindByNameAsync(input.Username);
            if (account is null) { await signIn.SignOutAsync(); return Results.Unauthorized(); }
            return Results.Ok(new { username = account.UserName, teamId = account.TeamId, isJudge = await users.IsInRoleAsync(account, "Judge"), isScreen = await users.IsInRoleAsync(account, "BroadcastScreen") });
        });
        app.MapPost("/api/session/logout", async (HttpContext context, IAntiforgery csrf, SignInManager<ContestUser> signIn) =>
        {
            if (!await csrf.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "Invalid request token." });
            await signIn.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization();
        app.MapGet("/api/lobby", async (string? q, bool? includeHidden, int? page, HttpContext context,
            UserManager<ContestUser> users, ContestDb db) =>
        {
            var user = await users.GetUserAsync(context.User);
            if (user is null) return Results.Unauthorized();
            q = q?.Trim();
            if (q is { Length: > 100 } || page is < 1 or > 10000) return Results.BadRequest(new { error = "Invalid search." });
            int pageIndex = page ?? 1;
            const int pageSize = 25;
            var teamId = user.TeamId;
            var versions = db.Submissions.AsNoTracking()
                .Where(v => teamId != null && v.TeamId == teamId && v.ArchivedUtc == null &&
                    (q == null || q == "" || v.DisplayName.Contains(q) || v.Version.Contains(q) || v.Id.Contains(q)))
                .Select(v => new { v.Id, name = v.DisplayName, v.Version, v.Status, v.CreatedUtc,
                    hidden = v.UploaderUserId == null && db.PersonalHiddenAiVersions.Any(h => h.UserId == user.Id && h.SubmissionId == v.Id) });
            if (includeHidden != true) versions = versions.Where(v => !v.hidden);
            var total = await versions.CountAsync(context.RequestAborted);
            var data = await versions.OrderByDescending(v => v.CreatedUtc).ThenBy(v => v.Id)
                .Skip((pageIndex - 1) * pageSize).Take(pageSize)
                .Select(v => new { v.Id, v.name, v.Version, v.Status, v.CreatedUtc, v.hidden, canSelect = v.Status == "ready" })
                .ToListAsync(context.RequestAborted);
            return Results.Ok(new { teamId, versions = data, page = pageIndex, pageSize, total });
        }).RequireAuthorization();
    }

    private static object View(HttpContext context, ContestUser user) =>
        new { username = user.UserName, teamId = user.TeamId, isJudge = context.User.IsInRole("Judge"), isScreen = context.User.IsInRole("BroadcastScreen") };
}

