#nullable enable
using System.Data;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace TuringSignalRelay.Evaluation;

public sealed class OfficialAiOperations(ContestDb db, ContestOperations matches)
{
    public const string TeamId = "0000000000000000000000000000a1ff";
    public const string TeamName = "官方 AI 练习对手";
    public const string Kind = "official-ai";
    public const string EvoHuntEvent = "evo-hunt";
    public const string Feature = "OfficialAi:Enabled";
    public static bool IsNonLeaderboardEvent(string? eventName) =>
        string.Equals(eventName, "seed-retest", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(eventName, EvoHuntEvent, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(eventName, "finals-hotfix-smoke", StringComparison.OrdinalIgnoreCase);
    private static readonly string[] DisplayOrder = ["poeT-Evo", "poeT", "poeM", "poem", "乐色", "NPC", "人上人", "顶级", "夯爆了"];
    private static int Rank(string name) => Array.IndexOf(DisplayOrder, name) is var i && i >= 0 ? i : int.MaxValue;

    public async Task<object> ListAsync(string userId, CancellationToken cancellation)
    {
        var account = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, cancellation);
        if (account?.TeamId is not { Length: > 0 } teamId || teamId == TeamId ||
            !await db.Teams.AnyAsync(x => x.Id == teamId && !x.Disqualified, cancellation))
            return Array.Empty<object>();
        if (!await db.Teams.AnyAsync(x => x.Id == TeamId && !x.Disqualified, cancellation))
            return Array.Empty<object>();
        var ready = await db.Submissions.AsNoTracking()
            .Where(x => x.TeamId == TeamId && x.Status == "ready" && x.ArchivedUtc == null)
            .OrderByDescending(x => x.CreatedUtc).ThenBy(x => x.Id)
            .Select(x => new { id = x.Id, displayName = x.DisplayName, version = x.Version, description = x.Note })
            .ToListAsync(cancellation);
        return ready.GroupBy(x => OfficialGroupKey(x.displayName, x.version), StringComparer.Ordinal).Select(g => g.First())
            .OrderBy(x => Rank(x.displayName)).ThenBy(x => x.displayName, StringComparer.Ordinal).ThenByDescending(x => x.version, StringComparer.Ordinal).ToArray();
    }

    private static string OfficialGroupKey(string displayName, string version)
    {
        if (string.Equals(displayName, "poeT-Evo", StringComparison.OrdinalIgnoreCase))
            return "poeT-Evo";
        bool isBoss = displayName.Contains("poem", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(displayName, "poeT", StringComparison.OrdinalIgnoreCase);
        if (!isBoss) return displayName;
        int dot = version.IndexOf('.');
        string major = dot > 0 ? version[..dot] : version;
        return $"{displayName}::{major}";
    }

    public async Task<ContestMatch> ChallengeAsync(string userId, string ownId, string opponentId,
        string requestKey, CancellationToken cancellation, int? seed = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
        var account = await db.Users.SingleOrDefaultAsync(x => x.Id == userId, cancellation);
        if (account?.TeamId is not { Length: > 0 } teamId || teamId == TeamId ||
            !await db.Teams.AnyAsync(x => x.Id == teamId && !x.Disqualified, cancellation))
            throw new UnauthorizedAccessException();
        if (!await db.Submissions.AnyAsync(x => x.Id == ownId && x.TeamId == teamId && x.Status == "ready" && x.ArchivedUtc == null, cancellation))
            throw new ArgumentException("请选择本队已编译通过的 AI。");
        var allReady = await db.Submissions.AsNoTracking()
            .Where(x => x.TeamId == TeamId && x.Status == "ready" && x.ArchivedUtc == null)
            .OrderByDescending(x => x.CreatedUtc).ThenBy(x => x.Id)
            .ToListAsync(cancellation);
        var activeIds = allReady
            .GroupBy(x => OfficialGroupKey(x.DisplayName, x.Version), StringComparer.Ordinal)
            .Select(g => g.First().Id)
            .ToHashSet(StringComparer.Ordinal);
        var opponent = allReady.FirstOrDefault(x => x.Id == opponentId);
        if (opponent == null || !activeIds.Contains(opponent.Id))
            throw new ArgumentException("该官方 AI 版本已下线或尚不可用，请刷新页面挑战最新官方版本。");
        var match = await matches.CreateMatchAsync(ownId, opponentId, seed, requestKey, Kind, cancellation, userId);
        match.RoundName = opponent.DisplayName + (opponent.Version.Length == 0 ? "" : " · " + opponent.Version);
        if (seed.HasValue)
            match.EventName = "seed-retest";
        await db.SaveChangesAsync(cancellation);
        await tx.CommitAsync(cancellation);
        return match;
    }

    public async Task<Submission> ImportAsync(string name, string version, string description, Stream source,
        CancellationToken cancellation)
    {
        name = name.Trim(); version = version.Trim(); description = description.Trim();
        if (name.Length is < 1 or > 64 || name.Any(char.IsControl) ||
            !Regex.IsMatch(version, "^[A-Za-z0-9][A-Za-z0-9._+-]{0,31}$", RegexOptions.CultureInvariant))
            throw new ArgumentException("名称应为 1–64 字符，版本须为 1–32 位字母、数字、点、加号、短横或下划线。");
        if (await db.Users.AnyAsync(x => x.TeamId == TeamId, cancellation))
            throw new InvalidOperationException("官方 AI 专用队伍不能有登录账号。");
        if (!await db.Teams.AnyAsync(x => x.Id == TeamId, cancellation))
        {
            if (await db.Teams.AnyAsync(x => x.Name == TeamName, cancellation))
                throw new ArgumentException("官方 AI 专用队名已被占用。");
            db.Teams.Add(new Team { Id = TeamId, Name = TeamName });
            await db.SaveChangesAsync(cancellation);
        }
        if (await db.Submissions.AnyAsync(x => x.TeamId == TeamId && x.DisplayName == name && x.Version == version, cancellation))
            throw new ArgumentException("此名称和版本已导入；变更代码时请使用新版本号。");
        return await matches.SubmitAsync(TeamId, description, source, cancellation, name, version);
    }
}