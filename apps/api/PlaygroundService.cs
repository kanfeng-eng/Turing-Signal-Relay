#nullable enable
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed class NpcCatalogTeam
{
    public string TeamId { get; set; } = "";
    public string TeamName { get; set; } = "";
    public string FrozenSubmissionId { get; set; } = "";
    public int PrelimRank { get; set; }
    public string Tier { get; set; } = "rank_41_61"; // top8 | rank_9_20 | rank_21_40 | rank_41_61
    public int SeriesPoints { get; set; }
    public int SeriesWins { get; set; }
    public int SeriesDraws { get; set; }
    public int SeriesLosses { get; set; }
    public int SweepWins { get; set; }
    public string StyleLabel { get; set; } = "";
    public Dictionary<string, double> Axes { get; set; } = new(StringComparer.Ordinal);
}

public sealed class NpcCatalogFile
{
    public string Schema { get; set; } = "";
    public int TeamCount { get; set; }
    public List<string> AxisLabels { get; set; } = [];
    public List<NpcCatalogTeam> Teams { get; set; } = [];
}

public sealed class OpenChallengeEntry
{
    public string TeamId { get; set; } = "";
    public string ListingId { get; set; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; set; }
    public string SubmissionId { get; set; } = "";
    public bool AnonymousTeam { get; set; }
    public bool AnonymousVersion { get; set; }
    public string AliasCode { get; set; } = "";
    public string Tagline { get; set; } = "";
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class PlayerNpcConsentEntry
{
    public string TeamId { get; set; } = "";
    public bool Enabled { get; set; }
    public string BattleCry { get; set; } = "";
    public bool ConfirmedPreFinalsRisk { get; set; }
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class MysteryPityEntry
{
    public int DrawsSinceLastSsr { get; set; }
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class PlaygroundService(ContestPaths paths, IConfiguration config)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex EmailRe = new(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b", RegexOptions.Compiled);
    private static readonly Regex PhoneRe = new(@"(?<!\d)1[3-9]\d{9}(?!\d)", RegexOptions.Compiled);
    private static readonly Regex UrlRe = new(@"https?://|www\.|[a-z0-9-]+\.(com|cn|net|org|io|gg|top)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LongDigitsRe = new(@"\d{8,}", RegexOptions.Compiled);

    private readonly object openLock = new();
    private readonly object npcLock = new();
    private readonly object pityLock = new();
    private readonly object catalogLock = new();
    private readonly object exhibitionLock = new();

    private string? cachedCatalogPath;
    private DateTime cachedCatalogMtimeUtc;
    private NpcCatalogFile cachedCatalog = new();

    private string? cachedExhibitionPath;
    private DateTime cachedExhibitionMtimeUtc = DateTime.MinValue;
    private HashSet<string> cachedExhibitionIds = new(StringComparer.Ordinal);

    private string PlaygroundDir => paths.File("playground");
    private string OpenFile => Path.Combine(PlaygroundDir, "open-challenges.json");
    private string NpcConsentFile => Path.Combine(PlaygroundDir, "player-npc-consent.json");
    private string MysteryPityFile => Path.Combine(PlaygroundDir, "mystery-pity.json");

    public int DailyMysteryDrawLimit => Math.Clamp(config.GetValue<int>("Playground:DailyMysteryDraws", 6), 1, 30);
    public int ExhibitionDailyMysteryDrawLimit => Math.Clamp(config.GetValue<int>("Playground:ExhibitionDailyMysteryDraws", 30), DailyMysteryDrawLimit, 60);
    public int HourlyPlaygroundLimit => Math.Clamp(config.GetValue<int>("Playground:HourlyMatchLimit", 30), 5, 120);
    public int SsrHardPityThreshold => 18;

    public bool IsExhibitionTeam(string? teamId)
    {
        if (string.IsNullOrWhiteSpace(teamId)) return false;
        return GetExhibitionTeamIds().Contains(teamId);
    }

    public int GetDailyMysteryDrawLimit(string? teamId) =>
        IsExhibitionTeam(teamId) ? ExhibitionDailyMysteryDrawLimit : DailyMysteryDrawLimit;

    private HashSet<string> GetExhibitionTeamIds()
    {
        string configured = config[PreliminaryApi.ExhibitionFileConfig]?.Trim() ?? "";
        string path = !string.IsNullOrWhiteSpace(configured) ? configured : PreliminaryApi.DefaultExhibitionFile;
        lock (exhibitionLock)
        {
            if (!File.Exists(path))
            {
                cachedExhibitionPath = path;
                cachedExhibitionMtimeUtc = DateTime.MinValue;
                cachedExhibitionIds = new HashSet<string>(StringComparer.Ordinal);
                return cachedExhibitionIds;
            }
            DateTime mtime = File.GetLastWriteTimeUtc(path);
            if (string.Equals(cachedExhibitionPath, path, StringComparison.Ordinal) && mtime == cachedExhibitionMtimeUtc)
                return cachedExhibitionIds;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                var ids = new HashSet<string>(StringComparer.Ordinal);
                if (doc.RootElement.TryGetProperty("exhibitionTeamIds", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        string? s = el.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(s)) ids.Add(s);
                    }
                }
                cachedExhibitionPath = path;
                cachedExhibitionMtimeUtc = mtime;
                cachedExhibitionIds = ids;
            }
            catch
            {
                // Keep last known snapshot on transient IO error.
            }
            return cachedExhibitionIds;
        }
    }

    public string ResolveEmblemPath(string teamId) =>
        Path.Combine(PlaygroundDir, "emblems", teamId + ".svg");

    public NpcCatalogFile GetNpcCatalog()
    {
        string configured = config["Playground:NpcCatalogFile"] ?? "";
        string path = !string.IsNullOrWhiteSpace(configured) && File.Exists(configured)
            ? configured
            : (File.Exists("/etc/tsr-r4/preliminary-npc-catalog.json")
                ? "/etc/tsr-r4/preliminary-npc-catalog.json"
                : Path.Combine(PlaygroundDir, "preliminary-npc-catalog.json"));

        lock (catalogLock)
        {
            if (!File.Exists(path))
                return cachedCatalog;
            DateTime mtime = File.GetLastWriteTimeUtc(path);
            if (string.Equals(cachedCatalogPath, path, StringComparison.Ordinal) && mtime == cachedCatalogMtimeUtc)
                return cachedCatalog;
            try
            {
                var parsed = JsonSerializer.Deserialize<NpcCatalogFile>(File.ReadAllText(path, Encoding.UTF8), JsonOpts);
                if (parsed?.Teams is { Count: > 0 })
                {
                    cachedCatalog = parsed;
                    cachedCatalogPath = path;
                    cachedCatalogMtimeUtc = mtime;
                }
            }
            catch
            {
                // Keep previous valid snapshot on transient IO error.
            }
            return cachedCatalog;
        }
    }

    public NpcCatalogTeam? FindCatalogTeam(string teamId) =>
        GetNpcCatalog().Teams.FirstOrDefault(t => string.Equals(t.TeamId, teamId, StringComparison.Ordinal));

    public Dictionary<string, OpenChallengeEntry> GetOpenChallengesSnapshot()
    {
        lock (openLock) return LoadDictUnsafe<OpenChallengeEntry>(OpenFile);
    }

    public OpenChallengeEntry? FindOpenChallengeByListing(string listingId)
    {
        if (string.IsNullOrWhiteSpace(listingId) || listingId.Length > 64) return null;
        lock (openLock)
        {
            var dict = LoadDictUnsafe<OpenChallengeEntry>(OpenFile);
            return dict.Values.FirstOrDefault(x => string.Equals(x.ListingId, listingId, StringComparison.Ordinal));
        }
    }

    public OpenChallengeEntry SaveOpenChallenge(
        string teamId,
        bool enabled,
        string submissionId,
        bool anonymousTeam,
        bool anonymousVersion,
        string? tagline)
    {
        string cleanTagline = SanitizeUserLine(tagline, maxChars: 40);
        // Red-Team P0: if team is anonymous, version MUST also be anonymous to block /api/teams correlation!
        bool effectiveAnonVer = anonymousTeam || anonymousVersion;

        lock (openLock)
        {
            var dict = LoadDictUnsafe<OpenChallengeEntry>(OpenFile);
            dict.TryGetValue(teamId, out var prev);

            bool rotateAlias = prev == null ||
                string.IsNullOrWhiteSpace(prev.AliasCode) ||
                (!prev.Enabled && enabled) ||
                (prev.AnonymousTeam != anonymousTeam);

            string alias = rotateAlias ? GenerateAliasCode() : prev!.AliasCode;
            string listingId = (prev == null || rotateAlias) ? Guid.NewGuid().ToString("N") : prev.ListingId;

            var updated = new OpenChallengeEntry
            {
                TeamId = teamId,
                ListingId = listingId,
                Enabled = enabled,
                SubmissionId = submissionId,
                AnonymousTeam = anonymousTeam,
                AnonymousVersion = effectiveAnonVer,
                AliasCode = alias,
                Tagline = cleanTagline,
                UpdatedUtc = DateTime.UtcNow
            };
            dict[teamId] = updated;
            SaveDictUnsafe(OpenFile, dict);
            return updated;
        }
    }

    public Dictionary<string, PlayerNpcConsentEntry> GetNpcConsentsSnapshot()
    {
        lock (npcLock) return LoadDictUnsafe<PlayerNpcConsentEntry>(NpcConsentFile);
    }

    public PlayerNpcConsentEntry SaveNpcConsent(
        string teamId,
        bool enabled,
        string? battleCry,
        bool confirmPreFinalsRisk)
    {
        string cleanCry = SanitizeUserLine(battleCry, maxChars: 30);
        lock (npcLock)
        {
            var dict = LoadDictUnsafe<PlayerNpcConsentEntry>(NpcConsentFile);
            var entry = new PlayerNpcConsentEntry
            {
                TeamId = teamId,
                Enabled = enabled,
                BattleCry = cleanCry,
                ConfirmedPreFinalsRisk = confirmPreFinalsRisk,
                UpdatedUtc = DateTime.UtcNow
            };
            dict[teamId] = entry;
            SaveDictUnsafe(NpcConsentFile, dict);
            return entry;
        }
    }

    public int GetDrawsSinceLastSsr(string teamId)
    {
        lock (pityLock)
        {
            var dict = LoadDictUnsafe<MysteryPityEntry>(MysteryPityFile);
            return dict.TryGetValue(teamId, out var e) ? Math.Max(0, e.DrawsSinceLastSsr) : 0;
        }
    }

    public int RecordMysteryDrawPity(string teamId, string rarity)
    {
        lock (pityLock)
        {
            var dict = LoadDictUnsafe<MysteryPityEntry>(MysteryPityFile);
            int next = string.Equals(rarity, "SSR", StringComparison.OrdinalIgnoreCase)
                ? 0
                : (dict.TryGetValue(teamId, out var prev) ? prev.DrawsSinceLastSsr + 1 : 1);
            dict[teamId] = new MysteryPityEntry { DrawsSinceLastSsr = next, UpdatedUtc = DateTime.UtcNow };
            SaveDictUnsafe(MysteryPityFile, dict);
            return next;
        }
    }

    public static string SanitizeUserLine(string? raw, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        foreach (char ch in raw.Trim())
        {
            if (char.IsControl(ch) || ch is '<' or '>') continue;
            sb.Append(ch);
        }
        string clean = Regex.Replace(sb.ToString().Trim(), @"\s+", " ");
        if (clean.Length > maxChars)
            throw new ArgumentException($"文案长度不能超过 {maxChars} 个字符。");
        if (EmailRe.IsMatch(clean) || PhoneRe.IsMatch(clean) || UrlRe.IsMatch(clean) || LongDigitsRe.IsMatch(clean))
            throw new ArgumentException("文案中请勿包含邮箱、手机号、长数字串或网址。");
        return clean;
    }

    public static string GenerateAliasCode()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(2);
        return Convert.ToHexString(bytes);
    }

    public static DateTime GetCstDayStartUtc(DateTime nowUtc)
    {
        DateTime cstNow = nowUtc.AddHours(8);
        DateTime cstMidnight = new(cstNow.Year, cstNow.Month, cstNow.Day, 0, 0, 0, DateTimeKind.Unspecified);
        return DateTime.SpecifyKind(cstMidnight.AddHours(-8), DateTimeKind.Utc);
    }

    private static Dictionary<string, T> LoadDictUnsafe<T>(string file)
    {
        if (!File.Exists(file)) return new Dictionary<string, T>(StringComparer.Ordinal);
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, T>>(File.ReadAllText(file, Encoding.UTF8), JsonOpts)
                ?? new Dictionary<string, T>(StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, T>(StringComparer.Ordinal);
        }
    }

    private void SaveDictUnsafe<T>(string file, Dictionary<string, T> data)
    {
        Directory.CreateDirectory(PlaygroundDir);
        string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(data, JsonOpts), new UTF8Encoding(false));
        File.Move(tmp, file, overwrite: true);
    }
}
