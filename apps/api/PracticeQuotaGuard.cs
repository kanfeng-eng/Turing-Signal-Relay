#nullable enable
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class PracticeQuotaGuard
{
    private static readonly bool PracticeQuotaEnabled = false;
    private const int DayPracticeLimitPerHour = 40;
    private const int NightPracticeLimitPerHour = 20;
    private const int DaySubmitLimitPerHour = 20;
    private const int NightSubmitLimitPerHour = 10;

    private sealed class QuotaOverrideEntry
    {
        public int? PracticePerHour { get; set; }
        public int? SubmitPerHour { get; set; }
        public DateTime? ExpiresUtc { get; set; }
    }

    private static QuotaOverrideEntry? ReadOverride(HttpContext http, string teamId, DateTime nowUtc)
    {
        try
        {
            var paths = http.RequestServices.GetService<ContestPaths>();
            if (paths is null) return null;
            string file = paths.File("quota-overrides.json");
            if (!File.Exists(file)) return null;
            var map = JsonSerializer.Deserialize<Dictionary<string, QuotaOverrideEntry>>(
                File.ReadAllText(file),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (map is null) return null;
            QuotaOverrideEntry? entry = null;
            if (!map.TryGetValue(teamId, out entry) || entry is null)
                map.TryGetValue("*", out entry);
            if (entry is null) return null;
            if (entry.ExpiresUtc.HasValue && DateTime.SpecifyKind(entry.ExpiresUtc.Value.ToUniversalTime(), DateTimeKind.Utc) <= nowUtc)
                return null;
            return entry;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsNightWindowCst(DateTime nowUtc)
    {
        int cstHour = nowUtc.AddHours(8).Hour;
        return cstHour >= 1 && cstHour < 7;
    }

    private sealed class PracticeFreezeConfig
    {
        public bool Paused { get; set; }
        public bool BlockSubmissions { get; set; }
        public string? Message { get; set; }
        public string? SubmissionMessage { get; set; }
    }

    internal static IResult? CheckPracticeMatchFreeze(HttpContext http)
    {
        if (http.User.IsInRole("Judge")) return null;
        try
        {
            var paths = http.RequestServices.GetService<ContestPaths>();
            if (paths is null) return null;
            string file = paths.File("practice-freeze.json");
            if (!File.Exists(file)) return null;
            var cfg = JsonSerializer.Deserialize<PracticeFreezeConfig>(
                File.ReadAllText(file),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (cfg is null || !cfg.Paused) return null;
            string msg = string.IsNullOrWhiteSpace(cfg.Message)
                ? "初赛已正式封板，服务器正在进行正式赛评测，已暂停所有练习、自测、试炼场与约战对局功能。"
                : cfg.Message.Trim();
            return Results.Json(new { error = msg }, statusCode: StatusCodes.Status403Forbidden);
        }
        catch
        {
            return null;
        }
    }

    internal static IResult? CheckSubmissionFreeze(HttpContext http)
    {
        if (http.User.IsInRole("Judge")) return null;
        try
        {
            var paths = http.RequestServices.GetService<ContestPaths>();
            if (paths is null) return null;
            string file = paths.File("practice-freeze.json");
            if (!File.Exists(file)) return null;
            var cfg = JsonSerializer.Deserialize<PracticeFreezeConfig>(
                File.ReadAllText(file),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (cfg is null || !cfg.BlockSubmissions) return null;
            string msg = string.IsNullOrWhiteSpace(cfg.SubmissionMessage)
                ? "初赛已正式封板，不再接受代码上传与补交，请静候正式赛评测结果。"
                : cfg.SubmissionMessage.Trim();
            return Results.Json(new { error = msg }, statusCode: StatusCodes.Status403Forbidden);
        }
        catch
        {
            return null;
        }
    }

    internal static async Task<IResult?> CheckPracticeMatchQuotaAsync(
        HttpContext http,
        ContestDb db,
        string userId,
        CancellationToken ct)
    {
        if (!PracticeQuotaEnabled) return null;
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
        var ov = ReadOverride(http, teamId, nowUtc);
        if (ov?.PracticePerHour is <= 0) return null;
        int limit = ov?.PracticePerHour is > 0 and <= 500
            ? ov.PracticePerHour.Value
            : (night ? NightPracticeLimitPerHour : DayPracticeLimitPerHour);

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
        var ov = ReadOverride(http, teamId, nowUtc);
        if (ov?.SubmitPerHour is <= 0) return null;
        int limit = ov?.SubmitPerHour is > 0 and <= 200
            ? ov.SubmitPerHour.Value
            : (night ? NightSubmitLimitPerHour : DaySubmitLimitPerHour);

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
