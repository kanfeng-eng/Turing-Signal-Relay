using Microsoft.EntityFrameworkCore;
using Npgsql;
using TuringSignalRelay;
using TuringSignalRelay.Evaluation;
using TuringSignalRelay.Worker;

// Only reached after QueueProof's disposable generated data/ledger and loopback
// marker checks. There is no Worker serve, sandbox executable, timer lease or
// contestant process. The tested ownership/claim/recovery code is the real code.
internal static class CrashQueueProof
{
    static readonly DateTime Clock = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);
    const string Unsealed = "crash-unsealed-fixture";
    const string Published = "crash-published-fixture";
    const string Future = "crash-future-fixture";

    internal static async Task RunAsync(ContestDb db, ContestPaths paths, DirectoryInfo legacy, bool pg, string mode)
    {
        if (mode == "verify-only")
        {
            Must(!pg, "A fixture PostgreSQL marker cannot authorize verification.");
            await WorkerDatabase.VerifySqliteReadOnlyAsync(paths, CancellationToken.None);
            Console.WriteLine("CRASH_PROOF_SQLITE_READ_ONLY_PASS");
            return;
        }
        if (mode is not ("seed" or "hold-unsealed" or "hold-published" or "contend" or "contend-pg" or
            "recover-unsealed" or "retry-unsealed" or "settle-unsealed" or "recover-published"))
            throw new ArgumentException("Unknown crash test phase.");
        var local = new WorkerAdmission(paths.Data, new string('0',64), pg);
        if (mode == "contend")
        {
            try { using var unexpected = local.AcquireDataOwnership(); }
            catch (IOException) { Console.WriteLine("CRASH_PROOF_LIVE_OWNER_BLOCKED"); return; }
            throw new InvalidOperationException("A live test owner did not block the second process.");
        }
        if (mode == "contend-pg")
        {
            Must(pg, "PG owner test requires its disposable loopback database.");
            await using var other = await OpenPgAsync();
            try { await WorkerDatabase.AcquirePostgresOwnershipAsync(other, CancellationToken.None); }
            catch (InvalidOperationException e) when (e.Message.StartsWith("Another Worker", StringComparison.Ordinal))
            { Console.WriteLine("CRASH_PROOF_LIVE_PG_SESSION_BLOCKED"); return; }
            throw new InvalidOperationException("A live PG session failed to exclude the second owner.");
        }

        using var lockFile = local.AcquireDataOwnership();
        await using var session = pg ? await OpenPgAsync() : null;
        if (session != null)
        {
            db.Database.SetDbConnection(session, contextOwnsConnection: false);
            await WorkerDatabase.AcquirePostgresOwnershipAsync(session, CancellationToken.None);
        }
        var ct = CancellationToken.None;
        var queue = new EvaluationQueue(db);
        var publication = new AttemptPublication(paths);
        Task<ContestMatch> Match(string id) => db.Matches.AsNoTracking().SingleAsync(m => m.Id == id);
        async Task RecoverMatches()
        {
            Must(!await db.Submissions.AnyAsync(x => x.Status == "compiling"), "Only sandbox-free match recovery is permitted.");
            await new AtomicEvaluation(db, paths, sandbox: null!).RecoverAsync(ct);
        }
        var sampleId = ContestJson.Read<System.Text.Json.JsonElement>(Path.Combine(legacy.FullName, "fixture.json"))
            .GetProperty("matchId").GetString() ?? throw new InvalidDataException("Missing synthetic match ID.");
        var sample = await Match(sampleId);
        var historical = Path.Combine(legacy.FullName, "data", sample.ResultDirectory);
        Must(sample.Status == "completed" && sample.Attempts == 1 && await db.Artifacts.CountAsync(a => a.MatchId == sampleId) == 3,
             "Historical fixture changed.");

        if (mode == "seed")
        {
            ContestMatch New(string id, int order, DateTime? when = null) => new()
            {
                Id = id, Kind = when.HasValue ? "official" : "practice", Seed = sample.Seed,
                TeamAId = sample.TeamAId, TeamBId = sample.TeamBId,
                TeamASubmissionId = sample.TeamASubmissionId, TeamBSubmissionId = sample.TeamBSubmissionId,
                RequestKey = id, CreatedUtc = Clock.AddMinutes(order), ScheduledUtc = when,
                SeriesRulesVersion = sample.SeriesRulesVersion, DecisiveAttackerTeam = sample.DecisiveAttackerTeam
            };
            db.Matches.AddRange(New(Unsealed,-2),New(Published,-1),New(Future,-3,Clock.AddDays(1)));
            await db.SaveChangesAsync();
        }
        else if (mode is "hold-unsealed" or "hold-published")
        {
            bool sealedMode = mode == "hold-published";
            var claim = (await queue.ClaimAsync(Clock,ct))?.Match ?? throw new InvalidOperationException("No fixture claim.");
            Must(claim.Id == (sealedMode ? Published : Unsealed) && claim.Status == "running" &&
                 claim.Attempts == 1 && claim.ResultDirectory == EvaluationAttemptPaths.Relative(claim.Id,1), "Unexpected fixture claim.");
            string stage = publication.OpenStage(claim);
            if (!sealedMode)
            {
                var snapshot = ContestJson.Read<ObserverSnapshotResponse>(Path.Combine(historical,"game-2","snapshot.json"));
                snapshot.tick = 37;
                snapshot.status = "running";
                var game = Directory.CreateDirectory(Path.Combine(stage,"game-2"));
                ContestJson.Write(Path.Combine(game.FullName,"snapshot.json"),snapshot);
                File.WriteAllText(Path.Combine(game.FullName,"ai-1.stderr.txt"),"unsealed fixture; not an output\n");
            }
            else
            {
                foreach (string round in new[]{"game-1","game-2"})
                {
                    var folder = Directory.CreateDirectory(Path.Combine(stage,round)).FullName;
                    foreach (string f in new[]{"relay.replay.json","relay.result.json","snapshot.json","ai-0.stderr.txt","ai-1.stderr.txt"})
                        File.Copy(Path.Combine(historical,round,f),Path.Combine(folder,f));
                    File.WriteAllText(Path.Combine(folder,"ai.report.json"),"{\"testOnly\":true}");
                    File.WriteAllText(Path.Combine(folder,"sandbox.audit.json"),"{\"testOnly\":true}");
                }
                string seriesFile = Path.Combine(stage,"series.result.json");
                File.Copy(Path.Combine(historical,"series.result.json"),seriesFile);
                await publication.SealAsync(claim,ContestJson.Read<RelaySeriesResult>(seriesFile),ct);
                Must(await publication.RecoverAsync(claim,ct) is { Artifacts.Count: 3 }, "Fixture rename did not complete.");
            }
            Must((await Match(claim.Id)).Status == "running" && !await db.Artifacts.AnyAsync(a=>a.MatchId==claim.Id),
                 "Hold point must be after claim but before DB completion.");
            Console.WriteLine(sealedMode ? "CRASH_PROOF_HOLD_PUBLISHED" : "CRASH_PROOF_HOLD_UNSEALED");
            Console.Out.Flush();
            await Task.Delay(TimeSpan.FromSeconds(65),ct);
            throw new TimeoutException("Parent did not terminate its own fixture process.");
        }
        else if (mode == "recover-unsealed")
        {
            Must((await Match(Unsealed)) is { Status:"running",Attempts:1 },"Expected an interrupted first attempt.");
            await RecoverMatches();
            await RecoverMatches();
            var recovered = await Match(Unsealed);
            Must(recovered is { Status:"queued",Attempts:1 } && Directory.Exists(publication.Stage(recovered)) &&
                 !Directory.Exists(publication.Final(recovered)) && !await db.Artifacts.AnyAsync(a=>a.MatchId==Unsealed),
                 "Unsealed output was not quarantined and retried exactly once.");
        }
        else if (mode == "retry-unsealed")
        {
            var stale = await Match(Unsealed);
            stale.Status = "running"; // A snapshot of the old process's original claim.
            var claim = (await queue.ClaimAsync(Clock,ct))?.Match;
            Must(claim is { Id:Unsealed,Status:"running",Attempts:2 } &&
                 claim.ResultDirectory != stale.ResultDirectory,"Retry did not get a distinct second attempt.");
            Must(await queue.ProgressAsync(stale,"stale progress",ct)==0 &&
                 !await queue.FinishAsync(stale,null,"stale result",ct) &&
                 await queue.ProgressAsync(claim!,"test second attempt",ct)==1,"Stale ownership wrote back.");
        }
        else if (mode == "settle-unsealed")
        {
            Must((await Match(Unsealed)) is { Status:"running",Attempts:2 },"Expected unsealed second attempt.");
            await RecoverMatches();
            Must((await Match(Unsealed)) is { Status:"failed",Attempts:2 } &&
                 !await db.Artifacts.AnyAsync(x=>x.MatchId==Unsealed),"Two interruptions did not exhaust the retry budget.");
        }
        else
        {
            var claim = await Match(Published);
            Must(claim is { Status:"running",Attempts:1 },"Expected renamed publication before DB commit.");
            var contents = File.ReadAllBytes(Path.Combine(publication.Final(claim),"series.result.json"));
            await RecoverMatches();
            await RecoverMatches();
            var after = await Match(Published);
            Must(after is { Status:"completed",Attempts:1 } &&
                 (await db.Artifacts.AsNoTracking().Where(x=>x.MatchId==Published).CountAsync())==3 &&
                 ContestJson.Hash(contents)==ContestJson.Hash(File.ReadAllBytes(Path.Combine(publication.Final(after),"series.result.json"))),
                 "Published result was not registered exactly once for the same attempt.");
        }
        Must((await Match(Future)) is { Status:"queued",Attempts:0 },"Future official activity was altered.");
        Console.WriteLine("CRASH_PROOF_PHASE_PASS " + mode);
    }

    private static async Task<NpgsqlConnection> OpenPgAsync()
    {
        var settings = new NpgsqlConnectionStringBuilder(ContestProvider.PostgresConnection())
            { Pooling=false,Multiplexing=false };
        if (settings.Host != "127.0.0.1" || settings.Database != "r4_fixture")
            throw new InvalidOperationException("Not the disposable database checked by QueueProof.");
        var connection = new NpgsqlConnection(settings.ConnectionString);
        try { await connection.OpenAsync(); return connection; }
        catch { await connection.DisposeAsync(); throw; }
    }

    private static void Must(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}

