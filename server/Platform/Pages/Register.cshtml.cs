using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform.Pages;

[EnableRateLimiting("player-registration")]
public sealed class RegisterModel(PlayerRegistration registration, SignInManager<ContestUser> signIn, IWebHostEnvironment environment, IConfiguration configuration) : PageModel
{
    [BindProperty, Required(ErrorMessage = "请输入用户名。"), StringLength(64, MinimumLength = 3, ErrorMessage = "用户名须为 3–64 个字符。"),
     RegularExpression(@"^[A-Za-z0-9._-]+$", ErrorMessage = "用户名只能包含字母、数字、点、下划线或短横线。")]
    public string Username { get; set; } = "";

    [BindProperty, Required(ErrorMessage = "请输入密码。"), StringLength(256, MinimumLength = 12, ErrorMessage = "密码须为 12–256 个字符。")]
    public string Password { get; set; } = "";

    [BindProperty, Required(ErrorMessage = "请再次输入密码。"), Compare(nameof(Password), ErrorMessage = "两次输入的密码不一致。")]
    public string ConfirmPassword { get; set; } = "";

    [BindProperty, StringLength(80, ErrorMessage = "队伍名称不能超过 80 个字符。")]
    public string? TeamName { get; set; }

    public bool CanRegister => Request.IsHttps || configuration.GetValue<bool>("Registration:AllowHttp") ||
        (environment.IsDevelopment() && HttpContext.Connection.RemoteIpAddress is IPAddress address && IPAddress.IsLoopback(address));

    public IActionResult OnGet() => User.Identity?.IsAuthenticated == true ? RedirectToPage("/Index") : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToPage("/Index");
        if (!CanRegister) { Response.StatusCode = StatusCodes.Status403Forbidden; return Page(); }
        if (!ModelState.IsValid) return Page();

        var (result, user) = await registration.CreateAsync(Username, Password, TeamName, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                if (error.Code.StartsWith("Password", StringComparison.Ordinal))
                {
                    ModelState.AddModelError(nameof(Password), "请使用同时包含大小写字母、数字和符号的密码。");
                    break;
                }
            }
            foreach (var error in result.Errors.Where(error => !error.Code.StartsWith("Password", StringComparison.Ordinal)))
            {
                ModelState.AddModelError("", error.Code switch
                {
                    "DuplicateUserName" => "该用户名已被使用，请换一个。",
                    "InvalidUserName" => "用户名只能使用字母、数字、点、下划线或短横线。",
                    _ => error.Description
                });
            }
            return Page();
        }

        await signIn.SignInAsync(user!, isPersistent: false);
        TempData["Message"] = user!.TeamId == null ? "注册成功。若要加入队伍，请让队长邀请你。" : "注册成功，新队伍已创建。";
        return RedirectToPage("/Index");
    }
}
