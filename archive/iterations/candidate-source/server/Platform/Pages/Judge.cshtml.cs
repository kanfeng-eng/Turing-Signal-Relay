using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform.Pages;

[Authorize(Roles = "Judge")]
public sealed class JudgeModel(ContestDb db, ContestOperations operations, ContestPaths paths, SubmissionReviewService reviews) : PageModel
{
    public List<Submission> Ready { get; private set; } = [];
    public Dictionary<string, string> Teams { get; private set; } = [];
    public List<Submission> RecentSubmissions { get; private set; } = [];
    public List<SubmissionReview> RecentReviews { get; private set; } = [];
    public Dictionary<string, SourceScan> Scans { get; } = [];
    public Dictionary<string, string> ScanErrors { get; } = [];
    [BindProperty] public string ReviewSubmissionId { get; set; } = "";
    [BindProperty] public string Decision { get; set; } = "approved";
    [BindProperty] public string ReviewReason { get; set; } = "";
    [BindProperty] public string FirstId { get; set; } = "";
    [BindProperty] public string SecondId { get; set; } = "";
    [BindProperty] public int Seed { get; set; } = 17;
    [BindProperty] public string RequestKey { get; set; } = Guid.NewGuid().ToString("N");
    public async Task OnGetAsync()
    {
        Ready = await db.Submissions.AsNoTracking().Where(x => x.Status == "ready" && x.ArchivedUtc == null && x.TeamId != OfficialAiOperations.TeamId && db.Teams.Any(team => team.Id == x.TeamId && !team.Disqualified)).OrderByDescending(x => x.CreatedUtc).ToListAsync();
        Teams = await db.Teams.ToDictionaryAsync(x => x.Id, x => x.Name);
        RecentSubmissions = await db.Submissions.AsNoTracking().Where(x => x.TeamId != OfficialAiOperations.TeamId).OrderByDescending(x => x.CreatedUtc).Take(20).ToListAsync();
        RecentReviews = await db.SubmissionReviews.AsNoTracking().OrderByDescending(x => x.CreatedUtc).Take(30).ToListAsync();
        foreach (var submission in RecentSubmissions)
        {
            try { Scans[submission.Id] = await SourceScanner.ReadScanAsync(paths, submission, HttpContext.RequestAborted); }
            catch (IOException) { ScanErrors[submission.Id] = "源码文件暂时不可用"; }
            catch (InvalidDataException) { ScanErrors[submission.Id] = "源码摘要异常，请检查原始文件"; }
        }
    }
    public async Task<IActionResult> OnPostReviewAsync()
    {
        try
        {
            await reviews.ReviewAsync(ReviewSubmissionId, User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value,
                Decision, ReviewReason, HttpContext.RequestAborted);
            TempData["Message"] = Decision == "disqualified" ? "复核结论已记录，该队伍相关比赛成绩已作废。" : "源码复核通过，结论已记录。";
            return RedirectToPage();
        }
        catch (ArgumentException error) { ModelState.AddModelError("", error.Message); }
        await OnGetAsync();
        return Page();
    }
    public async Task<IActionResult> OnPostMatchAsync()
    {
        if (!ModelState.IsValid) { await OnGetAsync(); return Page(); }
        try
        {
            var match = await operations.CreateMatchAsync(FirstId, SecondId, Seed, RequestKey, HttpContext.RequestAborted);
            return RedirectToPage("/Results", new { id = match.Id });
        }
        catch (ArgumentException error) { ModelState.AddModelError("", error.Message); }
        await OnGetAsync(); return Page();
    }
}
