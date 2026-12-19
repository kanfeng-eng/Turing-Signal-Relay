#nullable enable
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed class FinalEntryAuditItem
{
    public string SubmissionId { get; set; } = "";
    public string Label { get; set; } = "";
    public string ActorUserId { get; set; } = "";
    public string ActorUsername { get; set; } = "";
    public DateTime AtUtc { get; set; }
    public string Action { get; set; } = "lock";
}

public sealed class TeamFinalEntry
{
    public string? SubmissionId { get; set; }
    public string? SelectedByUserId { get; set; }
    public string? SelectedByUsername { get; set; }
    public DateTime? SelectedUtc { get; set; }
    public bool OverrideOpen { get; set; }
    public List<FinalEntryAuditItem> History { get; set; } = [];
}

public sealed class FinalEntryStore
{
    public DateTime? DeadlineUtc { get; set; }
    public bool IsFrozen { get; set; }
    public DateTime? FrozenAtUtc { get; set; }
    public bool CaptainOnly { get; set; } = true;
    public string Note { get; set; } = "";
    public Dictionary<string, TeamFinalEntry> Teams { get; set; } = new(StringComparer.Ordinal);
}

public sealed record FinalEntrySelectRequest(string SubmissionId);
public sealed record FinalEntryConfigRequest(DateTime? DeadlineUtc, bool IsFrozen, bool CaptainOnly, string? Note);
public sealed record FinalEntryTeamOverrideRequest(bool? OverrideOpen, string? SubmissionId, bool ClearSelection = false);

