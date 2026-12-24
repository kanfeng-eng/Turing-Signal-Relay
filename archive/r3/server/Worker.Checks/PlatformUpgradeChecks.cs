using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

public static class PlatformUpgradeChecks
{
    public static async Task RunAsync(string output)
    {
        string directory = Path.Combine(output, "platform-upgrade");
        Directory.CreateDirectory(directory);
        string? previous = Environment.GetEnvironmentVariable("TSR_DATA");
        Environment.SetEnvironmentVariable("TSR_DATA", directory);
        var paths = new ContestPaths(); paths.Initialize();
        var options = new DbContextOptionsBuilder<ContestDb>().UseSqlite(paths.ConnectionString).Options;
        var passed = new List<string>();
        void Check(bool value, string name) { if (!value) throw new Exception("PLATFORM_UPGRADE_FAIL " + name); passed.Add(name); }
        async Task<T> Use<T>(Func<PlatformUpgradeOperations, Task<T>> action)
        {
            await using var db = new ContestDb(options);
            return await action(new PlatformUpgradeOperations(db, new ContestOperations(db, paths)));
        }
        async Task Reject(Func<PlatformUpgradeOperations, Task> action, string name)
        {
            bool rejected = false;
            try { await Use(async operations => { await action(operations); return true; }); }
            catch (Exception error) when (error is ArgumentException or UnauthorizedAccessException or KeyNotFoundException) { rejected = true; }
            Check(rejected, name);
        }
        var token = CancellationToken.None;
        try
        {
            await using (var db = new ContestDb(options))
            {
                await db.Database.EnsureCreatedAsync();
                foreach (string name in new[] { "a", "am", "b", "bm", "bn", "c", "d", "e", "f", "g", "h", "i", "j", "loose", "judge" })
                    db.Users.Add(new ContestUser { Id = name, UserName = name, NormalizedUserName = name.ToUpperInvariant() });
                db.Roles.Add(new IdentityRole { Id = "judge-role", Name = "Judge", NormalizedName = "JUDGE" });
                db.UserRoles.Add(new IdentityUserRole<string> { RoleId = "judge-role", UserId = "judge" });
                await db.SaveChangesAsync();
                foreach (string name in new[] { "a", "b", "c", "d", "e", "f", "g", "h", "i", "j" })
                    db.Teams.Add(new Team { Id = name, Name = "Team " + name, CaptainUserId = name });
                await db.SaveChangesAsync();
                foreach (var user in await db.Users.ToListAsync())
                    if (user.Id is not ("loose" or "judge")) user.TeamId = user.Id == "am" ? "a" : user.Id is "bm" or "bn" ? "b" : user.Id;
                foreach (string name in new[] { "a", "b", "c", "d", "e", "f", "g", "h", "i", "j" })
                    for (int version = 1; version <= 2; version++)
                        db.Submissions.Add(new Submission { Id = name + version, TeamId = name, Status = "ready", DisplayName = "AI " + name,
                            Version = version.ToString(), SourceHash = "private-source", BinaryHash = "private-binary", Diagnostic = "private-diagnostic" });
                await db.SaveChangesAsync();
            }
            string publicTeams = JsonSerializer.Serialize(await Use(operations => operations.TeamsAsync(token)));
            Check(!publicTeams.Contains("private-source") && !publicTeams.Contains("private-binary") && !publicTeams.Contains("private-diagnostic"), "public teams do not disclose private submission data");
            await Reject(operations => operations.TeamAsync("a", false, "b", token), "foreign team roster denied");
            await Reject(operations => operations.RenameTeamAsync("am", false, null, "member rename", token), "ordinary member cannot manage team");
            await Reject(operations => operations.RenameTeamAsync("a", false, "b", "foreign rename", token), "foreign captain management denied");
            await Use(operations => operations.RenameTeamAsync("judge", true, "a", "Renamed A", token));
            Check(JsonSerializer.Serialize(await Use(operations => operations.TeamAsync("a", false, null, token))).Contains("Renamed A"), "judge manages selected team");
            await Reject(operations => operations.InviteMemberAsync("a", false, null, "judge", token), "judge cannot join team");
            await Reject(operations => operations.InviteMemberAsync("a", false, null, "b", token), "other team captain cannot be pulled into team");
            var memberInvite = await Use(operations => operations.InviteMemberAsync("a", false, null, "bm", token));
            await Reject(operations => operations.RespondMemberAsync("am", memberInvite.Id, true, token), "only invited person can accept membership");
            await Use(operations => operations.RespondMemberAsync("bm", memberInvite.Id, true, token));
            await Use(operations => operations.RespondMemberAsync("bm", memberInvite.Id, true, token));
            await using (var db = new ContestDb(options)) Check((await db.Users.SingleAsync(x => x.Id == "bm")).TeamId == "a", "membership acceptance moves member idempotently");
            await Reject(operations => operations.RemoveMemberAsync("a", false, null, "a", token), "captain cannot be removed before transfer");
            await Use(operations => operations.TransferCaptainAsync("a", false, null, "am", token));
            await Reject(operations => operations.RenameTeamAsync("a", false, null, "old captain", token), "former captain loses management rights");
            await Use(async operations => { await operations.RemoveMemberAsync("am", false, null, "a", token); return true; });
            await Use(operations => operations.TransferCaptainAsync("judge", true, "a", "bm", token));
            await Use(operations => operations.TransferCaptainAsync("judge", true, "a", "am", token));
            Check(true, "captain transfer judge override and member removal");
            var expiringMember = await Use(operations => operations.InviteMemberAsync("am", false, null, "loose", token));
            await using (var db = new ContestDb(options)) { (await db.TeamMemberInvitations.SingleAsync(x => x.Id == expiringMember.Id)).ExpiresUtc = DateTime.UtcNow.AddSeconds(-1); await db.SaveChangesAsync(); }
            await Reject(operations => operations.RespondMemberAsync("loose", expiringMember.Id, true, token), "expired member invitation rejected");
            var joining = await Use(operations => operations.InviteMemberAsync("am", false, null, "loose", token));
            var staleMember = await Use(operations => operations.InviteMemberAsync("b", false, null, "loose", token));
            await Use(operations => operations.RespondMemberAsync("loose", joining.Id, true, token));
            await Reject(operations => operations.RespondMemberAsync("loose", staleMember.Id, true, token), "joining a team invalidates other pending membership invitations");
            var newlyCaptain = await Use(operations => operations.InviteMemberAsync("b", false, null, "loose", token));
            await Use(operations => operations.TransferCaptainAsync("am", false, null, "loose", token));
            await Reject(operations => operations.RespondMemberAsync("loose", newlyCaptain.Id, true, token), "membership acceptance rechecks newly acquired captain status");
            await Use(operations => operations.TransferCaptainAsync("loose", false, null, "am", token));
            await Use(operations => operations.CancelMemberAsync("b", false, newlyCaptain.Id, token));

            await Reject(operations => operations.InviteMatchAsync("bm", "a", "a1", token), "same-team games use self-test rather than invitation");
            await Reject(operations => operations.InviteMatchAsync("bm", "b", "b1", token), "member invitation requires own ready version");
            var practiceInvite = await Use(operations => operations.InviteMatchAsync("bm", "b", "a1", token));
            var incoming = JsonSerializer.SerializeToElement(await Use(operations => operations.InvitationsAsync("bn", token))).GetProperty("incoming");
            Check(incoming[0].GetProperty("canRespond").GetBoolean(), "ordinary recipient can respond to team invitation");
            await Reject(operations => operations.RespondMatchAsync("c", practiceInvite.Id, true, "c1", token), "foreign captain cannot accept match");
            await Reject(operations => operations.RespondMatchAsync("bn", practiceInvite.Id, true, "a1", token), "recipient member cannot select another team's version");
            var accepted = await Use(operations => operations.RespondMatchAsync("bn", practiceInvite.Id, true, "b1", token));
            var retried = await Use(operations => operations.RespondMatchAsync("b", practiceInvite.Id, true, "b1", token));
            Check(accepted.MatchId == retried.MatchId, "acceptance idempotently returns one practice match");
            await using (var db = new ContestDb(options))
            {
                var match = await db.Matches.SingleAsync();
                Check(match.Kind == "practice" && match.TeamASubmissionId == "a1" && match.TeamBSubmissionId == "b1", "practice locks both selected versions");
            }
            await Reject(operations => operations.RespondMatchAsync("b", practiceInvite.Id, true, "b2", token), "accepted invitation cannot replace locked version");
            var busyInvite = await Use(operations => operations.InviteMatchAsync("c", "b", "c1", token));
            await Reject(operations => operations.RespondMatchAsync("b", busyInvite.Id, true, "b1", token), "one pending practice per team");
            await using (var db = new ContestDb(options))
            {
                Check((await db.MatchInvitations.SingleAsync(x => x.Id == busyInvite.Id)).Status == "pending" && await db.Matches.CountAsync() == 1, "quota rejection atomically preserves pending invitation");
            }
            await Use(operations => operations.RespondMatchAsync("bn", busyInvite.Id, false, null, token));
            Check(JsonSerializer.Serialize(await Use(operations => operations.InvitationsAsync("b", token))).Contains("declined"), "invitation list and refusal");
            var withdraw = await Use(operations => operations.InviteMatchAsync("am", "c", "a1", token));
            await Reject(operations => operations.CancelMatchAsync("c", withdraw.Id, token), "only sending team may withdraw");
            Check((await Use(operations => operations.CancelMatchAsync("bm", withdraw.Id, token))).Status == "cancelled", "member can withdraw on behalf of sending team");
            var expireMatch = await Use(operations => operations.InviteMatchAsync("d", "e", "d1", token));
            await using (var db = new ContestDb(options)) { (await db.MatchInvitations.SingleAsync(x => x.Id == expireMatch.Id)).ExpiresUtc = DateTime.UtcNow.AddSeconds(-1); await db.SaveChangesAsync(); }
            await Reject(operations => operations.RespondMatchAsync("e", expireMatch.Id, true, "e1", token), "expired match invitation rejected");
            var quotas = new List<string>();
            foreach (string target in new[] { "a", "b", "c", "d", "e" })
                quotas.Add((await Use(operations => operations.InviteMatchAsync("h", target, "h1", token))).Id);
            await Reject(operations => operations.InviteMatchAsync("h", "f", "h1", token), "five pending invitations per team");
            await Reject(operations => operations.CancelMatchAsync("f", quotas[0], token), "foreign captain cannot cancel invitation");
            await Use(operations => operations.CancelMatchAsync("h", quotas[0], token));
            await Use(operations => operations.CancelMatchAsync("h", quotas[0], token));
            await Use(operations => operations.InviteMatchAsync("h", "f", "h1", token));
            Check(true, "cancellation idempotence frees pending invitation quota");
            var simultaneous = await Use(operations => operations.InviteMatchAsync("f", "g", "f1", token));
            var concurrent = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => Use(operations => operations.RespondMatchAsync("g", simultaneous.Id, true, "g1", token)))));
            Check(concurrent[0].MatchId == concurrent[1].MatchId, "simultaneous invitation acceptance creates one match");
            await using (var db = new ContestDb(options))
                Check(await db.Matches.CountAsync(x => x.RequestKey == simultaneous.Id) == 1, "concurrent acceptance unique database result");
            var competingFirst = await Use(operations => operations.InviteMatchAsync("c", "d", "c1", token));
            var competingSecond = await Use(operations => operations.InviteMatchAsync("e", "d", "e1", token));
            var competing = await Task.WhenAll(new[] { competingFirst.Id, competingSecond.Id }.Select(id => Task.Run(async () => {
                try { await Use(operations => operations.RespondMatchAsync("d", id, true, "d1", token)); return true; }
                catch (ArgumentException) { return false; }
            })));
            Check(competing.Count(x => x) == 1, "concurrent distinct invitations enforce shared team practice quota");
            var cancelling = await Use(operations => operations.InviteMatchAsync("i", "j", "i1", token));
            await Task.WhenAll(Task.Run(async () => {
                try { await Use(operations => operations.RespondMatchAsync("j", cancelling.Id, true, "j1", token)); }
                catch (ArgumentException) { }
            }), Task.Run(async () => {
                try { await Use(operations => operations.CancelMatchAsync("i", cancelling.Id, token)); }
                catch (ArgumentException) { }
            }));
            await using (var db = new ContestDb(options))
            {
                var finalInvitation = await db.MatchInvitations.SingleAsync(x => x.Id == cancelling.Id);
                int count = await db.Matches.CountAsync(x => x.RequestKey == cancelling.Id);
                Check(finalInvitation.Status == "accepted" && count == 1 || finalInvitation.Status == "cancelled" && count == 0, "cancel acceptance race has one atomic outcome");
            }

            string selfTestKey = Guid.NewGuid().ToString("N");
            await Reject(operations => operations.CreateSelfTestAsync("a", "a1", "a2", selfTestKey, token), "former team member cannot start self-test");
            await Reject(operations => operations.CreateSelfTestAsync("judge", "a1", "a2", selfTestKey, token), "judge without team cannot enter team practice");
            await Reject(operations => operations.CreateSelfTestAsync("bm", "a1", "b1", selfTestKey, token), "self-test cannot use another team's AI");
            await Reject(operations => operations.CreateSelfTestAsync("bm", "a1", "a1", selfTestKey, token), "self-test requires distinct AI versions");
            await Reject(operations => operations.CreateSelfTestAsync("bm", "a1", "a2", selfTestKey, token), "queued cross-team practice occupies self-test slot");
            await using (var db = new ContestDb(options))
            {
                var prior = await db.Matches.SingleAsync(x => x.Id == accepted.MatchId);
                prior.Status = "completed";
                await db.SaveChangesAsync();
            }
            var tests = await Task.WhenAll(new[] { "bm", "loose" }.Select(user => Task.Run(() =>
                Use(operations => operations.CreateSelfTestAsync(user, "a1", "a2", selfTestKey, token)))));
            var selfTest = tests[0];
            Check(tests[1].Id == selfTest.Id && tests[1].Seed == selfTest.Seed && selfTest.Kind == ContestMatch.SelfTestKind &&
                selfTest.TeamAId == "a" && selfTest.TeamBId == "a" && selfTest.TeamASubmissionId == "a1" && selfTest.TeamBSubmissionId == "a2",
                "concurrent self-test retries preserve one match with both versions and original seed");
            await Reject(operations => operations.CreateSelfTestAsync("bm", "a2", "a1", selfTestKey, token), "self-test retry cannot change locked versions");
            var returnInvite = await Use(operations => operations.InviteMatchAsync("bn", "a", "b1", token));
            await Reject(operations => operations.RespondMatchAsync("bm", returnInvite.Id, true, "a1", token), "queued self-test blocks inbound practice acceptance");
            await using (var db = new ContestDb(options))
            {
                var test = await db.Matches.SingleAsync(x => x.Id == selfTest.Id);
                test.Status = "running";
                await db.SaveChangesAsync();
            }
            Check(JsonSerializer.SerializeToElement(await Use(operations => operations.InvitationsAsync("bm", token)))
                .GetProperty("activePracticeMatchId").GetString() == selfTest.Id, "lobby links to the team's active self-test");
            await Reject(operations => operations.RespondMatchAsync("bm", returnInvite.Id, true, "a1", token), "running self-test still occupies the practice slot");
            await using (var db = new ContestDb(options))
            {
                Check((await db.MatchInvitations.SingleAsync(x => x.Id == returnInvite.Id)).Status == "pending", "busy team can respond after self-test ends");
                (await db.Matches.SingleAsync(x => x.Id == selfTest.Id)).Status = "completed";
                await db.SaveChangesAsync();
            }
            var rematch = await Use(operations => operations.CreateSelfTestAsync("bm", "a2", "a1", Guid.NewGuid().ToString("N"), token));
            Check(selfTest.DecisiveAttackerTeam == 0 && rematch.DecisiveAttackerTeam == 0 && rematch.TeamASubmissionId == "a2", "self-test rotates decisive attacker by version even when order is reversed");
            await using (var db = new ContestDb(options))
            {
                (await db.Matches.SingleAsync(x => x.Id == rematch.Id)).Status = "completed";
                await db.SaveChangesAsync();
            }
            async Task<bool> Queue(Func<PlatformUpgradeOperations, Task> action)
            {
                try { await Use(async operations => { await action(operations); return true; }); return true; }
                catch (ArgumentException) { return false; }
            }
            var slotRace = await Task.WhenAll(
                Task.Run(() => Queue(operations => operations.CreateSelfTestAsync("bm", "a1", "a2", Guid.NewGuid().ToString("N"), token))),
                Task.Run(() => Queue(operations => operations.RespondMatchAsync("loose", returnInvite.Id, true, "a1", token))));
            Check(slotRace.Count(queued => queued) == 1, "concurrent self-test and invitation acceptance share one practice slot");

            DateTime scheduled = DateTime.UtcNow.AddDays(1);
            await Reject(operations => operations.SaveScheduleAsync(false, null, "a1", "b1", scheduled, "Cup", "R1", 17, token), "only judge schedules official matches");
            await Reject(operations => operations.SaveScheduleAsync(true, null, "a1", "a2", scheduled, "Cup", "R1", 17, token), "official match requires different teams");
            await Reject(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", DateTime.UtcNow.AddSeconds(-1), "Cup", "R1", 17, token), "past schedule rejected");
            await Reject(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", DateTime.SpecifyKind(scheduled, DateTimeKind.Unspecified), "Cup", "R1", 17, token), "timezone-free schedule rejected");
            var formal = await Use(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", scheduled, "Cup", "R1", 17, token));
            await Reject(operations => operations.SaveScheduleAsync(true, formal.Id, "a2", "b2", scheduled, "Cup", "R2", 17, token), "published official versions cannot be replaced");
            await Reject(operations => operations.SaveScheduleAsync(true, formal.Id, "a1", "b1", scheduled, "Cup", "R2", 19, token), "published official seed cannot be replaced");
            await Use(operations => operations.SaveScheduleAsync(true, formal.Id, "a1", "b1", scheduled.AddHours(1), "Cup", "R2", 17, token));
            await using (var db = new ContestDb(options))
            {
                var match = await db.Matches.SingleAsync(x => x.Id == formal.Id);
                Check(match.Kind == "official" && match.TeamASubmissionId == "a1" && match.TeamBSubmissionId == "b1" && match.RoundName == "R2", "official schedule keeps locked versions while updating round");
            }
            await Use(operations => operations.CancelScheduleAsync(true, formal.Id, token));
            await Use(operations => operations.CancelScheduleAsync(true, formal.Id, token));
            await Reject(operations => operations.SaveScheduleAsync(true, formal.Id, "a1", "b1", scheduled, "Cup", "R1", 17, token), "cancelled schedule cannot be silently reactivated");
            var running = await Use(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", scheduled, "Cup", "R1", 17, token));
            await using (var db = new ContestDb(options)) { var match = await db.Matches.SingleAsync(x => x.Id == running.Id); match.Status = "running"; match.Attempts = 1; await db.SaveChangesAsync(); }
            await Reject(operations => operations.SaveScheduleAsync(true, running.Id, "a2", "b2", scheduled, "Cup", "R1", 17, token), "running official versions remain locked");
            await Reject(operations => operations.CancelScheduleAsync(true, running.Id, token), "running official cannot be cancelled by schedule edit");
            string scheduleJson = JsonSerializer.Serialize(await Use(operations => operations.ScheduleAsync(false, token)));
            Check(scheduleJson.Contains("Cup") && !scheduleJson.Contains("private-diagnostic") && !scheduleJson.Contains("ResultDirectory"), "published schedule exposes metadata only");
            Check(scheduleJson.Contains("Z\""), "SQLite schedule timestamps retain explicit UTC in public DTO");
            string formalKey = Guid.NewGuid().ToString("N");
            var keyed = await Use(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", scheduled, "Retry Cup", "R1", 17, token, formalKey));
            var retry = await Use(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", scheduled, "Retry Cup", "R1", 17, token, formalKey));
            await using (var db = new ContestDb(options))
                Check(keyed.Id == retry.Id && await db.Matches.CountAsync(x => x.RequestKey == formalKey) == 1, "official creation retry across contexts returns one match");
            await Reject(operations => operations.SaveScheduleAsync(true, null, "a2", "b1", scheduled, "Retry Cup", "R1", 17, token, formalKey), "official request key rejects different first version");
            await Reject(operations => operations.SaveScheduleAsync(true, null, "a1", "b2", scheduled, "Retry Cup", "R1", 17, token, formalKey), "official request key rejects different second version");
            await Reject(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", scheduled, "Retry Cup", "R1", 19, token, formalKey), "official request key rejects different seed");
            await Reject(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", scheduled.AddHours(1), "Retry Cup", "R1", 17, token, formalKey), "official request key rejects different UTC time");
            await Reject(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", scheduled, "Other Cup", "R1", 17, token, formalKey), "official request key rejects different event");
            await Reject(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", scheduled, "Retry Cup", "R2", 17, token, formalKey), "official request key rejects different round");
            await Reject(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", scheduled, "Retry Cup", "R1", 17, token, "bad-key"), "official creation rejects malformed request key");
            await Reject(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", scheduled, "Retry Cup", "R1", 17, token, practiceInvite.Id), "official request cannot repurpose an accepted practice invitation key");
            await Reject(operations => operations.SaveScheduleAsync(true, null, "a1", "a2", scheduled, "Retry Cup", "R1", selfTest.Seed, token, selfTestKey), "official request cannot repurpose a self-test key");
            string concurrentKey = Guid.NewGuid().ToString("N");
            var concurrentSchedules = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
                Use(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", scheduled, "Concurrent Cup", "R1", 17, token, concurrentKey)))));
            await using (var db = new ContestDb(options))
                Check(concurrentSchedules[0].Id == concurrentSchedules[1].Id && await db.Matches.CountAsync(x => x.RequestKey == concurrentKey) == 1, "concurrent official creation has one database result");
            DateTime elapsedSchedule = DateTime.UtcNow.AddMinutes(-1);
            foreach (string status in new[] { "running", "completed", "cancelled" })
            {
                await using (var db = new ContestDb(options))
                {
                    var original = await db.Matches.SingleAsync(x => x.Id == keyed.Id);
                    original.ScheduledUtc = elapsedSchedule; original.Status = status; original.Attempts = 1;
                    await db.SaveChangesAsync();
                }
                var prior = await Use(operations => operations.SaveScheduleAsync(true, null, "a1", "b1", elapsedSchedule, "Retry Cup", "R1", 17, token, formalKey));
                Check(prior.Id == keyed.Id && prior.Status == status && prior.Attempts == 1, "official creation retry preserves " + status + " match after scheduled time");
            }
            await using (var db = new ContestDb(options))
            {
                db.Users.Add(new ContestUser { Id = "disqualified-member", UserName = "disqualified-member", NormalizedUserName = "DISQUALIFIED-MEMBER", TeamId = "b" });
                (await db.Teams.SingleAsync(x => x.Id == "b")).Disqualified = true;
                await db.SaveChangesAsync();
            }
            await Reject(operations => operations.RemoveMemberAsync("disqualified-member", false, null, "disqualified-member", token), "disqualified member cannot leave to bypass judge review");
            await Reject(operations => operations.RemoveMemberAsync("b", false, null, "disqualified-member", token), "disqualified captain cannot release member to bypass judge review");
            await Use(async operations => { await operations.RemoveMemberAsync("judge", true, "b", "disqualified-member", token); return true; });
            await using (var db = new ContestDb(options))
                Check((await db.Users.SingleAsync(x => x.Id == "disqualified-member")).TeamId == null, "judge can resolve disqualified team membership");
            await using (var db = new ContestDb(options))
            {
                var contests = new ContestOperations(db, paths);
                await using var source = new MemoryStream(Encoding.UTF8.GetBytes("int main(){return 0;}"));
                var submission = await contests.SubmitAsync("a", "new version", source, token, "Named AI", "v2");
                Check(submission.DisplayName == "Named AI" && submission.Version == "v2" && submission.Status == "queued", "submission metadata stored with queued record");
            }
            await File.WriteAllTextAsync(Path.Combine(directory, "CHECKS.json"), JsonSerializer.Serialize(new { status = "passed", caseCount = passed.Count, cases = passed }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("PLATFORM_UPGRADE_CHECKS_PASSED cases=" + passed.Count);
        }
        finally { Environment.SetEnvironmentVariable("TSR_DATA", previous); }
    }
}
