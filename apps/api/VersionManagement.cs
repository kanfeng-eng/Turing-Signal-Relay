using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed record VersionChange(int Status, string? Message = null);
public sealed class VersionManagement(ContestDb db, UserManager<ContestUser> users, FinalEntryService finalEntry, FinalsPortalService finalsPortal)
{
    public async Task<VersionChange> ChangeLegacyAsync(ClaimsPrincipal principal,string id,bool hide,CancellationToken ct)
    {
        var account = await users.GetUserAsync(principal);
        if (account?.TeamId == null || principal.IsInRole("Judge")) return new(403);
        if (string.IsNullOrWhiteSpace(id) || id.Length > 128) return new(404);
        
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Users.AnyAsync(x => x.Id == account.Id && x.TeamId == account.TeamId, ct))
            return new(403);
        if (!await db.Submissions.AnyAsync(x => x.Id == id && x.TeamId == account.TeamId
                && x.UploaderUserId == null && x.ArchivedUtc == null, ct))
            return new(404);
        var flag = await db.PersonalHiddenAiVersions.FindAsync([account.Id, id], ct);
        if (hide && flag == null)
            db.PersonalHiddenAiVersions.Add(new() { UserId = account.Id, SubmissionId = id });
        else if (!hide && flag != null)
            db.PersonalHiddenAiVersions.Remove(flag);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(204, hide ? "已从我的对战选择列表隐藏；其他队员不受影响。" : "已恢复到我的选择列表。");
    }

    public async Task<VersionChange> ChangeAsync(ClaimsPrincipal principal,string id,bool archive,CancellationToken ct)
    {
        var account = await users.GetUserAsync(principal);
        if (account?.TeamId == null || principal.IsInRole("Judge")) return new(403);
        
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Users.AnyAsync(x => x.Id == account.Id && x.TeamId == account.TeamId, ct) ||
            !await db.Teams.AnyAsync(t => t.Id == account.TeamId && !t.Disqualified, ct))
            return new(403);
        var version = await db.Submissions.SingleOrDefaultAsync(x =>
            x.Id == id && x.TeamId == account.TeamId && x.UploaderUserId == account.Id, ct);
        if (version == null) return new(404);
        if (archive == (version.ArchivedUtc != null)) return new(204);
        if (archive)
        {
            if (finalEntry.IsLockedSubmission(account.TeamId, id))
                return new(409, "该版本已被锁定为本队初赛最终参赛版本，请先更换后再归档。");
            if (finalsPortal.IsProtectedSubmission(account.TeamId, id))
                return new(409, "该版本已被锁定为总决赛参赛基线或中场热修记录，受系统保护不可归档。");
            var now = DateTime.UtcNow;
            if (version.Status is "queued" or "compiling" ||
                await db.Matches.AnyAsync(x =>
                    (x.Status == "queued" || x.Status == "running") &&
                    (x.TeamASubmissionId == id ||
                        (x.TeamBSubmissionId == id &&
                            x.Kind != PlaygroundKinds.MysteryBox &&
                            x.Kind != PlaygroundKinds.PlayerNpc &&
                            x.Kind != PlaygroundKinds.OpenChallenge)), ct) ||
                await db.MatchInvitations.AnyAsync(x => (x.FromSubmissionId == id || x.ToSubmissionId == id) &&
                    x.Status == "pending" && x.ExpiresUtc > now, ct))
                return new(409, "这个版本仍在编译、用于排队或进行中的比赛，或有待回应的约战。完成后再移除。");
            if (version.Status == "ready" && !await db.Submissions.AnyAsync(x => x.Id != id && x.TeamId == account.TeamId &&
                x.Status == "ready" && x.ArchivedUtc == null, ct))
                return new(409, "这是本队最后一个可用版本。请先准备另一个可用版本。");
            version.ArchivedUtc = now;
        }
        else version.ArchivedUtc = null;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(204, archive ? "已从对战版本选择中移除，可随时恢复。" : "已恢复，可用版本会重新显示在对战选择中。");
    }

}