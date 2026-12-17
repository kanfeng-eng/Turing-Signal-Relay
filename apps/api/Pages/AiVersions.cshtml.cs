using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform.Pages;

public sealed class AiVersionsModel(ContestDb db, UserManager<ContestUser> users, VersionManagement management) : PageModel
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

    private async Task<IActionResult> ChangeLegacyAsync(string id, bool hide) =>
        Complete(await management.ChangeLegacyAsync(User,id,hide,HttpContext.RequestAborted));
    private async Task<IActionResult> ChangeAsync(string id, bool archive) =>
        Complete(await management.ChangeAsync(User,id,archive,HttpContext.RequestAborted));
    private IActionResult Complete(VersionChange result)
    {
        if (result.Status == 403) return Forbid();
        if (result.Status == 404) return NotFound();
        Message = result.Message;
        return RedirectToPage(new { Archived, Number, Query });
    }
}