public sealed class FinalEntryService(ContestPaths paths)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object syncLock = new();
    private string StoreDir => paths.File("final-entry");
    private string StoreFile => Path.Combine(StoreDir, "state.json");

    public bool IsLockedSubmission(string teamId, string submissionId)
    {
        lock (syncLock)
        {
            var store = LoadUnsafe();
            return store.Teams.TryGetValue(teamId, out var entry)
                && string.Equals(entry.SubmissionId, submissionId, StringComparison.Ordinal);
        }
    }

    public FinalEntryStore GetSnapshot()
    {
        lock (syncLock)
        {
            return LoadUnsafe();
        }
    }

    public FinalEntryStore UpdateConfig(FinalEntryConfigRequest req)
    {
        lock (syncLock)
        {
            var store = LoadUnsafe();
            store.DeadlineUtc = req.DeadlineUtc.HasValue
                ? DateTime.SpecifyKind(req.DeadlineUtc.Value.ToUniversalTime(), DateTimeKind.Utc)
                : null;
            if (req.IsFrozen && !store.IsFrozen)
                store.FrozenAtUtc = DateTime.UtcNow;
            else if (!req.IsFrozen)
                store.FrozenAtUtc = null;
            store.IsFrozen = req.IsFrozen;
            store.CaptainOnly = req.CaptainOnly;
            store.Note = (req.Note ?? "").Trim();
            if (store.Note.Length > 240) store.Note = store.Note[..240];
            SaveUnsafe(store);
            return store;
        }
    }

    public bool IsEffectivelyFrozen(FinalEntryStore store, DateTime nowUtc) =>
        store.IsFrozen || (store.DeadlineUtc.HasValue && nowUtc >= store.DeadlineUtc.Value);

    public async Task<object> GetTeamViewAsync(ContestDb db, string userId, bool isJudge, CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;
        var store = GetSnapshot();
        bool globallyFrozen = IsEffectivelyFrozen(store, nowUtc);

        if (isJudge)
        {
            return new
            {
                isJudge = true,
                hasTeam = false,
                deadlineUtc = store.DeadlineUtc,
                isFrozen = store.IsFrozen,
                effectivelyFrozen = globallyFrozen,
                captainOnly = store.CaptainOnly,
                note = store.Note
            };
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, ct);
        if (user?.TeamId is not { Length: > 0 } teamId || teamId == OfficialAiOperations.TeamId)
        {
            return new
            {
                isJudge = false,
                hasTeam = false,
                deadlineUtc = store.DeadlineUtc,
                isFrozen = store.IsFrozen,
                effectivelyFrozen = globallyFrozen,
                captainOnly = store.CaptainOnly,
                note = store.Note
            };
        }

        var team = await db.Teams.AsNoTracking().SingleOrDefaultAsync(x => x.Id == teamId, ct);
        if (team == null || team.Disqualified)
        {
            return new
            {
                isJudge = false,
                hasTeam = false,
                disqualified = team?.Disqualified ?? false,
                deadlineUtc = store.DeadlineUtc,
                isFrozen = store.IsFrozen,
                effectivelyFrozen = globallyFrozen,
                captainOnly = store.CaptainOnly,
                note = store.Note
            };
        }

        var readySubs = await db.Submissions.AsNoTracking()
            .Where(x => x.TeamId == teamId && x.Status == "ready" && x.ArchivedUtc == null)
            .OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id)
            .Select(x => new
            {
                id = x.Id,
                displayName = x.DisplayName,
                version = x.Version,
                note = x.Note,
                createdUtc = x.CreatedUtc,
                sourceHash = x.SourceHash
            })
            .ToListAsync(ct);

        store.Teams.TryGetValue(teamId, out var entry);
        bool overrideOpen = entry?.OverrideOpen ?? false;
        bool isCaptain = string.IsNullOrEmpty(team.CaptainUserId) || string.Equals(team.CaptainUserId, userId, StringComparison.Ordinal);

        string? blockedReason = null;
        if (globallyFrozen && !overrideOpen)
            blockedReason = store.IsFrozen ? "裁判已手动封板，当前禁止修改最终参赛版本。" : "已超过最终参赛版本提交截止时间。";
        else if (store.CaptainOnly && !isCaptain)
            blockedReason = "当前设置为仅队长可锁定最终参赛版本，请联系队长操作。";
        else if (readySubs.Count == 0)
            blockedReason = "本队尚无已编译通过（ready）的可用版本，请先上传并通过编译。";

        var lockedSub = entry?.SubmissionId is { Length: > 0 } sid
            ? readySubs.FirstOrDefault(x => x.id == sid)
            : null;
        DateTime? freezeCutoff = GetFreezeCutoffUtc(store, nowUtc);
        var fallbackSub = (!overrideOpen && freezeCutoff.HasValue)
            ? readySubs.FirstOrDefault(x => x.createdUtc <= freezeCutoff.Value)
            : readySubs.FirstOrDefault();

        return new
        {
            isJudge = false,
            hasTeam = true,
            teamId = team.Id,
            teamName = team.Name,
            isCaptain,
            overrideOpen,
            canEdit = blockedReason == null,
            editBlockedReason = blockedReason,
            deadlineUtc = store.DeadlineUtc,
            isFrozen = store.IsFrozen,
            effectivelyFrozen = globallyFrozen,
            captainOnly = store.CaptainOnly,
            note = store.Note,
            selection = lockedSub == null ? null : new
            {
                submissionId = lockedSub.id,
                displayName = lockedSub.displayName,
                version = lockedSub.version,
                label = FormatLabel(lockedSub.displayName, lockedSub.version, lockedSub.id),
                selectedByUsername = entry?.SelectedByUsername,
                selectedUtc = entry?.SelectedUtc
            },
            fallback = fallbackSub == null ? null : new
            {
                submissionId = fallbackSub.id,
                displayName = fallbackSub.displayName,
                version = fallbackSub.version,
                label = FormatLabel(fallbackSub.displayName, fallbackSub.version, fallbackSub.id),
                createdUtc = fallbackSub.createdUtc
            },
            readyVersions = readySubs.Select(x => new
            {
                id = x.id,
                displayName = x.displayName,
                version = x.version,
                label = FormatLabel(x.displayName, x.version, x.id),
                note = x.note,
                createdUtc = x.createdUtc
            }).ToArray(),
            history = (entry?.History ?? []).Take(8).ToArray()
        };
    }

    public async Task<object> SelectTeamFinalAsync(ContestDb db, string userId, string submissionId, CancellationToken ct)
    {
        submissionId = (submissionId ?? "").Trim();
        if (string.IsNullOrWhiteSpace(submissionId) || submissionId.Length > 128)
            throw new ArgumentException("请选择有效的已编译通过版本。");

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, ct)
            ?? throw new UnauthorizedAccessException();
        if (user.TeamId is not { Length: > 0 } teamId || teamId == OfficialAiOperations.TeamId)
            throw new UnauthorizedAccessException();

        var team = await db.Teams.AsNoTracking().SingleOrDefaultAsync(x => x.Id == teamId && !x.Disqualified, ct)
            ?? throw new ArgumentException("本队当前无参赛资格，无法锁定最终版本。");

        var sub = await db.Submissions.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == submissionId && x.TeamId == teamId && x.Status == "ready" && x.ArchivedUtc == null, ct)
            ?? throw new ArgumentException("只能选择本队已编译通过（ready）且未归档的版本。");

        var nowUtc = DateTime.UtcNow;
        lock (syncLock)
        {
            var store = LoadUnsafe();
            store.Teams.TryGetValue(teamId, out var existing);
            bool overrideOpen = existing?.OverrideOpen ?? false;
            if (IsEffectivelyFrozen(store, nowUtc) && !overrideOpen)
                throw new InvalidOperationException(store.IsFrozen ? "裁判已封板，当前无法修改最终参赛版本。" : "已超过提交截止时间，无法修改最终参赛版本。");

            bool isCaptain = string.IsNullOrEmpty(team.CaptainUserId) || string.Equals(team.CaptainUserId, userId, StringComparison.Ordinal);
            if (store.CaptainOnly && !isCaptain)
                throw new InvalidOperationException("当前设置为仅队长可锁定最终参赛版本，请联系队长操作。");

            var entry = existing ?? new TeamFinalEntry();
            string label = FormatLabel(sub.DisplayName, sub.Version, sub.Id);
            entry.SubmissionId = sub.Id;
            entry.SelectedByUserId = user.Id;
            entry.SelectedByUsername = user.UserName ?? user.Id;
            entry.SelectedUtc = nowUtc;
            entry.History.Insert(0, new FinalEntryAuditItem
            {
                SubmissionId = sub.Id,
                Label = label,
                ActorUserId = user.Id,
                ActorUsername = user.UserName ?? user.Id,
                AtUtc = nowUtc,
                Action = "lock"
            });
            if (entry.History.Count > 15) entry.History.RemoveRange(15, entry.History.Count - 15);
            store.Teams[teamId] = entry;
            SaveUnsafe(store);
        }

        return await GetTeamViewAsync(db, userId, isJudge: false, ct);
    }

    public async Task<object> JudgeOverrideTeamAsync(
        ContestDb db, string judgeUserId, string judgeUsername, string teamId, FinalEntryTeamOverrideRequest req, CancellationToken ct)
    {
        var team = await db.Teams.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == teamId && x.Id != OfficialAiOperations.TeamId, ct)
            ?? throw new ArgumentException("未找到该参赛队伍。");

        Submission? sub = null;
        if (!string.IsNullOrWhiteSpace(req.SubmissionId))
        {
            sub = await db.Submissions.AsNoTracking().SingleOrDefaultAsync(
                x => x.Id == req.SubmissionId && x.TeamId == teamId && x.Status == "ready" && x.ArchivedUtc == null, ct)
                ?? throw new ArgumentException("所选版本不存在或不是该队的 ready 未归档版本。");
        }

        var nowUtc = DateTime.UtcNow;
        lock (syncLock)
        {
            var store = LoadUnsafe();
            if (!store.Teams.TryGetValue(team.Id, out var entry))
            {
                entry = new TeamFinalEntry();
                store.Teams[team.Id] = entry;
            }
            if (req.OverrideOpen.HasValue)
                entry.OverrideOpen = req.OverrideOpen.Value;

            if (req.ClearSelection)
            {
                entry.SubmissionId = null;
                entry.SelectedByUserId = judgeUserId;
                entry.SelectedByUsername = $"裁判:{judgeUsername}";
                entry.SelectedUtc = nowUtc;
                entry.History.Insert(0, new FinalEntryAuditItem
                {
                    SubmissionId = "",
                    Label = "(已清除手动锁定)",
                    ActorUserId = judgeUserId,
                    ActorUsername = $"裁判:{judgeUsername}",
                    AtUtc = nowUtc,
                    Action = "judge-clear"
                });
            }
            else if (sub != null)
            {
                string label = FormatLabel(sub.DisplayName, sub.Version, sub.Id);
                entry.SubmissionId = sub.Id;
                entry.SelectedByUserId = judgeUserId;
                entry.SelectedByUsername = $"裁判:{judgeUsername}";
                entry.SelectedUtc = nowUtc;
                entry.History.Insert(0, new FinalEntryAuditItem
                {
                    SubmissionId = sub.Id,
                    Label = label,
                    ActorUserId = judgeUserId,
                    ActorUsername = $"裁判:{judgeUsername}",
                    AtUtc = nowUtc,
                    Action = "judge-set"
                });
            }
            if (entry.History.Count > 15) entry.History.RemoveRange(15, entry.History.Count - 15);
            SaveUnsafe(store);
        }

        return await GetJudgeOverviewAsync(db, ct);
    }

    public sealed record JudgeRosterRow(
        string TeamId,
        string TeamName,
        string? CaptainUsername,
        string Status, // "locked" | "fallback" | "missing"
        int ReadyCount,
        bool OverrideOpen,
        string? LockedSubmissionId,
        string? LockedLabel,
        string? LockedBy,
        DateTime? LockedUtc,
        string? FallbackSubmissionId,
        string? FallbackLabel,
        string? EffectiveSubmissionId,
        string? EffectiveLabel,
        string? EffectiveDisplayName,
        string? EffectiveVersion,
        string? EffectiveSourceHash,
        string? EffectiveBinaryHash);

    public async Task<(FinalEntryStore Store, bool EffectivelyFrozen, List<JudgeRosterRow> Rows)> BuildJudgeRosterAsync(
        ContestDb db, CancellationToken ct)
    {
        var store = GetSnapshot();
        var nowUtc = DateTime.UtcNow;
        bool effFrozen = IsEffectivelyFrozen(store, nowUtc);

        var teams = await db.Teams.AsNoTracking()
            .Where(t => !t.Disqualified && t.Id != OfficialAiOperations.TeamId)
            .OrderBy(t => t.Name)
            .ToListAsync(ct);

        var captainIds = teams.Where(t => !string.IsNullOrEmpty(t.CaptainUserId)).Select(t => t.CaptainUserId!).Distinct().ToList();
        var captains = await db.Users.AsNoTracking()
            .Where(u => captainIds.Contains(u.Id))
            .Select(u => new { u.Id, u.UserName })
            .ToDictionaryAsync(u => u.Id, u => u.UserName ?? u.Id, ct);

        var teamIds = teams.Select(t => t.Id).ToList();
        var readySubs = await db.Submissions.AsNoTracking()
            .Where(s => teamIds.Contains(s.TeamId) && s.Status == "ready" && s.ArchivedUtc == null)
            .OrderByDescending(s => s.CreatedUtc).ThenByDescending(s => s.Id)
            .Select(s => new
            {
                s.Id,
                s.TeamId,
                s.DisplayName,
                s.Version,
                s.SourceHash,
                s.BinaryHash,
                s.CreatedUtc
            })
            .ToListAsync(ct);

        var readyByTeam = readySubs.GroupBy(s => s.TeamId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        DateTime? freezeCutoff = GetFreezeCutoffUtc(store, nowUtc);
        var rows = new List<JudgeRosterRow>(teams.Count);
        foreach (var t in teams)
        {
            readyByTeam.TryGetValue(t.Id, out var list);
            list ??= [];
            store.Teams.TryGetValue(t.Id, out var entry);
            var locked = entry?.SubmissionId is { Length: > 0 } sid
                ? list.FirstOrDefault(x => x.Id == sid)
                : null;
            bool overrideOpen = entry?.OverrideOpen ?? false;
            var fallback = (!overrideOpen && freezeCutoff.HasValue)
                ? list.FirstOrDefault(x => x.CreatedUtc <= freezeCutoff.Value)
                : list.FirstOrDefault();
            var eff = locked ?? fallback;
            string status = locked != null ? "locked" : fallback != null ? "fallback" : "missing";
            string? capName = t.CaptainUserId != null && captains.TryGetValue(t.CaptainUserId, out var cn) ? cn : null;

            rows.Add(new JudgeRosterRow(
                TeamId: t.Id,
                TeamName: t.Name,
                CaptainUsername: capName,
                Status: status,
                ReadyCount: list.Count,
                OverrideOpen: entry?.OverrideOpen ?? false,
                LockedSubmissionId: locked?.Id,
                LockedLabel: locked == null ? null : FormatLabel(locked.DisplayName, locked.Version, locked.Id),
                LockedBy: locked == null ? null : entry?.SelectedByUsername,
                LockedUtc: locked == null ? null : entry?.SelectedUtc,
                FallbackSubmissionId: fallback?.Id,
                FallbackLabel: fallback == null ? null : FormatLabel(fallback.DisplayName, fallback.Version, fallback.Id),
                EffectiveSubmissionId: eff?.Id,
                EffectiveLabel: eff == null ? null : FormatLabel(eff.DisplayName, eff.Version, eff.Id),
                EffectiveDisplayName: eff?.DisplayName,
                EffectiveVersion: eff?.Version,
                EffectiveSourceHash: eff?.SourceHash,
                EffectiveBinaryHash: eff?.BinaryHash));
        }

        return (store, effFrozen, rows);
    }

    public async Task<object> GetJudgeOverviewAsync(ContestDb db, CancellationToken ct)
    {
        var (store, effFrozen, rows) = await BuildJudgeRosterAsync(db, ct);
        return new
        {
            deadlineUtc = store.DeadlineUtc,
            isFrozen = store.IsFrozen,
            effectivelyFrozen = effFrozen,
            captainOnly = store.CaptainOnly,
            note = store.Note,
            summary = new
            {
                totalActiveTeams = rows.Count,
                lockedCount = rows.Count(r => r.Status == "locked"),
                fallbackCount = rows.Count(r => r.Status == "fallback"),
                missingCount = rows.Count(r => r.Status == "missing"),
                readyForTournamentCount = rows.Count(r => r.EffectiveSubmissionId != null)
            },
            teams = rows.Select(r => new
            {
                teamId = r.TeamId,
                teamName = r.TeamName,
                captainUsername = r.CaptainUsername,
                status = r.Status,
                readyCount = r.ReadyCount,
                overrideOpen = r.OverrideOpen,
                lockedSubmissionId = r.LockedSubmissionId,
                lockedLabel = r.LockedLabel,
                lockedBy = r.LockedBy,
                lockedUtc = r.LockedUtc,
                fallbackSubmissionId = r.FallbackSubmissionId,
                fallbackLabel = r.FallbackLabel,
                effectiveSubmissionId = r.EffectiveSubmissionId,
                effectiveLabel = r.EffectiveLabel
            }).ToArray()
        };
    }

    public static string BuildRosterCsv(IEnumerable<JudgeRosterRow> rows)
    {
        var sb = new StringBuilder();
        sb.Append('\uFEFF');
        sb.AppendLine("TeamId,TeamName,Captain,LockStatus,EffectiveSubmissionId,DisplayName,Version,SourceHash,BinaryHash,LockedBy,LockedUtc,ReadyCount");
        foreach (var r in rows)
        {
            sb.Append(Csv(r.TeamId)).Append(',')
              .Append(Csv(r.TeamName)).Append(',')
              .Append(Csv(r.CaptainUsername ?? "")).Append(',')
              .Append(Csv(r.Status)).Append(',')
              .Append(Csv(r.EffectiveSubmissionId ?? "")).Append(',')
              .Append(Csv(r.EffectiveDisplayName ?? "")).Append(',')
              .Append(Csv(r.EffectiveVersion ?? "")).Append(',')
              .Append(Csv(r.EffectiveSourceHash ?? "")).Append(',')
              .Append(Csv(r.EffectiveBinaryHash ?? "")).Append(',')
              .Append(Csv(r.LockedBy ?? "")).Append(',')
              .Append(Csv(r.LockedUtc?.ToString("O", CultureInfo.InvariantCulture) ?? "")).Append(',')
              .Append(r.ReadyCount.ToString(CultureInfo.InvariantCulture)).AppendLine();
        }
        return sb.ToString();
    }

    private static DateTime? GetFreezeCutoffUtc(FinalEntryStore store, DateTime nowUtc)
    {
        DateTime? cutoff = null;
        if (store.DeadlineUtc.HasValue && nowUtc >= store.DeadlineUtc.Value)
            cutoff = store.DeadlineUtc.Value;
        if (store.IsFrozen && store.FrozenAtUtc.HasValue)
            cutoff = cutoff.HasValue && cutoff.Value < store.FrozenAtUtc.Value ? cutoff : store.FrozenAtUtc.Value;
        return cutoff;
    }

    private static string Csv(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        string trimmed = value.TrimStart();
        if (trimmed.Length > 0 && (trimmed[0] is '=' or '+' or '-' or '@' or '\t' or '\r'))
            value = "'" + value;
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }

    private static string FormatLabel(string displayName, string version, string id)
    {
        string n = string.IsNullOrWhiteSpace(displayName) ? "未命名版本" : displayName.Trim();
        string v = string.IsNullOrWhiteSpace(version) ? "" : " " + version.Trim();
        string shortId = id.Length > 8 ? id[..8] : id;
        return $"{n}{v} ({shortId})";
    }

    private FinalEntryStore LoadUnsafe()
    {
        try
        {
            if (!File.Exists(StoreFile)) return new FinalEntryStore();
            string text = File.ReadAllText(StoreFile, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<FinalEntryStore>(text, JsonOpts);
            if (parsed == null) return new FinalEntryStore();
            parsed.Teams ??= new Dictionary<string, TeamFinalEntry>(StringComparer.Ordinal);
            return parsed;
        }
        catch
        {
            return new FinalEntryStore();
        }
    }

    private void SaveUnsafe(FinalEntryStore store)
    {
        Directory.CreateDirectory(StoreDir);
        if (OperatingSystem.IsLinux())
        {
            try
            {
                File.SetUnixFileMode(StoreDir,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute);
            }
            catch { }
        }
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(store, JsonOpts);
        string tmp = StoreFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, payload);
            if (OperatingSystem.IsLinux())
            {
                try
                {
                    File.SetUnixFileMode(tmp,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite |
                        UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
                }
                catch { }
            }
            File.Move(tmp, StoreFile, true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
