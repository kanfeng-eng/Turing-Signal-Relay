#nullable enable
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed class AiSurveyConfig
{
    public string Mode { get; set; } = "closed"; // closed | scheduled | open
    public DateTime? OpenAtUtc { get; set; }
    public DateTime? CloseAtUtc { get; set; }
    public string TeaserNote { get; set; } = "调研将在赛后由组委会统一开启，预计耗时 2 分钟，截止前可随时修改。";
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AiSurveyResponseEntry
{
    public string TeamId { get; set; } = "";
    public string TeamName { get; set; } = "";
    public string WorkflowLevel { get; set; } = "";
    public string AiCodeShare { get; set; } = "";
    public string RewriteDepth { get; set; } = "";
    public List<string> PrimaryModels { get; set; } = [];
    public Dictionary<string, string> ModuleDivision { get; set; } = new(StringComparer.Ordinal);
    public string LocalHarness { get; set; } = "";
    public string CodePacking { get; set; } = "";
    public string BestHelpVsPitfall { get; set; } = "";
    public string TrueDifferentiator { get; set; } = "";
    public bool CalibrationOptIn { get; set; }
    public string UpdatedByUsername { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AiSurveyService(ContestPaths paths, IConfiguration config, PlaygroundService playground)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex MultiNewlineBreakRe = new(@"\r\n|\r|\u2028|\u2029", RegexOptions.Compiled);

    public static readonly string[] WorkflowLevels =
    [
        "L0_pure_human", "L1_inline", "L2_chat_pair", "L3_agentic_ide", "L4_autonomous_agent"
    ];

    public static readonly string[] ShareBuckets =
    [
        "0%", "1-25%", "26-50%", "51-75%", "76-95%", "96-100%"
    ];

    public static readonly string[] RewriteDepths =
    [
        "R0_minimal_edit", "R1_tuned_thresholds", "R2_heavy_rewrite", "R3_pure_human_core"
    ];

    public static readonly string[] ModelChoices =
    [
        "Claude", "Gemini", "GPT", "DeepSeek", "Qwen", "GLM", "Kimi", "MiniMax", "OtherDomestic", "LocalOSS", "None"
    ];

    public static readonly string[] ModuleKeys =
    [
        "protocol", "tactics", "eval_tuning", "nn_training", "packing"
    ];

    public static readonly string[] ModuleModes =
    [
        "pure_human", "human_logic_ai_code", "ai_led_human_filter", "agent_auto_loop", "not_applicable"
    ];

    public static readonly string[] LocalHarnesses =
    [
        "online_only", "local_runner", "auto_search", "nn_embedded"
    ];

    public static readonly string[] CodePackings =
    [
        "standard", "amalgamated", "minified", "weights_embedded", "mixed"
    ];

    private readonly object configLock = new();
    private readonly object responsesLock = new();
    private readonly object exhibitionLock = new();

    private string? cachedExhibitionPath;
    private DateTime cachedExhibitionMtimeUtc = DateTime.MinValue;
    private HashSet<string> cachedExhibitionIds = new(StringComparer.Ordinal);

    private string SurveyDir => paths.File("ai-survey");
    private string ConfigPath => Path.Combine(SurveyDir, "config.json");
    private string ResponsesPath => Path.Combine(SurveyDir, "responses.json");

    private void EnsureSecureDir()
    {
        if (OperatingSystem.IsLinux())
        {
            Directory.CreateDirectory(SurveyDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            try { File.SetUnixFileMode(SurveyDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); } catch { }
        }
        else
        {
            Directory.CreateDirectory(SurveyDir);
        }
    }

    private void WriteSecureAtomic(string targetPath, string content)
    {
        EnsureSecureDir();
        string tmp = targetPath + ".tmp-" + Guid.NewGuid().ToString("N");
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        try
        {
            FileStreamOptions opts = OperatingSystem.IsLinux()
                ? new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                }
                : new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None
                };

            using (var fs = new FileStream(tmp, opts))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, targetPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    public AiSurveyConfig GetConfig()
    {
        lock (configLock)
        {
            if (!File.Exists(ConfigPath))
                return new AiSurveyConfig();
            string raw = File.ReadAllText(ConfigPath, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<AiSurveyConfig>(raw, JsonOpts)
                ?? throw new InvalidDataException("ai-survey config.json is empty or corrupted.");
            if (parsed.Mode is not ("closed" or "scheduled" or "open"))
                parsed.Mode = "closed";
            return parsed;
        }
    }

    public AiSurveyConfig SaveConfig(string mode, DateTime? openAtUtc, DateTime? closeAtUtc, string? teaserNote)
    {
        string normalizedMode = (mode ?? "").Trim().ToLowerInvariant();
        if (normalizedMode is not ("closed" or "scheduled" or "open"))
            throw new ArgumentException("无效的调研开关模式（仅支持 closed / scheduled / open）。");

        DateTime? normOpen = openAtUtc.HasValue ? DateTime.SpecifyKind(openAtUtc.Value.ToUniversalTime(), DateTimeKind.Utc) : null;
        DateTime? normClose = closeAtUtc.HasValue ? DateTime.SpecifyKind(closeAtUtc.Value.ToUniversalTime(), DateTimeKind.Utc) : null;

        if (normalizedMode == "scheduled")
        {
            if (!normOpen.HasValue)
                throw new ArgumentException("定时开放模式必须设置开始时间（北京时间）。");
            if (normClose.HasValue && normClose.Value <= normOpen.Value)
                throw new ArgumentException("结束时间必须晚于开始时间。");
        }
        else if (normOpen.HasValue && normClose.HasValue && normClose.Value <= normOpen.Value)
        {
            throw new ArgumentException("结束时间必须晚于开始时间。");
        }

        string cleanNote = NormalizeText(teaserNote, 240);
        if (string.IsNullOrWhiteSpace(cleanNote))
            cleanNote = "调研将在赛后由组委会统一开启，预计耗时 2 分钟，截止前可随时修改。";

        lock (configLock)
        {
            var cfg = new AiSurveyConfig
            {
                Mode = normalizedMode,
                OpenAtUtc = normOpen,
                CloseAtUtc = normClose,
                TeaserNote = cleanNote,
                UpdatedUtc = DateTime.UtcNow
            };
            WriteSecureAtomic(ConfigPath, JsonSerializer.Serialize(cfg, JsonOpts));
            return cfg;
        }
    }

    public static string ComputeEffectiveState(AiSurveyConfig cfg, DateTime nowUtc)
    {
        if (string.Equals(cfg.Mode, "open", StringComparison.Ordinal))
            return "open";
        if (string.Equals(cfg.Mode, "scheduled", StringComparison.Ordinal))
        {
            if (!cfg.OpenAtUtc.HasValue) return "closed";
            var openUtc = DateTime.SpecifyKind(cfg.OpenAtUtc.Value, DateTimeKind.Utc);
            if (nowUtc < openUtc) return "upcoming";
            if (cfg.CloseAtUtc.HasValue && nowUtc >= DateTime.SpecifyKind(cfg.CloseAtUtc.Value, DateTimeKind.Utc))
                return "ended";
            return "open";
        }
        return "closed";
    }

    private Dictionary<string, AiSurveyResponseEntry> LoadResponsesUnsafe()
    {
        if (!File.Exists(ResponsesPath))
            return new Dictionary<string, AiSurveyResponseEntry>(StringComparer.Ordinal);
        string raw = File.ReadAllText(ResponsesPath, Encoding.UTF8);
        return JsonSerializer.Deserialize<Dictionary<string, AiSurveyResponseEntry>>(raw, JsonOpts)
            ?? throw new InvalidDataException("ai-survey responses.json is corrupted.");
    }

    public Dictionary<string, AiSurveyResponseEntry> GetResponsesSnapshot()
    {
        lock (responsesLock)
        {
            return new Dictionary<string, AiSurveyResponseEntry>(LoadResponsesUnsafe(), StringComparer.Ordinal);
        }
    }

    public AiSurveyResponseEntry? GetTeamResponse(string teamId)
    {
        lock (responsesLock)
        {
            var dict = LoadResponsesUnsafe();
            return dict.TryGetValue(teamId, out var entry) ? entry : null;
        }
    }

    public AiSurveyResponseEntry UpsertResponse(
        string teamId,
        string teamName,
        string username,
        string workflowLevel,
        string aiCodeShare,
        string rewriteDepth,
        IReadOnlyList<string>? primaryModels,
        IReadOnlyDictionary<string, string>? moduleDivision,
        string localHarness,
        string codePacking,
        string? bestHelpVsPitfall,
        string? trueDifferentiator,
        bool calibrationOptIn)
    {
        if (!WorkflowLevels.Contains(workflowLevel, StringComparer.Ordinal))
            throw new ArgumentException("请选择有效的主力开发工作流档位（Q1）。");
        if (!ShareBuckets.Contains(aiCodeShare, StringComparer.Ordinal))
            throw new ArgumentException("请选择有效的 AI 生成行占比区间（Q2）。");
        if (!RewriteDepths.Contains(rewriteDepth, StringComparer.Ordinal))
            throw new ArgumentException("请选择有效的人工改写与精修程度（Q2b）。");

        var cleanModels = (primaryModels ?? [])
            .Select(m => m?.Trim() ?? "")
            .Where(m => m.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (cleanModels.Count == 0)
            throw new ArgumentException("请至少选择一项主力大模型家族（或选择「未使用任何大模型」）。");
        if (cleanModels.Any(m => !ModelChoices.Contains(m, StringComparer.Ordinal)))
            throw new ArgumentException("包含无效的模型家族选项（Q3）。");
        if (cleanModels.Contains("None", StringComparer.Ordinal) && cleanModels.Count > 1)
            throw new ArgumentException("「未使用任何大模型」不能与其他模型同时勾选（Q3）。");

        var cleanModules = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in ModuleKeys)
        {
            if (moduleDivision is null || !moduleDivision.TryGetValue(key, out string? mode) || string.IsNullOrWhiteSpace(mode))
                throw new ArgumentException("请完整填写 5 大核心模块的人机分工选项（Q4）。");
            string trimmed = mode.Trim();
            if (!ModuleModes.Contains(trimmed, StringComparer.Ordinal))
                throw new ArgumentException($"模块 {key} 的分工选项无效（Q4）。");
            cleanModules[key] = trimmed;
        }

        if (!LocalHarnesses.Contains(localHarness, StringComparer.Ordinal))
            throw new ArgumentException("请选择有效的本地评测与调参闭环方式（Q5）。");
        if (!CodePackings.Contains(codePacking, StringComparer.Ordinal))
            throw new ArgumentException("请选择有效的终版代码打包方式（Q6）。");

        string cleanHelp = NormalizeText(bestHelpVsPitfall, 600);
        string cleanDiff = NormalizeText(trueDifferentiator, 400);

        lock (responsesLock)
        {
            var dict = LoadResponsesUnsafe();
            DateTime now = DateTime.UtcNow;
            DateTime created = dict.TryGetValue(teamId, out var prev) ? prev.CreatedUtc : now;
            var entry = new AiSurveyResponseEntry
            {
                TeamId = teamId,
                TeamName = teamName,
                WorkflowLevel = workflowLevel,
                AiCodeShare = aiCodeShare,
                RewriteDepth = rewriteDepth,
                PrimaryModels = cleanModels,
                ModuleDivision = cleanModules,
                LocalHarness = localHarness,
                CodePacking = codePacking,
                BestHelpVsPitfall = cleanHelp,
                TrueDifferentiator = cleanDiff,
                CalibrationOptIn = calibrationOptIn,
                UpdatedByUsername = username,
                CreatedUtc = created,
                UpdatedUtc = now
            };
            dict[teamId] = entry;
            WriteSecureAtomic(ResponsesPath, JsonSerializer.Serialize(dict, JsonOpts));
            return entry;
        }
    }

    public HashSet<string> GetExhibitionTeamIds()
    {
        string path = config[PreliminaryApi.ExhibitionFileConfig]?.Trim() is { Length: > 0 } p
            ? p
            : PreliminaryApi.DefaultExhibitionFile;
        lock (exhibitionLock)
        {
            try
            {
                if (!File.Exists(path))
                {
                    cachedExhibitionPath = path;
                    cachedExhibitionMtimeUtc = DateTime.MinValue;
                    cachedExhibitionIds = new HashSet<string>(StringComparer.Ordinal);
                    return new HashSet<string>(cachedExhibitionIds, StringComparer.Ordinal);
                }
                var mtime = File.GetLastWriteTimeUtc(path);
                if (string.Equals(cachedExhibitionPath, path, StringComparison.Ordinal) && mtime == cachedExhibitionMtimeUtc)
                    return new HashSet<string>(cachedExhibitionIds, StringComparer.Ordinal);

                using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                var ids = new HashSet<string>(StringComparer.Ordinal);
                if (doc.RootElement.TryGetProperty("exhibitionTeamIds", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        var id = el.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(id)) ids.Add(id);
                    }
                }
                cachedExhibitionPath = path;
                cachedExhibitionMtimeUtc = mtime;
                cachedExhibitionIds = ids;
                return new HashSet<string>(ids, StringComparer.Ordinal);
            }
            catch
            {
                return new HashSet<string>(cachedExhibitionIds, StringComparer.Ordinal);
            }
        }
    }

    public (string Cohort, string RankTier) ClassifyTeam(string teamId, bool hasReadySubmission, bool disqualified)
    {
        if (disqualified || string.Equals(teamId, OfficialAiOperations.TeamId, StringComparison.Ordinal))
            return ("excluded", "other");
        var exhibitionIds = GetExhibitionTeamIds();
        if (exhibitionIds.Contains(teamId))
            return ("exhibition", "other");

        var cat = playground.FindCatalogTeam(teamId);
        if (cat is not null && !string.Equals(cat.Tier, "exhibition", StringComparison.Ordinal))
        {
            string tier = cat.Tier is ("top8" or "rank_9_20" or "rank_21_40" or "rank_41_61") ? cat.Tier : "rank_41_61";
            return ("formal_61", tier);
        }

        // If NPC catalog is not loaded (e.g. local dev preview), fall back to ready submission check
        bool catalogLoaded = playground.GetNpcCatalog().Teams.Count > 0;
        if (!catalogLoaded && hasReadySubmission)
            return ("formal_61", "undisclosed");

        return ("other_registered", "other");
    }

    public static List<string> DeriveCanonicalModels(IReadOnlyList<string> rawModels)
    {
        var list = new List<string>();
        foreach (string m in rawModels)
        {
            string canonical = m switch
            {
                "Claude" => "Claude",
                "Gemini" => "Gemini",
                "GPT" => "GPT",
                "DeepSeek" => "DeepSeek",
                "Qwen" => "Qwen",
                "GLM" or "Kimi" or "MiniMax" or "OtherDomestic" => "GLM/Kimi/Doubao",
                "LocalOSS" => "LocalOSS",
                "None" => "None",
                _ => ""
            };
            if (canonical.Length > 0 && !list.Contains(canonical, StringComparer.Ordinal))
                list.Add(canonical);
        }
        return list;
    }

    public static List<string> DeriveCanonicalAiRoles(IReadOnlyDictionary<string, string> modules, string workflowLevel)
    {
        bool IsAiInvolved(string key) =>
            modules.TryGetValue(key, out string? v) &&
            v is ("human_logic_ai_code" or "ai_led_human_filter" or "agent_auto_loop");

        var roles = new List<string>();
        if (IsAiInvolved("protocol")) roles.Add("cpp_impl");
        if (IsAiInvolved("tactics")) roles.Add("tactics");
        if (IsAiInvolved("eval_tuning") || IsAiInvolved("nn_training")) roles.Add("offline_tuning");
        if (IsAiInvolved("packing")) roles.Add("packing");
        if (workflowLevel is ("L1_inline" or "L2_chat_pair" or "L3_agentic_ide" or "L4_autonomous_agent") && roles.Count == 0)
            roles.Add("debug");
        if (roles.Count == 0)
            roles.Add("none");
        return roles;
    }

    public static string CombineQualitativeNotes(AiSurveyResponseEntry e)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(e.BestHelpVsPitfall))
            parts.Add("[助力与翻车] " + e.BestHelpVsPitfall);
        if (!string.IsNullOrWhiteSpace(e.TrueDifferentiator))
            parts.Add("[拉开差距的分水岭] " + e.TrueDifferentiator);
        return string.Join("\n", parts);
    }

    public static string FormatModuleDivisionCompact(IReadOnlyDictionary<string, string> modules)
    {
        return string.Join(";", ModuleKeys.Select(k => $"{k}={(modules.TryGetValue(k, out var v) ? v : "not_applicable")}"));
    }

    public static string CsvCell(string? raw, bool neutralizeFormula = false)
    {
        string s = MultiNewlineBreakRe.Replace(raw ?? "", "\n");
        if (neutralizeFormula)
        {
            string trimmedStart = s.TrimStart(' ');
            if (trimmedStart.Length > 0 && trimmedStart[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
                s = "'" + s;
        }
        if (s.IndexOfAny([',', '"', '\n', '\r']) >= 0)
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    public byte[] BuildCsvExport(IReadOnlyList<(AiSurveyResponseEntry Entry, string Cohort, string RankTier)> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", [
            "Q1_workflow_level",
            "Q2_ai_code_share",
            "Q2b_rewrite_depth",
            "Q3_primary_models",
            "Q3_models_detail",
            "Q4_ai_roles",
            "Q4_module_division",
            "Q5_local_harness",
            "Q6_code_packing",
            "Q7_rank_tier",
            "Q8_qualitative_notes",
            "Q9_team_or_pr_ref",
            "calibration_opt_in",
            "cohort",
            "updated_utc"
        ]));

        foreach (var (e, cohort, rankTier) in rows)
        {
            var canonicalModels = DeriveCanonicalModels(e.PrimaryModels);
            var canonicalRoles = DeriveCanonicalAiRoles(e.ModuleDivision, e.WorkflowLevel);
            string notes = CombineQualitativeNotes(e);
            sb.AppendLine(string.Join(",", [
                CsvCell(e.WorkflowLevel),
                CsvCell(e.AiCodeShare),
                CsvCell(e.RewriteDepth),
                CsvCell(string.Join(";", canonicalModels)),
                CsvCell(string.Join(";", e.PrimaryModels)),
                CsvCell(string.Join(";", canonicalRoles)),
                CsvCell(FormatModuleDivisionCompact(e.ModuleDivision)),
                CsvCell(e.LocalHarness),
                CsvCell(e.CodePacking),
                CsvCell(rankTier),
                CsvCell(notes, neutralizeFormula: true),
                CsvCell(e.TeamName, neutralizeFormula: true),
                e.CalibrationOptIn ? "true" : "false",
                CsvCell(cohort),
                CsvCell(DateTime.SpecifyKind(e.UpdatedUtc, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture))
            ]));
        }

        byte[] bom = Encoding.UTF8.GetPreamble();
        byte[] body = Encoding.UTF8.GetBytes(sb.ToString());
        byte[] combined = new byte[bom.Length + body.Length];
        Buffer.BlockCopy(bom, 0, combined, 0, bom.Length);
        Buffer.BlockCopy(body, 0, combined, bom.Length, body.Length);
        return combined;
    }

    public byte[] BuildCanonicalJsonExport(IReadOnlyList<(AiSurveyResponseEntry Entry, string Cohort, string RankTier)> rows)
    {
        // Strictly adheres to surveys/schema/ai_survey_v1.json (additionalProperties: false, snake_case)
        var payload = rows.Select((item, idx) =>
        {
            var (e, _, rankTier) = item;
            return new
            {
                schema = "tsr-ai-survey-v1",
                source_channel = "anonymous_external",
                record_id = $"platform:{idx + 1}",
                workflow_level = e.WorkflowLevel,
                ai_code_share = e.AiCodeShare,
                rewrite_depth = e.RewriteDepth,
                primary_models = DeriveCanonicalModels(e.PrimaryModels),
                ai_roles = DeriveCanonicalAiRoles(e.ModuleDivision, e.WorkflowLevel),
                local_harness = e.LocalHarness,
                code_packing = e.CodePacking,
                rank_tier = rankTier,
                calibration_opt_in = e.CalibrationOptIn,
                interview_opt_in = false,
                team_or_pr_ref = e.TeamName,
                qualitative_notes = CombineQualitativeNotes(e)
            };
        }).ToArray();

        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOpts) + "\n");
    }

    private static string NormalizeText(string? raw, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string normalized = MultiNewlineBreakRe.Replace(raw.Trim(), "\n");
        return normalized.Length <= maxLen ? normalized : normalized[..maxLen];
    }
}
