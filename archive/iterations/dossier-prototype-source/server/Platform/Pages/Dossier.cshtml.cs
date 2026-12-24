using System.Data;
using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform.Pages;

public sealed class DossierModel(ContestDb db, UserManager<ContestUser> users,
    IDataProtectionProvider protection, IConfiguration configuration) : PageModel
{
    private const string Feature = "Dossier:Enabled";
    private const int PilotRetentionDays = 90;
    [BindProperty] public string? Email { get; set; }
    [BindProperty] public string? Pr { get; set; }
    [BindProperty] public bool AllowPublishedName { get; set; }
    [BindProperty] public bool AllowEmailDelivery { get; set; }
    [TempData] public string? Message { get; set; }
    public bool CanRemove { get; private set; }
    public string? Status { get; private set; }
    private IDataProtector Protector => protection.CreateProtector("TSR.DossierContact.v1");

    public async Task<IActionResult> OnGetAsync()
    {
        Private();
        if (!configuration.GetValue<bool>(Feature)) return NotFound();
        var teamId = await CurrentCaptainTeamAsync(HttpContext.RequestAborted);
        if (teamId is null) return Forbid();
        var entry = await db.TeamDossierContacts.AsNoTracking().SingleOrDefaultAsync(x => x.TeamId == teamId, HttpContext.RequestAborted);
        if (entry is null) return Page();
        CanRemove = true;
        if (entry.ExpiresUtc <= DateTime.UtcNow)
        {
            Status = "这份登记已过期，不用于发信或公开。可删除或重新提交。";
            return Page();
        }
        AllowPublishedName = entry.AllowPublishedName;
        AllowEmailDelivery = entry.AllowEmailDelivery;
        Pr = entry.GitHubPrNumber?.ToString(CultureInfo.InvariantCulture);
        if (entry.AllowEmailDelivery && entry.ProtectedEmail is not null)
        {
            try { Email = Protector.Unprotect(entry.ProtectedEmail); }
            catch (CryptographicException)
            {
                Status = "既有邮箱无法读取。如仍同意收信，请重新输入邮箱或撤回登记。";
            }
        }
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Private();
        if (!configuration.GetValue<bool>(Feature)) return NotFound();
        var ct = HttpContext.RequestAborted;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var teamId = await CurrentCaptainTeamAsync(ct);
        if (teamId is null) return Forbid();
        var entry = await db.TeamDossierContacts.SingleOrDefaultAsync(x => x.TeamId == teamId, ct);
        CanRemove = entry is not null;
        string address = AllowEmailDelivery ? (Email ?? "").Trim() : "";
        if (AllowEmailDelivery && (address.Length is < 3 or > 160 || address.Any(char.IsControl) ||
            !MailAddress.TryCreate(address, out var parsed) || !string.Equals(parsed.Address, address, StringComparison.Ordinal)))
            ModelState.AddModelError(nameof(Email), "同意接收战报时，请填写有效邮箱。");
        string nr = (Pr ?? "").Trim().TrimStart('#');
        int? number = null;
        if (nr.Length > 0)
        {
            if (nr.Length > 9 || !int.TryParse(nr, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0)
                ModelState.AddModelError(nameof(Pr), "PR 编号可留空，填写时应为正整数。");
            else number = n;
        }
        if (!ModelState.IsValid) return Page();
        if (entry is null)
        {
            entry = new TeamDossierContact { TeamId = teamId };
            db.TeamDossierContacts.Add(entry);
        }
        entry.AllowPublishedName = AllowPublishedName;
        entry.AllowEmailDelivery = AllowEmailDelivery;
        entry.ProtectedEmail = AllowEmailDelivery ? Protector.Protect(address) : null;
        entry.GitHubPrNumber = number;
        entry.UpdatedUtc = DateTime.UtcNow;
        entry.ExpiresUtc = entry.UpdatedUtc.AddDays(PilotRetentionDays);
        entry.ConsentVersion = "pilot-v1";
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        Message = "本队登记已保存。这个候选不会自动发信或发布队名。";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostEraseAsync()
    {
        Private();
        if (!configuration.GetValue<bool>(Feature)) return NotFound();
        var ct = HttpContext.RequestAborted;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var teamId = await CurrentCaptainTeamAsync(ct);
        if (teamId is null) return Forbid();
        var entry = await db.TeamDossierContacts.SingleOrDefaultAsync(x => x.TeamId == teamId, ct);
        if (entry is not null)
        {
            db.TeamDossierContacts.Remove(entry);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        Message = "已撤回登记，不影响其他比赛数据。";
        return RedirectToPage();
    }

    private async Task<string?> CurrentCaptainTeamAsync(CancellationToken ct)
    {
        if (User.IsInRole("Judge")) return null;
        var uid = users.GetUserId(User);
        if (uid is null) return null;
        return await (from u in db.Users.AsNoTracking()
            join t in db.Teams.AsNoTracking() on u.TeamId equals t.Id
            where u.Id == uid && t.CaptainUserId == uid && !t.Disqualified
            select t.Id).SingleOrDefaultAsync(ct);
    }

    private void Private() => Response.Headers.CacheControl = "private, no-store";
}
