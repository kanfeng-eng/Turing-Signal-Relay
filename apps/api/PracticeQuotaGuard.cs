#nullable enable
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class PracticeQuotaGuard
{
    private const int DayPracticeLimitPerHour = 40;
    private const int NightPracticeLimitPerHour = 20;
    private const int DaySubmitLimitPerHour = 20;
    private const int NightSubmitLimitPerHour = 10;

    private static bool IsNightWindowCst(DateTime nowUtc)
    {
        int cstHour = nowUtc.AddHours(8).Hour;
        return cstHour >= 1 && cstHour < 7;
    }

    internal static async Task<IResult?> CheckPracticeMatchQuotaAsync(
        HttpContext http,
        ContestDb db,
        string userId,
        CancellationToken ct)
    {
        if (http.User.IsInRole("Judge")) return null;
        string? teamId = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.TeamId)
            .SingleOrDefaultAsync(ct);
        if (string.IsNullOrEmpty(teamId) || string.Equals(teamId, OfficialAiOperations.TeamId, StringComparison.Ordinal))
            return null;

        var nowUtc = DateTime.UtcNow;
        var windowStart = nowUtc.AddHours(-1);
        bool night = IsNightWindowCst(nowUtc);
        int limit = night ? NightPracticeLimitPerHour : DayPracticeLimitPerHour;

        var recent = await db.Matches.AsNoTracking()
            .Where(m => m.TeamAId == teamId
                && m.CreatedUtc >= windowStart
                && (m.Kind == OfficialAiOperations.Kind || m.Kind == ContestMatch.SelfTestKind)
                && m.EventName != "evo-hunt")
            .OrderBy(m => m.CreatedUtc)
            .Select(m => m.CreatedUtc)
            .ToListAsync(ct);

        if (recent.Count < limit) return null;

        int excessIdx = Math.Max(0, recent.Count - limit);
        var oldestRelevant = DateTime.SpecifyKind(recent[excessIdx], DateTimeKind.Utc);
        int retrySeconds = (int)Math.Clamp(Math.Ceiling((oldestRelevant.AddHours(1) - nowUtc).TotalSeconds), 60, 3600);
        int retryMinutes = Math.Max(1, (int)Math.Ceiling(retrySeconds / 60.0));
        http.Response.Headers.RetryAfter = retrySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        string periodText = night
            ? $"夜间时段（01:00–07:00）每小时上限 {NightPracticeLimitPerHour} 场"
            : $"日间时段每小时上限 {DayPracticeLimitPerHour} 场";
        return Results.Json(new
        {
            error = $"为保障评测队列公平，本队近 1 小时练习/试炼对局已达上限（{periodText}），请约 {retryMinutes} 分钟后再试；禁止使用自动化脚本持续挂机刷局。"
        }, statusCode: StatusCodes.Status429TooManyRequests);
    }

    internal static async Task<IResult?> CheckSubmissionQuotaAsync(
        HttpContext http,
        ContestDb db,
        string teamId,
        CancellationToken ct)
    {
        if (http.User.IsInRole("Judge") || string.IsNullOrEmpty(teamId) ||
            string.Equals(teamId, OfficialAiOperations.TeamId, StringComparison.Ordinal))
            return null;

        var nowUtc = DateTime.UtcNow;
        var windowStart = nowUtc.AddHours(-1);
        bool night = IsNightWindowCst(nowUtc);
        int limit = night ? NightSubmitLimitPerHour : DaySubmitLimitPerHour;

        var recent = await db.Submissions.AsNoTracking()
            .Where(s => s.TeamId == teamId && s.CreatedUtc >= windowStart)
            .OrderBy(s => s.CreatedUtc)
            .Select(s => s.CreatedUtc)
            .ToListAsync(ct);

        if (recent.Count < limit) return null;

        int excessIdx = Math.Max(0, recent.Count - limit);
        var oldestRelevant = DateTime.SpecifyKind(recent[excessIdx], DateTimeKind.Utc);
        int retrySeconds = (int)Math.Clamp(Math.Ceiling((oldestRelevant.AddHours(1) - nowUtc).TotalSeconds), 60, 3600);
        int retryMinutes = Math.Max(1, (int)Math.Ceiling(retrySeconds / 60.0));
        http.Response.Headers.RetryAfter = retrySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        string periodText = night
            ? $"夜间时段（01:00–07:00）每小时上限 {NightSubmitLimitPerHour} 次"
            : $"日间时段每小时上限 {DaySubmitLimitPerHour} 次";
        return Results.Json(new
        {
            error = $"为保障编译队列公平，本队近 1 小时代码提交已达上限（{periodText}），请约 {retryMinutes} 分钟后再试；禁止使用自动化脚本持续挂机提交。"
        }, statusCode: StatusCodes.Status429TooManyRequests);
    }
}
