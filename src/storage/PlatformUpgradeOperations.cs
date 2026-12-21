#nullable enable
using System.Data;
using Microsoft.EntityFrameworkCore;

namespace TuringSignalRelay.Evaluation;

public sealed class PlatformUpgradeOperations(ContestDb db, ContestOperations contests)
{
    public const int InvitationHours = 24;
    public const int PendingInvitationLimit = 5;

    public async Task<object> TeamsAsync(CancellationToken cancellation, string? viewerId = null, bool judge = false)
    {
        var teams = await db.Teams.AsNoTracking().Where(x => !x.Disqualified && x.Id != OfficialAiOperations.TeamId).OrderBy(x => x.Name).ToListAsync(cancellation);
        var users = await db.Users.AsNoTracking().Select(x => new { x.Id, x.UserName, x.TeamId }).ToListAsync(cancellation);
        var viewerTeam = users.FirstOrDefault(x => x.Id == viewerId)?.TeamId;
        var submissions = await db.Submissions.AsNoTracking().Where(x => x.Status == "ready" && x.ArchivedUtc == null).OrderByDescending(x => x.CreatedUtc).ToListAsync(cancellation);
        return teams.Select(team => new {
            id = team.Id, name = team.Name, captainUserId = team.CaptainUserId,
            captainUsername = users.FirstOrDefault(x => x.Id == team.CaptainUserId)?.UserName ?? "",
            memberCount = users.Count(x => x.TeamId == team.Id),
            readySubmissions = submissions.Where(x => x.TeamId == team.Id).Select(x => new { id = x.Id, displayName = x.DisplayName, version = x.Version, note = judge || team.Id == viewerTeam ? x.Note : "", createdUtc = Utc(x.CreatedUtc) }).ToArray()
        }).ToArray();
    }

