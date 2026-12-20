using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public static class SubmissionPackageApi
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/submission-packages", async (HttpContext context, UserManager<ContestUser> users, IAntiforgery antiforgery, ContestDb db, ContestOperations operations) => {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
                var account = await users.GetUserAsync(context.User);
                if (account?.TeamId == null) return Results.Forbid();
                if (PracticeQuotaGuard.CheckSubmissionFreeze(context) is { } frozen)
                    return frozen;
                if (await PracticeQuotaGuard.CheckSubmissionQuotaAsync(context, db, account.TeamId, context.RequestAborted) is { } throttled)
                    return throttled;
                if (!context.Request.HasFormContentType) return Results.BadRequest(new { error = "请使用文件表单上传 ZIP 参赛包。" });
                var form = await context.Request.ReadFormAsync(context.RequestAborted);
                var file = form.Files.GetFile("package");
                if (form.Files.Count != 1 || file == null || !file.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    return Results.BadRequest(new { error = "请上传一个 ZIP 参赛包，表单字段为 package。" });
                if (file.Length > SubmissionPackage.MaximumArchiveBytes) return Results.BadRequest(new { error = "参赛包压缩后最多 544 KiB。" });
                await using var input = file.OpenReadStream();
                var package = await SubmissionPackage.ReadAsync(input, context.RequestAborted);
                using var source = new MemoryStream(package.Source);
                var result = await operations.SubmitAsync(account.TeamId, package.Manifest.Description, source, context.RequestAborted,
                    displayName: package.Manifest.Name, version: package.Manifest.Version, uploaderUserId: account.Id);
                return Results.Accepted("/api/submissions/" + result.Id, new { id = result.Id, teamId = result.TeamId, name = result.DisplayName,
                    version = result.Version, status = result.Status, sourceHash = result.SourceHash });
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "页面登录状态已更新，请刷新后重试。" }); }
            catch (ArgumentException error) { return Results.BadRequest(new { error = error.Message }); }
            catch (InvalidDataException) { return Results.BadRequest(new { error = "上传格式无效，请使用模板重新打包。" }); }
        }).RequireAuthorization().DisableAntiforgery();
    }
}
