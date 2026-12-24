using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TuringSignalRelay;
using TuringSignalRelay.Evaluation;

internal static class DecisiveSeriesChecks
{
    public static async Task RunAsync(string output)
    {
        var options = new DbContextOptionsBuilder<ContestDb>()
            .UseSqlite("Data Source=" + Path.Combine(output, "decisive-migration.db")).Options;
        await using var db = new ContestDb(options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261203014927_CompetitionWorkspace");
        db.Teams.AddRange(new Team { Id = "a", Name = "A" }, new Team { Id = "b", Name = "B" });
        db.Submissions.AddRange(new Submission { Id = "a1", TeamId = "a", Status = "ready" },
            new Submission { Id = "b1", TeamId = "b", Status = "ready" });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO Matches (Id, TeamASubmissionId, TeamBSubmissionId, TeamAId, TeamBId,
              Seed, RequestKey, Status, Diagnostic, ResultDirectory, CreatedUtc, Attempts)
            VALUES ('legacy', 'a1', 'b1', 'a', 'b', 1, 'legacy', 'completed',
              'old draw retained', 'matches/legacy', '2026-12-03 00:00:00', 1)
            """);
        await db.Database.MigrateAsync();
        int cases = 0;
        void Check(bool condition, string name) { if (!condition) throw new Exception("DECISIVE_SERIES_FAIL " + name); cases++; }
        var legacy = await db.Matches.AsNoTracking().SingleAsync(x => x.Id == "legacy");
        Check(legacy.SeriesRulesVersion == "signal-relay-series-1" && legacy.DecisiveAttackerTeam == 0 &&
            legacy.Diagnostic == "old draw retained" && legacy.Status == "completed", "migration preserves historical rules and result");
        Check(!(await db.Database.GetPendingMigrationsAsync()).Any(), "all migrations applied");
        var operations = new ContestOperations(db, new ContestPaths());
        string firstKey = Guid.NewGuid().ToString("N");
        var first = await operations.CreateMatchAsync("a1", "b1", 7, firstKey, CancellationToken.None);
        Check(first.SeriesRulesVersion == RelayFrontlineDefinition.SeriesVersion && Attacker(first) == "a", "first meeting announces frontline rules and team A attack");
        var retry = await operations.CreateMatchAsync("a1", "b1", 7, firstKey, CancellationToken.None);
        Check(first.Id == retry.Id && retry.DecisiveAttackerTeam == first.DecisiveAttackerTeam, "request retry preserves role");
        first.SeriesRulesVersion = RelayDuelDefinition.SeriesVersion;
        await db.SaveChangesAsync();
        var second = await operations.CreateMatchAsync("b1", "a1", 7, Guid.NewGuid().ToString("N"), CancellationToken.None);
        Check(second.SeriesRulesVersion == RelayFrontlineDefinition.SeriesVersion && Attacker(second) == "b", "swapped listing and rules upgrade still alternate physical attacker");
        var third = await operations.CreateMatchAsync("a1", "b1", 7, Guid.NewGuid().ToString("N"), CancellationToken.None);
        Check(Attacker(third) == "a", "third meeting alternates back");
        Check(await db.Matches.CountAsync() == 4, "idempotency creates exactly one arranged match");
        bool rejected = false;
        try { await operations.CreateMatchAsync("b1", "a1", 7, firstKey, CancellationToken.None); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, "request key cannot change teams or announced roles");
        Console.WriteLine("DECISIVE_SERIES_CHECKS_PASSED cases=" + cases);
    }

    private static string Attacker(ContestMatch match) => match.DecisiveAttackerTeam == 0 ? match.TeamAId : match.TeamBId;
}
