using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace TuringSignalRelay.Platform.Pages;

[Authorize(Roles = "Judge")]
public sealed class JudgeTeamModel : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? TeamId { get; set; }

    public void OnGet()
    {
        Response.Headers.CacheControl = "private, no-store";
    }
}
