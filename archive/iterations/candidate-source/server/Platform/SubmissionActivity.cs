using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class SubmissionActivity
{
    private const int Days = 14;
    private const int BeijingOffset = 8;

    public static async Task<object> ReadAsync(ContestDb db, string teamId, DateTime utcNow, CancellationToken ct)
    {
        DateTime localStart = utcNow.AddHours(BeijingOffset).Date.AddDays(1 - Days);
        DateTime utcStart = localStart.AddHours(-BeijingOffset);
        var groups = await db.Submissions.AsNoTracking()
            .Where(x => x.TeamId == teamId && x.CreatedUtc >= utcStart && x.CreatedUtc <= utcNow)
            .GroupBy(x => new
            {
                Day = x.CreatedUtc.AddHours(BeijingOffset).Date,
                Hour = x.CreatedUtc.AddHours(BeijingOffset).Hour
            })
            .Select(g => new { g.Key.Day, g.Key.Hour, Total = g.Count(), Ready = g.Count(x => x.Status == "ready") })
            .ToListAsync(ct);
        var set = groups.ToDictionary(g => (g.Day, g.Hour));
        var days = Enumerable.Range(0, Days).Select(i =>
        {
            var day = localStart.AddDays(i);
            return new
            {
                date = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                counts = Enumerable.Range(0, 24).Select(hour => set.TryGetValue((day, hour), out var g) ? g.Total : 0).ToArray()
            };
        }).ToArray();
        return new
        {
            offset = "+08:00",
            total = groups.Sum(g => g.Total),
            ready = groups.Sum(g => g.Ready),
            days
        };
    }
}
