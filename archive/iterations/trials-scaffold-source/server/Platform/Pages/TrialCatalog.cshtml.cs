using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace TuringSignalRelay.Platform.Pages;

public sealed class TrialCatalogModel(IConfiguration configuration) : PageModel
{
    public sealed record Slot(string Code, string Dimension, string Level);
    private static readonly string[] Dimensions = ["破阵", "星驿", "铁脊", "逆风", "奇正", "孤锋"];
    private static readonly string[] Levels = ["砥砺", "精锐", "宗师"];
    public IReadOnlyList<Slot> Slots { get; private set; } = [];

    public IActionResult OnGet()
    {
        Response.Headers.CacheControl = "private, no-store";
        if (!configuration.GetValue<bool>("TrialCatalog:Enabled")) return NotFound();
        if (!User.IsInRole("Judge")) return Forbid();
        Slots = Dimensions.SelectMany((dimension, i) => Levels.Select((level, j) =>
            new Slot($"D{i + 1:00}-T{j + 1}", dimension, level)))
            .Append(new Slot("BOSS", "赛季 Boss", "特别挑战")).ToArray();
        return Page();
    }
}
