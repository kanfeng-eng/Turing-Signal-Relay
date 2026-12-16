using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform.Features;

public sealed record HeatmapDayRow(string Date, int[] Hours, int[] Levels, int DayTotal);

public sealed record SubmissionHeatmapView(
    string ScopeLabel,
    int TotalSubmissions,
    int ReadySubmissions,
    int ActiveDays,
    int LateNightCount,
    int PeakHour,
    int PeakHourCount,
    int MaxCellCount,
    IReadOnlyList<HeatmapDayRow> Days);

/// <summary>
/// Read-only temporal submission activity aggregator (date x hour in UTC+8).
/// Strictly queries submission timestamps and statuses only — zero map/replay coordinate exposure.
/// </summary>
public sealed class SubmissionHeatmapService(ContestDb db)
{
    public async Task<SubmissionHeatmapView> BuildAsync(string? teamId, string scopeLabel, int maxDays = 14, CancellationToken ct = default)
    {
        var query = db.Submissions.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(teamId))
            query = query.Where(x => x.TeamId == teamId);

        var items = await query
            .Select(x => new { x.CreatedUtc, x.Status })
            .ToListAsync(ct);

        int total = items.Count;
        int ready = 0;
        int lateNight = 0;
        int[] hourTotals = new int[24];
        var byDate = new SortedDictionary<DateOnly, int[]>();

        foreach (var item in items)
        {
            if (item.Status == "ready") ready++;
            var cst = item.CreatedUtc.AddHours(8);
            var date = DateOnly.FromDateTime(cst);
            int hour = cst.Hour;
            hourTotals[hour]++;
            if (hour < 5) lateNight++;

            if (!byDate.TryGetValue(date, out var buckets))
            {
                buckets = new int[24];
                byDate[date] = buckets;
            }
            buckets[hour]++;
        }

        int peakHour = 0;
        int peakCount = 0;
        for (int h = 0; h < 24; h++)
        {
            if (hourTotals[h] > peakCount)
            {
                peakCount = hourTotals[h];
                peakHour = h;
            }
        }

        // Build contiguous date window ending on the latest submission date (or today UTC+8), capped to maxDays.
        var todayCst = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
        var endDate = byDate.Count > 0 ? byDate.Keys.Max() : todayCst;
        if (todayCst > endDate && (todayCst.DayNumber - endDate.DayNumber) <= 3)
            endDate = todayCst;

        var startDate = byDate.Count > 0 ? byDate.Keys.Min() : endDate.AddDays(-(Math.Min(maxDays, 7) - 1));
        int span = endDate.DayNumber - startDate.DayNumber + 1;
        if (span > maxDays)
            startDate = endDate.AddDays(-(maxDays - 1));
        else if (span < 7)
            startDate = endDate.AddDays(-6);

        int maxCell = 0;
        var rawRows = new List<(DateOnly Date, int[] Hours, int DayTotal)>();
        for (var d = startDate; d <= endDate; d = d.AddDays(1))
        {
            int[] hours = byDate.TryGetValue(d, out var b) ? b : new int[24];
            int sum = 0;
            for (int h = 0; h < 24; h++)
            {
                sum += hours[h];
                if (hours[h] > maxCell) maxCell = hours[h];
            }
            rawRows.Add((d, hours, sum));
        }

        var rows = new List<HeatmapDayRow>(rawRows.Count);
        foreach (var row in rawRows)
        {
            int[] levels = new int[24];
            for (int h = 0; h < 24; h++)
                levels[h] = BucketLevel(row.Hours[h], maxCell);
            rows.Add(new HeatmapDayRow(row.Date.ToString("MM-dd"), row.Hours, levels, row.DayTotal));
        }

        return new SubmissionHeatmapView(
            ScopeLabel: scopeLabel,
            TotalSubmissions: total,
            ReadySubmissions: ready,
            ActiveDays: byDate.Count,
            LateNightCount: lateNight,
            PeakHour: peakHour,
            PeakHourCount: peakCount,
            MaxCellCount: maxCell,
            Days: rows);
    }

    private static int BucketLevel(int count, int maxCell)
    {
        if (count <= 0 || maxCell <= 0) return 0;
        if (maxCell <= 4) return Math.Min(4, count);
        double ratio = (double)count / maxCell;
        if (ratio <= 0.25) return 1;
        if (ratio <= 0.50) return 2;
        if (ratio <= 0.75) return 3;
        return 4;
    }
}
