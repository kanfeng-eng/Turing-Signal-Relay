#nullable enable
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace TuringSignalRelay.Evaluation;

public static class PlaygroundKinds
{
    public const string OpenChallenge = "open-challenge";
    public const string PlayerNpc = "player-npc";
    public const string MysteryBox = "mystery-box";

    private static readonly int[] BlindReservedSeeds = [20261217, 998244353];

    public static bool IsOpenChallenge(string? kind) =>
        string.Equals(kind, OpenChallenge, StringComparison.Ordinal);

    public static bool IsPlayerNpc(string? kind) =>
        string.Equals(kind, PlayerNpc, StringComparison.Ordinal);

    public static bool IsMysteryBox(string? kind) =>
        string.Equals(kind, MysteryBox, StringComparison.Ordinal);

    public static bool IsPlayground(string? kind) =>
        IsOpenChallenge(kind) || IsPlayerNpc(kind) || IsMysteryBox(kind);

    public static int SampleSafeSeed()
    {
        while (true)
        {
            int seed = RandomNumberGenerator.GetInt32(1, int.MaxValue);
            if (!BlindReservedSeeds.Contains(seed)) return seed;
        }
    }

    public static string ParseMysteryRarity(string? roundName)
    {
        if (string.IsNullOrWhiteSpace(roundName)) return "R";
        const string prefix = "mb:";
        string raw = roundName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? roundName[prefix.Length..].Trim().ToUpperInvariant()
            : roundName.Trim().ToUpperInvariant();
        return raw is "SSR" or "SR" or "R" or "N" ? raw : "R";
    }

    public static bool TryParseOpenChallengeAnonAlias(string? roundName, out string aliasCode)
    {
        aliasCode = "";
        if (string.IsNullOrWhiteSpace(roundName)) return false;
        const string prefix = "oc:anon:";
        if (!roundName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        string code = roundName[prefix.Length..].Trim().ToUpperInvariant();
        if (code.Length is < 2 or > 12) return false;
        aliasCode = code;
        return true;
    }

    public static string FormatAnonName(string aliasCode) => $"匿名电台 #{aliasCode}";
}

public sealed class MysteryCommentaryBeat
{
    [JsonPropertyName("phase")] public string Phase { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
}

public sealed class MysteryMetricItem
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("level")] public string Level { get; set; } = "even"; // dominant | edge | even | behind | pressured
    [JsonPropertyName("levelLabel")] public string LevelLabel { get; set; } = "势均力敌";
    [JsonPropertyName("hint")] public string Hint { get; set; } = "";
}

public sealed class MysteryCommentaryRecord
{
    [JsonPropertyName("schema")] public string Schema { get; set; } = "tsr-mystery-commentary-v2";
    [JsonPropertyName("rarityTier")] public string RarityTier { get; set; } = "R";
    [JsonPropertyName("outcome")] public string Outcome { get; set; } = "draw"; // win | draw | loss
    [JsonPropertyName("archetype")] public string Archetype { get; set; } = "";
    [JsonPropertyName("opponentFaultRefund")] public bool OpponentFaultRefund { get; set; }
    [JsonPropertyName("openingVariant")] public int OpeningVariant { get; set; }
    [JsonPropertyName("metrics")] public List<MysteryMetricItem> Metrics { get; set; } = [];
    [JsonPropertyName("stamps")] public List<string> Stamps { get; set; } = [];
    [JsonPropertyName("beats")] public List<MysteryCommentaryBeat> Beats { get; set; } = [];
}

public static class MysteryStampCatalog
{
    public sealed record StampDef(string Code, string Name, string Description);

    public static readonly StampDef[] All =
    [
        new("sweep", "双边零封", "单场盲盒执红与执蓝两局全胜"),
        new("comeback", "绝地翻盘", "首局失利或雷暴前落后，后程逆转取胜"),
        new("storm_rock", "雷暴稳态", "3600–6000 帧雷暴窗口净分占优并胜出"),
        new("giant_slayer", "八强破壁", "在盲盒中正面击败一次 SSR 八强频段"),
        new("signal_master", "信网大师", "普信吞吐与基建枢纽双项占优并取胜"),
        new("secret_ace", "密信奇兵", "密信交付建立明显优势并拿下对局"),
        new("nail_biter", "毫厘决胜", "总分极度胶着或打入 1800 帧决胜加赛胜出"),
        new("full_spectrum", "全频通晓", "累计截获 SSR / SR / R / N 全部四个频段")
    ];

    public static readonly Dictionary<string, StampDef> ByCode =
        All.ToDictionary(x => x.Code, StringComparer.Ordinal);
}
