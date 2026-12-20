using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed record TeamNameRequest(string Name, string? TeamId = null);
public sealed record MemberInvitationRequest(string Username, string? TeamId = null);
public sealed record TeamMemberRequest(string? TeamId = null);
public sealed record CaptainRequest(string UserId, string? TeamId = null);
public sealed record InvitationResponse(bool? Accept, string? SubmissionId = null);
public sealed record PracticeInvitationRequest(string TargetTeamId, string SubmissionId);
public sealed record OfficialAiRequest(string OwnSubmissionId, string OpponentId, string RequestKey, int? Seed = null);
public sealed record RematchRequest(string RequestKey, string? OwnSubmissionId = null, string? SecondSubmissionId = null, bool ReuseSeed = false);
public sealed record SelfTestRequest(string FirstSubmissionId, string SecondSubmissionId, string RequestKey);
public sealed record ScheduleRequest(string FirstSubmissionId, string SecondSubmissionId, DateTime ScheduledUtc, string EventName, string RoundName, int Seed, string? RequestKey = null);

public static class PlatformUpgradeApi
{
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/me/hidden-legacy-versions", async (HttpContext context, ContestDb db, UserManager<ContestUser> users) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var account = await users.GetUserAsync(context.User);
            if (account?.TeamId == null || Judge(context)) return Results.Ok(Array.Empty<string>());
            return Results.Ok(await db.PersonalHiddenAiVersions.AsNoTracking()
                .Where(h => h.UserId == account.Id && db.Submissions.Any(v => v.Id == h.SubmissionId
                    && v.TeamId == account.TeamId && v.UploaderUserId == null && v.ArchivedUtc == null))
                .Select(h => h.SubmissionId).ToListAsync(context.RequestAborted));
        });
        api.MapGet("/teams", (PlatformUpgradeOperations operations, HttpContext context) =>
            ReadAsync(() => operations.TeamsAsync(context.RequestAborted, UserId(context), Judge(context))));
        api.MapGet("/team", (string? teamId, HttpContext context, PlatformUpgradeOperations operations) =>
            ReadAsync(() => operations.TeamAsync(UserId(context), Judge(context), teamId, context.RequestAborted)));
        api.MapPost("/team", (TeamNameRequest request, HttpContext context, IAntiforgery antiforgery, PlatformUpgradeOperations operations) =>
            WriteAsync(context, antiforgery, async () => await operations.RenameTeamAsync(UserId(context), Judge(context), request.TeamId, request.Name, context.RequestAborted)));
        api.MapPost("/team/member-invitations", (MemberInvitationRequest request, HttpContext context, IAntiforgery antiforgery, PlatformUpgradeOperations operations) =>
            WriteAsync(context, antiforgery, async () => await operations.InviteMemberAsync(UserId(context), Judge(context), request.TeamId, request.Username, context.RequestAborted)));
        api.MapPost("/team/member-invitations/{id}/respond", (string id, InvitationResponse request, HttpContext context, IAntiforgery antiforgery, PlatformUpgradeOperations operations) =>
            WriteAsync(context, antiforgery, async () => await operations.RespondMemberAsync(UserId(context), id, Accept(request), context.RequestAborted)));
        api.MapPost("/team/member-invitations/{id}/cancel", (string id, HttpContext context, IAntiforgery antiforgery, PlatformUpgradeOperations operations) =>
            WriteAsync(context, antiforgery, async () => await operations.CancelMemberAsync(UserId(context), Judge(context), id, context.RequestAborted)));
        api.MapPost("/team/members/{userId}/remove", (string userId, TeamMemberRequest request, HttpContext context, IAntiforgery antiforgery, PlatformUpgradeOperations operations) =>
            WriteAsync(context, antiforgery, async () => {
                await operations.RemoveMemberAsync(UserId(context), Judge(context), request.TeamId, userId, context.RequestAborted);
                return new { status = "removed" };
            }));
        api.MapPost("/team/captain", (CaptainRequest request, HttpContext context, IAntiforgery antiforgery, PlatformUpgradeOperations operations) =>
            WriteAsync(context, antiforgery, async () => await operations.TransferCaptainAsync(UserId(context), Judge(context), request.TeamId, request.UserId, context.RequestAborted)));
        api.MapGet("/invitations", (int? incomingPage, int? playedPage, HttpContext context, PlatformUpgradeOperations operations) =>
            ReadAsync(() => operations.InvitationsAsync(UserId(context), context.RequestAborted, incomingPage ?? 1, playedPage ?? 1)));
        api.MapGet("/official-ai", (HttpContext context, IConfiguration config, OfficialAiOperations operations) =>
            config.GetValue<bool>(OfficialAiOperations.Feature)
                ? ReadAsync(() => operations.ListAsync(UserId(context), context.RequestAborted))
                : Task.FromResult(Results.NotFound()));
        api.MapPost("/official-ai/challenges", async (OfficialAiRequest request, HttpContext context,
            IConfiguration config, IAntiforgery antiforgery, ContestDb db, IServiceScopeFactory scopes) =>
        {
            if (!config.GetValue<bool>(OfficialAiOperations.Feature)) return Results.NotFound();
            if (Judge(context)) return Results.Forbid();
            if (PracticeQuotaGuard.CheckPracticeMatchFreeze(context) is { } frozen)
                return frozen;
            if (await PracticeQuotaGuard.CheckPracticeMatchQuotaAsync(context, db, UserId(context), context.RequestAborted) is { } throttled)
                return throttled;
            return await InvitationWriteAsync(context, antiforgery, scopes, async (_, services) => await services.GetRequiredService<OfficialAiOperations>().ChallengeAsync(UserId(context),
                request.OwnSubmissionId, request.OpponentId, request.RequestKey, context.RequestAborted, null));
        });
        api.MapPost("/matches/{id}/rematch", async (string id, RematchRequest request, HttpContext context,
            IConfiguration config, IAntiforgery antiforgery, ContestDb db, PlatformUpgradeOperations operations, OfficialAiOperations officialAi) =>
        {
            if (!config.GetValue<bool>(PlatformUpgradeOperations.RematchFeature)) return Results.NotFound();
            if (Judge(context)) return Results.Forbid();
            if (PracticeQuotaGuard.CheckPracticeMatchFreeze(context) is { } frozen)
                return frozen;
            if (await PracticeQuotaGuard.CheckPracticeMatchQuotaAsync(context, db, UserId(context), context.RequestAborted) is { } throttled)
                return throttled;
            return await WriteAsync(context, antiforgery, () => operations.RematchAsync(UserId(context), id, request.RequestKey,
                officialAi, config.GetValue<bool>(OfficialAiOperations.Feature), context.RequestAborted,
                request.OwnSubmissionId, request.SecondSubmissionId, request.ReuseSeed));
        });
        api.MapPost("/self-tests", async (SelfTestRequest request, HttpContext context, IAntiforgery antiforgery, ContestDb db, IServiceScopeFactory scopes) =>
        {
            if (PracticeQuotaGuard.CheckPracticeMatchFreeze(context) is { } frozen)
                return frozen;
            if (await PracticeQuotaGuard.CheckPracticeMatchQuotaAsync(context, db, UserId(context), context.RequestAborted) is { } throttled)
                return throttled;
            return await InvitationWriteAsync(context, antiforgery, scopes, async (operations, _) => await operations.CreateSelfTestAsync(UserId(context), request.FirstSubmissionId,
                request.SecondSubmissionId, request.RequestKey, context.RequestAborted));
        });
        api.MapPost("/invitations", (PracticeInvitationRequest request, HttpContext context, IAntiforgery antiforgery, IServiceScopeFactory scopes) =>
        {
            if (PracticeQuotaGuard.CheckPracticeMatchFreeze(context) is { } frozen)
                return Task.FromResult(frozen);
            return InvitationWriteAsync(context, antiforgery, scopes, async (operations, _) => await operations.InviteMatchAsync(UserId(context), request.TargetTeamId, request.SubmissionId, context.RequestAborted));
        });
        api.MapPost("/invitations/{id}/respond", (string id, InvitationResponse request, HttpContext context, IAntiforgery antiforgery, IServiceScopeFactory scopes) =>
        {
            if (request.Accept == true && PracticeQuotaGuard.CheckPracticeMatchFreeze(context) is { } frozen)
                return Task.FromResult(frozen);
            return InvitationWriteAsync(context, antiforgery, scopes, async (operations, _) => {
                var invitation = await operations.RespondMatchAsync(UserId(context), id, Accept(request), request.SubmissionId, context.RequestAborted);
                return new { invitation, matchId = invitation.MatchId };
            });
        });
        api.MapPost("/invitations/{id}/cancel", (string id, HttpContext context, IAntiforgery antiforgery, IServiceScopeFactory scopes) =>
            InvitationWriteAsync(context, antiforgery, scopes, async (operations,_) => await operations.CancelMatchAsync(UserId(context), id, context.RequestAborted)));
        api.MapGet("/schedule", (HttpContext context, PlatformUpgradeOperations operations) =>
            ReadAsync(() => operations.ScheduleAsync(Judge(context), context.RequestAborted)));
        api.MapPost("/schedule", (ScheduleRequest request, HttpContext context, IAntiforgery antiforgery, PlatformUpgradeOperations operations) =>
            WriteAsync(context, antiforgery, async () => await operations.SaveScheduleAsync(Judge(context), null, request.FirstSubmissionId, request.SecondSubmissionId,
                request.ScheduledUtc, request.EventName, request.RoundName, request.Seed, context.RequestAborted, ScheduleKey(request.RequestKey)))).RequireAuthorization(policy => policy.RequireRole("Judge"));
        api.MapPost("/schedule/{id}", (string id, ScheduleRequest request, HttpContext context, IAntiforgery antiforgery, PlatformUpgradeOperations operations) =>
            WriteAsync(context, antiforgery, async () => await operations.SaveScheduleAsync(Judge(context), id, request.FirstSubmissionId, request.SecondSubmissionId,
                request.ScheduledUtc, request.EventName, request.RoundName, request.Seed, context.RequestAborted))).RequireAuthorization(policy => policy.RequireRole("Judge"));
        api.MapPost("/schedule/{id}/cancel", (string id, HttpContext context, IAntiforgery antiforgery, PlatformUpgradeOperations operations) =>
            WriteAsync(context, antiforgery, async () => await operations.CancelScheduleAsync(Judge(context), id, context.RequestAborted))).RequireAuthorization(policy => policy.RequireRole("Judge"));
    }

    private static string UserId(HttpContext context) => context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new UnauthorizedAccessException();
    private static bool Judge(HttpContext context) => context.User.IsInRole("Judge");
    private static bool Accept(InvitationResponse request) => request.Accept ?? throw new ArgumentException("请选择接受或拒绝。");
    private static string ScheduleKey(string? key) => Guid.TryParseExact(key, "N", out var requestId)
        ? requestId.ToString("N") : throw new ArgumentException("正式赛程请求编号无效，请刷新页面后重试。");

    private static async Task<IResult> WriteAsync(HttpContext context, IAntiforgery antiforgery, Func<Task<object>> action)
    {
        try { await antiforgery.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "请刷新页面后重试。" }); }
        return await ReadAsync(action);
    }

    private static async Task<IResult> InvitationWriteAsync(HttpContext context, IAntiforgery csrf, IServiceScopeFactory scopes,
        Func<PlatformUpgradeOperations, IServiceProvider, Task<object>> action)
    {
        if (!await csrf.IsRequestValidAsync(context)) return Results.BadRequest();
        var ct = context.RequestAborted;
        return await ReadAsync(async () =>
        {
            for (int attempt=0;;attempt++)
            {
                await using var scope = scopes.CreateAsyncScope();
                try { return await action(scope.ServiceProvider.GetRequiredService<PlatformUpgradeOperations>(),scope.ServiceProvider); }
                catch (Exception ex) when (IsTransactionConflict(ex))
                {
                    if (attempt >= 2) throw new InvitationConflictException();
                }
                await Task.Delay(25 * (attempt+1),ct);
            }
        });
    }

    private sealed class InvitationConflictException : Exception;
    private static bool IsTransactionConflict(Exception ex)
    {
        for (Exception? cause=ex; cause!=null; cause=cause.InnerException)
            if(cause is Npgsql.PostgresException { SqlState: "40001" or "40P01" } ||
                cause is Microsoft.Data.Sqlite.SqliteException {SqliteErrorCode:5 or 6})
                return true;
        return false;
    }

    private static async Task<IResult> ReadAsync(Func<Task<object>> action)
    {
        try { return Results.Ok(await action()); }
        catch (ArgumentException error) { return Results.BadRequest(new { error = error.Message }); }
        catch (UnauthorizedAccessException) { return Results.Json(new { error = "当前账号无权执行此操作。" }, statusCode: 403); }
        catch (KeyNotFoundException) { return Results.NotFound(new { error = "记录不存在。" }); }
        catch (InvitationConflictException) { return Results.Conflict(new { error = "Concurrent update. Refresh and retry." }); }
        catch (DbUpdateException) { return Results.BadRequest(new { error = "记录发生冲突，请刷新后重试。" }); }
    }
}
