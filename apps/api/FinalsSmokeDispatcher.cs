#nullable enable
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed class FinalsSmokeDispatcher(
    IServiceScopeFactory scopeFactory,
    FinalsPortalService portal,
    ILogger<FinalsSmokeDispatcher> logger) : BackgroundService
{
    private const int HotfixSmokeSeed = 20261228;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await DispatchPendingSmokeTestsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "FinalsSmokeDispatcher tick failed.");
            }
        }
    }

    private async Task DispatchPendingSmokeTestsAsync(CancellationToken ct)
    {
        var store = portal.GetSnapshot();
        string phase = FinalsPortalService.ComputeHotfixPhase(store, DateTime.UtcNow);
        if (phase is not ("open" or "grace")) return;

        var pending = new List<(string TeamId, string SubmissionId)>();
        foreach (var (teamId, rec) in store.Teams)
        {
            if (!rec.HotfixEligible) continue;
            foreach (var attempt in rec.HotfixAttempts)
            {
                if (!string.IsNullOrWhiteSpace(attempt.SmokeMatchId)) continue;
                if (!attempt.ReceivedWithinWindow && !attempt.JudgeProxy) continue;
                pending.Add((teamId, attempt.SubmissionId));
            }
        }
        if (pending.Count == 0) return;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ContestDb>();
        var ops = scope.ServiceProvider.GetRequiredService<ContestOperations>();

        var baseline = await portal.ResolveSmokeBaselineAsync(db, store, ct);
        if (baseline == null) return;

        var subIds = pending.Select(p => p.SubmissionId).Distinct(StringComparer.Ordinal).ToList();
        var readySet = (await db.Submissions.AsNoTracking()
            .Where(s => subIds.Contains(s.Id) && s.Status == "ready" && s.ArchivedUtc == null)
            .Select(s => s.Id)
            .ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var (teamId, subId) in pending)
        {
            if (!readySet.Contains(subId)) continue;
            try
            {
                // Deterministic 32-hex RequestKey per hotfix submission to ensure idempotent smoke queuing.
                string reqKey = Convert.ToHexStringLower(
                    System.Security.Cryptography.MD5.HashData(
                        System.Text.Encoding.UTF8.GetBytes($"finals-smoke:{subId}:{baseline.Id}")));

                var match = await ops.CreateMatchAsync(
                    firstId: subId,
                    secondId: baseline.Id,
                    seed: HotfixSmokeSeed,
                    requestKey: reqKey,
                    kind: OfficialAiOperations.Kind,
                    cancellation: ct,
                    initiatorUserId: null,
                    eventName: FinalsPortalService.SmokeEventName,
                    roundName: "四强热修基线烟测");

                portal.AttachSmokeMatch(teamId, subId, match.Id);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Unable to queue finals hotfix smoke match for team {TeamId} submission {SubmissionId}.", teamId, subId);
            }
        }
    }
}
