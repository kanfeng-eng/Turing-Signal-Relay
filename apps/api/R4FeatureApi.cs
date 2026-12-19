#nullable enable
using System.Data;
using System.Globalization;
using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed record DossierSaveRequest(string? Pr, string? Email, bool AllowEmailDelivery, bool AllowPublishedName);

internal static class R4FeatureApi
{
    private const string DossierFeature = "Dossier:Enabled";
    private const int RetentionDays = 30;

    internal static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        // Official AI 7-Card Trial Arena & poem 4.0.0 Leaderboard
        api.MapGet("/trials/overview", async (HttpContext http, IConfiguration config, ContestDb db, OfficialTrialArenaService arena) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!config.GetValue<bool>(OfficialAiOperations.Feature)) return Results.NotFound();
            string? uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            return Results.Ok(await arena.GetOverviewAsync(db, uid, http.User.IsInRole("Judge"), http.RequestAborted));
        });

        api.MapPost("/trials/privacy", async (TrialPrivacyUpdateRequest body, HttpContext http, IConfiguration config,
            IAntiforgery csrf, ContestDb db, OfficialTrialArenaService arena) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!config.GetValue<bool>(OfficialAiOperations.Feature)) return Results.NotFound();
            if (http.User.IsInRole("Judge")) return Results.Forbid();
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest(new { error = "请刷新页面后重试。" });
            string? uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            try
            {
                return Results.Ok(await arena.UpdatePrivacyAsync(db, uid, false, body, http.RequestAborted));
            }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        // Privacy-by-Design Dossier Registration (30-day retention, Captain edit/erase, Member masked read-only)
        api.MapGet("/dossier", async (HttpContext http, IConfiguration config, ContestDb db,
            UserManager<ContestUser> users, IDataProtectionProvider protection) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!config.GetValue<bool>(DossierFeature)) return Results.NotFound();
            var ctx = await TeamContextAsync(http, db, users, http.RequestAborted);
            if (ctx is null) return Results.Forbid();

            var entry = await db.TeamDossierContacts.AsNoTracking()
                .SingleOrDefaultAsync(x => x.TeamId == ctx.Value.TeamId, http.RequestAborted);

            if (entry is null)
            {
                return Results.Ok(new
                {
                    teamName = ctx.Value.TeamName,
                    isCaptain = ctx.Value.IsCaptain,
                    hasRegistration = false,
                    isExpired = false,
                    retentionDays = RetentionDays,
                    pr = "",
                    email = "",
                    maskedEmail = (string?)null,
                    allowEmailDelivery = false,
                    allowPublishedName = false,
                    updatedUtc = (DateTime?)null,
                    expiresUtc = (DateTime?)null,
                    warning = (string?)null
                });
            }

            bool expired = entry.ExpiresUtc <= DateTime.UtcNow;
            string? plainEmail = null;
            string? masked = null;
            string? warning = expired ? "这份登记已超过 30 天留存期，不会用于发信或公开。队长可一键彻底删除或重新确认提交。" : null;

            if (!expired && entry.AllowEmailDelivery && entry.ProtectedEmail is not null)
            {
                try
                {
                    var protector = protection.CreateProtector("TSR.DossierContact.v1");
                    string decrypted = protector.Unprotect(entry.ProtectedEmail);
                    masked = MaskEmail(decrypted);
                    if (ctx.Value.IsCaptain) plainEmail = decrypted;
                }
                catch (CryptographicException)
                {
                    warning = "既有邮箱密文无法读取。如仍同意赛后收信，请由队长重新填写或撤回登记。";
                }
            }

            return Results.Ok(new
            {
                teamName = ctx.Value.TeamName,
                isCaptain = ctx.Value.IsCaptain,
                hasRegistration = true,
                isExpired = expired,
                retentionDays = RetentionDays,
                pr = expired ? "" : (entry.GitHubPrNumber?.ToString(CultureInfo.InvariantCulture) ?? ""),
                email = plainEmail ?? "",
                maskedEmail = masked,
                allowEmailDelivery = !expired && entry.AllowEmailDelivery,
                allowPublishedName = !expired && entry.AllowPublishedName,
                updatedUtc = DateTime.SpecifyKind(entry.UpdatedUtc, DateTimeKind.Utc),
                expiresUtc = DateTime.SpecifyKind(entry.ExpiresUtc, DateTimeKind.Utc),
                warning
            });
        });

        api.MapPost("/dossier", async (DossierSaveRequest body, HttpContext http, IConfiguration config,
            IAntiforgery csrf, ContestDb db, UserManager<ContestUser> users, IDataProtectionProvider protection) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!config.GetValue<bool>(DossierFeature)) return Results.NotFound();
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest(new { error = "请刷新页面后重试。" });

            var ct = http.RequestAborted;
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var ctx = await TeamContextAsync(http, db, users, ct);
            if (ctx is null || !ctx.Value.IsCaptain) return Results.Forbid();

            string address = body.AllowEmailDelivery ? (body.Email ?? "").Trim() : "";
            if (body.AllowEmailDelivery && (address.Length is < 3 or > 160 || address.Any(char.IsControl) ||
                !MailAddress.TryCreate(address, out var parsed) || !string.Equals(parsed.Address, address, StringComparison.Ordinal)))
                return Results.BadRequest(new { error = "同意接收战报时，请填写有效邮箱。" });

            string nr = (body.Pr ?? "").Trim().TrimStart('#');
            int? number = null;
            if (nr.Length > 0)
            {
                if (nr.Length > 9 || !int.TryParse(nr, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0)
                    return Results.BadRequest(new { error = "PR 编号可留空，填写时应为正整数。" });
                number = n;
            }

            var entry = await db.TeamDossierContacts.SingleOrDefaultAsync(x => x.TeamId == ctx.Value.TeamId, ct);
            if (entry is null)
            {
                entry = new TeamDossierContact { TeamId = ctx.Value.TeamId };
                db.TeamDossierContacts.Add(entry);
            }

            var protector = protection.CreateProtector("TSR.DossierContact.v1");
            entry.AllowPublishedName = body.AllowPublishedName;
            entry.AllowEmailDelivery = body.AllowEmailDelivery;
            entry.ProtectedEmail = body.AllowEmailDelivery ? protector.Protect(address) : null;
            entry.GitHubPrNumber = number;
            entry.UpdatedUtc = DateTime.UtcNow;
            entry.ExpiresUtc = entry.UpdatedUtc.AddDays(RetentionDays);
            entry.ConsentVersion = "dossier-v2-30d";
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return Results.Ok(new
            {
                status = "saved",
                retentionDays = RetentionDays,
                updatedUtc = DateTime.SpecifyKind(entry.UpdatedUtc, DateTimeKind.Utc),
                expiresUtc = DateTime.SpecifyKind(entry.ExpiresUtc, DateTimeKind.Utc)
            });
        });

        api.MapDelete("/dossier", async (HttpContext http, IConfiguration config, IAntiforgery csrf,
            ContestDb db, UserManager<ContestUser> users) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!config.GetValue<bool>(DossierFeature)) return Results.NotFound();
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest(new { error = "请刷新页面后重试。" });

            var ct = http.RequestAborted;
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var ctx = await TeamContextAsync(http, db, users, ct);
            if (ctx is null || !ctx.Value.IsCaptain) return Results.Forbid();

            var entry = await db.TeamDossierContacts.SingleOrDefaultAsync(x => x.TeamId == ctx.Value.TeamId, ct);
            if (entry is not null)
            {
                db.TeamDossierContacts.Remove(entry);
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            return Results.Ok(new { status = "erased" });
        });

        api.MapGet("/judge/dossiers", async (HttpContext http, IConfiguration config, ContestDb db, IDataProtectionProvider protection) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (!http.User.IsInRole("Judge")) return Results.Forbid();
            if (!config.GetValue<bool>(DossierFeature)) return Results.NotFound();

            var ct = http.RequestAborted;
            var entries = await db.TeamDossierContacts.AsNoTracking()
                .OrderByDescending(x => x.UpdatedUtc)
                .ToListAsync(ct);

            var allTeams = await db.Teams.AsNoTracking()
                .Where(t => t.Id != OfficialAiOperations.TeamId)
                .ToDictionaryAsync(t => t.Id, ct);
            int totalActiveTeams = allTeams.Values.Count(t => !t.Disqualified);

            var captainIds = allTeams.Values
                .Select(t => t.CaptainUserId)
                .Where(id => !string.IsNullOrEmpty(id))
                .Distinct()
                .ToArray();
            var captainNames = await db.Users.AsNoTracking()
                .Where(u => captainIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.UserName ?? u.Id[..Math.Min(8, u.Id.Length)], ct);

            var protector = protection.CreateProtector("TSR.DossierContact.v1");
            DateTime now = DateTime.UtcNow;

            var rows = new List<object>(entries.Count);
            int activeValidCount = 0, expiredCount = 0, allowEmailCount = 0, allowNameCount = 0, withPrCount = 0;

            foreach (var e in entries)
            {
                bool expired = e.ExpiresUtc <= now;
                if (expired) expiredCount++;
                else activeValidCount++;

                bool allowEmail = !expired && e.AllowEmailDelivery;
                bool allowName = !expired && e.AllowPublishedName;
                string prText = expired ? "" : (e.GitHubPrNumber?.ToString(CultureInfo.InvariantCulture) ?? "");
                if (allowEmail) allowEmailCount++;
                if (allowName) allowNameCount++;
                if (prText.Length > 0) withPrCount++;

                string? maskedEmail = null;
                if (allowEmail && e.ProtectedEmail is not null)
                {
                    try { maskedEmail = MaskEmail(protector.Unprotect(e.ProtectedEmail)); }
                    catch (CryptographicException) { maskedEmail = "密文异常"; }
                }

                allTeams.TryGetValue(e.TeamId, out var team);
                string teamName = team?.Name ?? e.TeamId[..Math.Min(8, e.TeamId.Length)];
                string captainName = team is not null && !string.IsNullOrEmpty(team.CaptainUserId)
                    ? captainNames.GetValueOrDefault(team.CaptainUserId, "—")
                    : "—";

                rows.Add(new
                {
                    teamId = e.TeamId,
                    teamName,
                    teamDisqualified = team?.Disqualified ?? false,
                    captainUsername = captainName,
                    maskedEmail,
                    allowEmailDelivery = allowEmail,
                    allowPublishedName = allowName,
                    pr = prText,
                    isExpired = expired,
                    updatedUtc = DateTime.SpecifyKind(e.UpdatedUtc, DateTimeKind.Utc),
                    expiresUtc = DateTime.SpecifyKind(e.ExpiresUtc, DateTimeKind.Utc)
                });
            }

            return Results.Ok(new
            {
                summary = new
                {
                    totalActiveTeams,
                    totalRegistered = entries.Count,
                    activeValidCount,
                    expiredCount,
                    allowEmailCount,
                    allowNameCount,
                    withPrCount
                },
                entries = rows
            });
        });
    }

    private static string? UserId(HttpContext context) => context.User.FindFirstValue(ClaimTypes.NameIdentifier);

    private static async Task<(string TeamId, string TeamName, bool IsCaptain)?> TeamContextAsync(
        HttpContext http, ContestDb db, UserManager<ContestUser> users, CancellationToken ct)
    {
        if (http.User.IsInRole("Judge")) return null;
        var uid = users.GetUserId(http.User);
        if (uid is null) return null;
        var found = await (from u in db.Users.AsNoTracking()
            join t in db.Teams.AsNoTracking() on u.TeamId equals t.Id
            where u.Id == uid && !t.Disqualified && t.Id != OfficialAiOperations.TeamId
            select new { t.Id, t.Name, IsCaptain = t.CaptainUserId == uid }).SingleOrDefaultAsync(ct);
        return found is null ? null : (found.Id, found.Name, found.IsCaptain);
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
}
