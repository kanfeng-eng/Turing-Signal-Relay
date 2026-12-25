#nullable enable
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed class FinalsAuditItem
{
    public string Action { get; set; } = "";
    public string SubmissionId { get; set; } = "";
    public string Label { get; set; } = "";
    public string ActorUsername { get; set; } = "";
    public DateTime AtUtc { get; set; }
    public string Detail { get; set; } = "";
}

public sealed class FinalsHotfixAttempt
{
    public string SubmissionId { get; set; } = "";
    public string Label { get; set; } = "";
    public string SourceHash { get; set; } = "";
    public string Note { get; set; } = "";
    public string UploadedBy { get; set; } = "";
    public DateTime UploadedUtc { get; set; }
    public bool ReceivedWithinWindow { get; set; } = true;
    public bool JudgeProxy { get; set; }
    public string? SmokeMatchId { get; set; }
    public DateTime? SmokeRequestedUtc { get; set; }
}

public sealed class TeamFinalsState
{
    public string? InitialSubmissionId { get; set; }
    public string? InitialLockedBy { get; set; }
    public DateTime? InitialLockedUtc { get; set; }
    public bool InitialOverrideOpen { get; set; }
    public string? BaselineSubmissionId { get; set; }
    public bool HotfixEligible { get; set; }
    public bool RevertToBaseline { get; set; }
    public List<FinalsHotfixAttempt> HotfixAttempts { get; set; } = [];
    public List<FinalsAuditItem> History { get; set; } = [];
}

public sealed class FinalsPortalStore
{
    // Default official 2026 Turing Cup Top-8 finalists ordered by preliminary FIDE rank (#1..#8).
    public List<string> FinalistTeamNames { get; set; } =
    [
        "混分暴力炸",
        "idea",
        "非遗手搓代码传承人",
        "苦练22反挑",
        "我们叫啥队",
        "低空摸鱼",
        "借过一下",
        "sofree"
    ];

    public List<string> ExtraFinalistTeamIds { get; set; } = [];
    // Internal test team names or usernames granted full /finals access for live testing,
    // strictly excluded from official 8-team public lists and official CSV/JSON roster exports.
    public List<string> TestTeamOrUserNames { get; set; } = ["lyric"];

    // Default initial deadline: 2026-12-27 19:00 Beijing Time (UTC+8) = 2026-12-27T11:00:00Z.
    public DateTime? InitialDeadlineUtc { get; set; } = new DateTime(2026, 12, 27, 11, 0, 0, DateTimeKind.Utc);
    public bool InitialFrozen { get; set; }
    public DateTime? InitialFrozenAtUtc { get; set; }
    public bool CaptainOnly { get; set; } = false;
    public string AnnouncementNote { get; set; } = "";

    // Phase 2: Final-4 Halftime Hotfix window (25m + 60s in-flight compile/smoke grace).
    public bool HotfixOpen { get; set; }
    public bool HotfixSealed { get; set; }
    public DateTime? HotfixStartUtc { get; set; }
    public DateTime? HotfixEndUtc { get; set; }
    public int HotfixDurationMinutes { get; set; } = 25;
    public int HotfixGraceSeconds { get; set; } = 60;
    public string? SmokeOpponentSubmissionId { get; set; }

    // Round 1..10 public replay pack metadata for Final-4 halftime hotfix.
    public string? ReplayPackFileName { get; set; }
    public string? ReplayPackSha256 { get; set; }
    public long ReplayPackBytes { get; set; }
    public DateTime? ReplayPackBoundUtc { get; set; }
    public string ReplayPackNote { get; set; } = "上半场第 1–10 轮全部已完赛对局完整公开回放（上帝视角，不含源码与 stderr 日志）";

    public Dictionary<string, TeamFinalsState> Teams { get; set; } = new(StringComparer.Ordinal);
}

public sealed record FinalsPortalConfigRequest(
    DateTime? InitialDeadlineUtc,
    bool InitialFrozen,
    bool CaptainOnly,
    string? AnnouncementNote,
    int? HotfixDurationMinutes,
    int? HotfixGraceSeconds,
    string? SmokeOpponentSubmissionId,
    List<string>? ExtraFinalistTeamIds);

public sealed record FinalsTeamManageRequest(
    bool? InitialOverrideOpen,
    bool? HotfixEligible,
    string? InitialSubmissionId,
    bool ClearInitialSelection,
    bool? RevertToBaseline);

public sealed record FinalsHotfixControlRequest(
    string Action, // "open" | "extend" | "seal" | "reset"
    int? DurationMinutes,
    int? ExtraMinutes,
    List<string>? FinalFourTeamIds);

public sealed record FinalsPortalServiceSmokeInfo(
    string Status, // "pending_compile" | "queued" | "running" | "passed" | "failed" | "skipped_no_baseline"
    string Summary,
    string? MatchId,
    double? SelfScore,
    double? BaselineScore);

