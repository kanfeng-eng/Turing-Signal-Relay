using System.Text.Json;
using TuringSignalRelay.Evaluation;
using TuringSignalRelay.Worker;

try
{
    if (args.Length == 1 && args[0] == "verify-config")
    {
        var admission = WorkerAdmission.Validate(new ContestPaths(), ContestProvider.UsePostgres);
        Console.WriteLine($"WORKER_ADMISSION_VALIDATED provider={(admission.UsePostgres ? "postgresql" : "sqlite")} database=not-checked worker=not-started");
        return 0;
    }
    if (args.Length == 1 && args[0] == "verify-database")
    {
        var paths = new ContestPaths();
        var admission = WorkerAdmission.Validate(paths, ContestProvider.UsePostgres);
        if (admission.UsePostgres)
        {
            await using var inspected = await WorkerDatabase.OpenVerifiedPostgresAsync(admission, CancellationToken.None);
        }
        else await WorkerDatabase.VerifySqliteReadOnlyAsync(paths, CancellationToken.None);
        Console.WriteLine("WORKER_DATABASE_VERIFIED worker=not-started");
        return 0;
    }
    if (args.Length == 1 && args[0] == "serve")
    {
        await EvaluationWorker.RunAsync();
        return 0;
    }
    if (args.Length == 1 && args[0] == "backfill-mystery-commentary")
    {
        var paths = new ContestPaths();
        var builder = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<ContestDb>();
        ContestProvider.Configure(builder, paths);
        await using var db = new ContestDb(builder.Options);
        var completed = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            db.Matches.Where(m => m.Kind == PlaygroundKinds.MysteryBox && m.Status == "completed" && m.ResultDirectory != ""));
        int backfilled = 0, scrubbed = 0, skipped = 0;
        foreach (var match in completed)
        {
            string outDir = paths.File(match.ResultDirectory);
            string seriesPath = Path.Combine(outDir, "series.result.json");
            string commPath = Path.Combine(outDir, "mystery-commentary.json");
            if (!File.Exists(seriesPath)) { skipped++; continue; }

            if (!File.Exists(commPath))
            {
                var series = ContestJson.Read<TuringSignalRelay.RelaySeriesResult>(seriesPath);
                var digests = new MysteryActionDigest?[2];
                for (int gi = 0; gi < 2; gi++)
                {
                    string replayFile = Path.Combine(outDir, $"game-{gi + 1}", "relay.replay.json");
                    if (File.Exists(replayFile))
                    {
                        try
                        {
                            var rec = ContestJson.Read<TuringSignalRelay.RelayRecording>(replayFile);
                            int[] teamOrder = series.games is { Length: > 1 } && series.games[gi]?.teamBySide is { Length: 2 } tbs
                                ? tbs : (gi == 0 ? new[] { 0, 1 } : new[] { 1, 0 });
                            digests[gi] = MysteryActionDigest.Extract(rec, teamOrder, challengerTeam: 0);
                        }
                        catch { /* Fallback to series-only telemetry if replay unreadable */ }
                    }
                }
                var commentary = MysteryCommentaryGenerator.Generate(match, series, digests);
                ContestJson.Write(commPath, commentary);

                await using var stream = File.OpenRead(commPath);
                string sha = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(stream));
                long len = stream.Length;

                var oldReplays = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                    db.Artifacts.Where(a => a.MatchId == match.Id && (a.Name == "replay-1" || a.Name == "replay-2" || a.Name == "replay-3")));
                if (oldReplays.Count > 0) db.Artifacts.RemoveRange(oldReplays);

                bool hasCommArt = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(
                    db.Artifacts, a => a.MatchId == match.Id && a.Name == "mystery-commentary");
                if (!hasCommArt)
                {
                    db.Artifacts.Add(new MatchArtifact
                    {
                        MatchId = match.Id,
                        Name = "mystery-commentary",
                        RelativePath = Path.Combine(match.ResultDirectory, "mystery-commentary.json").Replace('\\', '/'),
                        Sha256 = sha,
                        Bytes = len
                    });
                }
                match.Diagnostic = "加密盲盒结算完成。";
                await db.SaveChangesAsync();
                backfilled++;
            }

            // Burn-after-reading scrub for raw mystery-box replays/snapshots/stderr
            foreach (int gn in new[] { 1, 2, 3 })
            {
                string gdir = Path.Combine(outDir, $"game-{gn}");
                if (!Directory.Exists(gdir)) continue;
                foreach (string fn in new[] { "relay.replay.json", "relay.result.json", "snapshot.json", "ai-0.stderr.txt", "ai-1.stderr.txt" })
                {
                    string fp = Path.Combine(gdir, fn);
                    if (File.Exists(fp))
                    {
                        File.Delete(fp);
                        scrubbed++;
                    }
                }
            }
        }
        Console.WriteLine($"MYSTERY_BACKFILL_DONE total={completed.Count} backfilled={backfilled} scrubbed_files={scrubbed} skipped={skipped}");
        return 0;
    }
    // Explicit compatibility command for our own old Unity judge. Never pass
    // a contestant program or downloaded executable to this command.
    string[] bootstrap = args.Length == 4 && args[0] == "bootstrap" ? args[1..] : args;
    if (bootstrap.Length != 3)
    {
        Console.Error.WriteLine("Usage: Worker verify-config | verify-database | serve | bootstrap TRUSTED_JUDGE NEW_OUTPUT TIMEOUT_SECONDS");
        return 2;
    }
    var output = Path.GetFullPath(bootstrap[1]);
    if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Use a new output directory.");
    if (!int.TryParse(bootstrap[2], out int timeout) || timeout < 1 || timeout > 3600)
        throw new ArgumentException("Timeout must be 1..3600 seconds.");
    var runner = new BootstrapMatchRunner();
    var reports = new List<BootstrapRun>();
    for (int game = 0; game < 2; game++)
        reports.Add(await runner.RunAsync(bootstrap[0], Path.Combine(output, "game-" + game),
            TimeSpan.FromSeconds(timeout), CancellationToken.None));
    await File.WriteAllTextAsync(Path.Combine(output, "runs.json"), JsonSerializer.Serialize(reports,
        new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine("BOOTSTRAP_PAIR_FINISHED games=2 succeeded=" + reports.Count(result => result.Succeeded));
    return reports.All(result => result.Succeeded) ? 0 : 1;
}
catch (System.Data.Common.DbException)
{
    Console.Error.WriteLine("Worker could not verify the target database.");
    return 1;
}
catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException or InvalidDataException
    or JsonException or UnauthorizedAccessException or PlatformNotSupportedException)
{
    // Output is a local operator log, not a browser response. Don't echo approval or connection contents.
    Console.Error.WriteLine(error is IOException ?
        "Worker could not open or exclusively lock a required operator file." : error.Message);
    return 1;
}
