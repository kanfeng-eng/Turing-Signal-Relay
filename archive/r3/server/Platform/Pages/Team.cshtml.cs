using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform.Pages;

public sealed class TeamModel(PlayerRegistration registration, UserManager<ContestUser> users,
    IWebHostEnvironment environment, IConfiguration configuration) : PageModel
{
    [BindProperty, Required(ErrorMessage = "请输入队伍名称。"), StringLength(80, ErrorMessage = "队伍名称不能超过 80 个字符。")]
    public string TeamName { get; set; } = "";

    public bool ShowCreateForm { get; private set; }
    private bool CanUseRegistration => Request.IsHttps || configuration.GetValue<bool>("Registration:AllowHttp") ||
        (environment.IsDevelopment() && HttpContext.Connection.RemoteIpAddress is IPAddress address && IPAddress.IsLoopback(address));

    public async Task OnGetAsync()
    {
        if (!CanUseRegistration || User.IsInRole("Judge")) return;
        ShowCreateForm = await users.GetUserAsync(User) is { TeamId: null };
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (!CanUseRegistration || User.IsInRole("Judge")) return Forbid();
        string? userId = users.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Forbid();
        ShowCreateForm = true;
        if (!ModelState.IsValid) return Page();
        var result = await registration.CreateTeamForAccountAsync(userId, TeamName, HttpContext.RequestAborted);
        if (result.Succeeded) return RedirectToPage("/Team");
        if (result.Errors.Any(error => error.Code == "HasTeam")) return StatusCode(StatusCodes.Status409Conflict);
        foreach (var error in result.Errors)
            ModelState.AddModelError(nameof(TeamName), error.Description);
        return Page();
    }

}
