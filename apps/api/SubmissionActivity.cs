using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class SubmissionActivity
{
    private const int RecentDays = 14;
    private const int CalendarWeeks = 26;
    private const int BeijingOffset = 8;
    private const int DailyFreezeThreshold = 2;
    private const int EmptySlotFreezeRun = 3;
    private const int WarmThawStartThreshold = 4;
    private const int WarmThawStep = 2;
    private const int WarmThawLookbackDays = 7;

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

        DateTime? firstActiveDay = dailyTotal.Count > 0 ? dailyTotal.Keys.Min() : null;
        DateTime freezeWindowStart = firstActiveDay.HasValue && firstActiveDay.Value < recentStart
            ? firstActiveDay.Value
            : recentStart;

        int todayCount = dailyTotal.GetValueOrDefault(localToday);
        int warmThawBudget = todayCount >= WarmThawStartThreshold
            ? Math.Min(WarmThawLookbackDays, 1 + (todayCount - WarmThawStartThreshold) / WarmThawStep)
            : 0;

        // Walk backwards through the past WarmThawLookbackDays (yesterday..today-7) and thaw frozen/frosted days
        var warmThawedDays = new HashSet<DateTime>();
        int remainingBudget = warmThawBudget;
        int lookbackFrozenStill = 0;
        for (int back = 1; back <= WarmThawLookbackDays; back++)
        {
            DateTime d = localToday.AddDays(-back);
            if (d < freezeWindowStart) break;
            int cnt = dailyTotal.GetValueOrDefault(d);
            if (cnt < DailyFreezeThreshold)
            {
                if (remainingBudget > 0)
                {
                    warmThawedDays.Add(d);
                    remainingBudget--;
                }
                else
                {
                    lookbackFrozenStill++;
                }
            }
        }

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

            bool inFreezeWindow = day >= freezeWindowStart && day <= localToday;
            bool isWarmThawed = warmThawedDays.Contains(day);
            string dayFreezeState = !inFreezeWindow
                ? "pre"
                : isWarmThawed
                    ? "warm-thawed"
                    : total == 0 ? "frozen" : total < DailyFreezeThreshold ? "frosted" : "thawed";

            calendar[i] = new
            {
                date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                weekday = ((int)day.DayOfWeek + 6) % 7,
                total,
                ready,
                level = LevelOf(total),
                frozen = inFreezeWindow && !isWarmThawed && total < DailyFreezeThreshold,
                freezeState = dayFreezeState,
                thawedByToday = isWarmThawed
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
            hours[h] = new { hour = h, total = hourlyTotal[h], ready = hourlyReady[h], frozen = hourlyTotal[h] == 0 };
        }

        var days = new object[RecentDays];
        int frozenDaysCount = 0;
        int frozenSlotsCount = 0;
        DateTime localNow = utcNow.AddHours(BeijingOffset);
        int currentHour = localNow.Hour;
        DateTime? lastSubmissionLocal = null;
        foreach (var item in timestamps)
        {
            DateTime local = item.CreatedUtc.AddHours(BeijingOffset);
            if (lastSubmissionLocal == null || local > lastSubmissionLocal.Value)
                lastSubmissionLocal = local;
        }

        for (int i = 0; i < RecentDays; i++)
        {
            DateTime day = recentStart.AddDays(i);
            bool isToday = day == localToday;
            int maxObservedHour = isToday ? currentHour : 23;
            var counts = new int[24];
            var frozenHours = new bool[24];
            int dayTotal = 0, dayReady = 0;
            for (int hour = 0; hour < 24; hour++)
            {
                var cell = hourlyRecent.GetValueOrDefault((day, hour));
                counts[hour] = cell.Total;
                dayTotal += cell.Total;
                dayReady += cell.Ready;
            }

            bool isWarmThawed = warmThawedDays.Contains(day);
            string freezeState = isWarmThawed
                ? "warm-thawed"
                : dayTotal == 0 ? "frozen" : dayTotal < DailyFreezeThreshold ? "frosted" : "thawed";
            bool dayFrozen = !isWarmThawed && dayTotal < DailyFreezeThreshold;
            if (dayFrozen) frozenDaysCount++;

            // Mark contiguous empty-hour runs (>= EmptySlotFreezeRun hours) up to maxObservedHour as frozen slots
            // Warm-thawed days have their frost melted away
            if (!isWarmThawed)
            {
                int h = 0;
                while (h <= maxObservedHour)
                {
                    if (counts[h] > 0) { h++; continue; }
                    int runStart = h;
                    while (h <= maxObservedHour && counts[h] == 0) h++;
                    int runLen = h - runStart;
                    if (runLen >= EmptySlotFreezeRun || dayFrozen)
                    {
                        for (int k = runStart; k < h; k++)
                        {
                            frozenHours[k] = true;
                            frozenSlotsCount++;
                        }
                    }
                }
            }

            days[i] = new
            {
                date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                counts,
                total = dayTotal,
                ready = dayReady,
                frozen = dayFrozen,
                freezeState,
                thawedByToday = isWarmThawed,
                frozenHours
            };
        }

        string todayState = todayCount == 0 ? "frozen" : todayCount < DailyFreezeThreshold ? "frosted" : "thawed";
        int remainingToThaw = Math.Max(0, DailyFreezeThreshold - todayCount);
        int currentHourCount = hourlyRecent.GetValueOrDefault((localToday, currentHour)).Total;
        int? hoursSinceLast = lastSubmissionLocal.HasValue
            ? Math.Max(0, (int)Math.Floor((localNow - lastSubmissionLocal.Value).TotalHours))
            : null;
        bool slotFrozen = currentHourCount == 0 && (!hoursSinceLast.HasValue || hoursSinceLast.Value >= EmptySlotFreezeRun);
        bool isFrozen = todayCount < DailyFreezeThreshold || slotFrozen;
        int warmThawedDaysCount = warmThawedDays.Count;
        string[] warmThawedDates = warmThawedDays
            .OrderByDescending(d => d)
            .Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .ToArray();

        string freezeReason;
        if (todayCount == 0)
        {
            freezeReason = $"今日尚未提交，满 {DailyFreezeThreshold} 次解冻";
        }
        else if (todayCount < DailyFreezeThreshold)
        {
            freezeReason = $"今日 {todayCount} 次提交，再提交 {remainingToThaw} 次解冻";
        }
        else if (slotFrozen)
        {
            freezeReason = warmThawedDaysCount > 0
                ? $"今日 {todayCount} 次提交（已融化前 {warmThawedDaysCount} 日），当前已连续 {hoursSinceLast} 小时无新提交"
                : $"已连续 {hoursSinceLast} 小时无新提交";
        }
        else if (warmThawedDaysCount > 0)
        {
            freezeReason = lookbackFrozenStill > 0
                ? $"今日 {todayCount} 次提交，已融化近 {WarmThawLookbackDays} 天内 {warmThawedDaysCount} 个覆霜日"
                : $"今日 {todayCount} 次提交，近 {WarmThawLookbackDays} 天覆霜日已全部解冻";
        }
        else
        {
            freezeReason = $"今日 {todayCount} 次提交，当前活跃";
        }

        return new
        {
            offset = "+08:00",
            total = recentTotal,
            ready = recentReady,
            days,
            weeks = CalendarWeeks,
            thresholds = new[] { 0, q1, q2, q3 },
            freeze = new
            {
                isFrozen,
                todayState,
                todayCount,
                dailyThreshold = DailyFreezeThreshold,
                emptyRunThreshold = EmptySlotFreezeRun,
                remainingToThaw,
                currentHour,
                currentHourCount,
                hoursSinceLast,
                slotFrozen,
                frozenDaysCount,
                frozenSlotsCount,
                warmThawThreshold = WarmThawStartThreshold,
                warmThawStep = WarmThawStep,
                warmThawLookbackDays = WarmThawLookbackDays,
                warmThawBudget,
                warmThawedDaysCount,
                warmThawedDates,
                reason = freezeReason
            },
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
