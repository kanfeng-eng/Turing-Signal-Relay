#nullable enable
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text.Json;

namespace TuringSignalRelay.Evaluation;

public sealed class EvaluationProcessor(ContestDb db, ContestPaths paths, SandboxClient sandbox)
{
    private static readonly SemaphoreSlim ClaimGate = new(1, 1);

    public async Task RecoverAsync(CancellationToken cancellation)
    {
        foreach (var submission in await db.Submissions.Where(x => x.Status == "compiling").ToListAsync(cancellation))
        {
            await sandbox.InvokeAsync("cancel-compile", submission.Id, null, null, cancellation);
            submission.Status = submission.Attempts < 2 ? "queued" : "failed";
            submission.Diagnostic = "编译服务重启，已恢复记录。";
        }
        foreach (var match in await db.Matches.Where(x => x.Status == "running").ToListAsync(cancellation))
        {
            match.Status = match.Attempts < 2 ? "queued" : "failed";
            match.Diagnostic = "评测服务中断，按基础设施重试上限恢复。";
        }
        await db.SaveChangesAsync(cancellation);
    }

    public async Task<bool> ProcessOneAsync(CancellationToken cancellation)
    {
        DateTime now = DateTime.UtcNow;
        bool officialDue = await db.Matches.AnyAsync(x => x.Status == "queued" && (x.Kind == "finals" || x.Kind == "official") &&
            (x.ScheduledUtc == null || x.ScheduledUtc <= now), cancellation);
        var submission = officialDue ? null : await db.Submissions.OrderBy(x => x.CreatedUtc).FirstOrDefaultAsync(x => x.Status == "queued", cancellation);
        if (submission != null)
        {
            submission.Status = "compiling"; submission.Attempts++;
            await db.SaveChangesAsync(cancellation);
            try
            {
                var result = await sandbox.CompileAsync(submission, cancellation);
                if (result.SourceHash != submission.SourceHash) throw new InvalidDataException("Sandbox source digest mismatch.");
                submission.Status = result.Success ? "ready" : "failed";
                submission.BinaryHash = result.BinaryHash; submission.Compiler = result.Compiler;
                submission.Diagnostic = result.TimedOut ? "编译超过30秒限制。\n" + result.Diagnostic : result.Diagnostic;
                ContestJson.Write(paths.File("submissions", submission.Id, "compilation.json"), result);
            }
            catch (Exception error) when (error is not OperationCanceledException || !cancellation.IsCancellationRequested)
            {
                submission.Status = submission.Attempts < 2 ? "queued" : "failed";
                submission.Diagnostic = "编译基础设施故障 " + error.Message;
            }
            await db.SaveChangesAsync(cancellation);
            return true;
        }
        ContestMatch? match;
        await ClaimGate.WaitAsync(cancellation);
        try
        {
            await using var claim = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellation);
            DateTime yieldCutoff = now.AddSeconds(-45);
            match = await db.Matches.Where(x => x.Status == "queued" && (x.ScheduledUtc == null || x.ScheduledUtc <= now))
                .OrderByDescending(x => x.Kind == "finals")
                .ThenByDescending(x => x.Kind == "official")
                .ThenBy(x => x.EventName == OfficialAiOperations.EvoHuntEvent && x.CreatedUtc > yieldCutoff)
                .ThenBy(x => x.ScheduledUtc ?? x.CreatedUtc).ThenBy(x => x.CreatedUtc)
                .FirstOrDefaultAsync(cancellation);
            if (match == null) return false;
            match.Status = "running"; match.Attempts++;
            match.ResultDirectory = Path.Combine("matches", match.Id, "attempt-" + match.Attempts);
            await db.SaveChangesAsync(cancellation);
            await claim.CommitAsync(cancellation);
        }
        finally
        {
            ClaimGate.Release();
        }
        try
        {
            await RunMatchAsync(match, cancellation);
        }
        catch (Exception error) when (error is not OperationCanceledException || !cancellation.IsCancellationRequested)
        {
            match.Status = match.Attempts < 2 ? "queued" : "failed";
            match.Diagnostic = "评测基础设施故障 " + error.Message;
        }
        await ClaimGate.WaitAsync(cancellation);
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellation);
            if (await db.Teams.AnyAsync(x => (x.Id == match.TeamAId || x.Id == match.TeamBId) && x.Disqualified, cancellation))
            {
                match.Status = "disqualified";
                match.Diagnostic = "关联队伍已被裁判取消参赛资格。";
            }
            await db.SaveChangesAsync(cancellation);
            await transaction.CommitAsync(cancellation);
        }
        finally
        {
            ClaimGate.Release();
        }
        return true;
    }

    private async Task RunMatchAsync(ContestMatch match, CancellationToken cancellation)
    {
        string output = paths.File(match.ResultDirectory);
        Directory.CreateDirectory(output);
        if (await db.Teams.AnyAsync(x => (x.Id == match.TeamAId || x.Id == match.TeamBId) && x.Disqualified, cancellation)) return;
        var first = await db.Submissions.SingleAsync(x => x.Id == match.TeamASubmissionId, cancellation);
        var second = await db.Submissions.SingleAsync(x => x.Id == match.TeamBSubmissionId, cancellation);
        if (first.Status != "ready" || second.Status != "ready") throw new InvalidDataException("A match requires compiled submissions.");
        var compilationA = ContestJson.Read<CompilationResult>(paths.File("submissions", first.Id, "compilation.json"));
        var compilationB = ContestJson.Read<CompilationResult>(paths.File("submissions", second.Id, "compilation.json"));
        if (compilationA.SdkHash != compilationB.SdkHash) throw new InvalidDataException("Submissions use different SDK versions.");
        var bossDispatchPlan = await BossPreBattleDispatcher.BuildPlanAsync(db, paths, match, first, second, cancellation);
        var config = ContestJson.Read<RelayConfig>(Path.Combine(paths.Repository, "fixtures/protocol/relay-full-config.json"));
        var map = ContestJson.Read<RelayMapData>(Path.Combine(paths.Repository, "fixtures/world/map-v1.json"));
        config.seed = match.Seed;
        if (match.SeriesRulesVersion == RelayFrontlineDefinition.SeriesVersion) config = RelayFrontlineDefinition.Configuration(config);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        bool allowDecisive = RelayDuelDefinition.UsesDecisiveGame(match.SeriesRulesVersion);
        if (!allowDecisive && match.SeriesRulesVersion != "signal-relay-series-1") throw new InvalidDataException("Unsupported series rules.");
        deadline.CancelAfter(MatchTimeLimit(config.durationTicks) + (allowDecisive ? MatchTimeLimit(RelayDuelDefinition.DurationTicks) : TimeSpan.Zero));
        bool mysteryBox = PlaygroundKinds.IsMysteryBox(match.Kind);
        var mysteryDigests = new MysteryActionDigest?[2];
        async Task<RelayGameOutcome> RunGameAsync(int number, int[] teamOrder, RelayConfig gameConfig, RelayMapData gameMap)
        {
            var ordered = teamOrder.Select(team => team == 0 ? first : second).ToArray();
            string directory = Path.Combine(output, "game-" + (number + 1));
            Directory.CreateDirectory(directory);
            var runs = new List<SandboxRun>();
            try
            {
                foreach (var item in ordered) runs.Add(await sandbox.PrepareAsync(item.Id, directory, deadline.Token));
                var builder = mysteryBox ? null : new ObserverSnapshotBuilder(gameConfig, gameMap);
                var aiJson = new BossAwareSeedAiJson(new ServerAiJson(), ordered, bossDispatchPlan, number);
                Action<TuringSignalRelay.RelayMatchEngine>? captureAction = mysteryBox
                    ? null
                    : engine =>
                    {
                        ContestJson.Write(Path.Combine(directory, "snapshot.json"), new ObserverSnapshotResponse { protocolVersion = 1,
                            tick = engine.Tick, status = engine.Completed ? "completed" : "running", snapshot = builder!.Create(engine.GetSnapshot()) });
                    };
                var game = await RelayAiSession.RunAsync(gameConfig, gameMap, runs.Select(x => x.Launcher).ToArray(), aiJson, true,
                    deadline.Token, bridgeFactory: side => runs[side].Bridge(), capture: captureAction);
                if (!mysteryBox)
                {
                    ContestJson.Write(Path.Combine(directory, "snapshot.json"), new ObserverSnapshotResponse { protocolVersion = 1,
                        tick = game.result.finalSnapshot.tick, status = game.recording.forfeit ? "forfeit" : "completed", snapshot = builder!.Create(game.result.finalSnapshot) });
                }
                game.recording.aiSourceHashes = ordered.Select(x => x.SourceHash).ToArray();
                game.recording.aiBinaryHashes = ordered.Select(x => x.BinaryHash).ToArray();
                var audits = await Task.WhenAll(runs.Select(run => sandbox.InvokeAsync("inspect", run.Token, null, null, CancellationToken.None)));
                if (audits.Any(audit => audit.GetProperty("infrastructureFailure").GetBoolean()))
                    throw new IOException("The trusted sandbox supervisor reported an infrastructure failure.");
                ContestJson.Write(Path.Combine(directory, "sandbox.audit.json"), audits);
                game.recording.sdkSourceHash = compilationA.SdkHash;
                var verified = RelayReplay.Verify(game.recording);
                if (verified.StateHash() != game.result.stateHash) throw new InvalidDataException("Evaluation replay digest mismatch.");
                if (mysteryBox && number is 0 or 1)
                {
                    mysteryDigests[number] = MysteryActionDigest.Extract(game.recording, teamOrder, challengerTeam: 0);
                }
                if (!mysteryBox)
                {
                    ContestJson.Write(Path.Combine(directory, "relay.replay.json"), game.recording);
                    ContestJson.Write(Path.Combine(directory, "relay.result.json"), game.result);
                }
                ContestJson.Write(Path.Combine(directory, "ai.report.json"), new { game.cpuBudgetEnforced, game.timeouts,
                    game.failures, game.observedPeakBytes, resources = runs.Select(x => new {
                        cpu = File.ReadAllText(Path.Combine(x.ResourceDirectory, "cpu.stat")),
                        memory = File.ReadAllText(Path.Combine(x.ResourceDirectory, "memory.events")),
                        pids = File.ReadAllText(Path.Combine(x.ResourceDirectory, "pids.events")) }).ToArray() });
                if (!mysteryBox)
                {
                    for (int side = 0; side < 2; side++) await File.WriteAllTextAsync(Path.Combine(directory, "ai-" + side + ".stderr.txt"), game.diagnostics[side] ?? "", deadline.Token);
                }
                return new RelayGameOutcome { result = game.result, forfeit = game.recording.forfeit, faultSide = game.recording.faultSide,
                    teamBySide = teamOrder };
            }
            catch
            {
                deadline.Cancel();
                throw;
            }
            finally
            {
                await Task.WhenAll(runs.Select(run => run.ReleaseAsync()));
            }
        }
        var outcomes = await Task.WhenAll(RunGameAsync(0, new[] { 0, 1 }, config, map), RunGameAsync(1, new[] { 1, 0 }, config, map));
        var series = RelaySeries.Aggregate(outcomes[0], outcomes[1], match.DecisiveAttackerTeam, decisiveRequired: allowDecisive);
        if (match.Kind == "finals" && series.status == "needs-decisive-stage")
        {
            series.status = "completed";
            series.decision = "draw";
            series.winnerTeam = -1;
        }
        if (series.status == "needs-decisive-stage")
        {
            match.Diagnostic = mysteryBox ? "加密盲盒对局仍在结算中。" : "常规双局完全同分，正在进行3分钟攻防决胜。";
            await db.SaveChangesAsync(cancellation);
            var decisive = await RunGameAsync(2, new[] { match.DecisiveAttackerTeam, 1 - match.DecisiveAttackerTeam }, RelayDuelDefinition.Configuration(config), RelayDuelDefinition.Map());
            series = RelaySeries.Aggregate(outcomes[0], outcomes[1], match.DecisiveAttackerTeam, decisive);
        }
        ContestJson.Write(Path.Combine(output, "series.result.json"), series);
        if (mysteryBox)
        {
            var commentary = MysteryCommentaryGenerator.Generate(match, series, mysteryDigests);
            ContestJson.Write(Path.Combine(output, "mystery-commentary.json"), commentary);
        }
        BossPreBattleDispatcher.RecordCompletedSeries(paths, bossDispatchPlan, series);
        var artifacts = new List<MatchArtifact>();
        var outputs = mysteryBox
            ? new List<(string, string)> { ("result", "series.result.json"), ("mystery-commentary", "mystery-commentary.json") }
            : new List<(string, string)> { ("result", "series.result.json"), ("replay-1", "game-1/relay.replay.json"), ("replay-2", "game-2/relay.replay.json") };
        if (!mysteryBox && series.decisiveGame != null) outputs.Add(("replay-3", "game-3/relay.replay.json"));
        foreach (var artifact in outputs)
        {
            string file = Path.Combine(output, artifact.Item2);
            await using var stream = File.OpenRead(file);
            artifacts.Add(new MatchArtifact { MatchId = match.Id, Name = artifact.Item1,
                RelativePath = Path.Combine(match.ResultDirectory, artifact.Item2),
                Sha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellation)), Bytes = stream.Length });
        }
        db.Artifacts.AddRange(artifacts);
        match.Status = "completed";
        match.Diagnostic = mysteryBox
            ? "加密盲盒结算完成。"
            : (series.status != "completed" ? "评测完成，存在选手故障。" : series.decisiveGame != null ? "攻防决胜完成，已决出胜负。" : "双局评测完成。");
    }

    public static TimeSpan MatchTimeLimit(int durationTicks)
    {
        if (durationTicks is < 1 or > 9000) throw new ArgumentOutOfRangeException(nameof(durationTicks));
        return TimeSpan.FromMilliseconds((long)durationTicks * RelayAiSession.FrameWallMilliseconds +
            2L * RelayAiSession.StartupMilliseconds) + TimeSpan.FromMinutes(2);
    }
}
