using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.Json.Serialization;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform.Pages;

public sealed class ResultsModel(ContestDb db, UserManager<ContestUser> users, ContestPaths paths, IDataProtectionProvider protection) : PageModel
{
    public List<ContestMatch> Matches { get; private set; } = [];
    public Dictionary<string, string> Teams { get; private set; } = [];
    public ContestMatch? Selected { get; private set; }
    public TuringSignalRelay.RelaySeriesResult? Series { get; private set; }
    public string SpectatorToken { get; private set; } = "";
    public string? ViewerTeamId { get; private set; }
    public string[] FaultReasons { get; } = new string[3];
    public bool ResultUnavailable { get; private set; }
    public bool CanViewFullReplay => Selected != null && MatchPrivacy.CanReadFull(User, ViewerTeamId, Selected);
    private Dictionary<string, string> versionNames = [];

    public async Task<IActionResult> OnGetAsync(string? id)
    {
        var account = await users.GetUserAsync(User);
        ViewerTeamId = account?.TeamId;
        bool isJudge = User.IsInRole("Judge");
        if (!isJudge && string.IsNullOrEmpty(ViewerTeamId)) return Page();
        var allowed = db.Matches.AsNoTracking().Where(x =>
            isJudge ||
            x.TeamAId == ViewerTeamId ||
            (x.TeamBId == ViewerTeamId &&
                x.Kind != PlaygroundKinds.MysteryBox &&
                x.Kind != PlaygroundKinds.PlayerNpc &&
                x.Kind != PlaygroundKinds.OpenChallenge));
        if (isJudge)
        {
            Matches = await allowed.OrderByDescending(x => x.CreatedUtc).Take(100).ToListAsync();
        }
        else
        {
            var userRows = await allowed.Where(x => x.EventName != OfficialAiOperations.EvoHuntEvent).OrderByDescending(x => x.CreatedUtc).Take(90).ToListAsync();
            var huntRows = await allowed.Where(x => x.EventName == OfficialAiOperations.EvoHuntEvent).OrderByDescending(x => x.CreatedUtc).Take(10).ToListAsync();
            Matches = userRows.Concat(huntRows).OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id).Take(100).ToList();
        }
        Teams = await db.Teams.ToDictionaryAsync(x => x.Id, x => x.Name);
        if (id != null)
        {
            Selected = await allowed.SingleOrDefaultAsync(x => x.Id == id);
            if (Selected == null) return NotFound();
        }
        IEnumerable<ContestMatch> displayedMatches = Selected == null ? Matches : [Selected];
        versionNames = await MatchVersionLabels.LoadAsync(db,
            displayedMatches.SelectMany(x => new[] { x.TeamASubmissionId, x.TeamBSubmissionId }), HttpContext.RequestAborted);
        if (Selected == null) return Page();
        if (!isJudge && PlaygroundKinds.IsMysteryBox(Selected.Kind))
            return Redirect("/playground");
        if (Selected.Status == "completed")
        {
            try
            {
                var series = await ContestJson.ReadAsync<TuringSignalRelay.RelaySeriesResult>(paths.File(Selected.ResultDirectory, "series.result.json"), HttpContext.RequestAborted);
                if (series.totalScoreHalfPoints is not { Length: 2 } || series.games is not { Length: 2 } ||
                    series.games.Any(game => game?.result?.finalSnapshot?.scoreHalfPoints is not { Length: 2 }))
                    throw new InvalidDataException("Invalid match result.");
                Series = series;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or JsonException)
            {
                ResultUnavailable = true;
                return Page();
            }
            if (CanViewFullReplay) for (int game = 0; game < 2; game++) if (Series.games[game].forfeit)
            {
                try
                {
                    FaultReasons[game] = (await ContestJson.ReadAsync<ReplayTermination>(paths.File(Selected.ResultDirectory, "game-" + (game + 1), "relay.replay.json"), HttpContext.RequestAborted)).Reason ?? "";
                }
                catch (Exception error) when (error is IOException or InvalidDataException or JsonException)
                {
                    FaultReasons[game] = "故障详情暂时不可用。";
                }
            }
        }
        return Page();
    }
    public async Task<IActionResult> OnPostTokenAsync(string id)
    {
        var result = await OnGetAsync(id);
        if (Selected == null) return result;
        if (!CanViewFullReplay) return Forbid();
        SpectatorToken = protection.CreateProtector(MatchPrivacy.SnapshotProtector).ToTimeLimitedDataProtector().Protect(id, TimeSpan.FromHours(1));
        return Page();
    }
    public string SeatVersion(ContestMatch match, int seat)
    {
        if (!User.IsInRole("Judge") && seat == 1)
        {
            if (PlaygroundKinds.IsMysteryBox(match.Kind)) return "加密频段";
            if (PlaygroundKinds.IsOpenChallenge(match.Kind) &&
                PlaygroundKinds.TryParseOpenChallengeAnonAlias(match.RoundName, out _) &&
                ViewerTeamId != match.TeamBId)
                return "匿名版本";
        }
        return MatchVersionLabels.Get(versionNames, seat == 0 ? match.TeamASubmissionId : match.TeamBSubmissionId);
    }

    public string SeatName(ContestMatch match, int seat)
    {
        if (match.Kind == ContestMatch.SelfTestKind) return $"版本 {(seat == 0 ? "A" : "B")}：{SeatVersion(match, seat)}";
        if (match.Kind == OfficialAiOperations.Kind && seat == 1) return "官方 AI";
        if (!User.IsInRole("Judge") && seat == 1)
        {
            if (PlaygroundKinds.IsMysteryBox(match.Kind)) return $"盲盒对手 [{PlaygroundKinds.ParseMysteryRarity(match.RoundName)}]";
            if (PlaygroundKinds.IsOpenChallenge(match.Kind) &&
                PlaygroundKinds.TryParseOpenChallengeAnonAlias(match.RoundName, out var alias) &&
                ViewerTeamId != match.TeamBId)
                return PlaygroundKinds.FormatAnonName(alias);
        }
        return Teams.GetValueOrDefault(seat == 0 ? match.TeamAId : match.TeamBId, "未指定队伍");
    }

    public static string KindLabel(ContestMatch match) =>
        string.Equals(match.EventName, OfficialAiOperations.EvoHuntEvent, StringComparison.OrdinalIgnoreCase)
            ? "关主主动巡猎 · 不计榜"
            : KindLabel(match.Kind);
    public static string KindLabel(string kind) => kind switch
    {
        OfficialAiOperations.Kind => "挑战官方 AI",
        ContestMatch.SelfTestKind => "队内自测",
        "practice" => "跨队练习",
        PlaygroundKinds.OpenChallenge => "自动约战",
        PlaygroundKinds.PlayerNpc => "初赛影子",
        PlaygroundKinds.MysteryBox => "信号盲盒",
        _ => "正式赛"
    };
    public static string StatusLabel(string status) => status switch { "queued" => "等待评测", "running" => "正在比赛", "completed" => "评测完成", "failed" => "需要裁判处理", "disqualified" => "违规成绩作废", _ => status };
    public static string DecisionLabel(string decision) => decision switch {
        "total-score" => "按双局总分决胜", "best-game-score" => "按单局最高分决胜", "urgent-deliveries" => "按急报类送达数量决胜",
        "frontline-captures" => "按前线夺取次数决胜",
        "decisive-attack" => "攻防决胜：攻方完成突破", "decisive-defense" => "攻防决胜：守方守住时限",
        "participant-fault" => "选手故障判负", "draw" => "历史版本：按原规则平局", _ => decision };

    private sealed record ReplayTermination([property: JsonPropertyName("terminationReason")] string? Reason);
}
