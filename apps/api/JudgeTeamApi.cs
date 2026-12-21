#nullable enable
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class JudgeTeamApi
{
    private sealed record CachedSeriesSummary(int TeamAHalf, int TeamBHalf, int WinnerTeam, int FaultCount);

    private static readonly ConcurrentDictionary<string, CachedSeriesSummary> ScoreCache = new(StringComparer.Ordinal);
    private static readonly DateTime ProcessStartUtc = DateTime.UtcNow;
    private static readonly object CpuSampleLock = new();
    private static (long Total, long Idle, DateTime AtUtc)? LastCpuSample;

    internal static void Map(WebApplication app)
    {
        var judge = app.MapGroup("/api/judge")
            .RequireAuthorization(policy => policy.RequireRole("Judge"));

        judge.MapGet("/teams", async (HttpContext http, ContestDb db) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var ct = http.RequestAborted;

            var teams = await db.Teams.AsNoTracking()
                .OrderBy(x => x.Id == OfficialAiOperations.TeamId ? 1 : 0)
                .ThenBy(x => x.Disqualified ? 1 : 0)
                .ThenBy(x => x.Name)
                .ToListAsync(ct);

            var memberCounts = await db.Users.AsNoTracking()
                .Where(x => x.TeamId != null)
                .GroupBy(x => x.TeamId!)
                .Select(g => new { TeamId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.TeamId, x => x.Count, ct);

            var submissionStats = await db.Submissions.AsNoTracking()
                .GroupBy(x => x.TeamId)
                .Select(g => new
                {
                    TeamId = g.Key,
                    Total = g.Count(),
                    Ready = g.Count(s => s.Status == "ready" && s.ArchivedUtc == null),
                    LatestUtc = g.Max(s => s.CreatedUtc)
                })
                .ToDictionaryAsync(x => x.TeamId, ct);

            var captainIds = teams.Where(x => x.CaptainUserId != null).Select(x => x.CaptainUserId!).Distinct().ToArray();
            var captainNames = captainIds.Length == 0
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : await db.Users.AsNoTracking()
                    .Where(x => captainIds.Contains(x.Id))
                    .Select(x => new { x.Id, x.UserName })
                    .ToDictionaryAsync(x => x.Id, x => x.UserName ?? x.Id[..Math.Min(8, x.Id.Length)], ct);

            var latestReadyByTeam = (await db.Submissions.AsNoTracking()
                .Where(s => s.Status == "ready" && s.ArchivedUtc == null)
                .OrderByDescending(s => s.CreatedUtc).ThenByDescending(s => s.Id)
                .Select(s => new { s.TeamId, s.Id, s.DisplayName, s.Version })
                .ToListAsync(ct))
                .GroupBy(s => s.TeamId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            var regNames = await LoadRegisteredTeamNamesAsync(ct);

            var matchAsA = await db.Matches.AsNoTracking()
                .GroupBy(x => x.TeamAId)
                .Select(g => new { TeamId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.TeamId, x => x.Count, ct);

            var matchAsB = await db.Matches.AsNoTracking()
                .Where(x => x.TeamBId != x.TeamAId)
                .GroupBy(x => x.TeamBId)
                .Select(g => new { TeamId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.TeamId, x => x.Count, ct);

            int queuedMatches = await db.Matches.AsNoTracking().CountAsync(x => x.Status == "queued", ct);
            int runningMatches = await db.Matches.AsNoTracking().CountAsync(x => x.Status == "running", ct);
            int queuedSubmissions = await db.Submissions.AsNoTracking().CountAsync(x => x.Status == "queued" || x.Status == "compiling", ct);

            var judgeRoleId = await db.Roles.AsNoTracking()
                .Where(r => r.Name == "Judge")
                .Select(r => r.Id)
                .SingleOrDefaultAsync(ct);
            var judgeUserIds = judgeRoleId == null
                ? new HashSet<string>(StringComparer.Ordinal)
                : (await db.UserRoles.AsNoTracking().Where(ur => ur.RoleId == judgeRoleId).Select(ur => ur.UserId).ToListAsync(ct))
                    .ToHashSet(StringComparer.Ordinal);
            int unassignedUsersCount = (await db.Users.AsNoTracking()
                .Where(u => u.TeamId == null)
                .Select(u => u.Id)
                .ToListAsync(ct))
                .Count(id => !judgeUserIds.Contains(id));

            var rows = teams.Select(t =>
            {
                submissionStats.TryGetValue(t.Id, out var ss);
                latestReadyByTeam.TryGetValue(t.Id, out var lr);
                int matchCount = matchAsA.GetValueOrDefault(t.Id) + matchAsB.GetValueOrDefault(t.Id);
                string trimmed = t.Name.Trim();
                bool? inRegistration = regNames == null ? null : regNames.Contains(trimmed);
                string? latestReadyLabel = lr == null
                    ? null
                    : string.IsNullOrWhiteSpace(lr.Version)
                        ? (string.IsNullOrWhiteSpace(lr.DisplayName) ? lr.Id[..Math.Min(8, lr.Id.Length)] : lr.DisplayName)
                        : $"{(string.IsNullOrWhiteSpace(lr.DisplayName) ? "AI" : lr.DisplayName)} {lr.Version}";
                return new
                {
                    id = t.Id,
                    name = t.Name,
                    disqualified = t.Disqualified,
                    isOfficial = t.Id == OfficialAiOperations.TeamId,
                    captainUsername = t.CaptainUserId != null ? captainNames.GetValueOrDefault(t.CaptainUserId) : null,
                    inRegistration,
                    memberCount = memberCounts.GetValueOrDefault(t.Id),
                    submissionCount = ss?.Total ?? 0,
                    readyCount = ss?.Ready ?? 0,
                    latestReadySubmissionId = lr?.Id,
                    latestReadyLabel,
                    matchCount,
                    latestSubmissionUtc = ss != null ? DateTime.SpecifyKind(ss.LatestUtc, DateTimeKind.Utc) : (DateTime?)null
                };
            }).OrderBy(x => x.isOfficial ? 1 : 0)
              .ThenBy(x => x.disqualified ? 1 : 0)
              .ThenByDescending(x => x.latestSubmissionUtc ?? DateTime.MinValue)
              .ThenBy(x => x.name, StringComparer.OrdinalIgnoreCase)
              .ToArray();

            return Results.Ok(new
            {
                teams = rows,
                summary = new
                {
                    totalTeams = rows.Length,
                    activeTeams = rows.Count(x => !x.disqualified && !x.isOfficial),
                    archivedTeams = rows.Count(x => x.disqualified && !x.isOfficial),
                    registrationCount = regNames?.Count,
                    queuedMatches,
                    runningMatches,
                    queuedSubmissions,
                    unassignedUsersCount
                }
            });
        });

        judge.MapGet("/teams/{teamId}/overview", async (string teamId, HttpContext http, ContestDb db,
            ContestPaths paths, IDataProtectionProvider protection) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var ct = http.RequestAborted;
            if (string.IsNullOrWhiteSpace(teamId) || teamId.Length > 128)
                return Results.BadRequest(new { error = "无效的队伍编号。" });

            var team = await db.Teams.AsNoTracking().SingleOrDefaultAsync(x => x.Id == teamId, ct);
            if (team is null) return Results.NotFound(new { error = "未找到该队伍。" });

            var membersRaw = await db.Users.AsNoTracking()
                .Where(x => x.TeamId == teamId)
                .OrderBy(x => x.Id == team.CaptainUserId ? 0 : 1)
                .ThenBy(x => x.UserName)
                .Select(x => new { x.Id, x.UserName, x.LockoutEnd, x.AccessFailedCount })
                .ToListAsync(ct);

            var uploaderCounts = await db.Submissions.AsNoTracking()
                .Where(x => x.TeamId == teamId && x.UploaderUserId != null)
                .GroupBy(x => x.UploaderUserId!)
                .Select(g => new
                {
                    UserId = g.Key,
                    Total = g.Count(),
                    Ready = g.Count(s => s.Status == "ready" && s.ArchivedUtc == null)
                })
                .ToDictionaryAsync(x => x.UserId, ct);

            var nowUtcOffset = DateTimeOffset.UtcNow;
            var memberNameMap = membersRaw.ToDictionary(x => x.Id, x => x.UserName ?? x.Id[..Math.Min(8, x.Id.Length)], StringComparer.Ordinal);
            var members = membersRaw.Select(m =>
            {
                uploaderCounts.TryGetValue(m.Id, out var uc);
                bool lockedOut = m.LockoutEnd.HasValue && m.LockoutEnd.Value > nowUtcOffset;
                return new
                {
                    id = m.Id,
                    username = m.UserName ?? m.Id[..Math.Min(8, m.Id.Length)],
                    isCaptain = m.Id == team.CaptainUserId,
                    isLockedOut = lockedOut,
                    lockoutEndUtc = lockedOut ? m.LockoutEnd!.Value.UtcDateTime : (DateTime?)null,
                    accessFailedCount = m.AccessFailedCount,
                    submissionCount = uc?.Total ?? 0,
                    readyCount = uc?.Ready ?? 0
                };
            }).ToArray();

            var regNames = await LoadRegisteredTeamNamesAsync(ct);
            bool? teamInRegistration = regNames == null ? null : regNames.Contains(team.Name.Trim());

            // Member invitations
            var memberInvsRaw = await db.TeamMemberInvitations.AsNoTracking()
                .Where(x => x.TeamId == teamId)
                .OrderByDescending(x => x.CreatedUtc)
                .Take(30)
                .ToListAsync(ct);

            var extraUserIds = memberInvsRaw.SelectMany(x => new[] { x.UserId, x.InviterUserId })
                .Distinct().ToArray();
            var userLookup = extraUserIds.Length == 0
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : await db.Users.AsNoTracking()
                    .Where(x => extraUserIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.UserName ?? x.Id[..Math.Min(8, x.Id.Length)], ct);

            var memberInvitations = memberInvsRaw.Select(x => new
            {
                id = x.Id,
                username = userLookup.GetValueOrDefault(x.UserId, x.UserId[..Math.Min(8, x.UserId.Length)]),
                inviterUsername = userLookup.GetValueOrDefault(x.InviterUserId, x.InviterUserId[..Math.Min(8, x.InviterUserId.Length)]),
                status = x.Status,
                createdUtc = DateTime.SpecifyKind(x.CreatedUtc, DateTimeKind.Utc),
                expiresUtc = DateTime.SpecifyKind(x.ExpiresUtc, DateTimeKind.Utc)
            }).ToArray();

            // Dossier registration metadata (privacy-safe: masked email only)
            var dossierEntry = await db.TeamDossierContacts.AsNoTracking()
                .SingleOrDefaultAsync(x => x.TeamId == teamId, ct);
            object dossier;
            if (dossierEntry is null)
            {
                dossier = new
                {
                    hasRegistration = false,
                    isExpired = false,
                    pr = "",
                    maskedEmail = (string?)null,
                    allowPublishedName = false,
                    allowEmailDelivery = false,
                    updatedUtc = (DateTime?)null,
                    expiresUtc = (DateTime?)null
                };
            }
            else
            {
                bool expired = dossierEntry.ExpiresUtc <= DateTime.UtcNow;
                string? maskedEmail = null;
                if (!expired && dossierEntry.AllowEmailDelivery && dossierEntry.ProtectedEmail is not null)
                {
                    try
                    {
                        var protector = protection.CreateProtector("TSR.DossierContact.v1");
                        maskedEmail = MaskEmail(protector.Unprotect(dossierEntry.ProtectedEmail));
                    }
                    catch (CryptographicException)
                    {
                        maskedEmail = "（密文不可读）";
                    }
                }
                dossier = new
                {
                    hasRegistration = true,
                    isExpired = expired,
                    pr = expired ? "" : (dossierEntry.GitHubPrNumber?.ToString(CultureInfo.InvariantCulture) ?? ""),
                    maskedEmail,
                    allowPublishedName = !expired && dossierEntry.AllowPublishedName,
                    allowEmailDelivery = !expired && dossierEntry.AllowEmailDelivery,
                    updatedUtc = DateTime.SpecifyKind(dossierEntry.UpdatedUtc, DateTimeKind.Utc),
                    expiresUtc = DateTime.SpecifyKind(dossierEntry.ExpiresUtc, DateTimeKind.Utc)
                };
            }

            // All submissions for this team (summary counts across all + latest 200 detailed rows)
            var allSubMeta = await db.Submissions.AsNoTracking()
                .Where(x => x.TeamId == teamId)
                .Select(x => new { x.Id, x.Status, x.ArchivedUtc })
                .ToListAsync(ct);

            int totalSubmissions = allSubMeta.Count;
            int readySubmissions = allSubMeta.Count(x => x.Status == "ready");
            int activeReadySubmissions = allSubMeta.Count(x => x.Status == "ready" && x.ArchivedUtc == null);
            int archivedSubmissions = allSubMeta.Count(x => x.ArchivedUtc != null);
            int failedSubmissions = allSubMeta.Count(x => x.Status == "failed");
            int pendingSubmissions = allSubMeta.Count(x => x.Status is "queued" or "compiling");

            var recentSubsRaw = await db.Submissions.AsNoTracking()
                .Where(x => x.TeamId == teamId)
                .OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id)
                .Take(200)
                .ToListAsync(ct);

            var subUploaderIds = recentSubsRaw.Where(x => x.UploaderUserId != null)
                .Select(x => x.UploaderUserId!).Distinct().ToArray();
            var subUploaderMap = subUploaderIds.Length == 0
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : await db.Users.AsNoTracking()
                    .Where(x => subUploaderIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.UserName ?? x.Id[..Math.Min(8, x.Id.Length)], ct);

            // Reviews for any submission of this team (join in SQL to avoid large IN lists)
            var teamReviewsQuery =
                from r in db.SubmissionReviews.AsNoTracking()
                join s in db.Submissions.AsNoTracking() on r.SubmissionId equals s.Id
                where s.TeamId == teamId
                select r;

            int totalReviewCount = await teamReviewsQuery.CountAsync(ct);
            int approvedReviewsCount = await teamReviewsQuery.CountAsync(r => r.Decision == "approved", ct);
            int disqualifiedReviewsCount = await teamReviewsQuery.CountAsync(r => r.Decision == "disqualified", ct);

            var reviewsRaw = totalReviewCount == 0
                ? []
                : await teamReviewsQuery
                    .OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id)
                    .Take(100)
                    .ToListAsync(ct);

            var judgeIds = reviewsRaw.Select(x => x.JudgeId).Distinct().ToArray();
            var judgeMap = judgeIds.Length == 0
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : await db.Users.AsNoTracking()
                    .Where(x => judgeIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.UserName ?? x.Id[..Math.Min(8, x.Id.Length)], ct);

            var latestReviewBySub = reviewsRaw
                .GroupBy(x => x.SubmissionId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            var reviewSubLabels = await MatchVersionLabels.LoadAsync(db, reviewsRaw.Select(x => x.SubmissionId), ct);

            var submissions = recentSubsRaw.Select(s =>
            {
                latestReviewBySub.TryGetValue(s.Id, out var rev);
                return new
                {
                    id = s.Id,
                    displayName = s.DisplayName,
                    version = s.Version,
                    note = s.Note,
                    status = s.Status,
                    archivedUtc = s.ArchivedUtc.HasValue ? DateTime.SpecifyKind(s.ArchivedUtc.Value, DateTimeKind.Utc) : (DateTime?)null,
                    createdUtc = DateTime.SpecifyKind(s.CreatedUtc, DateTimeKind.Utc),
                    compiler = s.Compiler,
                    sourceHash = s.SourceHash,
                    diagnostic = s.Diagnostic,
                    uploaderUsername = s.UploaderUserId != null
                        ? subUploaderMap.GetValueOrDefault(s.UploaderUserId, s.UploaderUserId[..Math.Min(8, s.UploaderUserId.Length)])
                        : "（未记录）",
                    latestReviewDecision = rev?.Decision,
                    latestReviewReason = rev?.Reason
                };
            }).ToArray();

            var reviews = reviewsRaw.Select(r => new
            {
                id = r.Id,
                submissionId = r.SubmissionId,
                submissionLabel = MatchVersionLabels.Get(reviewSubLabels, r.SubmissionId),
                decision = r.Decision,
                reason = r.Reason,
                judgeUsername = judgeMap.GetValueOrDefault(r.JudgeId, r.JudgeId[..Math.Min(8, r.JudgeId.Length)]),
                createdUtc = DateTime.SpecifyKind(r.CreatedUtc, DateTimeKind.Utc)
            }).ToArray();

            // Matches involving this team (load full history for accurate stats & trial summary, cap detailed list at 200)
            var allMatches = await db.Matches.AsNoTracking()
                .Where(x => x.TeamAId == teamId || x.TeamBId == teamId)
                .OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id)
                .ToListAsync(ct);

            var detailMatches = allMatches.Take(200).ToList();
            var matchTeamIds = detailMatches.SelectMany(x => new[] { x.TeamAId, x.TeamBId }).Distinct().ToArray();
            var teamNames = matchTeamIds.Length == 0
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : await db.Teams.AsNoTracking()
                    .Where(x => matchTeamIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.Name, ct);

            var officialOppSubIds = allMatches
                .Where(x => x.Kind == OfficialAiOperations.Kind)
                .Select(x => x.TeamAId == teamId ? x.TeamBSubmissionId : x.TeamASubmissionId)
                .Distinct().ToArray();

            var labelSubIds = detailMatches
                .SelectMany(x => new[] { x.TeamASubmissionId, x.TeamBSubmissionId })
                .Concat(officialOppSubIds)
                .Distinct().ToArray();

            var versionLabels = await MatchVersionLabels.LoadAsync(db, labelSubIds, ct);

            var officialSubInfo = officialOppSubIds.Length == 0
                ? new Dictionary<string, (string DisplayName, string Version)>(StringComparer.Ordinal)
                : (await db.Submissions.AsNoTracking()
                    .Where(x => officialOppSubIds.Contains(x.Id))
                    .Select(x => new { x.Id, x.DisplayName, x.Version })
                    .ToListAsync(ct))
                    .ToDictionary(x => x.Id, x => (x.DisplayName, x.Version), StringComparer.Ordinal);

            int completedMatches = 0, queuedOrRunningMatches = 0, failedMatches = 0;
            int totalWins = 0, totalLosses = 0, totalDraws = 0;
            var kindBuckets = new Dictionary<string, int[]>(StringComparer.Ordinal)
            {
                ["official"] = new int[5],      // [total, completed, wins, losses, draws]
                [OfficialAiOperations.Kind] = new int[5],
                ["practice"] = new int[5],
                [ContestMatch.SelfTestKind] = new int[5],
                [PlaygroundKinds.OpenChallenge] = new int[5],
                [PlaygroundKinds.PlayerNpc] = new int[5],
                [PlaygroundKinds.MysteryBox] = new int[5]
            };

            // Group official-ai trial performance by opponent submission displayName+version
            var trialGroups = new Dictionary<string, TrialAccumulator>(StringComparer.Ordinal);
            var matchScoreMap = new Dictionary<string, (CachedSeriesSummary? Score, string Outcome, int OwnHalf, int OppHalf)>(StringComparer.Ordinal);

            foreach (var m in allMatches)
            {
                string kindKey = kindBuckets.ContainsKey(m.Kind) ? m.Kind : "official";
                var bucket = kindBuckets[kindKey];
                bucket[0]++;

                if (m.Status is "queued" or "running") queuedOrRunningMatches++;
                else if (m.Status == "failed") failedMatches++;
                else if (m.Status == "completed")
                {
                    completedMatches++;
                    bucket[1]++;
                    var sc = !string.IsNullOrEmpty(m.ResultDirectory) ? ReadScoreCached(paths, m.Id, m.ResultDirectory) : null;
                    if (sc != null)
                    {
                        bool isTeamA = m.TeamAId == teamId;
                        bool isSelf = m.TeamAId == m.TeamBId;
                        int ownHalf = isTeamA ? sc.TeamAHalf : sc.TeamBHalf;
                        int oppHalf = isTeamA ? sc.TeamBHalf : sc.TeamAHalf;
                        string outcome;
                        if (isSelf)
                        {
                            outcome = "self";
                        }
                        else if ((isTeamA && sc.WinnerTeam == 0) || (!isTeamA && sc.WinnerTeam == 1))
                        {
                            outcome = "win";
                            totalWins++;
                            bucket[2]++;
                        }
                        else if ((isTeamA && sc.WinnerTeam == 1) || (!isTeamA && sc.WinnerTeam == 0))
                        {
                            outcome = "loss";
                            totalLosses++;
                            bucket[3]++;
                        }
                        else
                        {
                            outcome = "draw";
                            totalDraws++;
                            bucket[4]++;
                        }
                        matchScoreMap[m.Id] = (sc, outcome, ownHalf, oppHalf);

                        if (m.Kind == OfficialAiOperations.Kind && !isSelf &&
                            !string.Equals(m.EventName, OfficialAiOperations.EvoHuntEvent, StringComparison.OrdinalIgnoreCase))
                        {
                            string oppSubId = isTeamA ? m.TeamBSubmissionId : m.TeamASubmissionId;
                            var info = officialSubInfo.TryGetValue(oppSubId, out var pair)
                                ? pair
                                : (MatchVersionLabels.Get(versionLabels, oppSubId), "");
                            string gKey = string.IsNullOrWhiteSpace(info.Item1) ? oppSubId : $"{info.Item1}|{info.Item2}";
                            if (!trialGroups.TryGetValue(gKey, out var acc))
                            {
                                acc = new TrialAccumulator(info.Item1, info.Item2, oppSubId);
                                trialGroups[gKey] = acc;
                            }
                            int net = ownHalf - oppHalf;
                            acc.Add(m.Id, m.CreatedUtc, ownHalf, oppHalf, net, outcome);
                        }
                    }
                }
            }

            var matches = detailMatches.Select(m =>
            {
                bool isTeamA = m.TeamAId == teamId;
                bool isSelf = m.TeamAId == m.TeamBId;
                string oppTeamId = isTeamA ? m.TeamBId : m.TeamAId;
                string ownSubId = isTeamA ? m.TeamASubmissionId : m.TeamBSubmissionId;
                string oppSubId = isTeamA ? m.TeamBSubmissionId : m.TeamASubmissionId;
                bool hasSc = matchScoreMap.TryGetValue(m.Id, out var scInfo) && scInfo.Score != null;
                int? ownHalf = hasSc ? scInfo.OwnHalf : null;
                int? oppHalf = hasSc ? scInfo.OppHalf : null;
                int? netHalf = hasSc ? scInfo.OwnHalf - scInfo.OppHalf : null;
                string outcome = hasSc ? scInfo.Outcome
                    : m.Status == "failed" ? "failed"
                    : m.Status == "completed" ? "completed" : "pending";

                return new
                {
                    id = m.Id,
                    kind = m.Kind,
                    eventName = m.EventName,
                    roundName = m.RoundName,
                    status = m.Status,
                    seed = m.Seed,
                    createdUtc = DateTime.SpecifyKind(m.CreatedUtc, DateTimeKind.Utc),
                    scheduledUtc = m.ScheduledUtc.HasValue ? DateTime.SpecifyKind(m.ScheduledUtc.Value, DateTimeKind.Utc) : (DateTime?)null,
                    isSelfTest = isSelf,
                    opponentTeamId = oppTeamId,
                    opponentTeamName = teamNames.GetValueOrDefault(oppTeamId, oppTeamId[..Math.Min(8, oppTeamId.Length)]),
                    ownSubmissionId = ownSubId,
                    ownVersionLabel = MatchVersionLabels.Get(versionLabels, ownSubId),
                    opponentSubmissionId = oppSubId,
                    opponentVersionLabel = MatchVersionLabels.Get(versionLabels, oppSubId),
                    ownScoreHalf = ownHalf,
                    oppScoreHalf = oppHalf,
                    netHalf,
                    scoreText = hasSc ? $"{FormatHalf(scInfo.OwnHalf)} : {FormatHalf(scInfo.OppHalf)}" : null,
                    netText = hasSc ? FormatNet(scInfo.OwnHalf - scInfo.OppHalf) : null,
                    outcome,
                    faults = hasSc ? scInfo.Score!.FaultCount : (int?)null
                };
            }).ToArray();

            var officialTrials = trialGroups.Values
                .OrderBy(x => TrialSortPriority(x.OpponentName, x.OpponentVersion))
                .ThenByDescending(x => x.BestNetHalf)
                .Select(x => new
                {
                    opponentName = string.IsNullOrWhiteSpace(x.OpponentName) ? "官方 AI" : x.OpponentName,
                    opponentVersion = x.OpponentVersion,
                    opponentSubmissionId = x.OpponentSubmissionId,
                    attempts = x.Attempts,
                    wins = x.Wins,
                    losses = x.Losses,
                    draws = x.Draws,
                    bestNetHalfPoints = x.BestNetHalf,
                    bestNetText = FormatNet(x.BestNetHalf),
                    bestScoreText = $"{FormatHalf(x.BestOwnHalf)} : {FormatHalf(x.BestOppHalf)}",
                    bestMatchId = x.BestMatchId,
                    latestNetHalfPoints = x.LatestNetHalf,
                    latestNetText = FormatNet(x.LatestNetHalf),
                    latestMatchId = x.LatestMatchId,
                    latestCreatedUtc = DateTime.SpecifyKind(x.LatestUtc, DateTimeKind.Utc)
                }).ToArray();

            // Match invitations (recent 50)
            var invsRaw = await db.MatchInvitations.AsNoTracking()
                .Where(x => x.FromTeamId == teamId || x.ToTeamId == teamId)
                .OrderByDescending(x => x.CreatedUtc)
                .Take(50)
                .ToListAsync(ct);

            var invTeamIds = invsRaw.SelectMany(x => new[] { x.FromTeamId, x.ToTeamId }).Distinct().ToArray();
            var invTeamNames = invTeamIds.Length == 0
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : await db.Teams.AsNoTracking()
                    .Where(x => invTeamIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.Name, ct);

            var invSubIds = invsRaw.SelectMany(x => new[] { x.FromSubmissionId, x.ToSubmissionId })
                .Where(x => !string.IsNullOrEmpty(x)).Cast<string>().Distinct().ToArray();
            var invSubLabels = await MatchVersionLabels.LoadAsync(db, invSubIds, ct);

            var matchInvitations = invsRaw.Select(x => new
            {
                id = x.Id,
                direction = x.FromTeamId == teamId ? "outgoing" : "incoming",
                fromTeamId = x.FromTeamId,
                fromTeamName = invTeamNames.GetValueOrDefault(x.FromTeamId, x.FromTeamId[..Math.Min(8, x.FromTeamId.Length)]),
                toTeamId = x.ToTeamId,
                toTeamName = invTeamNames.GetValueOrDefault(x.ToTeamId, x.ToTeamId[..Math.Min(8, x.ToTeamId.Length)]),
                fromVersionLabel = MatchVersionLabels.Get(invSubLabels, x.FromSubmissionId),
                toVersionLabel = string.IsNullOrEmpty(x.ToSubmissionId) ? null : MatchVersionLabels.Get(invSubLabels, x.ToSubmissionId),
                status = x.Status,
                requestedSeed = x.RequestedSeed,
                matchId = x.MatchId,
                createdUtc = DateTime.SpecifyKind(x.CreatedUtc, DateTimeKind.Utc),
                expiresUtc = DateTime.SpecifyKind(x.ExpiresUtc, DateTimeKind.Utc)
            }).ToArray();

            var activity = await SubmissionActivity.ReadAsync(db, teamId, DateTime.UtcNow, ct);

            object BucketObj(string k)
            {
                var b = kindBuckets[k];
                return new { total = b[0], completed = b[1], wins = b[2], losses = b[3], draws = b[4] };
            }

            return Results.Ok(new
            {
                team = new
                {
                    id = team.Id,
                    name = team.Name,
                    disqualified = team.Disqualified,
                    isOfficial = team.Id == OfficialAiOperations.TeamId,
                    inRegistration = teamInRegistration,
                    captainUserId = team.CaptainUserId,
                    captainUsername = team.CaptainUserId != null
                        ? memberNameMap.GetValueOrDefault(team.CaptainUserId, team.CaptainUserId[..Math.Min(8, team.CaptainUserId.Length)])
                        : null
                },
                members,
                memberInvitations,
                dossier,
                summary = new
                {
                    totalSubmissions,
                    readySubmissions,
                    activeReadySubmissions,
                    archivedSubmissions,
                    failedSubmissions,
                    pendingSubmissions,
                    totalMatches = allMatches.Count,
                    completedMatches,
                    queuedOrRunningMatches,
                    failedMatches,
                    wins = totalWins,
                    losses = totalLosses,
                    draws = totalDraws,
                    byKind = new
                    {
                        official = BucketObj("official"),
                        officialAi = BucketObj(OfficialAiOperations.Kind),
                        practice = BucketObj("practice"),
                        selfTest = BucketObj(ContestMatch.SelfTestKind)
                    },
                    reviewCount = totalReviewCount,
                    approvedReviews = approvedReviewsCount,
                    disqualifiedReviews = disqualifiedReviewsCount
                },
                officialTrials,
                submissions,
                matches,
                matchInvitations,
                reviews,
                activity
            });
        });

        judge.MapPost("/teams/{teamId}/archive", async (string teamId, ArchiveTeamRequest req,
            HttpContext http, ContestDb db, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await ValidateCsrfAsync(http, antiforgery))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            var ct = http.RequestAborted;
            if (string.IsNullOrWhiteSpace(teamId) || teamId.Length > 128)
                return Results.BadRequest(new { error = "无效的队伍编号。" });
            if (teamId == OfficialAiOperations.TeamId && req.Archived)
                return Results.BadRequest(new { error = "官方陪练队不可归档。" });

            var team = await db.Teams.SingleOrDefaultAsync(x => x.Id == teamId, ct);
            if (team is null) return Results.NotFound(new { error = "未找到该队伍。" });

            team.Disqualified = req.Archived;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { id = team.Id, name = team.Name, disqualified = team.Disqualified });
        });

        judge.MapPost("/teams/bulk-archive", async (BulkArchiveTeamsRequest req,
            HttpContext http, ContestDb db, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await ValidateCsrfAsync(http, antiforgery))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            var ct = http.RequestAborted;
            var ids = (req.TeamIds ?? [])
                .Where(x => !string.IsNullOrWhiteSpace(x) && x.Length <= 128 && !(req.Archived && x == OfficialAiOperations.TeamId))
                .Distinct(StringComparer.Ordinal)
                .Take(200)
                .ToArray();
            if (ids.Length == 0)
                return Results.BadRequest(new { error = "未选择可操作的队伍。" });

            var targets = await db.Teams.Where(x => ids.Contains(x.Id)).ToListAsync(ct);
            int changed = 0;
            foreach (var t in targets)
            {
                if (t.Disqualified != req.Archived)
                {
                    t.Disqualified = req.Archived;
                    changed++;
                }
            }
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { updatedCount = changed, matchedCount = targets.Count, archived = req.Archived });
        });

        judge.MapPost("/teams/{teamId}/rename", async (string teamId, RenameTeamRequest req,
            HttpContext http, ContestDb db, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await ValidateCsrfAsync(http, antiforgery))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            var ct = http.RequestAborted;
            if (teamId == OfficialAiOperations.TeamId)
                return Results.BadRequest(new { error = "官方陪练队不可改名。" });
            string newName = (req.Name ?? "").Trim();
            if (newName.Length is < 1 or > 80)
                return Results.BadRequest(new { error = "队名须为 1–80 个字符。" });

            var team = await db.Teams.SingleOrDefaultAsync(x => x.Id == teamId, ct);
            if (team is null) return Results.NotFound(new { error = "未找到该队伍。" });

            bool duplicate = await db.Teams.MatchingName(newName).AnyAsync(x => x.Id != teamId, ct);
            if (duplicate)
                return Results.Conflict(new { error = "已有其他队伍使用该队名，请先核对。" });

            team.Name = newName;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException err) when (ContestProvider.IsUniqueViolation(err))
            {
                return Results.Conflict(new { error = "已有其他队伍使用该队名。" });
            }
            return Results.Ok(new { id = team.Id, name = team.Name });
        });

        judge.MapPost("/teams/{teamId}/captain", async (string teamId, SetCaptainRequest req,
            HttpContext http, ContestDb db, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await ValidateCsrfAsync(http, antiforgery))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            var ct = http.RequestAborted;
            var team = await db.Teams.SingleOrDefaultAsync(x => x.Id == teamId, ct);
            if (team is null) return Results.NotFound(new { error = "未找到该队伍。" });
            var member = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == req.UserId && x.TeamId == teamId, ct);
            if (member is null) return Results.BadRequest(new { error = "该账号不是此队伍成员。" });

            team.CaptainUserId = member.Id;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { teamId = team.Id, captainUserId = member.Id, captainUsername = member.UserName });
        });

        judge.MapPost("/teams/{teamId}/members/add", async (string teamId, AddTeamMemberRequest req,
            HttpContext http, ContestDb db, UserManager<ContestUser> userManager, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await ValidateCsrfAsync(http, antiforgery))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            var ct = http.RequestAborted;
            if (teamId == OfficialAiOperations.TeamId)
                return Results.BadRequest(new { error = "不可向官方陪练队添加成员。" });
            string username = (req.Username ?? "").Trim();
            if (string.IsNullOrWhiteSpace(username))
                return Results.BadRequest(new { error = "请输入要加入队伍的用户名。" });

            var team = await db.Teams.SingleOrDefaultAsync(x => x.Id == teamId, ct);
            if (team is null) return Results.NotFound(new { error = "未找到该队伍。" });

            var user = await userManager.FindByNameAsync(username);
            if (user is null) return Results.NotFound(new { error = $"未找到账号「{username}」。" });
            if (await userManager.IsInRoleAsync(user, "Judge"))
                return Results.BadRequest(new { error = "不可将裁判账号加入参赛队伍。" });
            if (!string.IsNullOrEmpty(user.TeamId))
                return Results.Conflict(new { error = "该账号已属于其他队伍，请先将其从原队伍移出。" });

            var trackedUser = await db.Users.SingleAsync(x => x.Id == user.Id, ct);
            trackedUser.TeamId = team.Id;
            if (string.IsNullOrEmpty(team.CaptainUserId))
                team.CaptainUserId = trackedUser.Id;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { teamId = team.Id, userId = trackedUser.Id, username = trackedUser.UserName });
        });

        judge.MapPost("/teams/{teamId}/members/{userId}/remove", async (string teamId, string userId,
            HttpContext http, ContestDb db, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await ValidateCsrfAsync(http, antiforgery))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            var ct = http.RequestAborted;
            var team = await db.Teams.SingleOrDefaultAsync(x => x.Id == teamId, ct);
            if (team is null) return Results.NotFound(new { error = "未找到该队伍。" });
            var member = await db.Users.SingleOrDefaultAsync(x => x.Id == userId && x.TeamId == teamId, ct);
            if (member is null) return Results.NotFound(new { error = "该账号不在当前队伍中。" });

            member.TeamId = null;
            if (team.CaptainUserId == member.Id)
            {
                var nextCaptain = await db.Users.AsNoTracking()
                    .Where(x => x.TeamId == teamId && x.Id != member.Id)
                    .OrderBy(x => x.UserName)
                    .Select(x => x.Id)
                    .FirstOrDefaultAsync(ct);
                team.CaptainUserId = nextCaptain;
            }
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { teamId = team.Id, removedUserId = userId, captainUserId = team.CaptainUserId });
        });

        judge.MapGet("/users", async (string? q, string? filter, HttpContext http, ContestDb db) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var ct = http.RequestAborted;
            var judgeRoleId = await db.Roles.AsNoTracking()
                .Where(r => r.Name == "Judge")
                .Select(r => r.Id)
                .SingleOrDefaultAsync(ct);
            var judgeIds = judgeRoleId == null
                ? new HashSet<string>(StringComparer.Ordinal)
                : (await db.UserRoles.AsNoTracking().Where(ur => ur.RoleId == judgeRoleId).Select(ur => ur.UserId).ToListAsync(ct))
                    .ToHashSet(StringComparer.Ordinal);

            var allUsers = await db.Users.AsNoTracking()
                .OrderBy(x => x.UserName)
                .Select(x => new { x.Id, x.UserName, x.TeamId, x.LockoutEnd, x.AccessFailedCount })
                .ToListAsync(ct);

            var teamMap = await db.Teams.AsNoTracking()
                .ToDictionaryAsync(x => x.Id, x => new { x.Name, x.CaptainUserId, x.Disqualified }, ct);

            var nowUtcOffset = DateTimeOffset.UtcNow;
            string term = (q ?? "").Trim();
            string mode = (filter ?? "all").Trim().ToLowerInvariant();

            var matched = allUsers
                .Where(u => !judgeIds.Contains(u.Id))
                .Select(u =>
                {
                    bool hasTeam = u.TeamId != null && teamMap.TryGetValue(u.TeamId, out _);
                    var teamInfo = hasTeam ? teamMap[u.TeamId!] : null;
                    bool lockedOut = u.LockoutEnd.HasValue && u.LockoutEnd.Value > nowUtcOffset;
                    return new
                    {
                        id = u.Id,
                        username = u.UserName ?? u.Id[..Math.Min(8, u.Id.Length)],
                        teamId = u.TeamId,
                        teamName = teamInfo?.Name,
                        teamDisqualified = teamInfo?.Disqualified ?? false,
                        isCaptain = teamInfo?.CaptainUserId == u.Id,
                        isLockedOut = lockedOut,
                        lockoutEndUtc = lockedOut ? u.LockoutEnd!.Value.UtcDateTime : (DateTime?)null,
                        accessFailedCount = u.AccessFailedCount
                    };
                })
                .Where(u => mode switch
                {
                    "unassigned" => u.teamId == null,
                    "locked" => u.isLockedOut || u.accessFailedCount > 0,
                    _ => true
                })
                .Where(u => term.Length == 0 ||
                            u.username.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                            (u.teamName != null && u.teamName.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                            u.id.Contains(term, StringComparison.OrdinalIgnoreCase))
                .ToList();

            return Results.Ok(new
            {
                total = matched.Count,
                users = matched.Take(200).ToArray()
            });
        });

        judge.MapPost("/users/{userId}/reset-password", async (string userId, ResetPasswordRequest? req,
            HttpContext http, UserManager<ContestUser> userManager, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await ValidateCsrfAsync(http, antiforgery))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });

            var user = await userManager.FindByIdAsync(userId);
            if (user is null) return Results.NotFound(new { error = "未找到该账号。" });
            if (await userManager.IsInRoleAsync(user, "Judge"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            string custom = (req?.Password ?? "").Trim();
            string newPassword = custom.Length > 0 ? custom : GenerateStrongTemporaryPassword();

            var token = await userManager.GeneratePasswordResetTokenAsync(user);
            var reset = await userManager.ResetPasswordAsync(user, token, newPassword);
            if (!reset.Succeeded)
            {
                string detail = string.Join("；", reset.Errors.Select(e => e.Description));
                return Results.BadRequest(new { error = string.IsNullOrWhiteSpace(detail) ? "密码不符合强度要求（至少 12 位，含大小写字母、数字与符号）。" : detail });
            }

            await userManager.SetLockoutEndDateAsync(user, null);
            await userManager.ResetAccessFailedCountAsync(user);
            return Results.Ok(new
            {
                userId = user.Id,
                username = user.UserName ?? user.Id,
                temporaryPassword = newPassword
            });
        });

        judge.MapPost("/users/{userId}/unlock", async (string userId,
            HttpContext http, UserManager<ContestUser> userManager, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await ValidateCsrfAsync(http, antiforgery))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });

            var user = await userManager.FindByIdAsync(userId);
            if (user is null) return Results.NotFound(new { error = "未找到该账号。" });
            if (await userManager.IsInRoleAsync(user, "Judge"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            await userManager.SetLockoutEndDateAsync(user, null);
            await userManager.ResetAccessFailedCountAsync(user);
            return Results.Ok(new { userId = user.Id, username = user.UserName ?? user.Id, unlocked = true });
        });

        judge.MapPost("/matches/{matchId}/requeue", async (string matchId,
            HttpContext http, ContestDb db, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await ValidateCsrfAsync(http, antiforgery))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            var ct = http.RequestAborted;
            var match = await db.Matches.SingleOrDefaultAsync(x => x.Id == matchId, ct);
            if (match is null) return Results.NotFound(new { error = "未找到该比赛。" });
            if (!string.Equals(match.Status, "failed", StringComparison.Ordinal))
                return Results.BadRequest(new { error = "仅失败状态（failed）的比赛允许重新排队。" });

            match.Status = "queued";
            match.Attempts = 0;
            match.Diagnostic = "";
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { matchId = match.Id, status = match.Status });
        });

        judge.MapPost("/submissions/{submissionId}/requeue", async (string submissionId,
            HttpContext http, ContestDb db, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!await ValidateCsrfAsync(http, antiforgery))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            var ct = http.RequestAborted;
            var sub = await db.Submissions.SingleOrDefaultAsync(x => x.Id == submissionId, ct);
            if (sub is null) return Results.NotFound(new { error = "未找到该提交。" });
            if (!string.Equals(sub.Status, "failed", StringComparison.Ordinal))
                return Results.BadRequest(new { error = "仅编译失败（failed）的提交允许重新排队编译。" });

            sub.Status = "queued";
            sub.Attempts = 0;
            sub.Diagnostic = "";
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { submissionId = sub.Id, status = sub.Status });
        });

        judge.MapGet("/teams/export.csv", async (string? scope, HttpContext http, ContestDb db) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var ct = http.RequestAborted;
            bool includeArchived = string.Equals(scope, "all", StringComparison.OrdinalIgnoreCase);
            var teams = await db.Teams.AsNoTracking()
                .Where(t => t.Id != OfficialAiOperations.TeamId && (includeArchived || !t.Disqualified))
                .OrderBy(t => t.Disqualified ? 1 : 0)
                .ThenBy(t => t.Name)
                .ToListAsync(ct);

            var usersByTeam = (await db.Users.AsNoTracking()
                .Where(u => u.TeamId != null)
                .Select(u => new { u.Id, u.UserName, u.TeamId })
                .ToListAsync(ct))
                .GroupBy(u => u.TeamId!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

            var readySubs = (await db.Submissions.AsNoTracking()
                .Where(s => s.Status == "ready" && s.ArchivedUtc == null)
                .OrderByDescending(s => s.CreatedUtc).ThenByDescending(s => s.Id)
                .Select(s => new { s.TeamId, s.Id, s.DisplayName, s.Version, s.CreatedUtc })
                .ToListAsync(ct))
                .GroupBy(s => s.TeamId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

            var regNames = await LoadRegisteredTeamNamesAsync(ct);

            var sb = new StringBuilder();
            sb.Append('\uFEFF'); // UTF-8 BOM for Excel
            sb.AppendLine("队名,队伍ID,状态,报名表匹配,队长,成员数,成员列表,可用版本数,最新可用版本,最新可用版本ID");
            foreach (var t in teams)
            {
                usersByTeam.TryGetValue(t.Id, out var mems);
                readySubs.TryGetValue(t.Id, out var subs);
                string captain = mems?.FirstOrDefault(m => m.Id == t.CaptainUserId)?.UserName ?? "";
                string memberList = mems == null ? "" : string.Join(" / ", mems.Select(m => m.UserName ?? m.Id));
                var latest = subs?.FirstOrDefault();
                string latestLabel = latest == null ? "" : $"{latest.DisplayName} {latest.Version}".Trim();
                string regText = regNames == null ? "未知" : (regNames.Contains(t.Name.Trim()) ? "已匹配" : "未在表");
                sb.AppendLine(string.Join(",",
                    CsvEscape(t.Name),
                    CsvEscape(t.Id),
                    CsvEscape(t.Disqualified ? "已归档" : "活跃"),
                    CsvEscape(regText),
                    CsvEscape(captain),
                    (mems?.Count ?? 0).ToString(CultureInfo.InvariantCulture),
                    CsvEscape(memberList),
                    (subs?.Count ?? 0).ToString(CultureInfo.InvariantCulture),
                    CsvEscape(latestLabel),
                    CsvEscape(latest?.Id ?? "")));
            }
            string fileName = includeArchived ? "teams-all.csv" : "teams-active.csv";
            return Results.File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", fileName);
        });

        judge.MapGet("/server-status", async (HttpContext http, ContestDb db, ContestPaths paths) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var ct = http.RequestAborted;
            var now = DateTime.UtcNow;

            var cpuUsage = await SampleCpuUsagePercentAsync(ct);
            var (load1, load5, load15, runProcs, totalProcs) = ReadLoadAvg();
            var mem = ReadMemoryInfo();
            var disk = ReadDiskInfo(paths.File("."));
            double? hostUptimeSeconds = ReadHostUptimeSeconds();
            int logicalCores = Environment.ProcessorCount;

            int runningMatches = await db.Matches.AsNoTracking().CountAsync(x => x.Status == "running", ct);
            int queuedMatches = await db.Matches.AsNoTracking().CountAsync(x => x.Status == "queued", ct);
            int completedMatchesTotal = await db.Matches.AsNoTracking().CountAsync(x => x.Status == "completed", ct);
            var cutoff24h = now.AddHours(-24);
            var cutoff60m = now.AddMinutes(-60);
            var cutoff30m = now.AddMinutes(-30);
            var cutoff10m = now.AddMinutes(-10);

            int failedMatches24h = await db.Matches.AsNoTracking()
                .CountAsync(x => x.Status == "failed" && x.CreatedUtc >= cutoff24h, ct);
            int matchesLast60m = await db.Matches.AsNoTracking()
                .CountAsync(x => x.CreatedUtc >= cutoff60m, ct);
            int matchesLast30m = await db.Matches.AsNoTracking()
                .CountAsync(x => x.CreatedUtc >= cutoff30m, ct);
            int matchesLast10m = await db.Matches.AsNoTracking()
                .CountAsync(x => x.CreatedUtc >= cutoff10m, ct);

            DateTime? oldestQueuedMatchUtc = queuedMatches > 0
                ? await db.Matches.AsNoTracking()
                    .Where(x => x.Status == "queued")
                    .OrderBy(x => x.CreatedUtc)
                    .Select(x => (DateTime?)x.CreatedUtc)
                    .FirstOrDefaultAsync(ct)
                : null;
            int? oldestQueuedMatchSeconds = oldestQueuedMatchUtc.HasValue
                ? Math.Max(0, (int)(now - DateTime.SpecifyKind(oldestQueuedMatchUtc.Value, DateTimeKind.Utc)).TotalSeconds)
                : null;

            int compilingSubmissions = await db.Submissions.AsNoTracking().CountAsync(x => x.Status == "compiling", ct);
            int queuedSubmissions = await db.Submissions.AsNoTracking().CountAsync(x => x.Status == "queued", ct);
            int readySubmissionsTotal = await db.Submissions.AsNoTracking()
                .CountAsync(x => x.Status == "ready" && x.ArchivedUtc == null, ct);

            int activeTeams = await db.Teams.AsNoTracking()
                .CountAsync(x => !x.Disqualified && x.Id != OfficialAiOperations.TeamId, ct);
            int archivedTeams = await db.Teams.AsNoTracking()
                .CountAsync(x => x.Disqualified && x.Id != OfficialAiOperations.TeamId, ct);

            var regNames = await LoadRegisteredTeamNamesAsync(ct);

            double loadRatio = load1.HasValue && logicalCores > 0 ? load1.Value / logicalCores : (cpuUsage ?? 0) / 100.0;
            string level;
            string recommendation;
            if (loadRatio >= 1.15 || (mem.UsedPercent ?? 0) >= 92 || (disk.UsedPercent ?? 0) >= 92)
            {
                level = "high";
                recommendation = "高负载/资源紧张，建议暂停后台任务并观察 Worker 队列";
            }
            else if (loadRatio >= 0.70 || runningMatches >= 2 || queuedMatches >= 3 || matchesLast10m >= 12)
            {
                level = "busy";
                recommendation = "线上评测繁忙，后台实验建议控制在 1~2 路";
            }
            else if (loadRatio >= 0.30 || matchesLast10m >= 3)
            {
                level = "normal";
                recommendation = "运行平稳，后台实验可安全开 2~3 路";
            }
            else
            {
                level = "idle";
                recommendation = "服务器空闲，后台实验可安全开 3~4 路";
            }

            return Results.Ok(new
            {
                sampledUtc = now,
                os = RuntimeInformation.OSDescription,
                level,
                recommendation,
                cpu = new
                {
                    logicalCores,
                    usagePercent = cpuUsage,
                    load1,
                    load5,
                    load15,
                    runningProcesses = runProcs,
                    totalProcesses = totalProcs
                },
                memory = new
                {
                    totalBytes = mem.TotalBytes,
                    availableBytes = mem.AvailableBytes,
                    usedBytes = mem.UsedBytes,
                    usedPercent = mem.UsedPercent,
                    swapTotalBytes = mem.SwapTotalBytes,
                    swapUsedBytes = mem.SwapUsedBytes
                },
                disk = new
                {
                    mountPath = disk.MountPath,
                    totalBytes = disk.TotalBytes,
                    freeBytes = disk.FreeBytes,
                    usedBytes = disk.UsedBytes,
                    usedPercent = disk.UsedPercent
                },
                uptime = new
                {
                    hostUptimeSeconds,
                    processUptimeSeconds = Math.Max(0, (int)(now - ProcessStartUtc).TotalSeconds),
                    processWorkingSetBytes = Process.GetCurrentProcess().WorkingSet64
                },
                contest = new
                {
                    runningMatches,
                    queuedMatches,
                    oldestQueuedMatchSeconds,
                    failedMatches24h,
                    completedMatchesTotal,
                    matchesLast10m,
                    matchesLast30m,
                    matchesLast60m,
                    compilingSubmissions,
                    queuedSubmissions,
                    readySubmissionsTotal,
                    activeTeams,
                    archivedTeams,
                    registrationCount = regNames?.Count,
                    registrationSyncOk = regNames != null || !ContestProvider.UsePostgres
                }
            });
        });
    }

    private static (long Total, long Idle)? ReadProcStatCpu()
    {
        try
        {
            if (!OperatingSystem.IsLinux() || !File.Exists("/proc/stat")) return null;
            using var reader = new StreamReader("/proc/stat");
            string? line = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("cpu ", StringComparison.Ordinal)) return null;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5) return null;
            long total = 0;
            for (int i = 1; i < parts.Length; i++)
            {
                if (long.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out long v))
                    total += v;
            }
            long idle = long.Parse(parts[4], CultureInfo.InvariantCulture);
            if (parts.Length > 5 && long.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out long iowait))
                idle += iowait;
            return (total, idle);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<double?> SampleCpuUsagePercentAsync(CancellationToken ct)
    {
        var cur = ReadProcStatCpu();
        if (cur is null) return null;
        var now = DateTime.UtcNow;
        (long Total, long Idle, DateTime AtUtc)? prev;
        lock (CpuSampleLock)
        {
            prev = LastCpuSample;
        }
        if (prev is null || (now - prev.Value.AtUtc).TotalSeconds > 30 || (now - prev.Value.AtUtc).TotalMilliseconds < 100)
        {
            var first = cur.Value;
            await Task.Delay(120, ct);
            var second = ReadProcStatCpu();
            if (second is null) return null;
            lock (CpuSampleLock) { LastCpuSample = (second.Value.Total, second.Value.Idle, DateTime.UtcNow); }
            long dt = second.Value.Total - first.Total;
            long di = second.Value.Idle - first.Idle;
            if (dt <= 0) return 0.0;
            return Math.Round(Math.Clamp((dt - di) * 100.0 / dt, 0.0, 100.0), 1);
        }
        lock (CpuSampleLock) { LastCpuSample = (cur.Value.Total, cur.Value.Idle, now); }
        long dTotal = cur.Value.Total - prev.Value.Total;
        long dIdle = cur.Value.Idle - prev.Value.Idle;
        if (dTotal <= 0) return 0.0;
        return Math.Round(Math.Clamp((dTotal - dIdle) * 100.0 / dTotal, 0.0, 100.0), 1);
    }

    private static (double? Load1, double? Load5, double? Load15, int? Running, int? Total) ReadLoadAvg()
    {
        try
        {
            if (!OperatingSystem.IsLinux() || !File.Exists("/proc/loadavg")) return (null, null, null, null, null);
            string text = File.ReadAllText("/proc/loadavg").Trim();
            var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double? l1 = parts.Length > 0 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var v1) ? v1 : null;
            double? l5 = parts.Length > 1 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v5) ? v5 : null;
            double? l15 = parts.Length > 2 && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var v15) ? v15 : null;
            int? run = null, tot = null;
            if (parts.Length > 3 && parts[3].Contains('/'))
            {
                var rt = parts[3].Split('/');
                if (int.TryParse(rt[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int r)) run = r;
                if (rt.Length > 1 && int.TryParse(rt[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int t)) tot = t;
            }
            return (l1, l5, l15, run, tot);
        }
        catch
        {
            return (null, null, null, null, null);
        }
    }

    private sealed record MemorySnapshot(long? TotalBytes, long? AvailableBytes, long? UsedBytes, double? UsedPercent, long? SwapTotalBytes, long? SwapUsedBytes);

    private static MemorySnapshot ReadMemoryInfo()
    {
        try
        {
            if (OperatingSystem.IsLinux() && File.Exists("/proc/meminfo"))
            {
                long? totalKb = null, availKb = null, freeKb = null, swapTotalKb = null, swapFreeKb = null;
                foreach (var line in File.ReadLines("/proc/meminfo"))
                {
                    if (line.StartsWith("MemTotal:", StringComparison.Ordinal)) totalKb = ParseMemKb(line);
                    else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal)) availKb = ParseMemKb(line);
                    else if (line.StartsWith("MemFree:", StringComparison.Ordinal)) freeKb = ParseMemKb(line);
                    else if (line.StartsWith("SwapTotal:", StringComparison.Ordinal)) swapTotalKb = ParseMemKb(line);
                    else if (line.StartsWith("SwapFree:", StringComparison.Ordinal)) swapFreeKb = ParseMemKb(line);
                }
                if (totalKb is > 0)
                {
                    long total = totalKb.Value * 1024L;
                    long avail = (availKb ?? freeKb ?? 0L) * 1024L;
                    long used = Math.Max(0L, total - avail);
                    double pct = Math.Round(used * 100.0 / total, 1);
                    long? swapTot = swapTotalKb.HasValue ? swapTotalKb.Value * 1024L : null;
                    long? swapUsed = swapTotalKb.HasValue && swapFreeKb.HasValue ? Math.Max(0L, (swapTotalKb.Value - swapFreeKb.Value) * 1024L) : null;
                    return new MemorySnapshot(total, avail, used, pct, swapTot, swapUsed);
                }
            }
            var gc = GC.GetGCMemoryInfo();
            if (gc.TotalAvailableMemoryBytes > 0)
            {
                long total = gc.TotalAvailableMemoryBytes;
                long used = Math.Clamp(gc.MemoryLoadBytes, 0L, total);
                long avail = Math.Max(0L, total - used);
                return new MemorySnapshot(total, avail, used, Math.Round(used * 100.0 / total, 1), null, null);
            }
        }
        catch { }
        return new MemorySnapshot(null, null, null, null, null, null);
    }

    private static long? ParseMemKb(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long kb) ? kb : null;
    }

    private sealed record DiskSnapshot(string MountPath, long? TotalBytes, long? FreeBytes, long? UsedBytes, double? UsedPercent);

    private static DiskSnapshot ReadDiskInfo(string rootPath)
    {
        try
        {
            string target = OperatingSystem.IsLinux() ? "/" : (Path.GetPathRoot(rootPath) ?? "/");
            var drive = new DriveInfo(target);
            if (drive.IsReady && drive.TotalSize > 0)
            {
                long total = drive.TotalSize;
                long free = drive.AvailableFreeSpace;
                long used = Math.Max(0L, total - free);
                return new DiskSnapshot(drive.Name, total, free, used, Math.Round(used * 100.0 / total, 1));
            }
        }
        catch { }
        return new DiskSnapshot("/", null, null, null, null);
    }

    private static double? ReadHostUptimeSeconds()
    {
        try
        {
            if (!OperatingSystem.IsLinux() || !File.Exists("/proc/uptime")) return null;
            var parts = File.ReadAllText("/proc/uptime").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) ? sec : null;
        }
        catch
        {
            return null;
        }
    }

    private sealed record ArchiveTeamRequest(bool Archived);
    private sealed record BulkArchiveTeamsRequest(string[]? TeamIds, bool Archived);
    private sealed record RenameTeamRequest(string? Name);
    private sealed record SetCaptainRequest(string? UserId);
    private sealed record AddTeamMemberRequest(string? Username);
    private sealed record ResetPasswordRequest(string? Password);

    private static async Task<bool> ValidateCsrfAsync(HttpContext http, IAntiforgery antiforgery)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(http);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
    }

    private static string GenerateStrongTemporaryPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "@#$%&*?!";
        const string all = upper + lower + digits + symbols;

        Span<char> chars = stackalloc char[14];
        chars[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        chars[1] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        chars[2] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        chars[3] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        chars[4] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        chars[5] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        chars[6] = symbols[RandomNumberGenerator.GetInt32(symbols.Length)];
        chars[7] = symbols[RandomNumberGenerator.GetInt32(symbols.Length)];
        for (int i = 8; i < chars.Length; i++)
            chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
        for (int i = chars.Length - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars);
    }

    private static async Task<HashSet<string>?> LoadRegisteredTeamNamesAsync(CancellationToken ct)
    {
        if (!ContestProvider.UsePostgres) return null;
        try
        {
            string regDb = Environment.GetEnvironmentVariable("TSR_REGISTRATION_DB") is { Length: > 0 } configured
                ? configured : "registration";
            var csb = new NpgsqlConnectionStringBuilder(ContestProvider.PostgresConnection()) { Database = regDb };
            await using var conn = new NpgsqlConnection(csb.ConnectionString);
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                "SELECT DISTINCT btrim(team_name) FROM public.registrations WHERE team_name IS NOT NULL AND btrim(team_name) <> ''", conn);
            var set = new HashSet<string>(StringComparer.Ordinal);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (!reader.IsDBNull(0)) set.Add(reader.GetString(0));
            }
            return set;
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return null;
        }
    }

    private static string CsvEscape(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        string trimmed = s.TrimStart();
        if (trimmed.Length > 0 && (trimmed[0] is '=' or '+' or '-' or '@' or '\t' or '\r'))
            s = "'" + s;
        if (s.IndexOfAny([',', '"', '\r', '\n']) >= 0)
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    private sealed class TrialAccumulator(string opponentName, string opponentVersion, string opponentSubmissionId)
    {
        public string OpponentName { get; } = opponentName;
        public string OpponentVersion { get; } = opponentVersion;
        public string OpponentSubmissionId { get; } = opponentSubmissionId;
        public int Attempts { get; private set; }
        public int Wins { get; private set; }
        public int Losses { get; private set; }
        public int Draws { get; private set; }
        public int BestNetHalf { get; private set; } = int.MinValue;
        public int BestOwnHalf { get; private set; }
        public int BestOppHalf { get; private set; }
        public string BestMatchId { get; private set; } = "";
        public int LatestNetHalf { get; private set; }
        public string LatestMatchId { get; private set; } = "";
        public DateTime LatestUtc { get; private set; } = DateTime.MinValue;

        public void Add(string matchId, DateTime createdUtc, int ownHalf, int oppHalf, int netHalf, string outcome)
        {
            Attempts++;
            if (outcome == "win") Wins++;
            else if (outcome == "loss") Losses++;
            else if (outcome == "draw") Draws++;

            if (createdUtc >= LatestUtc)
            {
                LatestUtc = createdUtc;
                LatestMatchId = matchId;
                LatestNetHalf = netHalf;
            }
            if (netHalf > BestNetHalf || (netHalf == BestNetHalf && ownHalf > BestOwnHalf))
            {
                BestNetHalf = netHalf;
                BestOwnHalf = ownHalf;
                BestOppHalf = oppHalf;
                BestMatchId = matchId;
            }
        }
    }

    private static int TrialSortPriority(string name, string version)
    {
        if (string.Equals(name, "poeT-Evo", StringComparison.OrdinalIgnoreCase)) return 0;
        if (string.Equals(name, "poeT", StringComparison.OrdinalIgnoreCase)) return 1;
        bool isPoem = name.Contains("poem", StringComparison.OrdinalIgnoreCase);
        if (isPoem && version.StartsWith("5.", StringComparison.Ordinal)) return 2;
        if (isPoem && version.StartsWith("4.", StringComparison.Ordinal)) return 3;
        if (isPoem) return 4;
        if (name.Contains("宗师", StringComparison.Ordinal)) return 5;
        if (name.Contains("精锐", StringComparison.Ordinal)) return 6;
        if (name.Contains("砥砺", StringComparison.Ordinal)) return 7;
        return 8;
    }

    private static string FormatHalf(int half) =>
        (half / 2m).ToString("0.0", CultureInfo.InvariantCulture);

    private static string FormatNet(int netHalf)
    {
        decimal pts = netHalf / 2m;
        if (pts == 0m) return "0.0";
        string formatted = pts.ToString("0.0", CultureInfo.InvariantCulture);
        return pts > 0 ? "+" + formatted : formatted;
    }

    private static string MaskEmail(string email)
    {
        int at = email.IndexOf('@');
        if (at <= 0) return "***";
        string local = email[..at];
        string domain = email[(at + 1)..];
        string head = local.Length <= 2 ? local[..1] : local[..2];
        return $"{head}***@{domain}";
    }

    private static CachedSeriesSummary? ReadScoreCached(ContestPaths paths, string matchId, string resultDirectory)
    {
        string key = matchId + "|" + resultDirectory;
        if (ScoreCache.TryGetValue(key, out var cached)) return cached;
        try
        {
            string file = paths.File(resultDirectory, "series.result.json");
            if (!File.Exists(file)) return null;
            var raw = ContestJson.Read<TuringSignalRelay.RelaySeriesResult>(file);
            if (raw.totalScoreHalfPoints is not { Length: 2 }) return null;
            int faults = 0;
            if (raw.games != null)
            {
                foreach (var g in raw.games)
                {
                    if (g?.faultSide is 0 or 1 or 2) faults++;
                }
            }
            if (raw.decisiveGame?.faultSide is 0 or 1 or 2) faults++;
            var summary = new CachedSeriesSummary(raw.totalScoreHalfPoints[0], raw.totalScoreHalfPoints[1], raw.winnerTeam, faults);
            ScoreCache.TryAdd(key, summary);
            return summary;
        }
        catch
        {
            return null;
        }
    }
}
