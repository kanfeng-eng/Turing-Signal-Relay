using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Worker;

internal sealed class AtomicEvaluation(ContestDb db,ContestPaths paths,SandboxClient sandbox)
{
    readonly EvaluationQueue queue=new(db);
    readonly AttemptPublication publication=new(paths);

    internal async Task RecoverAsync(CancellationToken ct)
    {
        var jobs=await db.Submissions.AsNoTracking().Where(x=>x.Status=="compiling").OrderBy(x=>x.Id).ToListAsync(ct);
        foreach(var build in jobs)
        {
            if(!EvaluationAttemptPaths.HasSafeId(build.Id))throw new InvalidDataException("Unsafe submission ID.");
            await sandbox.InvokeAsync("cancel-compile",build.Id,null,null,ct);
            await queue.FinishCompilationAsync(build,null,"编译服务重启，已恢复记录。",ct);
        }
        var matches=await db.Matches.AsNoTracking().Where(x=>x.Status=="running").OrderBy(x=>x.Id).ToListAsync(ct);
        foreach(var match in matches)
        {
            PublishedAttempt? saved;
            try { saved=await publication.RecoverAsync(match,ct); }
            catch(InvalidDataException) { saved=null; }
            catch(System.Text.Json.JsonException) { saved=null; }
            catch(FileNotFoundException) { saved=null; }
            await queue.FinishAsync(match,saved,"评测服务中断，按基础设施重试上限恢复。",ct);
            db.ChangeTracker.Clear();
        }
    }

    internal async Task<bool> ProcessOneAsync(CancellationToken ct)
    {
        var claim=await queue.ClaimAsync(DateTime.UtcNow,ct);
        if(claim==null)return false;
        if(claim.Submission is Submission build)
        {
            CompilationResult? result=null;
            string fault="编译基础设施故障。";
            try
            {
                var actual=await sandbox.CompileAsync(build,ct);
                if(actual.SourceHash!=build.SourceHash)throw new InvalidDataException("Sandbox source digest mismatch.");
                ContestJson.Write(paths.File("submissions",build.Id,"compilation.json"),actual);
                result=actual;
            }
            catch(Exception e) when(e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                fault="编译基础设施故障：" + e.GetType().Name;
            }
            await queue.FinishCompilationAsync(build,result,fault,ct);
            return true;
        }
        var match=claim.Match!;
        if(await queue.IneligibleAsync(match,ct)) {
            await queue.FinishAsync(match,null,"关联队伍已被裁判取消参赛资格。",ct);
            return true;
        }
        try
        {
            string stage=publication.OpenStage(match);
            var series=await RunInSandboxAsync(match,stage,ct);
            await publication.SealAsync(match,series,ct);
        }
        catch(Exception e) when(e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // A fully sealed/published match must never be requeued just because
            // publication or the following DB transaction becomes unavailable.
            if(!File.Exists(Path.Combine(publication.Stage(match),AttemptPublication.SealName))&&
               !File.Exists(Path.Combine(publication.Final(match),AttemptPublication.SealName)))
            {
                await queue.FinishAsync(match,null,"评测基础设施故障：" + e.GetType().Name,ct);
                return true;
            }
            throw;
        }
        var published=await publication.RecoverAsync(match,ct)??throw new InvalidDataException("Validated result disappeared.");
        await queue.FinishAsync(match,published,"",ct);
        return true;
    }
    // Existing sandbox session and rule implementation retained; only IO/state boundaries change.
    private async Task<RelaySeriesResult> RunInSandboxAsync(ContestMatch match, string output, CancellationToken cancellation)
    {



        var first = await db.Submissions.AsNoTracking().SingleAsync(x => x.Id == match.TeamASubmissionId, cancellation);
        var second = await db.Submissions.AsNoTracking().SingleAsync(x => x.Id == match.TeamBSubmissionId, cancellation);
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
        deadline.CancelAfter(EvaluationProcessor.MatchTimeLimit(config.durationTicks) + (allowDecisive ? EvaluationProcessor.MatchTimeLimit(RelayDuelDefinition.DurationTicks) : TimeSpan.Zero));
        bool mysteryBox = PlaygroundKinds.IsMysteryBox(match.Kind);
        var mysteryDigests = new MysteryActionDigest?[2];
        async Task<RelayGameOutcome> RunGameAsync(int number, int[] teamOrder, RelayConfig gameConfig, RelayMapData gameMap)
        {
            var ordered = teamOrder.Select(team => team == 0 ? first : second).ToArray();
            string directory = Path.Combine(output, "game-" + (number + 1));
            Directory.CreateDirectory(directory);
            var runs = new List<SandboxRun>();
            string launch = output + ".launch";
            Directory.CreateDirectory(launch);
            try
            {
                foreach (var item in ordered) runs.Add(await sandbox.PrepareAsync(item.Id, launch, deadline.Token));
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
            string progText = mysteryBox ? "加密盲盒对局仍在结算中。" : "常规双局完全同分，正在进行3分钟攻防决胜。";
            if(await queue.ProgressAsync(match, progText, cancellation)!=1) throw new InvalidOperationException("Evaluation claim changed.");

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
        return series;
    }
}
