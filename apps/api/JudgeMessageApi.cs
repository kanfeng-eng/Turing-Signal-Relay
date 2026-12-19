#nullable enable
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class JudgeMessageApi
{
    internal static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        var judge = api.MapGroup("/judge/messages")
            .RequireAuthorization(policy => policy.RequireRole("Judge"));

        // Judge: list sent messages (with one-way replies & acks) + active teams ordered by latest activity
        judge.MapGet("", async (HttpContext http, ContestDb db, JudgeMessageService store) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var ct = http.RequestAborted;

            var teams = await db.Teams.AsNoTracking()
                .Where(t => !t.Disqualified && t.Id != OfficialAiOperations.TeamId)
                .Select(t => new { t.Id, t.Name })
                .ToListAsync(ct);

            var latestSub = await db.Submissions.AsNoTracking()
                .Where(s => s.TeamId != OfficialAiOperations.TeamId)
                .GroupBy(s => s.TeamId)
                .Select(g => new { TeamId = g.Key, LastUtc = g.Max(x => x.CreatedUtc) })
                .ToDictionaryAsync(x => x.TeamId, x => x.LastUtc, ct);

            var latestMatchA = await db.Matches.AsNoTracking()
                .Where(m => m.TeamAId != OfficialAiOperations.TeamId && m.EventName != "evo-hunt")
                .GroupBy(m => m.TeamAId)
                .Select(g => new { TeamId = g.Key, LastUtc = g.Max(x => x.CreatedUtc) })
                .ToDictionaryAsync(x => x.TeamId, x => x.LastUtc, ct);

            var teamRows = teams.Select(t =>
            {
                DateTime? subUtc = latestSub.TryGetValue(t.Id, out var s) ? DateTime.SpecifyKind(s, DateTimeKind.Utc) : null;
                DateTime? matchUtc = latestMatchA.TryGetValue(t.Id, out var m) ? DateTime.SpecifyKind(m, DateTimeKind.Utc) : null;
                DateTime? lastActivityUtc = subUtc.HasValue && matchUtc.HasValue
                    ? (subUtc.Value >= matchUtc.Value ? subUtc : matchUtc)
                    : (subUtc ?? matchUtc);
                return new
                {
                    id = t.Id,
                    name = t.Name,
                    lastActivityUtc
                };
            })
            .OrderByDescending(x => x.lastActivityUtc ?? DateTime.MinValue)
            .ThenBy(x => x.name, StringComparer.OrdinalIgnoreCase)
            .ToList();

            var messages = store.ListAll().Select(m => new
            {
                id = m.Id,
                targetTeamId = m.TargetTeamId,
                targetTeamName = m.TargetTeamName,
                senderLabel = m.SenderLabel,
                senderJudgeUsername = m.SenderJudgeUsername,
                content = m.Content,
                allowReply = m.AllowReply,
                createdUtc = DateTime.SpecifyKind(m.CreatedUtc, DateTimeKind.Utc),
                replyCount = m.Replies.Count,
                ackCount = m.Acks.Count,
                replies = m.Replies
                    .OrderByDescending(r => r.CreatedUtc)
                    .Select(r => new
                    {
                        teamId = r.TeamId,
                        teamName = r.TeamName,
                        senderUsername = r.SenderUsername,
                        content = r.Content,
                        createdUtc = DateTime.SpecifyKind(r.CreatedUtc, DateTimeKind.Utc)
                    })
                    .ToList(),
                acks = m.Acks
                    .OrderByDescending(a => a.AckedUtc)
                    .Select(a => new
                    {
                        teamId = a.TeamId,
                        teamName = a.TeamName,
                        username = a.Username,
                        ackedUtc = DateTime.SpecifyKind(a.AckedUtc, DateTimeKind.Utc)
                    })
                    .ToList()
            }).ToList();

            int totalReplies = messages.Sum(m => m.replyCount);
            return Results.Ok(new
            {
                summary = new
                {
                    totalMessages = messages.Count,
                    totalReplies
                },
                teams = teamRows,
                messages
            });
        });

        // Judge: send a message to a specific team or all teams
        judge.MapPost("", async (CreateJudgeMessageRequest body, HttpContext http, IAntiforgery csrf,
            ContestDb db, JudgeMessageService store) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await csrf.IsRequestValidAsync(http))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });

            string content = (body.Content ?? "").Replace("\r\n", "\n").Trim();
            if (content.Length is 0 or > 1000)
                return Results.BadRequest(new { error = "消息内容需在 1 到 1000 字之间。" });

            string senderLabel = (body.SenderLabel ?? "").Trim();
            if (senderLabel.Length == 0) senderLabel = "裁判席";
            if (senderLabel.Length > 40)
                return Results.BadRequest(new { error = "落款长度不能超过 40 字。" });

            string? targetTeamId = string.IsNullOrWhiteSpace(body.TargetTeamId) ? null : body.TargetTeamId.Trim();
            string targetTeamName = "全体参赛队伍";
            if (targetTeamId is not null)
            {
                if (string.Equals(targetTeamId, OfficialAiOperations.TeamId, StringComparison.Ordinal))
                    return Results.BadRequest(new { error = "不能向官方 AI 发送消息。" });
                var team = await db.Teams.AsNoTracking()
                    .SingleOrDefaultAsync(t => t.Id == targetTeamId, http.RequestAborted);
                if (team is null)
                    return Results.BadRequest(new { error = "指定的队伍不存在。" });
                targetTeamName = team.Name;
            }

            string judgeName = http.User.Identity?.Name ?? "judge";
            var created = store.Create(
                targetTeamId,
                targetTeamName,
                senderLabel,
                judgeName,
                content,
                body.AllowReply ?? true);

            return Results.Ok(new
            {
                id = created.Id,
                targetTeamId = created.TargetTeamId,
                targetTeamName = created.TargetTeamName,
                senderLabel = created.SenderLabel,
                content = created.Content,
                allowReply = created.AllowReply,
                createdUtc = DateTime.SpecifyKind(created.CreatedUtc, DateTimeKind.Utc)
            });
        });

        // Judge: recall/delete a sent message
        judge.MapDelete("/{id}", async (string id, HttpContext http, IAntiforgery csrf, JudgeMessageService store) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await csrf.IsRequestValidAsync(http))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            if (string.IsNullOrWhiteSpace(id) || id.Length > 64)
                return Results.BadRequest(new { error = "无效的消息编号。" });
            if (!store.Delete(id.Trim()))
                return Results.NotFound(new { error = "消息不存在或已撤回。" });
            return Results.NoContent();
        });

        // Contestant: poll inbox (strictly scoped to own TeamId + global broadcasts; never exposes other teams' replies)
        api.MapGet("/messages/inbox", async (HttpContext http, UserManager<ContestUser> users,
            ContestDb db, JudgeMessageService store) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (http.User.IsInRole("Judge"))
                return Results.Ok(new { messages = Array.Empty<object>() });

            var account = await users.GetUserAsync(http.User);
            if (account is null) return Results.Unauthorized();
            if (string.IsNullOrEmpty(account.TeamId) ||
                string.Equals(account.TeamId, OfficialAiOperations.TeamId, StringComparison.Ordinal))
                return Results.Ok(new { messages = Array.Empty<object>() });

            var team = await db.Teams.AsNoTracking()
                .SingleOrDefaultAsync(t => t.Id == account.TeamId, http.RequestAborted);
            if (team is null || team.Disqualified)
                return Results.Ok(new { messages = Array.Empty<object>() });

            var rows = store.ListForTeam(team.Id).Select(m =>
            {
                var ownReply = m.Replies.FirstOrDefault(r => string.Equals(r.TeamId, team.Id, StringComparison.Ordinal));
                bool acked = m.Acks.Any(a => string.Equals(a.TeamId, team.Id, StringComparison.Ordinal));
                return new
                {
                    id = m.Id,
                    isBroadcast = string.IsNullOrEmpty(m.TargetTeamId),
                    senderLabel = m.SenderLabel,
                    content = m.Content,
                    allowReply = m.AllowReply,
                    createdUtc = DateTime.SpecifyKind(m.CreatedUtc, DateTimeKind.Utc),
                    acked,
                    myReply = ownReply is null ? null : new
                    {
                        senderUsername = ownReply.SenderUsername,
                        content = ownReply.Content,
                        createdUtc = DateTime.SpecifyKind(ownReply.CreatedUtc, DateTimeKind.Utc)
                    }
                };
            }).ToList();

            return Results.Ok(new { messages = rows });
        });

        // Contestant: send one-way reply back to judge (max 1 reply per team per message)
        api.MapPost("/messages/{id}/reply", async (string id, ContestantReplyRequest body, HttpContext http,
            IAntiforgery csrf, UserManager<ContestUser> users, ContestDb db, JudgeMessageService store) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (http.User.IsInRole("Judge")) return Results.Forbid();
            if (!await csrf.IsRequestValidAsync(http))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });

            var account = await users.GetUserAsync(http.User);
            if (account is null) return Results.Unauthorized();
            if (string.IsNullOrEmpty(account.TeamId) ||
                string.Equals(account.TeamId, OfficialAiOperations.TeamId, StringComparison.Ordinal))
                return Results.Forbid();

            var team = await db.Teams.AsNoTracking()
                .SingleOrDefaultAsync(t => t.Id == account.TeamId, http.RequestAborted);
            if (team is null || team.Disqualified) return Results.Forbid();

            string content = (body.Content ?? "").Replace("\r\n", "\n").Trim();
            if (content.Length is 0 or > 500)
                return Results.BadRequest(new { error = "回信内容需在 1 到 500 字之间。" });

            var (status, error, reply) = store.AddOneWayReply(
                id.Trim(),
                team.Id,
                team.Name,
                account.Id,
                account.UserName ?? account.Id[..Math.Min(8, account.Id.Length)],
                content);

            if (status != 200 || reply is null)
                return Results.Json(new { error }, statusCode: status);

            return Results.Ok(new
            {
                senderUsername = reply.SenderUsername,
                content = reply.Content,
                createdUtc = DateTime.SpecifyKind(reply.CreatedUtc, DateTimeKind.Utc)
            });
        });

        // Contestant: acknowledge/dismiss message
        api.MapPost("/messages/{id}/ack", async (string id, HttpContext http,
            IAntiforgery csrf, UserManager<ContestUser> users, ContestDb db, JudgeMessageService store) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (http.User.IsInRole("Judge")) return Results.Forbid();
            if (!await csrf.IsRequestValidAsync(http))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });

            var account = await users.GetUserAsync(http.User);
            if (account is null) return Results.Unauthorized();
            if (string.IsNullOrEmpty(account.TeamId) ||
                string.Equals(account.TeamId, OfficialAiOperations.TeamId, StringComparison.Ordinal))
                return Results.Forbid();

            var team = await db.Teams.AsNoTracking()
                .SingleOrDefaultAsync(t => t.Id == account.TeamId, http.RequestAborted);
            if (team is null || team.Disqualified) return Results.Forbid();

            var (status, error) = store.Acknowledge(
                id.Trim(),
                team.Id,
                team.Name,
                account.Id,
                account.UserName ?? account.Id[..Math.Min(8, account.Id.Length)]);

            if (status != 200)
                return Results.Json(new { error }, statusCode: status);

            return Results.NoContent();
        });
    }
}
