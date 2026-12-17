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
        // PostgreSQL stores .NET ticks as bigint, SQLite uses its original timestamp
        // format. Filter by typed UTC bounds on the server and share one +08 grouping.
        // Stream the two columns; the response and working memory stay 14x24.
        var counts=new int[Days,24];
        int total=0, ready=0;
        var rows=db.Submissions.AsNoTracking()
            .Where(x=>x.TeamId==teamId&&x.CreatedUtc>=utcStart&&x.CreatedUtc<=utcNow)
            .Select(x=>new {x.CreatedUtc,x.Status}).AsAsyncEnumerable();
        await foreach(var point in rows.WithCancellation(ct))
        {
            var local=point.CreatedUtc.AddHours(BeijingOffset);
            int day=(local.Date-localStart).Days;
            if(day<0||day>=Days) continue;
            counts[day,local.Hour]++;
            total++;
            if(point.Status=="ready")ready++;
        }
        return new { offset="+08:00", total, ready, days=Enumerable.Range(0,Days).Select(i=>new {
            date=localStart.AddDays(i).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            counts=Enumerable.Range(0,24).Select(h=>counts[i,h]).ToArray()
        }).ToArray() };
    }
}
