using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

internal static class ScheduleChecks
{
    public static async Task RunAsync(string output)
    {
        var paths = new ContestPaths();
        var options = new DbContextOptionsBuilder<ContestDb>().UseSqlite("Data Source=" + Path.Combine(output, "schedule-check.db")).Options;
        await using var db = new ContestDb(options);
        await db.Database.EnsureCreatedAsync();
        db.Teams.AddRange(new Team { Id = "first", Name = "first" }, new Team { Id = "second", Name = "second" });
        db.Submissions.AddRange(new Submission { Id = "one", TeamId = "first", Status = "ready" }, new Submission { Id = "two", TeamId = "second", Status = "ready" });
        var future = Match("future", "official"); future.ScheduledUtc = DateTime.UtcNow.AddHours(1);
        db.Matches.Add(future); await db.SaveChangesAsync();
        var processor = new EvaluationProcessor(db, paths, null!);
        if (await processor.ProcessOneAsync(CancellationToken.None) || future.Attempts != 0)
            throw new Exception("A future official match was claimed early.");
        var practice = Match("practice", "practice"); practice.CreatedUtc = DateTime.UtcNow.AddHours(-1);
        var selfTest = Match("self-test", ContestMatch.SelfTestKind);
        selfTest.TeamBId = "first";
        selfTest.TeamBSubmissionId = "third";
        selfTest.CreatedUtc = DateTime.UtcNow.AddHours(-2);
        var official = Match("official", "official"); official.ScheduledUtc = DateTime.UtcNow.AddSeconds(-5);
        db.Matches.AddRange(practice, selfTest, official);
        db.Submissions.AddRange(new Submission { Id = "compile", TeamId = "first" }, new Submission { Id = "third", TeamId = "first", Status = "ready" });
        await db.SaveChangesAsync();
        // No compilation fixtures are supplied: this checks task claiming, not game execution.
        if (!await processor.ProcessOneAsync(CancellationToken.None) || official.Attempts != 1 || practice.Attempts != 0 || selfTest.Attempts != 0 ||
            future.Attempts != 0 || (await db.Submissions.SingleAsync(x => x.Id == "compile")).Attempts != 0)
            throw new Exception("Due official match did not take priority over compilation and practice.");
        Console.WriteLine("SCHEDULE_CLAIM_CHECKS_PASSED future-not-started official-first");
    }

    private static ContestMatch Match(string id, string kind) => new() {
        Id = id, RequestKey = id, TeamAId = "first", TeamBId = "second", TeamASubmissionId = "one", TeamBSubmissionId = "two", Kind = kind
    };
}