public sealed class FinalsPortalService(ContestPaths paths)
{
    public const string SmokeEventName = "finals-hotfix-smoke";
    private const int MaxHistoryItems = 30;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] PreferredSmokeBaselines = ["NPC", "乐色", "人上人", "poem", "poeM", "poeT"];

    private readonly object syncLock = new();
    private string StoreDir => paths.File("finals-portal");
    private string StoreFile => Path.Combine(StoreDir, "state.json");
    public string ReplayDir => Path.Combine(StoreDir, "replays");

    public FinalsPortalStore GetSnapshot()
    {
        lock (syncLock) return LoadUnsafe();
    }

    public static bool IsInitialFrozen(FinalsPortalStore store, DateTime nowUtc) =>
        store.InitialFrozen || (store.InitialDeadlineUtc.HasValue && nowUtc >= NormalizeUtc(store.InitialDeadlineUtc.Value));

    public static DateTime? GetInitialCutoffUtc(FinalsPortalStore store, DateTime nowUtc)
    {
        DateTime? dl = store.InitialDeadlineUtc.HasValue ? NormalizeUtc(store.InitialDeadlineUtc.Value) : null;
        DateTime? fr = store.InitialFrozen && store.InitialFrozenAtUtc.HasValue ? NormalizeUtc(store.InitialFrozenAtUtc.Value) : null;
        if (dl.HasValue && nowUtc >= dl.Value && fr.HasValue) return dl.Value <= fr.Value ? dl : fr;
        if (dl.HasValue && nowUtc >= dl.Value) return dl;
        if (fr.HasValue) return fr;
        return null;
    }

    public static string ComputeHotfixPhase(FinalsPortalStore store, DateTime nowUtc)
    {
        if (store.HotfixSealed) return "sealed";
        if (!store.HotfixOpen || !store.HotfixEndUtc.HasValue) return "idle";
        var endUtc = NormalizeUtc(store.HotfixEndUtc.Value);
        if (nowUtc < endUtc) return "open";
        int grace = Math.Clamp(store.HotfixGraceSeconds, 0, 300);
        if (nowUtc < endUtc.AddSeconds(grace)) return "grace";
        return "sealed";
    }

    public bool IsProtectedSubmission(string teamId, string submissionId)
    {
        lock (syncLock)
        {
            var store = LoadUnsafe();
            if (!store.Teams.TryGetValue(teamId, out var rec)) return false;
            if (string.Equals(rec.InitialSubmissionId, submissionId, StringComparison.Ordinal)) return true;
            if (string.Equals(rec.BaselineSubmissionId, submissionId, StringComparison.Ordinal)) return true;
            return rec.HotfixAttempts.Any(a => string.Equals(a.SubmissionId, submissionId, StringComparison.Ordinal));
        }
    }

    public async Task<List<(Team Team, int Seed, string Pool, bool IsTest)>> ResolveFinalistTeamsAsync(
        ContestDb db, FinalsPortalStore store, CancellationToken ct)
    {
        var allTeams = await db.Teams.AsNoTracking()
            .Where(t => !t.Disqualified && t.Id != OfficialAiOperations.TeamId)
            .ToListAsync(ct);

        var byName = allTeams.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
        var byId = allTeams.ToDictionary(t => t.Id, StringComparer.Ordinal);
        var result = new List<(Team Team, int Seed, string Pool, bool IsTest)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        int seed = 1;
        foreach (string name in store.FinalistTeamNames)
        {
            if (byName.TryGetValue(name, out var t) && seen.Add(t.Id))
            {
                result.Add((t, seed, seed <= 4 ? "一档种子池" : "二档挑战池", false));
                seed++;
            }
        }
        foreach (string id in store.ExtraFinalistTeamIds)
        {
            if (byId.TryGetValue(id, out var t) && seen.Add(t.Id))
            {
                result.Add((t, seed, seed <= 4 ? "一档种子池" : "二档挑战池", false));
                seed++;
            }
        }

        // Resolve internal test accounts/teams (e.g. "lyric") by team name OR member username.
        var testNames = (store.TestTeamOrUserNames ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (testNames.Count > 0)
        {
            foreach (string tn in testNames)
            {
                if (byName.TryGetValue(tn, out var t) && seen.Add(t.Id))
                    result.Add((t, 0, "测试号", true));
            }
            var upperTestNames = testNames.Select(x => x.ToUpperInvariant()).ToList();
            var testUserTeamIds = await db.Users.AsNoTracking()
                .Where(u => u.TeamId != null && u.NormalizedUserName != null && upperTestNames.Contains(u.NormalizedUserName))
                .Select(u => u.TeamId!)
                .Distinct()
                .ToListAsync(ct);
            foreach (string tid in testUserTeamIds)
            {
                if (byId.TryGetValue(tid, out var t) && seen.Add(t.Id))
                    result.Add((t, 0, "测试号", true));
            }
        }
        return result;
    }

    public async Task<Submission?> ResolveSmokeBaselineAsync(ContestDb db, FinalsPortalStore store, CancellationToken ct)
    {
        var officialSubs = await db.Submissions.AsNoTracking()
            .Where(s => s.TeamId == OfficialAiOperations.TeamId && s.Status == "ready" && s.ArchivedUtc == null)
            .OrderByDescending(s => s.CreatedUtc).ThenByDescending(s => s.Id)
            .ToListAsync(ct);

        if (officialSubs.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(store.SmokeOpponentSubmissionId))
        {
            var explicitSub = officialSubs.FirstOrDefault(s => string.Equals(s.Id, store.SmokeOpponentSubmissionId, StringComparison.Ordinal));
            if (explicitSub != null) return explicitSub;
        }

        foreach (string preferred in PreferredSmokeBaselines)
        {
            var found = officialSubs.FirstOrDefault(s =>
                string.Equals(s.DisplayName, preferred, StringComparison.OrdinalIgnoreCase));
            if (found != null) return found;
        }
        return officialSubs[0];
    }

    public async Task<object> GetAccessAsync(ContestDb db, string userId, bool isJudge, CancellationToken ct)
    {
        var store = GetSnapshot();
        var nowUtc = DateTime.UtcNow;
        string hotfixPhase = ComputeHotfixPhase(store, nowUtc);
        bool initialFrozen = IsInitialFrozen(store, nowUtc);

        if (isJudge)
        {
            return new
            {
                isJudge = true,
                isFinalist = false,
                canAccess = true,
                hotfixEligible = false,
                hotfixPhase,
                initialFrozen
            };
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user?.TeamId is not { Length: > 0 } teamId)
        {
            return new { isJudge = false, isFinalist = false, canAccess = false, hotfixEligible = false, hotfixPhase, initialFrozen };
        }

        var finalists = await ResolveFinalistTeamsAsync(db, store, ct);
        var match = finalists.FirstOrDefault(f => string.Equals(f.Team.Id, teamId, StringComparison.Ordinal));
        bool isFinalist = match.Team != null;
        bool hotfixEligible = isFinalist && store.Teams.TryGetValue(teamId, out var rec) && rec.HotfixEligible;

        return new
        {
            isJudge = false,
            isFinalist,
            isTest = isFinalist && match.IsTest,
            canAccess = isFinalist,
            seed = isFinalist ? match.Seed : 0,
            pool = isFinalist ? match.Pool : "",
            hotfixEligible,
            hotfixPhase,
            initialFrozen
        };
    }

    public async Task<object> GetTeamWorkspaceAsync(ContestDb db, string userId, bool isJudge, CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;
        var store = GetSnapshot();
        bool initialFrozen = IsInitialFrozen(store, nowUtc);
        string hotfixPhase = ComputeHotfixPhase(store, nowUtc);
        var finalists = await ResolveFinalistTeamsAsync(db, store, ct);
        var smokeBaseline = await ResolveSmokeBaselineAsync(db, store, ct);

        if (isJudge)
        {
            return new
            {
                isJudge = true,
                isFinalist = false,
                serverNowUtc = nowUtc,
                initialDeadlineUtc = NormalizeUtcNullable(store.InitialDeadlineUtc),
                initialFrozen = store.InitialFrozen,
                initialEffectivelyFrozen = initialFrozen,
                captainOnly = store.CaptainOnly,
                announcementNote = store.AnnouncementNote,
                hotfixPhase,
                hotfixStartUtc = NormalizeUtcNullable(store.HotfixStartUtc),
                hotfixEndUtc = NormalizeUtcNullable(store.HotfixEndUtc),
                hotfixGraceSeconds = store.HotfixGraceSeconds,
                hotfixDurationMinutes = store.HotfixDurationMinutes,
                smokeBaselineLabel = smokeBaseline == null ? null : FormatLabel(smokeBaseline.DisplayName, smokeBaseline.Version, smokeBaseline.Id),
                replayPack = BuildReplayPackView(store, allowDownload: true),
                finalists = finalists.Where(f => !f.IsTest).Select(f => new { seed = f.Seed, pool = f.Pool, teamName = f.Team.Name }).ToArray()
            };
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user?.TeamId is not { Length: > 0 } teamId)
        {
            return new
            {
                isJudge = false,
                isFinalist = false,
                serverNowUtc = nowUtc,
                announcementNote = store.AnnouncementNote,
                finalists = finalists.Where(f => !f.IsTest).Select(f => new { seed = f.Seed, pool = f.Pool, teamName = f.Team.Name }).ToArray()
            };
        }

        var hit = finalists.FirstOrDefault(f => string.Equals(f.Team.Id, teamId, StringComparison.Ordinal));
        if (hit.Team == null)
        {
            return new
            {
                isJudge = false,
                isFinalist = false,
                serverNowUtc = nowUtc,
                announcementNote = store.AnnouncementNote,
                finalists = finalists.Where(f => !f.IsTest).Select(f => new { seed = f.Seed, pool = f.Pool, teamName = f.Team.Name }).ToArray()
            };
        }

        var team = hit.Team;
        bool isCaptain = string.IsNullOrEmpty(team.CaptainUserId) || string.Equals(team.CaptainUserId, userId, StringComparison.Ordinal);
        store.Teams.TryGetValue(team.Id, out var rec);
        rec ??= new TeamFinalsState();

        var allSubs = await db.Submissions.AsNoTracking()
            .Where(s => s.TeamId == team.Id && s.ArchivedUtc == null)
            .OrderByDescending(s => s.CreatedUtc).ThenByDescending(s => s.Id)
            .Take(80)
            .ToListAsync(ct);

        var smokeMatchIds = rec.HotfixAttempts
            .Where(a => !string.IsNullOrWhiteSpace(a.SmokeMatchId))
            .Select(a => a.SmokeMatchId!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var smokeMatches = smokeMatchIds.Count == 0
            ? new Dictionary<string, ContestMatch>(StringComparer.Ordinal)
            : await db.Matches.AsNoTracking()
                .Where(m => smokeMatchIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id, StringComparer.Ordinal, ct);

        var resolved = EvaluateTeamResolution(store, rec, allSubs, smokeMatches, smokeBaseline != null, nowUtc);

        string? initialBlockedReason = null;
        if (initialFrozen && !rec.InitialOverrideOpen)
            initialBlockedReason = store.InitialFrozen ? "裁判已手动封板，当前无法更改初始参赛版本。" : "已超过决赛初始版本截稿时间，当前已锁定。";
        else if (store.CaptainOnly && !isCaptain)
            initialBlockedReason = "当前设置为仅队长可修改初始参赛版本，请联系队长操作。";

        string? hotfixBlockedReason = null;
        if (!rec.HotfixEligible)
            hotfixBlockedReason = "仅晋级终极四强的队伍在中场热修窗口开放时可使用热修提交通道。";
        else if (hotfixPhase == "idle")
            hotfixBlockedReason = "四强中场 25 分钟战术热修窗口尚未开启，请等待第 10 轮结束后裁判开启。";
        else if (hotfixPhase == "grace")
            hotfixBlockedReason = "25 分钟热修上传时间已到，已停止接收新包，正在等待截止前已收到的在途编译与烟测完成。";
        else if (hotfixPhase == "sealed")
            hotfixBlockedReason = "四强中场热修二次封版已完成，下半场出战版本已锁定。";

        bool canDownloadReplay = rec.HotfixEligible && hotfixPhase is "open" or "grace" or "sealed";
        bool canToggleRevert = rec.HotfixEligible && hotfixPhase is "open" or "grace";

        return new
        {
            isJudge = false,
            isFinalist = true,
            isTest = hit.IsTest,
            serverNowUtc = nowUtc,
            teamId = team.Id,
            teamName = team.Name,
            seed = hit.Seed,
            pool = hit.Pool,
            isCaptain,
            captainOnly = store.CaptainOnly,
            announcementNote = store.AnnouncementNote,
            initialDeadlineUtc = NormalizeUtcNullable(store.InitialDeadlineUtc),
            initialFrozen = store.InitialFrozen,
            initialEffectivelyFrozen = initialFrozen,
            initialOverrideOpen = rec.InitialOverrideOpen,
            canEditInitial = initialBlockedReason == null,
            initialBlockedReason,
            hotfixEligible = rec.HotfixEligible,
            hotfixPhase,
            hotfixStartUtc = NormalizeUtcNullable(store.HotfixStartUtc),
            hotfixEndUtc = NormalizeUtcNullable(store.HotfixEndUtc),
            hotfixGraceSeconds = store.HotfixGraceSeconds,
            hotfixDurationMinutes = store.HotfixDurationMinutes,
            canSubmitHotfix = hotfixBlockedReason == null,
            hotfixBlockedReason,
            canToggleRevert,
            revertToBaseline = rec.RevertToBaseline,
            smokeBaselineLabel = smokeBaseline == null ? null : FormatLabel(smokeBaseline.DisplayName, smokeBaseline.Version, smokeBaseline.Id),
            replayPack = BuildReplayPackView(store, canDownloadReplay),
            initialSelection = resolved.InitialLockedView,
            initialFallback = resolved.InitialFallbackView,
            baseline = resolved.BaselineView,
            effective = resolved.EffectiveView,
            effectiveMode = resolved.EffectiveMode,
            effectiveExplain = resolved.EffectiveExplain,
            readyVersions = allSubs.Where(s => s.Status == "ready").Select(SubView).ToArray(),
            recentSubmissions = allSubs.Take(12).Select(SubView).ToArray(),
            hotfixAttempts = resolved.AttemptViews,
            history = rec.History.Take(12).Select(h => new
            {
                action = h.Action,
                submissionId = h.SubmissionId,
                label = h.Label,
                actorUsername = h.ActorUsername,
                atUtc = NormalizeUtc(h.AtUtc),
                detail = h.Detail
            }).ToArray(),
            finalists = finalists.Where(f => !f.IsTest).Select(f => new { seed = f.Seed, pool = f.Pool, teamName = f.Team.Name }).ToArray()
        };
    }

    public async Task LockInitialAsync(ContestDb db, string userId, string submissionId, CancellationToken ct)
    {
        submissionId = (submissionId ?? "").Trim();
        if (string.IsNullOrWhiteSpace(submissionId) || submissionId.Length > 128)
            throw new ArgumentException("请选择有效的已编译通过版本。");

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedAccessException();
        if (user.TeamId is not { Length: > 0 } teamId)
            throw new UnauthorizedAccessException();

        var storeSnap = GetSnapshot();
        var finalists = await ResolveFinalistTeamsAsync(db, storeSnap, ct);
        var hit = finalists.FirstOrDefault(f => string.Equals(f.Team.Id, teamId, StringComparison.Ordinal));
        if (hit.Team == null)
            throw new UnauthorizedAccessException("仅晋级总决赛的八强队伍可锁定决赛参赛版本。");

        var sub = await db.Submissions.AsNoTracking().SingleOrDefaultAsync(
            s => s.Id == submissionId && s.TeamId == teamId && s.Status == "ready" && s.ArchivedUtc == null, ct)
            ?? throw new ArgumentException("只能锁定本队已编译通过（ready）且未归档的版本。");

        var nowUtc = DateTime.UtcNow;
        lock (syncLock)
        {
            var store = LoadUnsafe();
            store.Teams.TryGetValue(teamId, out var rec);
            rec ??= new TeamFinalsState();

            if (IsInitialFrozen(store, nowUtc) && !rec.InitialOverrideOpen)
                throw new InvalidOperationException(store.InitialFrozen ? "裁判已手动封板，当前禁止修改初始版本。" : "已超过决赛初始版本截稿时间，无法再修改。");

            bool isCaptain = string.IsNullOrEmpty(hit.Team.CaptainUserId) || string.Equals(hit.Team.CaptainUserId, userId, StringComparison.Ordinal);
            if (store.CaptainOnly && !isCaptain)
                throw new InvalidOperationException("当前设置为仅队长可锁定初始参赛版本，请联系队长操作。");

            string label = FormatLabel(sub.DisplayName, sub.Version, sub.Id, sub.Note);
            rec.InitialSubmissionId = sub.Id;
            rec.InitialLockedBy = user.UserName ?? user.Id;
            rec.InitialLockedUtc = nowUtc;
            if (!store.HotfixOpen && !store.HotfixSealed)
                rec.BaselineSubmissionId = sub.Id;

            AddHistory(rec, "initial-lock", sub.Id, label, user.UserName ?? user.Id, nowUtc, "锁定决赛初始出战版本（基线 A）");
            store.Teams[teamId] = rec;
            SaveUnsafe(store);
        }
    }

    public async Task RecordHotfixAttemptAsync(
        ContestDb db, string teamId, Submission submission, string actorUsername, bool judgeProxy, CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;
        var storeSnap = GetSnapshot();
        var finalists = await ResolveFinalistTeamsAsync(db, storeSnap, ct);
        if (!finalists.Any(f => string.Equals(f.Team.Id, teamId, StringComparison.Ordinal)))
            throw new UnauthorizedAccessException("非决赛八强队伍。");

        lock (syncLock)
        {
            var store = LoadUnsafe();
            store.Teams.TryGetValue(teamId, out var rec);
            rec ??= new TeamFinalsState();

            if (!judgeProxy)
            {
                if (!rec.HotfixEligible)
                    throw new InvalidOperationException("本队当前未开通四强中场热修权限。");
                string phase = ComputeHotfixPhase(store, nowUtc);
                if (phase != "open")
                    throw new InvalidOperationException(phase == "grace"
                        ? "25 分钟热修上传窗口已截止，当前仅等待截止前在途提交完成编译与烟测。"
                        : "当前不在四强中场热修开放窗口内。");
            }

            string label = FormatLabel(submission.DisplayName, submission.Version, submission.Id, submission.Note);
            bool withinWindow = judgeProxy || (store.HotfixEndUtc.HasValue && nowUtc <= NormalizeUtc(store.HotfixEndUtc.Value));

            rec.HotfixAttempts.Insert(0, new FinalsHotfixAttempt
            {
                SubmissionId = submission.Id,
                Label = label,
                SourceHash = submission.SourceHash,
                Note = submission.Note,
                UploadedBy = actorUsername,
                UploadedUtc = nowUtc,
                ReceivedWithinWindow = withinWindow,
                JudgeProxy = judgeProxy
            });
            if (rec.HotfixAttempts.Count > 20)
                rec.HotfixAttempts.RemoveRange(20, rec.HotfixAttempts.Count - 20);

            rec.RevertToBaseline = false;
            AddHistory(rec, judgeProxy ? "judge-proxy-hotfix" : "hotfix-upload", submission.Id, label, actorUsername, nowUtc,
                judgeProxy ? "裁判离线应急代传热修版本" : "提交中场热修版本，等待编译与 30s 基线烟测");
            store.Teams[teamId] = rec;
            SaveUnsafe(store);
        }
    }

    public void CheckHotfixUploadEligibility(string teamId)
    {
        var nowUtc = DateTime.UtcNow;
        lock (syncLock)
        {
            var store = LoadUnsafe();
            if (!store.Teams.TryGetValue(teamId, out var rec) || !rec.HotfixEligible)
                throw new InvalidOperationException("本队当前未开通四强中场热修权限。");
            string phase = ComputeHotfixPhase(store, nowUtc);
            if (phase != "open")
                throw new InvalidOperationException(phase == "grace"
                    ? "25 分钟热修上传时间已到，已停止接收新提交，正在完成在途编译与烟测。"
                    : "当前不在四强中场热修开放窗口内。");

            var latest = rec.HotfixAttempts.FirstOrDefault();
            if (latest != null && (nowUtc - NormalizeUtc(latest.UploadedUtc)).TotalSeconds < 10)
                throw new InvalidOperationException("热修提交间隔至少 10 秒，请稍候再试。");
        }
    }

    public async Task SetRevertToBaselineAsync(ContestDb db, string userId, bool revert, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedAccessException();
        if (user.TeamId is not { Length: > 0 } teamId)
            throw new UnauthorizedAccessException();

        var nowUtc = DateTime.UtcNow;
        lock (syncLock)
        {
            var store = LoadUnsafe();
            if (!store.Teams.TryGetValue(teamId, out var rec) || !rec.HotfixEligible)
                throw new InvalidOperationException("仅四强队伍可操作中场热修回退开关。");
            string phase = ComputeHotfixPhase(store, nowUtc);
            if (phase is not ("open" or "grace"))
                throw new InvalidOperationException("热修已封版或尚未开启，无法切换版本。");

            rec.RevertToBaseline = revert;
            AddHistory(rec, revert ? "hotfix-revert-baseline" : "hotfix-resume", rec.BaselineSubmissionId ?? "",
                revert ? "退回上半场初始封版（基线 A）" : "恢复采用最新通过验证的热修版本",
                user.UserName ?? user.Id, nowUtc,
                revert ? "选手主动放弃热修，锁定沿用上半场基线 A" : "选手取消退回，重新启用最新已验证热修版");
            store.Teams[teamId] = rec;
            SaveUnsafe(store);
        }
    }

    public FinalsPortalStore UpdateConfig(FinalsPortalConfigRequest req)
    {
        lock (syncLock)
        {
            var store = LoadUnsafe();
            store.InitialDeadlineUtc = req.InitialDeadlineUtc.HasValue
                ? NormalizeUtc(req.InitialDeadlineUtc.Value)
                : null;
            if (req.InitialFrozen && !store.InitialFrozen)
                store.InitialFrozenAtUtc = DateTime.UtcNow;
            else if (!req.InitialFrozen)
                store.InitialFrozenAtUtc = null;
            store.InitialFrozen = req.InitialFrozen;
            store.CaptainOnly = req.CaptainOnly;
            store.AnnouncementNote = (req.AnnouncementNote ?? "").Trim();
            if (store.AnnouncementNote.Length > 360) store.AnnouncementNote = store.AnnouncementNote[..360];
            if (req.HotfixDurationMinutes.HasValue)
                store.HotfixDurationMinutes = Math.Clamp(req.HotfixDurationMinutes.Value, 5, 60);
            if (req.HotfixGraceSeconds.HasValue)
                store.HotfixGraceSeconds = Math.Clamp(req.HotfixGraceSeconds.Value, 0, 300);
            if (req.SmokeOpponentSubmissionId != null)
                store.SmokeOpponentSubmissionId = string.IsNullOrWhiteSpace(req.SmokeOpponentSubmissionId)
                    ? null
                    : req.SmokeOpponentSubmissionId.Trim();
            if (req.ExtraFinalistTeamIds != null)
            {
                store.ExtraFinalistTeamIds = req.ExtraFinalistTeamIds
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x.Trim())
                    .Distinct(StringComparer.Ordinal)
                    .Take(16)
                    .ToList();
            }
            SaveUnsafe(store);
            return store;
        }
    }

    public async Task JudgeUpdateTeamAsync(
        ContestDb db, string judgeUsername, string teamId, FinalsTeamManageRequest req, CancellationToken ct)
    {
        var team = await db.Teams.AsNoTracking().SingleOrDefaultAsync(t => t.Id == teamId && t.Id != OfficialAiOperations.TeamId, ct)
            ?? throw new ArgumentException("未找到该队伍。");

        Submission? sub = null;
        if (!string.IsNullOrWhiteSpace(req.InitialSubmissionId))
        {
            sub = await db.Submissions.AsNoTracking().SingleOrDefaultAsync(
                s => s.Id == req.InitialSubmissionId && s.TeamId == teamId && s.Status == "ready" && s.ArchivedUtc == null, ct)
                ?? throw new ArgumentException("所选版本不存在或不是该队 ready 未归档版本。");
        }

        var nowUtc = DateTime.UtcNow;
        lock (syncLock)
        {
            var store = LoadUnsafe();
            if (!store.Teams.TryGetValue(team.Id, out var rec))
            {
                rec = new TeamFinalsState();
                store.Teams[team.Id] = rec;
            }
            if (req.InitialOverrideOpen.HasValue)
                rec.InitialOverrideOpen = req.InitialOverrideOpen.Value;
            if (req.HotfixEligible.HasValue)
                rec.HotfixEligible = req.HotfixEligible.Value;
            if (req.RevertToBaseline.HasValue)
                rec.RevertToBaseline = req.RevertToBaseline.Value;

            if (req.ClearInitialSelection)
            {
                rec.InitialSubmissionId = null;
                rec.InitialLockedBy = $"裁判:{judgeUsername}";
                rec.InitialLockedUtc = nowUtc;
                AddHistory(rec, "judge-clear-initial", "", "(清除初始手动锁定)", $"裁判:{judgeUsername}", nowUtc, "裁判清除初始锁定");
            }
            else if (sub != null)
            {
                string label = FormatLabel(sub.DisplayName, sub.Version, sub.Id, sub.Note);
                rec.InitialSubmissionId = sub.Id;
                rec.InitialLockedBy = $"裁判:{judgeUsername}";
                rec.InitialLockedUtc = nowUtc;
                if (!store.HotfixOpen && !store.HotfixSealed)
                    rec.BaselineSubmissionId = sub.Id;
                AddHistory(rec, "judge-set-initial", sub.Id, label, $"裁判:{judgeUsername}", nowUtc, "裁判指定决赛初始参赛版本");
            }

            SaveUnsafe(store);
        }
    }

    public async Task ControlHotfixAsync(ContestDb db, string judgeUsername, FinalsHotfixControlRequest req, CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;
        string action = (req.Action ?? "").Trim().ToLowerInvariant();
        var storeSnap = GetSnapshot();
        var finalists = await ResolveFinalistTeamsAsync(db, storeSnap, ct);

        // Pre-fetch ready submissions so "open" can snapshot immutable Baseline A for every finalist.
        var finalistIds = finalists.Select(f => f.Team.Id).ToList();
        var readySubs = await db.Submissions.AsNoTracking()
            .Where(s => finalistIds.Contains(s.TeamId) && s.Status == "ready" && s.ArchivedUtc == null)
            .OrderByDescending(s => s.CreatedUtc).ThenByDescending(s => s.Id)
            .ToListAsync(ct);
        var readyByTeam = readySubs.GroupBy(s => s.TeamId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        lock (syncLock)
        {
            var store = LoadUnsafe();
            DateTime? cutoff = GetInitialCutoffUtc(store, nowUtc);

            if (req.FinalFourTeamIds != null)
            {
                var set = req.FinalFourTeamIds.ToHashSet(StringComparer.Ordinal);
                foreach (var f in finalists)
                {
                    if (!store.Teams.TryGetValue(f.Team.Id, out var rec))
                    {
                        rec = new TeamFinalsState();
                        store.Teams[f.Team.Id] = rec;
                    }
                    rec.HotfixEligible = set.Contains(f.Team.Id);
                }
            }

            switch (action)
            {
                case "open":
                {
                    int eligibleCount = finalists.Count(f => store.Teams.TryGetValue(f.Team.Id, out var r) && r.HotfixEligible);
                    if (eligibleCount == 0)
                        throw new ArgumentException("请先勾选至少 1 支晋级四强的队伍，再开启中场热修窗口。");

                    int mins = Math.Clamp(req.DurationMinutes ?? store.HotfixDurationMinutes, 5, 60);
                    store.HotfixDurationMinutes = mins;
                    store.InitialFrozen = true;
                    store.InitialFrozenAtUtc ??= nowUtc;
                    store.HotfixOpen = true;
                    store.HotfixSealed = false;
                    store.HotfixStartUtc = nowUtc;
                    store.HotfixEndUtc = nowUtc.AddMinutes(mins);

                    foreach (var f in finalists)
                    {
                        if (!store.Teams.TryGetValue(f.Team.Id, out var rec))
                        {
                            rec = new TeamFinalsState();
                            store.Teams[f.Team.Id] = rec;
                        }
                        if (string.IsNullOrWhiteSpace(rec.BaselineSubmissionId))
                        {
                            readyByTeam.TryGetValue(f.Team.Id, out var list);
                            list ??= [];
                            var locked = rec.InitialSubmissionId is { Length: > 0 } sid
                                ? list.FirstOrDefault(x => x.Id == sid)
                                : null;
                            var fallback = (!rec.InitialOverrideOpen && cutoff.HasValue)
                                ? list.FirstOrDefault(x => NormalizeUtc(x.CreatedUtc) <= cutoff.Value)
                                : list.FirstOrDefault();
                            rec.BaselineSubmissionId = (locked ?? fallback)?.Id;
                        }
                        if (rec.HotfixEligible)
                            AddHistory(rec, "hotfix-window-open", rec.BaselineSubmissionId ?? "", $"开启 {mins} 分钟热修窗口", $"裁判:{judgeUsername}", nowUtc, "已锁定基线 A 作为自动回滚保底");
                    }
                    break;
                }
                case "extend":
                {
                    if (!store.HotfixOpen || !store.HotfixEndUtc.HasValue)
                        throw new InvalidOperationException("当前未处于热修窗口开启状态，无法顺延。");
                    int extra = Math.Clamp(req.ExtraMinutes ?? 5, 1, 30);
                    var baseEnd = NormalizeUtc(store.HotfixEndUtc.Value);
                    store.HotfixEndUtc = (baseEnd < nowUtc ? nowUtc : baseEnd).AddMinutes(extra);
                    store.HotfixSealed = false;
                    break;
                }
                case "seal":
                {
                    store.HotfixOpen = false;
                    store.HotfixSealed = true;
                    store.HotfixEndUtc ??= nowUtc;
                    break;
                }
                case "reset":
                {
                    store.HotfixOpen = false;
                    store.HotfixSealed = false;
                    store.HotfixStartUtc = null;
                    store.HotfixEndUtc = null;
                    break;
                }
                default:
                    throw new ArgumentException("不支持的热修控制动作。");
            }

            SaveUnsafe(store);
        }
    }

    public async Task BindReplayPackAsync(string fileName, string? note, CancellationToken ct)
    {
        string safe = Path.GetFileName((fileName ?? "").Trim());
        if (string.IsNullOrWhiteSpace(safe) || safe.Contains("..", StringComparison.Ordinal))
            throw new ArgumentException("回放包文件名无效。");
        Directory.CreateDirectory(ReplayDir);
        string full = Path.Combine(ReplayDir, safe);
        if (!File.Exists(full))
            throw new ArgumentException($"未在服务器回放目录找到文件：{safe}");

        await using var stream = File.OpenRead(full);
        string sha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
        long bytes = new FileInfo(full).Length;

        lock (syncLock)
        {
            var store = LoadUnsafe();
            store.ReplayPackFileName = safe;
            store.ReplayPackSha256 = sha256;
            store.ReplayPackBytes = bytes;
            store.ReplayPackBoundUtc = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(note))
                store.ReplayPackNote = note.Trim().Length > 200 ? note.Trim()[..200] : note.Trim();
            SaveUnsafe(store);
        }
    }

    public async Task SaveUploadedReplayPackAsync(string rawFileName, Stream input, string? note, CancellationToken ct)
    {
        string safe = Path.GetFileName((rawFileName ?? "r10-replays.zip").Trim());
        if (string.IsNullOrWhiteSpace(safe) || (!safe.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !safe.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("仅支持上传 .zip 或 .tar.gz 格式回放包。");
        Directory.CreateDirectory(ReplayDir);
        string dest = Path.Combine(ReplayDir, safe);
        string tmp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await input.CopyToAsync(fs, ct);
            }
            File.Move(tmp, dest, true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
        await BindReplayPackAsync(safe, note, ct);
    }

    public (string FullPath, string FileName, string ExpectedSha256)? GetReplayPackFile(FinalsPortalStore store)
    {
        if (string.IsNullOrWhiteSpace(store.ReplayPackFileName) || string.IsNullOrWhiteSpace(store.ReplayPackSha256))
            return null;
        string safe = Path.GetFileName(store.ReplayPackFileName);
        string full = Path.Combine(ReplayDir, safe);
        if (!File.Exists(full)) return null;
        return (full, safe, store.ReplayPackSha256);
    }

    public void AttachSmokeMatch(string teamId, string submissionId, string matchId)
    {
        lock (syncLock)
        {
            var store = LoadUnsafe();
            if (!store.Teams.TryGetValue(teamId, out var rec)) return;
            var attempt = rec.HotfixAttempts.FirstOrDefault(a => string.Equals(a.SubmissionId, submissionId, StringComparison.Ordinal));
            if (attempt == null || !string.IsNullOrWhiteSpace(attempt.SmokeMatchId)) return;
            attempt.SmokeMatchId = matchId;
            attempt.SmokeRequestedUtc = DateTime.UtcNow;
            SaveUnsafe(store);
        }
    }

    public async Task<object> GetJudgeOverviewAsync(ContestDb db, CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;
        var store = GetSnapshot();
        bool initialFrozen = IsInitialFrozen(store, nowUtc);
        string hotfixPhase = ComputeHotfixPhase(store, nowUtc);
        var finalists = await ResolveFinalistTeamsAsync(db, store, ct);
        var smokeBaseline = await ResolveSmokeBaselineAsync(db, store, ct);

        var officialSubs = await db.Submissions.AsNoTracking()
            .Where(s => s.TeamId == OfficialAiOperations.TeamId && s.Status == "ready" && s.ArchivedUtc == null)
            .OrderByDescending(s => s.CreatedUtc).ThenByDescending(s => s.Id)
            .Take(20)
            .ToListAsync(ct);

        var allTeams = await db.Teams.AsNoTracking()
            .Where(t => !t.Disqualified && t.Id != OfficialAiOperations.TeamId)
            .OrderBy(t => t.Name)
            .Select(t => new { id = t.Id, name = t.Name })
            .ToListAsync(ct);

        var finalistIds = finalists.Select(f => f.Team.Id).ToList();
        var subs = await db.Submissions.AsNoTracking()
            .Where(s => finalistIds.Contains(s.TeamId) && s.ArchivedUtc == null)
            .OrderByDescending(s => s.CreatedUtc).ThenByDescending(s => s.Id)
            .ToListAsync(ct);
        var subsByTeam = subs.GroupBy(s => s.TeamId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var smokeIds = store.Teams.Values
            .SelectMany(t => t.HotfixAttempts)
            .Where(a => !string.IsNullOrWhiteSpace(a.SmokeMatchId))
            .Select(a => a.SmokeMatchId!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var smokeMatches = smokeIds.Count == 0
            ? new Dictionary<string, ContestMatch>(StringComparer.Ordinal)
            : await db.Matches.AsNoTracking()
                .Where(m => smokeIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id, StringComparer.Ordinal, ct);

        var teamRows = new List<object>(finalists.Count);
        int officialTotal = 0, initialLockedCount = 0, initialReadyCount = 0, hotfixEligibleCount = 0, hotfixUpgradedCount = 0;

        foreach (var (team, seed, pool, isTest) in finalists)
        {
            store.Teams.TryGetValue(team.Id, out var rec);
            rec ??= new TeamFinalsState();
            subsByTeam.TryGetValue(team.Id, out var list);
            list ??= [];

            var resolved = EvaluateTeamResolution(store, rec, list, smokeMatches, smokeBaseline != null, nowUtc);
            if (!isTest)
            {
                officialTotal++;
                if (resolved.InitialLockedSub != null) initialLockedCount++;
                if (resolved.BaselineSub != null) initialReadyCount++;
                if (rec.HotfixEligible) hotfixEligibleCount++;
                if (rec.HotfixEligible && resolved.EffectiveMode == "hotfix_verified") hotfixUpgradedCount++;
            }

            teamRows.Add(new
            {
                teamId = team.Id,
                teamName = team.Name,
                seed,
                pool,
                isTest,
                initialOverrideOpen = rec.InitialOverrideOpen,
                hotfixEligible = rec.HotfixEligible,
                revertToBaseline = rec.RevertToBaseline,
                initialStatus = resolved.InitialLockedSub != null ? "locked" : resolved.InitialFallbackSub != null ? "fallback" : "missing",
                initialLocked = resolved.InitialLockedView,
                initialLockedBy = rec.InitialLockedBy,
                initialLockedUtc = NormalizeUtcNullable(rec.InitialLockedUtc),
                baseline = resolved.BaselineView,
                effective = resolved.EffectiveView,
                effectiveMode = resolved.EffectiveMode,
                effectiveExplain = resolved.EffectiveExplain,
                readyCount = list.Count(s => s.Status == "ready"),
                readyVersions = list.Where(s => s.Status == "ready").Take(25).Select(SubView).ToArray(),
                hotfixAttempts = resolved.AttemptViews
            });
        }

        Directory.CreateDirectory(ReplayDir);
        var availableReplayFiles = Directory.EnumerateFiles(ReplayDir)
            .Select(f => new FileInfo(f))
            .Where(fi => !fi.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(fi => fi.LastWriteTimeUtc)
            .Select(fi => new { fileName = fi.Name, bytes = fi.Length, updatedUtc = fi.LastWriteTimeUtc })
            .ToArray();

        return new
        {
            serverNowUtc = nowUtc,
            initialDeadlineUtc = NormalizeUtcNullable(store.InitialDeadlineUtc),
            initialFrozen = store.InitialFrozen,
            initialEffectivelyFrozen = initialFrozen,
            captainOnly = store.CaptainOnly,
            announcementNote = store.AnnouncementNote,
            hotfixPhase,
            hotfixOpen = store.HotfixOpen,
            hotfixSealed = store.HotfixSealed,
            hotfixStartUtc = NormalizeUtcNullable(store.HotfixStartUtc),
            hotfixEndUtc = NormalizeUtcNullable(store.HotfixEndUtc),
            hotfixDurationMinutes = store.HotfixDurationMinutes,
            hotfixGraceSeconds = store.HotfixGraceSeconds,
            smokeOpponentSubmissionId = store.SmokeOpponentSubmissionId ?? "",
            smokeBaselineLabel = smokeBaseline == null ? "（无官方基线 AI，编译通过即视为就绪）" : FormatLabel(smokeBaseline.DisplayName, smokeBaseline.Version, smokeBaseline.Id),
            officialBaselines = officialSubs.Select(s => new { id = s.Id, label = FormatLabel(s.DisplayName, s.Version, s.Id) }).ToArray(),
            replayPack = BuildReplayPackView(store, allowDownload: true),
            availableReplayFiles,
            extraFinalistTeamIds = store.ExtraFinalistTeamIds,
            allTeams,
            summary = new
            {
                totalFinalists = officialTotal,
                initialLockedCount,
                initialReadyCount,
                hotfixEligibleCount,
                hotfixUpgradedCount
            },
            teams = teamRows
        };
    }

    public async Task<(string Csv, object JsonPayload)> BuildExportsAsync(ContestDb db, CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;
        var store = GetSnapshot();
        var finalists = await ResolveFinalistTeamsAsync(db, store, ct);
        var smokeBaseline = await ResolveSmokeBaselineAsync(db, store, ct);
        var finalistIds = finalists.Select(f => f.Team.Id).ToList();

        var subs = await db.Submissions.AsNoTracking()
            .Where(s => finalistIds.Contains(s.TeamId) && s.ArchivedUtc == null)
            .OrderByDescending(s => s.CreatedUtc).ThenByDescending(s => s.Id)
            .ToListAsync(ct);
        var subsByTeam = subs.GroupBy(s => s.TeamId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var smokeIds = store.Teams.Values
            .SelectMany(t => t.HotfixAttempts)
            .Where(a => !string.IsNullOrWhiteSpace(a.SmokeMatchId))
            .Select(a => a.SmokeMatchId!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var smokeMatches = smokeIds.Count == 0
            ? new Dictionary<string, ContestMatch>(StringComparer.Ordinal)
            : await db.Matches.AsNoTracking()
                .Where(m => smokeIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id, StringComparer.Ordinal, ct);

        var sb = new StringBuilder();
        sb.AppendLine("Seed,Pool,TeamId,TeamName,HotfixEligible,BaselineSubmissionId,BaselineLabel,BaselineSourceHash,EffectiveMode,EffectiveSubmissionId,EffectiveLabel,EffectiveSourceHash,EffectiveBinaryHash");
        var entries = new List<object>();

        foreach (var (team, seed, pool, isTest) in finalists)
        {
            if (isTest) continue;
            store.Teams.TryGetValue(team.Id, out var rec);
            rec ??= new TeamFinalsState();
            subsByTeam.TryGetValue(team.Id, out var list);
            list ??= [];
            var res = EvaluateTeamResolution(store, rec, list, smokeMatches, smokeBaseline != null, nowUtc);

            string baseId = res.BaselineSub?.Id ?? "";
            string baseLabel = res.BaselineSub == null ? "" : FormatLabel(res.BaselineSub.DisplayName, res.BaselineSub.Version, res.BaselineSub.Id);
            string baseHash = res.BaselineSub?.SourceHash ?? "";
            string effId = res.EffectiveSub?.Id ?? "";
            string effLabel = res.EffectiveSub == null ? "" : FormatLabel(res.EffectiveSub.DisplayName, res.EffectiveSub.Version, res.EffectiveSub.Id);
            string effHash = res.EffectiveSub?.SourceHash ?? "";
            string effBin = res.EffectiveSub?.BinaryHash ?? "";

            sb.AppendLine(string.Join(",",
                seed.ToString(CultureInfo.InvariantCulture),
                CsvCell(pool),
                CsvCell(team.Id),
                CsvCell(team.Name),
                rec.HotfixEligible ? "true" : "false",
                CsvCell(baseId),
                CsvCell(baseLabel),
                CsvCell(baseHash),
                CsvCell(res.EffectiveMode),
                CsvCell(effId),
                CsvCell(effLabel),
                CsvCell(effHash),
                CsvCell(effBin)));

            entries.Add(new
            {
                seed,
                pool,
                teamId = team.Id,
                teamName = team.Name,
                hotfixEligible = rec.HotfixEligible,
                baselineSubmissionId = baseId,
                baselineLabel = baseLabel,
                baselineSourceHash = baseHash,
                effectiveMode = res.EffectiveMode,
                effectiveSubmissionId = effId,
                effectiveLabel = effLabel,
                effectiveSourceHash = effHash,
                effectiveBinaryHash = effBin
            });
        }

        var json = new
        {
            exportedUtc = nowUtc,
            initialDeadlineUtc = NormalizeUtcNullable(store.InitialDeadlineUtc),
            initialEffectivelyFrozen = IsInitialFrozen(store, nowUtc),
            hotfixPhase = ComputeHotfixPhase(store, nowUtc),
            replayPackSha256 = store.ReplayPackSha256,
            entries
        };
        return (sb.ToString(), json);
    }

    private sealed record ResolvedTeamFinals(
        Submission? InitialLockedSub,
        Submission? InitialFallbackSub,
        Submission? BaselineSub,
        Submission? EffectiveSub,
        string EffectiveMode,
        string EffectiveExplain,
        object? InitialLockedView,
        object? InitialFallbackView,
        object? BaselineView,
        object? EffectiveView,
        object[] AttemptViews);

    private ResolvedTeamFinals EvaluateTeamResolution(
        FinalsPortalStore store,
        TeamFinalsState rec,
        List<Submission> allSubs,
        Dictionary<string, ContestMatch> smokeMatches,
        bool hasSmokeBaseline,
        DateTime nowUtc)
    {
        var subMap = allSubs.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var readySubs = allSubs.Where(s => s.Status == "ready").ToList();
        DateTime? cutoff = GetInitialCutoffUtc(store, nowUtc);

        Submission? initialLocked = rec.InitialSubmissionId is { Length: > 0 } lockedId && subMap.TryGetValue(lockedId, out var ls) && ls.Status == "ready"
            ? ls
            : null;
        Submission? initialFallback = (!rec.InitialOverrideOpen && cutoff.HasValue)
            ? readySubs.FirstOrDefault(s => NormalizeUtc(s.CreatedUtc) <= cutoff.Value)
            : readySubs.FirstOrDefault();

        Submission? baseline = rec.BaselineSubmissionId is { Length: > 0 } baseId && subMap.TryGetValue(baseId, out var bs) && bs.Status == "ready"
            ? bs
            : (initialLocked ?? initialFallback);

        var attemptViews = new List<object>(rec.HotfixAttempts.Count);
        Submission? latestVerifiedHotfix = null;

        foreach (var attempt in rec.HotfixAttempts)
        {
            subMap.TryGetValue(attempt.SubmissionId, out var sub);
            string compileStatus = sub?.Status ?? "missing";
            var smoke = EvaluateSmoke(attempt, sub, smokeMatches, hasSmokeBaseline);
            bool verified = (attempt.ReceivedWithinWindow || attempt.JudgeProxy)
                && compileStatus == "ready"
                && smoke.Status is "passed" or "skipped_no_baseline";

            if (verified && latestVerifiedHotfix == null && sub != null)
                latestVerifiedHotfix = sub;

            attemptViews.Add(new
            {
                submissionId = attempt.SubmissionId,
                label = sub != null ? FormatLabel(sub.DisplayName, sub.Version, sub.Id, sub.Note) : attempt.Label,
                sourceHash = sub?.SourceHash ?? attempt.SourceHash,
                note = sub?.Note ?? attempt.Note,
                uploadedBy = attempt.UploadedBy,
                uploadedUtc = NormalizeUtc(attempt.UploadedUtc),
                receivedWithinWindow = attempt.ReceivedWithinWindow,
                judgeProxy = attempt.JudgeProxy,
                compileStatus,
                compileDiagnostic = sub?.Diagnostic ?? "",
                smokeStatus = smoke.Status,
                smokeSummary = smoke.Summary,
                smokeMatchId = smoke.MatchId,
                smokeSelfScore = smoke.SelfScore,
                smokeBaselineScore = smoke.BaselineScore,
                verified
            });
        }

        Submission? effective;
        string effectiveMode;
        string effectiveExplain;

        if (!rec.HotfixEligible)
        {
            effective = baseline;
            effectiveMode = baseline != null ? "initial_baseline" : "missing";
            effectiveExplain = initialLocked != null
                ? "已采用本队手动锁定的决赛初始出战版本（基线 A）。"
                : baseline != null
                    ? "尚未手动锁定，若截稿前未手动指定将自动采用最新已编译通过版本作为基线 A。"
                    : "尚无已编译通过（ready）的版本，请尽快上传并确认编译通过。";
        }
        else if (rec.RevertToBaseline)
        {
            effective = baseline;
            effectiveMode = "reverted_to_baseline";
            effectiveExplain = "已手动选择放弃热修，锁定沿用上半场初始封版（基线 A）出战下半场。";
        }
        else if (latestVerifiedHotfix != null)
        {
            effective = latestVerifiedHotfix;
            effectiveMode = "hotfix_verified";
            effectiveExplain = "已通过编译与官方基线烟测，当前将使用最新验证通过的热修版本出战下半场（若后续新提交失败，自动保底锁定此版）。";
        }
        else
        {
            effective = baseline;
            effectiveMode = baseline != null ? "baseline_fallback" : "missing";
            effectiveExplain = rec.HotfixAttempts.Count > 0
                ? "最新热修提交尚在编译/烟测中或未通过验证，自动回滚安全气囊当前保底锁定上半场初始封版（基线 A），绝不判负。"
                : "尚未提交热修新版，当前保底锁定上半场初始封版（基线 A）出战下半场。";
        }

        return new ResolvedTeamFinals(
            initialLocked,
            initialFallback,
            baseline,
            effective,
            effectiveMode,
            effectiveExplain,
            initialLocked == null ? null : SubView(initialLocked),
            initialFallback == null ? null : SubView(initialFallback),
            baseline == null ? null : SubView(baseline),
            effective == null ? null : SubView(effective),
            attemptViews.ToArray());
    }

    private FinalsPortalServiceSmokeInfo EvaluateSmoke(
        FinalsHotfixAttempt attempt,
        Submission? sub,
        Dictionary<string, ContestMatch> smokeMatches,
        bool hasSmokeBaseline)
    {
        if (sub == null)
            return new("failed", "未找到该提交记录", attempt.SmokeMatchId, null, null);
        if (sub.Status is "queued" or "compiling")
            return new("pending_compile", "等待 Linux GCC 13.3.0 编译完成", attempt.SmokeMatchId, null, null);
        if (sub.Status != "ready")
            return new("failed", "编译失败，未进入烟测（自动回滚安全气囊保底）", attempt.SmokeMatchId, null, null);
        if (!hasSmokeBaseline)
            return new("skipped_no_baseline", "编译通过（本地环境无官方基线 AI，直接视为就绪）", null, null, null);
        if (string.IsNullOrWhiteSpace(attempt.SmokeMatchId) || !smokeMatches.TryGetValue(attempt.SmokeMatchId, out var match))
            return new("queued", "编译已通过，正在自动排入 30s 官方基线烟测…", attempt.SmokeMatchId, null, null);

        if (match.Status == "queued")
            return new("queued", "30s 官方基线烟测排队中…", match.Id, null, null);
        if (match.Status == "running")
            return new("running", "正在运行 30s 官方基线烟测（核验零崩溃/零超时）…", match.Id, null, null);
        if (match.Status != "completed")
            return new("failed", $"烟测异常结束（{match.Status}）：{match.Diagnostic}", match.Id, null, null);

        try
        {
            string resultPath = paths.File(match.ResultDirectory, "series.result.json");
            if (!File.Exists(resultPath))
                return new("failed", "烟测结果文件缺失", match.Id, null, null);
            var raw = ContestJson.Read<TuringSignalRelay.RelaySeriesResult>(resultPath);
            bool selfFault = raw.games != null && raw.games.Any(g =>
                g.forfeit && (g.faultSide == 2 ||
                    (g.faultSide is 0 or 1 && g.teamBySide is { Length: 2 } && g.teamBySide[g.faultSide] == 0)));
            double? selfScore = raw.totalScoreHalfPoints is { Length: 2 } ? raw.totalScoreHalfPoints[0] / 2.0 : null;
            double? baseScore = raw.totalScoreHalfPoints is { Length: 2 } ? raw.totalScoreHalfPoints[1] / 2.0 : null;
            if (selfFault)
                return new("failed", "烟测触发崩溃、初始化失败或 3 次单帧超时（未通过，自动保底旧版）", match.Id, selfScore, baseScore);
            return new("passed", $"烟测通过（零崩溃 · 零超时 · 两局总分 {selfScore:0.#} : {baseScore:0.#}）", match.Id, selfScore, baseScore);
        }
        catch
        {
            return new("failed", "烟测结果解析异常", match.Id, null, null);
        }
    }

    private static object? BuildReplayPackView(FinalsPortalStore store, bool allowDownload)
    {
        if (string.IsNullOrWhiteSpace(store.ReplayPackFileName) || string.IsNullOrWhiteSpace(store.ReplayPackSha256))
            return null;
        return new
        {
            fileName = store.ReplayPackFileName,
            sha256 = store.ReplayPackSha256,
            bytes = store.ReplayPackBytes,
            boundUtc = NormalizeUtcNullable(store.ReplayPackBoundUtc),
            note = store.ReplayPackNote,
            canDownload = allowDownload
        };
    }

    private static object SubView(Submission s) => new
    {
        id = s.Id,
        displayName = s.DisplayName,
        version = s.Version,
        label = FormatLabel(s.DisplayName, s.Version, s.Id, s.Note),
        note = s.Note,
        status = s.Status,
        diagnostic = s.Diagnostic,
        sourceHash = s.SourceHash,
        binaryHash = s.BinaryHash,
        createdUtc = NormalizeUtc(s.CreatedUtc)
    };

    private static void AddHistory(TeamFinalsState rec, string action, string submissionId, string label, string actor, DateTime atUtc, string detail)
    {
        rec.History.Insert(0, new FinalsAuditItem
        {
            Action = action,
            SubmissionId = submissionId,
            Label = label,
            ActorUsername = actor,
            AtUtc = atUtc,
            Detail = detail
        });
        if (rec.History.Count > MaxHistoryItems)
            rec.History.RemoveRange(MaxHistoryItems, rec.History.Count - MaxHistoryItems);
    }

    private static string FormatLabel(string displayName, string version, string id, string? note = null)
    {
        string left = string.IsNullOrWhiteSpace(displayName) ? "" : displayName.Trim();
        string ver = string.IsNullOrWhiteSpace(version) ? "" : " " + version.Trim();
        string shortId = id.Length > 8 ? id[..8] : id;
        if (left.Length == 0 && !string.IsNullOrWhiteSpace(note))
        {
            string trimmed = note.Trim();
            left = trimmed.Length > 24 ? trimmed[..24] + "…" : trimmed;
        }
        if (left.Length == 0) left = "单文件 ai.cpp";
        return $"{left}{ver} ({shortId})";
    }

    private static DateTime NormalizeUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt.ToUniversalTime(), DateTimeKind.Utc);

    private static DateTime? NormalizeUtcNullable(DateTime? dt) =>
        dt.HasValue ? NormalizeUtc(dt.Value) : null;

    private static string CsvCell(string? value)
    {
        string s = value ?? "";
        if (s.Length > 0 && (s[0] is '=' or '+' or '-' or '@'))
            s = "'" + s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    private FinalsPortalStore LoadUnsafe()
    {
        try
        {
            if (!File.Exists(StoreFile))
                return new FinalsPortalStore();
            string json = File.ReadAllText(StoreFile, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<FinalsPortalStore>(json, JsonOpts);
            if (parsed == null) return new FinalsPortalStore();
            parsed.Teams ??= new Dictionary<string, TeamFinalsState>(StringComparer.Ordinal);
            parsed.FinalistTeamNames ??= [];
            parsed.ExtraFinalistTeamIds ??= [];
            parsed.TestTeamOrUserNames ??= ["lyric"];
            return parsed;
        }
        catch
        {
            return new FinalsPortalStore();
        }
    }

    private void SaveUnsafe(FinalsPortalStore store)
    {
        Directory.CreateDirectory(StoreDir);
        string tmp = StoreFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            string json = JsonSerializer.Serialize(store, JsonOpts);
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, StoreFile, true);
            if (OperatingSystem.IsLinux())
            {
                try
                {
                    File.SetUnixFileMode(StoreFile,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
                }
                catch { }
            }
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