    public async Task<object> TeamAsync(string userId, bool judge, string? teamId, CancellationToken cancellation)
    {
        var account = await UserAsync(userId, cancellation);
        if (!judge && !string.IsNullOrEmpty(teamId) && teamId != account.TeamId) throw new UnauthorizedAccessException();
        string? selected = judge && !string.IsNullOrEmpty(teamId) ? teamId : account.TeamId;
        var team = selected == null ? null : await db.Teams.AsNoTracking().SingleOrDefaultAsync(x => x.Id == selected, cancellation);
        var users = await db.Users.AsNoTracking().Select(x => new { x.Id, x.UserName, x.TeamId }).ToListAsync(cancellation);
        var teams = await db.Teams.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, cancellation);
        var invitations = await db.TeamMemberInvitations.AsNoTracking()
            .Where(x => x.UserId == userId || (selected != null && x.TeamId == selected))
            .OrderByDescending(x => x.CreatedUtc).Take(100).ToListAsync(cancellation);
        bool captain = team?.CaptainUserId == userId;
        object View(TeamMemberInvitation item) => new {
            id = item.Id, teamId = item.TeamId, teamName = teams.GetValueOrDefault(item.TeamId, ""),
            username = users.FirstOrDefault(x => x.Id == item.UserId)?.UserName ?? "",
            inviterUsername = users.FirstOrDefault(x => x.Id == item.InviterUserId)?.UserName ?? "",
            status = Status(item.Status, item.ExpiresUtc), createdUtc = Utc(item.CreatedUtc), expiresUtc = Utc(item.ExpiresUtc),
            canRespond = item.UserId == userId && Pending(item.Status, item.ExpiresUtc),
            canCancel = (judge || captain && item.TeamId == team?.Id) && Pending(item.Status, item.ExpiresUtc)
        };
        return new {
            team = team == null ? null : new { id = team.Id, name = team.Name, captainUserId = team.CaptainUserId,
                captainUsername = users.FirstOrDefault(x => x.Id == team.CaptainUserId)?.UserName ?? "", disqualified = team.Disqualified },
            members = users.Where(x => x.TeamId == selected && selected != null).Select(x => new { id = x.Id, username = x.UserName ?? "", isCaptain = x.Id == team?.CaptainUserId }).ToArray(),
            isCaptain = captain, isJudge = judge,
            incomingInvitations = invitations.Where(x => x.UserId == userId).Select(View).ToArray(),
            outgoingInvitations = captain || judge ? invitations.Where(x => x.TeamId == selected).Select(View).ToArray() : []
        };
    }

    public async Task<Team> RenameTeamAsync(string userId, bool judge, string? teamId, string name, CancellationToken cancellation)
    {
        name = (name ?? "").Trim();
        if (name.Length is < 1 or > 80) throw new ArgumentException("队伍名称须为1—80字。");
        if (name.StartsWith("RUNNER-", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("队伍名称不能使用系统保留前缀 RUNNER-。");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        var team = await ManageTeamAsync(userId, judge, teamId, cancellation);
        // Use the same SQLite comparison as registration and team creation. The
        // existing serializable write transaction keeps the check and rename atomic.
        if (await db.Teams.MatchingName(name).AnyAsync(x => x.Id != team.Id, cancellation))
            throw new ArgumentException("队伍名称已被使用。");
        team.Name = name;
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return team;
    }

    public async Task<TeamMemberInvitation> InviteMemberAsync(string userId, bool judge, string? teamId, string username, CancellationToken cancellation)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        var team = await ManageTeamAsync(userId, judge, teamId, cancellation);
        string normalized = (username ?? "").Trim().ToUpperInvariant();
        var target = await db.Users.SingleOrDefaultAsync(x => x.NormalizedUserName == normalized, cancellation)
            ?? throw new ArgumentException("找不到该用户名，请确认对方已注册。");
        if (target.TeamId == team.Id) throw new ArgumentException("该用户已在本队。");
        await CanJoinAsync(target, team.Id, cancellation);
        DateTime now = DateTime.UtcNow;
        var existing = await db.TeamMemberInvitations.SingleOrDefaultAsync(x => x.TeamId == team.Id && x.UserId == target.Id && x.Status == "pending" && x.ExpiresUtc > now, cancellation);
        if (existing != null) return existing;
        var invitation = new TeamMemberInvitation { TeamId = team.Id, UserId = target.Id, InviterUserId = userId };
        db.TeamMemberInvitations.Add(invitation);
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return invitation;
    }

    public async Task<TeamMemberInvitation> RespondMemberAsync(string userId, string id, bool accept, CancellationToken cancellation)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        var invitation = await db.TeamMemberInvitations.SingleOrDefaultAsync(x => x.Id == id, cancellation) ?? throw new KeyNotFoundException();
        if (invitation.UserId != userId) throw new UnauthorizedAccessException();
        string decision = accept ? "accepted" : "declined";
        if (invitation.Status == decision) return invitation;
        RequirePending(invitation.Status, invitation.ExpiresUtc);
        if (accept)
        {
            var team = await AvailableTeamAsync(invitation.TeamId, cancellation);
            var account = await UserAsync(userId, cancellation);
            await CanJoinAsync(account, team.Id, cancellation);
            account.TeamId = team.Id;
            foreach (var other in await db.TeamMemberInvitations.Where(x => x.UserId == userId && x.Id != id && x.Status == "pending").ToListAsync(cancellation))
                other.Status = "cancelled";
        }
        invitation.Status = decision;
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return invitation;
    }

    public async Task<TeamMemberInvitation> CancelMemberAsync(string userId, bool judge, string id, CancellationToken cancellation)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        var invitation = await db.TeamMemberInvitations.SingleOrDefaultAsync(x => x.Id == id, cancellation) ?? throw new KeyNotFoundException();
        await ManageTeamAsync(userId, judge, invitation.TeamId, cancellation);
        if (invitation.Status == "cancelled") return invitation;
        RequirePending(invitation.Status, invitation.ExpiresUtc);
        invitation.Status = "cancelled";
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return invitation;
    }

    public async Task RemoveMemberAsync(string userId, bool judge, string? teamId, string memberId, CancellationToken cancellation)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        var account = await UserAsync(userId, cancellation);
        string? selected = judge && !string.IsNullOrEmpty(teamId) ? teamId : account.TeamId;
        var team = await db.Teams.SingleOrDefaultAsync(x => x.Id == selected, cancellation) ?? throw new KeyNotFoundException();
        if (!judge && (!string.IsNullOrEmpty(teamId) && teamId != account.TeamId || team.CaptainUserId != userId && memberId != userId)) throw new UnauthorizedAccessException();
        if (!judge && team.Disqualified) throw new ArgumentException("已取消资格队伍的成员请先联系裁判处理。");
        var member = await UserAsync(memberId, cancellation);
        if (member.TeamId != team.Id) throw new ArgumentException("该用户不属于本队。");
        if (team.CaptainUserId == member.Id) throw new ArgumentException("请先将队长转让给本队其他成员，再移除原队长。");
        member.TeamId = null;
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
    }

    public async Task<Team> TransferCaptainAsync(string userId, bool judge, string? teamId, string memberId, CancellationToken cancellation)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        var team = await ManageTeamAsync(userId, judge, teamId, cancellation);
        var member = await UserAsync(memberId, cancellation);
        if (member.TeamId != team.Id) throw new ArgumentException("新队长必须是本队现有成员。");
        team.CaptainUserId = member.Id;
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return team;
    }

    private IQueryable<MatchInvitation> ActiveInvitations(string teamId, DateTime now) =>
        db.MatchInvitations.AsNoTracking().Where(x => (x.FromTeamId == teamId || x.ToTeamId == teamId) &&
            x.Status == "pending" && x.ExpiresUtc > now);

    public async Task<object> InvitationsAsync(string userId, CancellationToken cancellation, int incomingPage = 1, int playedPage = 1)
    {
        var account = await UserAsync(userId, cancellation);
        var team = await db.Teams.AsNoTracking().SingleOrDefaultAsync(x => x.Id == account.TeamId, cancellation);
        bool canPractice = team is { Disqualified: false };
        int practiceQueueLimit = contests.MaxActivePerTeam;
        var activeMatches = await contests.ActivePracticeMatches(team?.Id ?? "")
            .Where(x => team != null).OrderByDescending(x => x.Status == "running").ThenBy(x => x.CreatedUtc)
            .Select(x => new { x.Id, x.Status }).ToListAsync(cancellation);
        string? activePracticeMatchId = activeMatches.FirstOrDefault()?.Id;
        string? activePracticeMatchStatus = activeMatches.FirstOrDefault()?.Status;
        int activePracticeMatchCount = activeMatches.Count;
        bool canQueuePractice = canPractice && activePracticeMatchCount < practiceQueueLimit;
        var relevant = db.MatchInvitations.AsNoTracking().Where(x =>
            (x.FromTeamId == account.TeamId && x.SenderUserId == userId) ||
            (x.ToTeamId == account.TeamId && (x.SenderUserId != null || x.RecipientUserId != null || x.ResponderUserId != null)));
        DateTime now = DateTime.UtcNow;
        const int pageSize = 10;
        var incomingQuery = relevant.Where(x => x.ToTeamId == account.TeamId);
        int incomingTotal = await incomingQuery.CountAsync(cancellation);
        int pendingInvitationCount = team == null ? 0 : await ActiveInvitations(team.Id, now).CountAsync(cancellation);
        int incomingPendingCount = await incomingQuery.CountAsync(x => x.Status == "pending" && x.ExpiresUtc > now, cancellation);
        int incomingPages = Math.Max(1, (incomingTotal + pageSize - 1) / pageSize);
        incomingPage = Math.Clamp(incomingPage, 1, incomingPages);
        var incoming = await incomingQuery.OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id)
            .Skip((incomingPage - 1) * pageSize).Take(pageSize).ToListAsync(cancellation);
        var outgoing = await relevant.Where(x => x.FromTeamId == account.TeamId).OrderByDescending(x => x.CreatedUtc)
            .ThenByDescending(x => x.Id).Take(100).ToListAsync(cancellation);
        var legacy = await db.MatchInvitations.AsNoTracking().Where(x =>
            (x.FromTeamId == account.TeamId || x.ToTeamId == account.TeamId) &&
            x.SenderUserId == null && x.RecipientUserId == null && x.ResponderUserId == null &&
            x.Status == "pending" && x.ExpiresUtc > now).OrderByDescending(x => x.CreatedUtc).Take(100).ToListAsync(cancellation);
        var linkedMatchIds = relevant.Where(x => x.Status == "accepted" && x.MatchId != null).Select(x => x.MatchId);
        var playedQuery = db.Matches.AsNoTracking().Where(x =>
            (x.Kind == "practice" || x.Kind == ContestMatch.SelfTestKind || x.Kind == OfficialAiOperations.Kind) &&
            (x.TeamAId == account.TeamId || x.TeamBId == account.TeamId) &&
            (x.Status == "completed" || x.Status == "failed" || x.Status == "disqualified") &&
            (x.InitiatorUserId == userId || linkedMatchIds.Contains(x.Id)));
        int playedTotal = await playedQuery.CountAsync(cancellation);
        int playedPages = Math.Max(1, (playedTotal + pageSize - 1) / pageSize);
        playedPage = Math.Clamp(playedPage, 1, playedPages);
        var playedMatches = await playedQuery.OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id)
            .Skip((playedPage - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.TeamAId, x.TeamBId, x.TeamASubmissionId, x.TeamBSubmissionId,
                x.Kind, x.Status, x.CreatedUtc, x.RoundName }).ToArrayAsync(cancellation);
        var matchLabels = await MatchVersionLabels.LoadAsync(db,
            playedMatches.SelectMany(x => new[] { x.TeamASubmissionId, x.TeamBSubmissionId }), cancellation);
        var played = playedMatches.Select(x => new { x.Id, x.TeamAId, x.TeamBId, x.TeamASubmissionId,
            x.TeamBSubmissionId, x.Kind, x.Status, createdUtc = Utc(x.CreatedUtc), x.RoundName,
            teamAVersionLabel = MatchVersionLabels.Get(matchLabels, x.TeamASubmissionId),
            teamBVersionLabel = MatchVersionLabels.Get(matchLabels, x.TeamBSubmissionId) }).ToArray();
        var teams = await db.Teams.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, cancellation);
        var fromSubmissionIds = incoming.Concat(outgoing).Concat(legacy).Select(i => i.FromSubmissionId).Distinct().ToArray();
        var versions = await db.Submissions.AsNoTracking().Where(x => fromSubmissionIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellation);
        object View(MatchInvitation item) => new {
            id = item.Id, fromTeamId = item.FromTeamId, fromTeamName = teams.GetValueOrDefault(item.FromTeamId, ""),
            toTeamId = item.ToTeamId, toTeamName = teams.GetValueOrDefault(item.ToTeamId, ""), fromSubmissionId = item.FromSubmissionId,
            fromDisplayName = versions.GetValueOrDefault(item.FromSubmissionId)?.DisplayName ?? "",
            fromVersion = versions.GetValueOrDefault(item.FromSubmissionId)?.Version ?? "",
            status = Status(item.Status, item.ExpiresUtc), createdUtc = Utc(item.CreatedUtc), expiresUtc = Utc(item.ExpiresUtc), matchId = item.MatchId,
            requestedSeed = item.RequestedSeed,
            requiredOwnSubmissionId = item.ToTeamId == team?.Id &&
                Pending(item.Status, item.ExpiresUtc) ? item.ToSubmissionId : null,
            canRespond = canPractice && item.ToTeamId == team?.Id &&
                Pending(item.Status, item.ExpiresUtc),
            canCancel = canPractice && item.FromTeamId == team?.Id && (Legacy(item) || item.SenderUserId == userId) &&
                Pending(item.Status, item.ExpiresUtc)
        };
        return new { pendingInvitationCount, pendingInvitationLimit = PendingInvitationLimit, canPractice, canQueuePractice, activePracticeMatchId, activePracticeMatchStatus, activePracticeMatchCount, practiceQueueLimit,
            incomingPage, incomingPages, incomingTotal, incomingPendingCount, playedPage, playedPages, playedTotal,
            incoming = incoming.Select(View).ToArray(),
            outgoing = outgoing.Select(View).ToArray(),
            legacyIncoming = legacy.Where(x => x.ToTeamId == account.TeamId).Select(View).ToArray(),
            legacyOutgoing = legacy.Where(x => x.FromTeamId == account.TeamId).Select(View).ToArray(), played };
    }

    public async Task<ContestMatch> CreateSelfTestAsync(string userId, string firstId, string secondId, string requestKey, CancellationToken cancellation, int? seed = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        var team = await MemberTeamAsync(userId, null, cancellation);
        await ReadySubmissionAsync(firstId, team.Id, cancellation);
        await ReadySubmissionAsync(secondId, team.Id, cancellation);
        var match = await contests.CreateMatchAsync(firstId, secondId, seed, requestKey, ContestMatch.SelfTestKind, cancellation, userId);
        await transaction.CommitAsync(cancellation);
        return match;
    }

    public const string RematchFeature = "Rematch:Enabled";

    public async Task<object> RematchAsync(string userId, string matchId, string key, OfficialAiOperations officialAi,
        bool officialAiEnabled, CancellationToken cancellation,
        string? ownSubmissionId = null, string? secondSubmissionId = null, bool reuseSeed = false)
    {
        if (!Guid.TryParseExact(key, "N", out _)) throw new ArgumentException("请求编号无效，请刷新后重试。");
        var team = await MemberTeamAsync(userId, null, cancellation);
        var match = await db.Matches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == matchId &&
            (x.TeamAId == team.Id || x.TeamBId == team.Id), cancellation) ?? throw new KeyNotFoundException();
        if (PlaygroundKinds.IsMysteryBox(match.Kind))
            throw new UnauthorizedAccessException("盲盒战禁止复测同一对手或同一种子，请重新开启新盲盒。");
        if (PlaygroundKinds.IsOpenChallenge(match.Kind) || PlaygroundKinds.IsPlayerNpc(match.Kind))
            throw new ArgumentException("请前往「赛后游乐场」重新发起自动约战或初赛影子切磋。");
        if (match.Status != "completed") throw new ArgumentException("仅可重赛已完成的练习。");
        var atA = match.TeamAId == team.Id;
        var originalOwn = atA ? match.TeamASubmissionId : match.TeamBSubmissionId;
        var originalOther = atA ? match.TeamBSubmissionId : match.TeamASubmissionId;
        var opponent = atA ? match.TeamBId : match.TeamAId;
        string chosenOwn = string.IsNullOrWhiteSpace(ownSubmissionId) ? originalOwn : ownSubmissionId.Trim();
        int? chosenSeed = reuseSeed ? match.Seed : null;

        if (match.Kind == ContestMatch.SelfTestKind && opponent == team.Id)
        {
            string chosenSecond = string.IsNullOrWhiteSpace(secondSubmissionId) ? originalOther : secondSubmissionId.Trim();
            if (chosenOwn == chosenSecond) throw new ArgumentException("队内自测需要选择两个不同的 AI 版本。");
            var queued = await CreateSelfTestAsync(userId, chosenOwn, chosenSecond, key, cancellation, chosenSeed);
            return new { matchId = queued.Id, seed = queued.Seed };
        }
        if (match.Kind == OfficialAiOperations.Kind && opponent == OfficialAiOperations.TeamId && officialAiEnabled)
        {
            var queued = await officialAi.ChallengeAsync(userId, chosenOwn, originalOther, key, cancellation, chosenSeed);
            return new { matchId = queued.Id, seed = queued.Seed };
        }
        if (match.Kind == "practice" && opponent != team.Id && opponent != OfficialAiOperations.TeamId)
        {
            string? requiredTarget = chosenOwn == originalOwn ? originalOther : null;
            var invitation = await InviteMatchAsync(userId, opponent, chosenOwn, cancellation,
                requiredTargetSubmissionId: requiredTarget, requestedSeed: chosenSeed);
            return new { invitationId = invitation.Id, lockedOpponentVersion = requiredTarget != null, requestedSeed = invitation.RequestedSeed };
        }
        throw new ArgumentException("该比赛不支持重赛；正式赛仍由裁判通过原有入口安排。");
    }

    public async Task<MatchInvitation> InviteMatchAsync(string userId, string targetTeamId, string submissionId, CancellationToken cancellation,
        string? requiredTargetSubmissionId = null, int? requestedSeed = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        var team = await MemberTeamAsync(userId, null, cancellation);
        var target = await AvailableTeamAsync(targetTeamId, cancellation);
        if (target.Id == team.Id) throw new ArgumentException("请选择另一支队伍。");
        string? recipient = target.CaptainUserId;
        if (recipient == null || !await db.Users.AnyAsync(x => x.Id == recipient && x.TeamId == target.Id, cancellation))
            throw new ArgumentException("对方队伍没有可接收约战的现任队长。");
        bool recipientIsJudge = await (from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            where userRole.UserId == recipient && role.NormalizedName == "JUDGE"
            select userRole.UserId).AnyAsync(cancellation);
        if (recipientIsJudge) throw new ArgumentException("对方队伍没有可接收约战的选手队长。");
        await ReadySubmissionAsync(submissionId, team.Id, cancellation);
        if (requiredTargetSubmissionId != null)
            await ReadySubmissionAsync(requiredTargetSubmissionId, target.Id, cancellation);
        DateTime now = DateTime.UtcNow;
        var existing = await db.MatchInvitations.FirstOrDefaultAsync(x => x.FromTeamId == team.Id && x.ToTeamId == target.Id &&
            x.Status == "pending" && x.ExpiresUtc > now, cancellation);
        if (existing is not null)
        {
            if ((requiredTargetSubmissionId != null || requestedSeed != null) && existing.SenderUserId == userId && existing.RecipientUserId == recipient &&
                existing.FromSubmissionId == submissionId && existing.ToSubmissionId == requiredTargetSubmissionId &&
                existing.RequestedSeed == requestedSeed)
                return existing;
            throw new ArgumentException("已向该队发送待回应邀请。");
        }
        foreach (string identifier in new[] { team.Id, target.Id })
            if (await ActiveInvitations(identifier, now).CountAsync(cancellation) >= PendingInvitationLimit)
                throw new ArgumentException(identifier == team.Id ? "本队待应答约战邀请已满（上限 5 条）；可撤回已发邀请或处理收到的邀请。" : "对方队伍待应答约战邀请已满，请稍后重试或选择其他队伍。");
        var invitation = new MatchInvitation { FromTeamId = team.Id, ToTeamId = target.Id, FromSubmissionId = submissionId,
            ToSubmissionId = requiredTargetSubmissionId, RequestedSeed = requestedSeed, SenderUserId = userId, RecipientUserId = recipient };
        db.MatchInvitations.Add(invitation);
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return invitation;
    }

    public async Task<MatchInvitation> RespondMatchAsync(string userId, string id, bool accept, string? submissionId, CancellationToken cancellation)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        var invitation = await db.MatchInvitations.SingleOrDefaultAsync(x => x.Id == id, cancellation) ?? throw new KeyNotFoundException();
        bool legacy = Legacy(invitation);
        await MemberTeamAsync(userId, invitation.ToTeamId, cancellation);
        string decision = accept ? "accepted" : "declined";
        if (invitation.Status == decision && (legacy || invitation.ResponderUserId == userId))
        {
            if (accept && invitation.ToSubmissionId != submissionId) throw new ArgumentException("该邀请已锁定其他AI版本。");
            return invitation;
        }
        RequirePending(invitation.Status, invitation.ExpiresUtc);
        if (accept)
        {
            if (!legacy && invitation.ToSubmissionId != null && invitation.ToSubmissionId != submissionId)
                throw new ArgumentException("原版本重赛不能改用其他版本；可拒绝后重新发起普通约战。");
            await AvailableTeamAsync(invitation.FromTeamId, cancellation);
            await ReadySubmissionAsync(invitation.FromSubmissionId, invitation.FromTeamId, cancellation);
            await ReadySubmissionAsync(submissionId ?? "", invitation.ToTeamId, cancellation);
            var match = await contests.CreateMatchAsync(invitation.FromSubmissionId, submissionId!, invitation.RequestedSeed, invitation.Id, "practice", cancellation);
            invitation.ToSubmissionId = submissionId;
            invitation.MatchId = match.Id;
        }
        invitation.Status = decision;
        if (!legacy) invitation.ResponderUserId = userId;
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return invitation;
    }

    private static bool Legacy(MatchInvitation item) =>
        item.SenderUserId == null && item.RecipientUserId == null && item.ResponderUserId == null;

    public async Task<MatchInvitation> CancelMatchAsync(string userId, string id, CancellationToken cancellation)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        var invitation = await db.MatchInvitations.SingleOrDefaultAsync(x => x.Id == id, cancellation) ?? throw new KeyNotFoundException();
        if (!Legacy(invitation) && invitation.SenderUserId != userId) throw new KeyNotFoundException();
        await MemberTeamAsync(userId, invitation.FromTeamId, cancellation);
        if (invitation.Status == "cancelled") return invitation;
        RequirePending(invitation.Status, invitation.ExpiresUtc);
        invitation.Status = "cancelled";
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return invitation;
    }

    public async Task<object> ScheduleAsync(bool judge, CancellationToken cancellation)
    {
        var matches = await db.Matches.AsNoTracking().Where(x => x.Kind == "official" && x.ScheduledUtc != null)
            .OrderBy(x => x.ScheduledUtc).ToListAsync(cancellation);
        var teams = await db.Teams.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, cancellation);
        return matches.Select(x => new { id = x.Id, eventName = x.EventName, roundName = x.RoundName, scheduledUtc = x.ScheduledUtc.HasValue ? Utc(x.ScheduledUtc.Value) : (DateTime?)null,
            status = x.Status, teamAId = x.TeamAId, teamAName = teams.GetValueOrDefault(x.TeamAId, ""), teamBId = x.TeamBId,
            teamBName = teams.GetValueOrDefault(x.TeamBId, ""), firstSubmissionId = x.TeamASubmissionId, secondSubmissionId = x.TeamBSubmissionId,
            seed = x.Seed, canManage = judge && x.Status == "queued" && x.Attempts == 0 }).ToArray();
    }

    public async Task<ContestMatch> SaveScheduleAsync(bool judge, string? id, string firstId, string secondId, DateTime scheduledUtc, string eventName, string roundName, int seed, CancellationToken cancellation, string? requestKey = null)
    {
        if (!judge) throw new UnauthorizedAccessException();
        eventName = (eventName ?? "").Trim(); roundName = (roundName ?? "").Trim();
        if (eventName.Length is < 1 or > 80 || roundName.Length is < 1 or > 80) throw new ArgumentException("赛事名称和轮次须为1—80字。");
        if (scheduledUtc.Kind == DateTimeKind.Unspecified) throw new ArgumentException("计划时间必须包含UTC或时区信息。");
        scheduledUtc = scheduledUtc.ToUniversalTime();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        if (id == null)
        {
            if (!Guid.TryParseExact(requestKey ?? Guid.NewGuid().ToString("N"), "N", out var requestId))
                throw new ArgumentException("正式赛程请求编号无效，请刷新页面后重试。");
            requestKey = requestId.ToString("N");
            var existing = await db.Matches.SingleOrDefaultAsync(x => x.RequestKey == requestKey, cancellation);
            if (existing != null)
            {
                if (existing.Kind != "official" || existing.TeamASubmissionId != firstId || existing.TeamBSubmissionId != secondId ||
                    existing.Seed != seed || existing.ScheduledUtc != scheduledUtc || existing.EventName != eventName || existing.RoundName != roundName)
                    throw new ArgumentException("该请求编号已用于其他赛程，请刷新页面后重试。");
                return existing;
            }
        }
        if (scheduledUtc <= DateTime.UtcNow) throw new ArgumentException("请选择未来的UTC计划时间。");
        ContestMatch match;
        if (id == null)
            match = await contests.CreateMatchAsync(firstId, secondId, seed, requestKey!, cancellation);
        else
        {
            match = await db.Matches.SingleOrDefaultAsync(x => x.Id == id, cancellation) ?? throw new KeyNotFoundException();
            if (match.Kind != "official" || match.ScheduledUtc == null || match.Status != "queued" || match.Attempts != 0)
                throw new ArgumentException("只能修改尚未执行的正式赛程。");
            if (match.TeamASubmissionId != firstId || match.TeamBSubmissionId != secondId || match.Seed != seed)
                throw new ArgumentException("正式赛已锁定双方AI版本与种子，需要更换时请取消后新建赛程。");
        }
        match.Kind = "official"; match.ScheduledUtc = scheduledUtc; match.EventName = eventName; match.RoundName = roundName;
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return match;
    }

    public async Task<ContestMatch> CancelScheduleAsync(bool judge, string id, CancellationToken cancellation)
    {
        if (!judge) throw new UnauthorizedAccessException();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        var match = await db.Matches.SingleOrDefaultAsync(x => x.Id == id, cancellation) ?? throw new KeyNotFoundException();
        if (match.Kind != "official" || match.ScheduledUtc == null) throw new ArgumentException("该比赛不属于正式赛程。");
        if (match.Status == "cancelled") return match;
        if (match.Status != "queued" || match.Attempts != 0) throw new ArgumentException("只能取消尚未执行的正式赛程。");
        match.Status = "cancelled";
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return match;
    }

    private async Task<ContestUser> UserAsync(string id, CancellationToken cancellation) =>
        await db.Users.SingleOrDefaultAsync(x => x.Id == id, cancellation) ?? throw new UnauthorizedAccessException();

    private async Task<Team> AvailableTeamAsync(string id, CancellationToken cancellation) =>
        await db.Teams.SingleOrDefaultAsync(x => x.Id == id && x.Id != OfficialAiOperations.TeamId && !x.Disqualified, cancellation) ?? throw new ArgumentException("队伍不存在或已取消资格。");

    private async Task<Team> MemberTeamAsync(string userId, string? teamId, CancellationToken cancellation)
    {
        var account = await UserAsync(userId, cancellation);
        if (account.TeamId == null || (teamId != null && teamId != account.TeamId)) throw new UnauthorizedAccessException();
        return await AvailableTeamAsync(account.TeamId, cancellation);
    }

    private async Task<Team> ManageTeamAsync(string userId, bool judge, string? teamId, CancellationToken cancellation)
    {
        var account = await UserAsync(userId, cancellation);
        if (!judge && !string.IsNullOrEmpty(teamId) && teamId != account.TeamId) throw new UnauthorizedAccessException();
        string? selected = judge && !string.IsNullOrEmpty(teamId) ? teamId : account.TeamId;
        var team = await AvailableTeamAsync(selected ?? "", cancellation);
        if (!judge && team.CaptainUserId != userId) throw new UnauthorizedAccessException();
        return team;
    }

    private async Task CanJoinAsync(ContestUser user, string teamId, CancellationToken cancellation)
    {
        if (await db.UserRoles.AnyAsync(x => x.UserId == user.Id && db.Roles.Any(role => role.Id == x.RoleId && role.Name == "Judge"), cancellation))
            throw new ArgumentException("裁判账号不能加入队伍。");
        if (await db.Teams.AnyAsync(x => x.CaptainUserId == user.Id && x.Id != teamId, cancellation))
            throw new ArgumentException("其他队伍的队长须先转让队长身份，才能接受入队邀请。");
        if (await db.Teams.AnyAsync(x => x.Id == user.TeamId && x.Disqualified, cancellation))
            throw new ArgumentException("已取消资格队伍的成员请先联系裁判处理。");
    }

    private async Task<Submission> ReadySubmissionAsync(string id, string? teamId, CancellationToken cancellation) =>
        await db.Submissions.SingleOrDefaultAsync(x => x.Id == id && x.Status == "ready" && x.ArchivedUtc == null && (teamId == null || x.TeamId == teamId), cancellation)
            ?? throw new ArgumentException("请选择对应队伍已编译的AI版本。");

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
    private static bool Pending(string status, DateTime expiresUtc) => status == "pending" && expiresUtc > DateTime.UtcNow;
    private static string Status(string status, DateTime expiresUtc) => status == "pending" && !Pending(status, expiresUtc) ? "expired" : status;
    private static void RequirePending(string status, DateTime expiresUtc)
    {
        if (!Pending(status, expiresUtc)) throw new ArgumentException("邀请已处理或已过期。");
    }
}
