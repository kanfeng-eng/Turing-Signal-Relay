#nullable enable
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class JudgeTeamApi
{
    private sealed record CachedSeriesSummary(int TeamAHalf, int TeamBHalf, int WinnerTeam, int FaultCount);

    private static readonly ConcurrentDictionary<string, CachedSeriesSummary> ScoreCache = new(StringComparer.Ordinal);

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

            var matchAsA = await db.Matches.AsNoTracking()
                .GroupBy(x => x.TeamAId)
                .Select(g => new { TeamId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.TeamId, x => x.Count, ct);

            var matchAsB = await db.Matches.AsNoTracking()
                .Where(x => x.TeamBId != x.TeamAId)
                .GroupBy(x => x.TeamBId)
                .Select(g => new { TeamId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.TeamId, x => x.Count, ct);

            var rows = teams.Select(t =>
            {
                submissionStats.TryGetValue(t.Id, out var ss);
                int matchCount = matchAsA.GetValueOrDefault(t.Id) + matchAsB.GetValueOrDefault(t.Id);
                return new
                {
                    id = t.Id,
                    name = t.Name,
                    disqualified = t.Disqualified,
                    isOfficial = t.Id == OfficialAiOperations.TeamId,
                    memberCount = memberCounts.GetValueOrDefault(t.Id),
                    submissionCount = ss?.Total ?? 0,
                    readyCount = ss?.Ready ?? 0,
                    matchCount,
                    latestSubmissionUtc = ss != null ? DateTime.SpecifyKind(ss.LatestUtc, DateTimeKind.Utc) : (DateTime?)null
                };
            }).OrderBy(x => x.isOfficial ? 1 : 0)
              .ThenByDescending(x => x.latestSubmissionUtc ?? DateTime.MinValue)
              .ThenBy(x => x.name, StringComparer.OrdinalIgnoreCase)
              .ToArray();

            return Results.Ok(new { teams = rows });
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
                .Select(x => new { x.Id, x.UserName })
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

            var memberNameMap = membersRaw.ToDictionary(x => x.Id, x => x.UserName ?? x.Id[..Math.Min(8, x.Id.Length)], StringComparer.Ordinal);
            var members = membersRaw.Select(m =>
            {
                uploaderCounts.TryGetValue(m.Id, out var uc);
                return new
                {
                    id = m.Id,
                    username = m.UserName ?? m.Id[..Math.Min(8, m.Id.Length)],
                    isCaptain = m.Id == team.CaptainUserId,
                    submissionCount = uc?.Total ?? 0,
                    readyCount = uc?.Ready ?? 0
                };
            }).ToArray();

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
                [ContestMatch.SelfTestKind] = new int[5]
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

                        if (m.Kind == OfficialAiOperations.Kind && !isSelf)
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
        bool isPoem = name.Contains("poem", StringComparison.OrdinalIgnoreCase) || name.Contains("poeT", StringComparison.OrdinalIgnoreCase);
        if (isPoem && version.StartsWith("5.", StringComparison.Ordinal)) return 0;
        if (isPoem && version.StartsWith("4.", StringComparison.Ordinal)) return 1;
        if (isPoem) return 2;
        if (name.Contains("宗师", StringComparison.Ordinal)) return 3;
        if (name.Contains("精锐", StringComparison.Ordinal)) return 4;
        if (name.Contains("砥砺", StringComparison.Ordinal)) return 5;
        return 6;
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
