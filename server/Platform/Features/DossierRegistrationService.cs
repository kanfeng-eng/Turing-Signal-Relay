using System.Net.Mail;
using System.Text;
using System.Text.Json;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform.Features;

public sealed record DossierRegistration(
    string TeamId,
    string TeamName,
    string Email,
    int? GitHubPrNumber,
    bool AllowPublicHighlightAttribution,
    bool AllowDossierEmailDelivery,
    string UpdatedByUserId,
    DateTime UpdatedUtc);

public sealed record DossierUpdateInput(
    string Email,
    string? GitHubPrRaw,
    bool AllowPublicHighlightAttribution,
    bool AllowDossierEmailDelivery);

/// <summary>
/// Isolated private store for Season Dossier email & PR# pre-registration.
/// Strictly auth-bound to the authenticated team; stored outside ContestDb under
/// Data/dossier-private/registrations.json with Linux 0700/0600 permissions.
/// </summary>
public sealed class DossierRegistrationService(ContestPaths paths)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private string PrivateDir => paths.File("dossier-private");
    private string StorePath => Path.Combine(PrivateDir, "registrations.json");

    public async Task<DossierRegistration?> GetForTeamAsync(string teamId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(teamId)) return null;
        await Gate.WaitAsync(ct);
        try
        {
            var map = await LoadUnsafeAsync(ct);
            return map.TryGetValue(teamId, out var rec) ? rec : null;
        }
        finally { Gate.Release(); }
    }

    public async Task<IReadOnlyList<DossierRegistration>> ListAllForJudgeAsync(CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var map = await LoadUnsafeAsync(ct);
            return map.Values.OrderByDescending(x => x.UpdatedUtc).ToList();
        }
        finally { Gate.Release(); }
    }

    public async Task<DossierRegistration> SaveForTeamAsync(
        string teamId,
        string teamName,
        string userId,
        DossierUpdateInput input,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(teamId))
            throw new ArgumentException("仅参赛队伍账号可登记结赛档案邮箱。");

        string email = (input.Email ?? "").Trim();
        if (email.Length == 0 || email.Length > 160 || email.Any(char.IsControl) || !IsValidEmail(email))
            throw new ArgumentException("请输入有效的电子邮箱地址（不超过160字）。");

        int? prNumber = ParsePrNumber(input.GitHubPrRaw);

        var record = new DossierRegistration(
            TeamId: teamId,
            TeamName: teamName,
            Email: email,
            GitHubPrNumber: prNumber,
            AllowPublicHighlightAttribution: input.AllowPublicHighlightAttribution,
            AllowDossierEmailDelivery: input.AllowDossierEmailDelivery,
            UpdatedByUserId: userId,
            UpdatedUtc: DateTime.UtcNow);

        await Gate.WaitAsync(ct);
        try
        {
            EnsurePrivateDirectory();
            var map = await LoadUnsafeAsync(ct);
            map[teamId] = record;
            await WriteSecureAtomicAsync(map, ct);
            return record;
        }
        finally { Gate.Release(); }
    }

    public static int? ParsePrNumber(string? raw)
    {
        string text = (raw ?? "").Trim();
        if (text.Length == 0) return null;
        if (text.StartsWith('#')) text = text[1..].Trim();
        if (!int.TryParse(text, out int value) || value is < 1 or > 999999)
            throw new ArgumentException("PR 编号请填写正整数（如 42 或 #42），赛前可留空。");
        return value;
    }

    private static bool IsValidEmail(string email)
    {
        try
        {
            var parsed = new MailAddress(email);
            return string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase) && email.Contains('.');
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private void EnsurePrivateDirectory()
    {
        Directory.CreateDirectory(PrivateDir);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                PrivateDir,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private async Task<Dictionary<string, DossierRegistration>> LoadUnsafeAsync(CancellationToken ct)
    {
        if (!File.Exists(StorePath))
            return new Dictionary<string, DossierRegistration>(StringComparer.Ordinal);

        string json = await File.ReadAllTextAsync(StorePath, Encoding.UTF8, ct);
        return JsonSerializer.Deserialize<Dictionary<string, DossierRegistration>>(json, JsonOptions)
            ?? new Dictionary<string, DossierRegistration>(StringComparer.Ordinal);
    }

    private async Task WriteSecureAtomicAsync(Dictionary<string, DossierRegistration> data, CancellationToken ct)
    {
        string tempPath = StorePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        byte[] payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data, JsonOptions));
        try
        {
            // Set 0600 mode on temp file BEFORE writing any plaintext PII on Linux.
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (OperatingSystem.IsLinux())
                    File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                await stream.WriteAsync(payload, ct);
                await stream.FlushAsync(ct);
            }
            File.Move(tempPath, StorePath, overwrite: true);
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(StorePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
