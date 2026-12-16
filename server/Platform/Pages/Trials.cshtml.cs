using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TuringSignalRelay.Evaluation;
using TuringSignalRelay.Platform.Features;

namespace TuringSignalRelay.Platform.Pages;

public sealed class TrialsModel(
    UserManager<ContestUser> users,
    OfficialTrialService trials) : PageModel
{
    public TrialOverviewView Overview { get; private set; } = null!;
    public IReadOnlyList<JudgeBreakerDto> JudgeBreakers { get; private set; } = [];
    public bool IsJudge => User.IsInRole("Judge");
    public string? ErrorMessage { get; private set; }

    [BindProperty] public string? ArchiveSeasonLabel { get; set; }

    public async Task OnGetAsync()
    {
        var account = await users.GetUserAsync(User);
        if (IsJudge)
        {
            var (overview, judgeRows) = await trials.GetJudgeOverviewAsync(account?.TeamId, HttpContext.RequestAborted);
            Overview = overview;
            JudgeBreakers = judgeRows;
        }
        else
        {
            Overview = await trials.GetOverviewAsync(account?.TeamId, HttpContext.RequestAborted);
        }
    }

    public async Task<IActionResult> OnPostChallengeAsync(string botKey)
    {
        var account = await users.GetUserAsync(User);
        if (string.IsNullOrWhiteSpace(account?.TeamId)) return Forbid();
        try
        {
            var match = await trials.ChallengeBotAsync(botKey, account.TeamId, HttpContext.RequestAborted);
            TempData["Message"] = $"已发起官方试炼（对局 {match.Id}），评测完成后自动计入六维矩阵与破关榜。";
            return RedirectToPage("/Results", new { id = match.Id });
        }
        catch (ArgumentException error)
        {
            ErrorMessage = error.Message;
            await OnGetAsync();
            return Page();
        }
    }

    public async Task<IActionResult> OnPostArchiveSeasonAsync()
    {
        if (!IsJudge) return Forbid();
        string judgeId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "judge";
        var summary = await trials.ArchiveSeasonSnapshotAsync(ArchiveSeasonLabel, judgeId, HttpContext.RequestAborted);
        TempData["Message"] = $"已归档本赛季破关快照 {summary.FileName}（共记录 {summary.BreakerCount} 支破关队伍）。";
        return RedirectToPage("/Trials");
    }
}
