using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform.Pages;

public sealed class AiVersionsModel(ContestDb db, UserManager<ContestUser> users) : PageModel
{
    private const int PageSize = 50;
    [BindProperty(SupportsGet = true)] public int Number { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public bool Archived { get; set; }
    [BindProperty(SupportsGet = true)] public string? Query { get; set; }
    [TempData] public string? Message { get; set; }
    public List<Submission> Versions { get; private set; } = [];
    public bool More { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var account = await users.GetUserAsync(User);
        if (account?.TeamId == null || User.IsInRole("Judge")) return Forbid();
        var query = db.Submissions.AsNoTracking().Where(x => x.TeamId == account.TeamId &&
            (x.UploaderUserId == account.Id || x.UploaderUserId == null));
        query = query.Where(x => x.UploaderUserId == account.Id
            ? (x.ArchivedUtc != null) == Archived
            : x.ArchivedUtc == null && db.PersonalHiddenAiVersions
                .Any(h => h.UserId == account.Id && h.SubmissionId == x.Id) == Archived);
        Query = Query?.Trim();
        if (!string.IsNullOrEmpty(Query))
        {
            Query = Query[..Math.Min(Query.Length, 80)].ToLowerInvariant();
            string term = Query;
            query = query.Where(x => x.DisplayName.ToLower().Contains(term) ||
                x.Version.ToLower().Contains(term) || x.Note.ToLower().Contains(term) || x.Id.ToLower().Contains(term));
        }
        Number = Math.Clamp(Number, 1, Math.Max(1, (await query.CountAsync() + PageSize - 1) / PageSize));
        Versions = await query.OrderByDescending(x => x.CreatedUtc).ThenBy(x => x.Id)
            .Skip((Number - 1) * PageSize).Take(PageSize + 1).ToListAsync();
        More = Versions.Count > PageSize;
        if (More) Versions.RemoveAt(PageSize);
        return Page();
    }

    public Task<IActionResult> OnPostArchiveAsync(string id) => ChangeAsync(id, true);
    public Task<IActionResult> OnPostRestoreAsync(string id) => ChangeAsync(id, false);

    public Task<IActionResult> OnPostHideLegacyAsync(string id) => ChangeLegacyAsync(id, true);
    public Task<IActionResult> OnPostShowLegacyAsync(string id) => ChangeLegacyAsync(id, false);

    private async Task<IActionResult> ChangeLegacyAsync(string id, bool hide)
    {
        var account = await users.GetUserAsync(User);
        if (account?.TeamId == null || User.IsInRole("Judge")) return Forbid();
        if (string.IsNullOrWhiteSpace(id) || id.Length > 128) return NotFound();
        var ct = HttpContext.RequestAborted;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Users.AnyAsync(x => x.Id == account.Id && x.TeamId == account.TeamId, ct))
            return Forbid();
        if (!await db.Submissions.AnyAsync(x => x.Id == id && x.TeamId == account.TeamId
                && x.UploaderUserId == null && x.ArchivedUtc == null, ct))
            return NotFound();
        var flag = await db.PersonalHiddenAiVersions.FindAsync([account.Id, id], ct);
        if (hide && flag == null)
            db.PersonalHiddenAiVersions.Add(new() { UserId = account.Id, SubmissionId = id });
        else if (!hide && flag != null)
            db.PersonalHiddenAiVersions.Remove(flag);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        Message = hide ? "已从我的对战选择列表隐藏；其他队员不受影响。" : "已恢复到我的选择列表。";
        return RedirectToPage(new { Archived, Number, Query });
    }

    private async Task<IActionResult> ChangeAsync(string id, bool archive)
    {
        var account = await users.GetUserAsync(User);
        if (account?.TeamId == null || User.IsInRole("Judge")) return Forbid();
        var ct = HttpContext.RequestAborted;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Users.AnyAsync(x => x.Id == account.Id && x.TeamId == account.TeamId, ct) ||
            !await db.Teams.AnyAsync(t => t.Id == account.TeamId && !t.Disqualified, ct))
            return Forbid();
        var version = await db.Submissions.SingleOrDefaultAsync(x =>
            x.Id == id && x.TeamId == account.TeamId && x.UploaderUserId == account.Id, ct);
        if (version == null) return NotFound();
        if (archive == (version.ArchivedUtc != null)) return RedirectToPage(new { Archived, Number, Query });
        if (archive)
        {
            var now = DateTime.UtcNow;
            if (version.Status is "queued" or "compiling" ||
                await db.Matches.AnyAsync(x => (x.TeamASubmissionId == id || x.TeamBSubmissionId == id) &&
                    (x.Status == "queued" || x.Status == "running"), ct) ||
                await db.MatchInvitations.AnyAsync(x => (x.FromSubmissionId == id || x.ToSubmissionId == id) &&
                    x.Status == "pending" && x.ExpiresUtc > now, ct))
                return Notice("这个版本仍在编译、用于排队或进行中的比赛，或有待回应的约战。完成后再移除。");
            if (version.Status == "ready" && !await db.Submissions.AnyAsync(x => x.Id != id && x.TeamId == account.TeamId &&
                x.Status == "ready" && x.ArchivedUtc == null, ct))
                return Notice("这是本队最后一个可用版本。请先准备另一个可用版本。");
            version.ArchivedUtc = now;
        }
        else version.ArchivedUtc = null;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Notice(archive ? "已从对战版本选择中移除，可随时恢复。" : "已恢复，可用版本会重新显示在对战选择中。");
    }

    private IActionResult Notice(string message)
    {
        Message = message;
        return RedirectToPage(new { Archived, Number, Query });
    }
}
