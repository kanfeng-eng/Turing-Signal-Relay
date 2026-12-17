using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class SubmissionActivity
{
    private const int RecentDays = 14;
    private const int CalendarWeeks = 26;
    private const int BeijingOffset = 8;

    public static async Task<object> ReadAsync(ContestDb db, string teamId, DateTime utcNow, CancellationToken ct)
    {
        DateTime localToday = utcNow.AddHours(BeijingOffset).Date;
        int daysSinceMonday = ((int)localToday.DayOfWeek + 6) % 7;
        DateTime currentWeekMonday = localToday.AddDays(-daysSinceMonday);
        DateTime calendarStart = currentWeekMonday.AddDays(-(CalendarWeeks - 1) * 7);
        int totalCalendarDays = (int)(localToday - calendarStart).TotalDays + 1;

        DateTime recentStart = localToday.AddDays(1 - RecentDays);
        DateTime queryLocalStart = calendarStart < recentStart ? calendarStart : recentStart;
        DateTime queryUtcStart = queryLocalStart.AddHours(-BeijingOffset);

        var timestamps = await db.Submissions.AsNoTracking()
            .Where(x => x.TeamId == teamId && x.CreatedUtc >= queryUtcStart && x.CreatedUtc <= utcNow)
            .Select(x => new { x.CreatedUtc, x.Status })
            .ToListAsync(ct);

        var dailyTotal = new Dictionary<DateTime, int>();
        var dailyReady = new Dictionary<DateTime, int>();
        var hourlyRecent = new Dictionary<(DateTime Day, int Hour), (int Total, int Ready)>();
        var hourlyTotal = new int[24];
        var hourlyReady = new int[24];

        int recentTotal = 0, recentReady = 0, rangeTotal = 0, rangeReady = 0;

        foreach (var item in timestamps)
        {
            DateTime local = item.CreatedUtc.AddHours(BeijingOffset);
            DateTime day = local.Date;
            int hour = local.Hour;
            bool isReady = item.Status == "ready";

            if (day >= calendarStart && day <= localToday)
            {
                rangeTotal++;
                if (isReady) rangeReady++;
                dailyTotal[day] = dailyTotal.GetValueOrDefault(day) + 1;
                if (isReady) dailyReady[day] = dailyReady.GetValueOrDefault(day) + 1;
                hourlyTotal[hour]++;
                if (isReady) hourlyReady[hour]++;
            }

            if (day >= recentStart && day <= localToday)
            {
                recentTotal++;
                if (isReady) recentReady++;
                var key = (day, hour);
                var prev = hourlyRecent.GetValueOrDefault(key);
                hourlyRecent[key] = (prev.Total + 1, prev.Ready + (isReady ? 1 : 0));
            }
        }

        var nonZeroCounts = dailyTotal.Values.Where(v => v > 0).OrderBy(v => v).ToArray();
        int q1 = 1, q2 = 2, q3 = 4;
        if (nonZeroCounts.Length > 0)
        {
            int max = nonZeroCounts[^1];
            if (max <= 4) { q1 = 1; q2 = 2; q3 = 3; }
            else
            {
                q1 = Math.Max(1, Quantile(nonZeroCounts, 0.25));
                q2 = Math.Max(q1 + 1, Quantile(nonZeroCounts, 0.50));
                q3 = Math.Max(q2 + 1, Quantile(nonZeroCounts, 0.75));
            }
        }

        int LevelOf(int count) => count <= 0 ? 0 : count <= q1 ? 1 : count <= q2 ? 2 : count <= q3 ? 3 : 4;

        var calendar = new object[totalCalendarDays];
        int activeDays = 0, longestStreak = 0, runningStreak = 0;
        for (int i = 0; i < totalCalendarDays; i++)
        {
            DateTime day = calendarStart.AddDays(i);
            int total = dailyTotal.GetValueOrDefault(day);
            int ready = dailyReady.GetValueOrDefault(day);
            if (total > 0)
            {
                activeDays++;
                runningStreak++;
                if (runningStreak > longestStreak) longestStreak = runningStreak;
            }
            else runningStreak = 0;

            calendar[i] = new
            {
                date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                weekday = ((int)day.DayOfWeek + 6) % 7,
                total,
                ready,
                level = LevelOf(total)
            };
        }

        int currentStreak = 0;
        DateTime cursor = dailyTotal.GetValueOrDefault(localToday) > 0 ? localToday : localToday.AddDays(-1);
        while (cursor >= calendarStart && dailyTotal.GetValueOrDefault(cursor) > 0)
        {
            currentStreak++;
            cursor = cursor.AddDays(-1);
        }

        int peakHour = 0, peakHourCount = 0, lateNightCount = 0;
        var hours = new object[24];
        for (int h = 0; h < 24; h++)
        {
            if (hourlyTotal[h] > peakHourCount) { peakHourCount = hourlyTotal[h]; peakHour = h; }
            if (h <= 4) lateNightCount += hourlyTotal[h];
            hours[h] = new { hour = h, total = hourlyTotal[h], ready = hourlyReady[h] };
        }

        var days = Enumerable.Range(0, RecentDays).Select(i =>
        {
            DateTime day = recentStart.AddDays(i);
            return new
            {
                date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                counts = Enumerable.Range(0, 24).Select(hour => hourlyRecent.GetValueOrDefault((day, hour)).Total).ToArray()
            };
        }).ToArray();

        return new
        {
            offset = "+08:00",
            total = recentTotal,
            ready = recentReady,
            days,
            weeks = CalendarWeeks,
            thresholds = new[] { 0, q1, q2, q3 },
            stats = new
            {
                totalSubmissions = rangeTotal,
                readySubmissions = rangeReady,
                activeDays,
                currentStreak,
                longestStreak,
                peakHour,
                peakHourCount,
                lateNightCount,
                lateNightPercent = rangeTotal > 0 ? Math.Round(lateNightCount * 100.0 / rangeTotal, 1) : 0.0,
                rangeStart = calendarStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                rangeEnd = localToday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            },
            calendar,
            hours
        };
    }

    private static int Quantile(int[] sorted, double q)
    {
        if (sorted.Length == 0) return 0;
        int index = (int)Math.Ceiling(q * sorted.Length) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
    }
}
