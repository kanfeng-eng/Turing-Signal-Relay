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
        var allowed = db.Matches.AsNoTracking().Where(x => User.IsInRole("Judge") || x.TeamAId == account!.TeamId || x.TeamBId == account.TeamId);
        Matches = await allowed.OrderByDescending(x => x.CreatedUtc).Take(100).ToListAsync();
        Teams = await db.Teams.ToDictionaryAsync(x => x.Id, x => x.Name);
        if (id != null)
        {
            Selected = await allowed.SingleOrDefaultAsync(x => x.Id == id);
            if (Selected == null) return NotFound();
        }
        IEnumerable<ContestMatch> displayedMatches = Selected == null ? Matches : [Selected];
        string[] versionIds = displayedMatches.Where(x => x.Kind == ContestMatch.SelfTestKind)
            .SelectMany(x => new[] { x.TeamASubmissionId, x.TeamBSubmissionId }).Distinct().ToArray();
        if (versionIds.Length > 0)
            versionNames = await db.Submissions.AsNoTracking().Where(x => versionIds.Contains(x.Id))
                .Select(x => new { x.Id, x.DisplayName, x.Version })
                .ToDictionaryAsync(x => x.Id, x => string.Join(" · ", new[] { x.DisplayName, x.Version }.Where(value => !string.IsNullOrWhiteSpace(value))));
        if (Selected == null) return Page();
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
    public string SeatName(ContestMatch match, int seat)
    {
        if (match.Kind == OfficialAiOperations.Kind && seat == 1) return string.IsNullOrEmpty(match.RoundName) ? "官方 AI" : match.RoundName;
        if (match.Kind != ContestMatch.SelfTestKind)
            return Teams.GetValueOrDefault(seat == 0 ? match.TeamAId : match.TeamBId, "未指定队伍");
        string id = seat == 0 ? match.TeamASubmissionId : match.TeamBSubmissionId;
        string? name = versionNames.GetValueOrDefault(id);
        return $"版本 {(seat == 0 ? "A" : "B")} · {(string.IsNullOrEmpty(name) ? id[..Math.Min(8, id.Length)] : name)}";
    }

    public static string KindLabel(string kind) => kind switch { OfficialAiOperations.Kind => "挑战官方 AI", ContestMatch.SelfTestKind => "队内自测", "practice" => "跨队练习", _ => "正式赛" };
    public static string StatusLabel(string status) => status switch { "queued" => "等待评测", "running" => "正在比赛", "completed" => "评测完成", "failed" => "需要裁判处理", "disqualified" => "违规成绩作废", _ => status };
    public static string DecisionLabel(string decision) => decision switch {
        "total-score" => "按双局总分决胜", "best-game-score" => "按单局最高分决胜", "urgent-deliveries" => "按急报类送达数量决胜",
        "frontline-captures" => "按前线夺取次数决胜",
        "decisive-attack" => "攻防决胜：攻方完成突破", "decisive-defense" => "攻防决胜：守方守住时限",
        "participant-fault" => "选手故障判负", "draw" => "历史版本：按原规则平局", _ => decision };

    private sealed record ReplayTermination([property: JsonPropertyName("terminationReason")] string? Reason);
}
