using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;
using TuringSignalRelay.Platform.Features;

namespace TuringSignalRelay.Platform.Pages;

public sealed class WorkspaceModel(
    ContestDb db,
    UserManager<ContestUser> users,
    ContestOperations operations,
    SubmissionHeatmapService heatmapService,
    DossierRegistrationService dossierService) : PageModel
{
    public List<Submission> Submissions { get; private set; } = [];
    public string TeamName { get; private set; } = "";
    public SubmissionHeatmapView? Heatmap { get; private set; }
    public DossierRegistration? SavedDossier { get; private set; }
    public string? DossierError { get; private set; }

    [BindProperty] public IFormFile? Source { get; set; }
    [BindProperty] public string Note { get; set; } = "";

    [BindProperty] public string DossierEmail { get; set; } = "";
    [BindProperty] public string DossierGitHubPr { get; set; } = "";
    [BindProperty] public bool AllowPublicHighlightAttribution { get; set; } = true;
    [BindProperty] public bool AllowDossierEmailDelivery { get; set; } = true;

    public async Task OnGetAsync()
    {
        await LoadStateAsync(populateDossierForm: true);
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var account = await users.GetUserAsync(User);
        if (account?.TeamId == null) return Forbid();
        if (Source == null || Source.FileName != "ai.cpp") ModelState.AddModelError("", "请选择名为ai.cpp的源文件。");
        if (ModelState.IsValid)
        {
            try
            {
                await using var input = Source!.OpenReadStream();
                await operations.SubmitAsync(account.TeamId, Note ?? "", input, HttpContext.RequestAborted);
                return RedirectToPage("/History");
            }
            catch (ArgumentException error) { ModelState.AddModelError("", error.Message); }
        }
        await LoadStateAsync(populateDossierForm: true);
        return Page();
    }

    public async Task<IActionResult> OnPostDossierAsync()
    {
        var account = await users.GetUserAsync(User);
        if (string.IsNullOrWhiteSpace(account?.TeamId)) return Forbid();
        string teamName = await db.Teams.AsNoTracking()
            .Where(x => x.Id == account.TeamId)
            .Select(x => x.Name)
            .SingleAsync(HttpContext.RequestAborted);

        try
        {
            await dossierService.SaveForTeamAsync(
                account.TeamId,
                teamName,
                account.Id,
                new DossierUpdateInput(
                    DossierEmail,
                    DossierGitHubPr,
                    AllowPublicHighlightAttribution,
                    AllowDossierEmailDelivery),
                HttpContext.RequestAborted);
            TempData["Message"] = "已保存本队结赛档案登记信息（邮箱与 PR 编号可随时回来更新）。";
            return RedirectToPage("/Index");
        }
        catch (ArgumentException error)
        {
            DossierError = error.Message;
            await LoadStateAsync(populateDossierForm: false);
            return Page();
        }
    }

    private async Task LoadStateAsync(bool populateDossierForm)
    {
        var account = await users.GetUserAsync(User);
        bool isJudge = User.IsInRole("Judge");
        TeamName = account?.TeamId == null ? "裁判账号" : (await db.Teams.SingleAsync(x => x.Id == account.TeamId)).Name;
        Submissions = await db.Submissions.AsNoTracking()
            .Where(x => isJudge || x.TeamId == account!.TeamId)
            .OrderByDescending(x => x.CreatedUtc)
            .Take(100)
            .ToListAsync();

        Heatmap = await heatmapService.BuildAsync(
            isJudge ? null : account?.TeamId,
            isJudge ? "全赛池提交活跃度" : TeamName,
            maxDays: 14,
            HttpContext.RequestAborted);

        if (!string.IsNullOrWhiteSpace(account?.TeamId))
        {
            SavedDossier = await dossierService.GetForTeamAsync(account.TeamId, HttpContext.RequestAborted);
            if (populateDossierForm && SavedDossier != null)
            {
                DossierEmail = SavedDossier.Email;
                DossierGitHubPr = SavedDossier.GitHubPrNumber?.ToString() ?? "";
                AllowPublicHighlightAttribution = SavedDossier.AllowPublicHighlightAttribution;
                AllowDossierEmailDelivery = SavedDossier.AllowDossierEmailDelivery;
            }
        }
    }

    public static string StatusLabel(string status) => status switch {
        "queued" => "等待编译", "compiling" => "正在编译", "ready" => "可参加比赛", "failed" => "编译失败", _ => status };
}
