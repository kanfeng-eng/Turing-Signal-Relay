#nullable enable
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed record FinalsLockInitialRequest(string SubmissionId);
public sealed record FinalsRevertRequest(bool RevertToBaseline);
public sealed record FinalsBindReplayRequest(string FileName, string? Note);
public sealed record FinalsPracticeAccessRequest(string Mode);

internal static class FinalsPortalApi
{
    internal static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/finals").RequireAuthorization();

        api.MapGet("/access", async (HttpContext ctx, ContestDb db, FinalsPortalService svc) =>
        {
            ctx.Response.Headers.CacheControl = "private, no-store";
            string uid = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
            bool isJudge = ctx.User.IsInRole("Judge");
            return Results.Ok(await svc.GetAccessAsync(db, uid, isJudge, ctx.RequestAborted));
        });

        api.MapGet("/me", async (HttpContext ctx, ContestDb db, FinalsPortalService svc) =>
        {
            ctx.Response.Headers.CacheControl = "private, no-store";
            string uid = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
            bool isJudge = ctx.User.IsInRole("Judge");
            return Results.Ok(await svc.GetTeamWorkspaceAsync(db, uid, isJudge, ctx.RequestAborted));
        });

        api.MapPost("/initial-lock", async (
            FinalsLockInitialRequest req,
            HttpContext ctx,
            IAntiforgery csrf,
            ContestDb db,
            FinalsPortalService svc) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx))
                return Results.BadRequest(new { error = "页面登录状态已更新，请刷新后重试。" });
            if (ctx.User.IsInRole("Judge"))
                return Results.Forbid();
            string uid = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
            try
            {
                await svc.LockInitialAsync(db, uid, req.SubmissionId, ctx.RequestAborted);
                return Results.Ok(await svc.GetTeamWorkspaceAsync(db, uid, false, ctx.RequestAborted));
            }
            catch (UnauthorizedAccessException ex) { return Results.Json(new { error = string.IsNullOrWhiteSpace(ex.Message) ? "无权操作决赛交稿。" : ex.Message }, statusCode: 403); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return Results.BadRequest(new { error = ex.Message }); }
        });

        api.MapPost("/initial-upload", async (
            HttpContext ctx,
            IAntiforgery csrf,
            ContestDb db,
            ContestOperations operations,
            FinalsPortalService svc) =>
        {
            try
            {
                await csrf.ValidateRequestAsync(ctx);
                if (ctx.User.IsInRole("Judge")) return Results.Forbid();
                string uid = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
                var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == uid, ctx.RequestAborted);
                if (user?.TeamId is not { Length: > 0 } teamId) return Results.Forbid();

                var store = svc.GetSnapshot();
                var finalists = await svc.ResolveFinalistTeamsAsync(db, store, ctx.RequestAborted);
                var hit = finalists.FirstOrDefault(f => string.Equals(f.Team.Id, teamId, StringComparison.Ordinal));
                if (hit.Team == null)
                    return Results.Json(new { error = "仅晋级总决赛的八强队伍可使用决赛专区上传通道。" }, statusCode: 403);

                store.Teams.TryGetValue(teamId, out var rec);
                bool overrideOpen = rec?.InitialOverrideOpen ?? false;
                if (FinalsPortalService.IsInitialFrozen(store, DateTime.UtcNow) && !overrideOpen)
                    return Results.BadRequest(new { error = "决赛初始版本已截稿封板，无法继续上传。" });

                bool isCaptain = string.IsNullOrEmpty(hit.Team.CaptainUserId) || string.Equals(hit.Team.CaptainUserId, uid, StringComparison.Ordinal);
                if (store.CaptainOnly && !isCaptain)
                    return Results.BadRequest(new { error = "当前设置为仅队长可提交决赛初始版本，请联系队长操作。" });

                var sub = await AcceptSingleOrPackageUploadAsync(ctx, operations, teamId, uid, ctx.RequestAborted);
                return Results.Accepted("/api/submissions/" + sub.Id, new
                {
                    id = sub.Id,
                    status = sub.Status,
                    sourceHash = sub.SourceHash,
                    message = "代码已接收并进入编译队列，编译变为「编译通过」后请在下方点击锁定为决赛初始出战版。"
                });
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "页面登录状态已更新，请刷新后重试。" }); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return Results.BadRequest(new { error = ex.Message }); }
        }).DisableAntiforgery();

        api.MapPost("/hotfix-submit", async (
            HttpContext ctx,
            IAntiforgery csrf,
            ContestDb db,
            ContestOperations operations,
            FinalsPortalService svc) =>
        {
            try
            {
                await csrf.ValidateRequestAsync(ctx);
                if (ctx.User.IsInRole("Judge")) return Results.Forbid();
                string uid = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
                var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == uid, ctx.RequestAborted);
                if (user?.TeamId is not { Length: > 0 } teamId) return Results.Forbid();

                // Strictly verifies Final-4 eligibility, open window (< HotfixEndUtc) and 10s fair cooldown.
                // Deliberately bypasses practice-freeze.json blockSubmissions so only Final-4 can submit during finals.
                svc.CheckHotfixUploadEligibility(teamId);

                int activeCompiling = await db.Submissions.CountAsync(
                    s => s.TeamId == teamId && (s.Status == "queued" || s.Status == "compiling"), ctx.RequestAborted);
                if (activeCompiling >= 2)
                    return Results.BadRequest(new { error = "为保障四强编译队列公平，每队最多同时有 2 个热修版本在编译中，请稍候。" });

                var sub = await AcceptSingleOrPackageUploadAsync(ctx, operations, teamId, uid, ctx.RequestAborted);
                await svc.RecordHotfixAttemptAsync(db, teamId, sub, user.UserName ?? uid, judgeProxy: false, ctx.RequestAborted);

                return Results.Accepted("/api/finals/me", new
                {
                    id = sub.Id,
                    status = sub.Status,
                    sourceHash = sub.SourceHash,
                    message = "热修版本已接收，正在进行 Linux GCC 编译与 30 秒官方基线烟测。"
                });
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "页面登录状态已更新，请刷新后重试。" }); }
            catch (UnauthorizedAccessException ex) { return Results.Json(new { error = ex.Message }, statusCode: 403); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return Results.BadRequest(new { error = ex.Message }); }
        }).DisableAntiforgery();

        api.MapPost("/hotfix-revert", async (
            FinalsRevertRequest req,
            HttpContext ctx,
            IAntiforgery csrf,
            ContestDb db,
            FinalsPortalService svc) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx))
                return Results.BadRequest(new { error = "页面登录状态已更新，请刷新后重试。" });
            if (ctx.User.IsInRole("Judge")) return Results.Forbid();
            string uid = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
            try
            {
                await svc.SetRevertToBaselineAsync(db, uid, req.RevertToBaseline, ctx.RequestAborted);
                return Results.Ok(await svc.GetTeamWorkspaceAsync(db, uid, false, ctx.RequestAborted));
            }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return Results.BadRequest(new { error = ex.Message }); }
        });

        api.MapGet("/replay-pack", async (HttpContext ctx, ContestDb db, FinalsPortalService svc) =>
        {
            ctx.Response.Headers.CacheControl = "private, no-store";
            var store = svc.GetSnapshot();
            bool isJudge = ctx.User.IsInRole("Judge");
            if (!isJudge)
            {
                string uid = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
                var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == uid, ctx.RequestAborted);
                if (user?.TeamId is not { Length: > 0 } teamId) return Results.Forbid();
                if (!store.Teams.TryGetValue(teamId, out var rec) || !rec.HotfixEligible) return Results.Forbid();
                string phase = FinalsPortalService.ComputeHotfixPhase(store, DateTime.UtcNow);
                if (phase is not ("open" or "grace" or "sealed")) return Results.Forbid();
            }

            var file = svc.GetReplayPackFile(store);
            if (file == null) return Results.NotFound(new { error = "裁判尚未绑定上半场回放压缩包。" });

            FileStream? stream = null;
            try
            {
                stream = new FileStream(file.Value.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
                string actualSha = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ctx.RequestAborted));
                if (!string.Equals(actualSha, file.Value.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                    return Results.Problem("回放包 SHA-256 校验失败，请联系裁判组。");
                stream.Position = 0;
                var result = Results.File(stream, "application/octet-stream", file.Value.FileName);
                stream = null;
                return result;
            }
            finally
            {
                if (stream != null) await stream.DisposeAsync();
            }
        });

        var judge = app.MapGroup("/api/judge/finals")
            .RequireAuthorization(policy => policy.RequireRole("Judge"));

        judge.MapGet("/overview", async (HttpContext ctx, ContestDb db, FinalsPortalService svc) =>
        {
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(await svc.GetJudgeOverviewAsync(db, ctx.RequestAborted));
        });

        judge.MapPost("/config", async (
            FinalsPortalConfigRequest req,
            HttpContext ctx,
            IAntiforgery csrf,
            ContestDb db,
            FinalsPortalService svc) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            svc.UpdateConfig(req);
            return Results.Ok(await svc.GetJudgeOverviewAsync(db, ctx.RequestAborted));
        });

        judge.MapPost("/teams/{teamId}", async (
            string teamId,
            FinalsTeamManageRequest req,
            HttpContext ctx,
            IAntiforgery csrf,
            ContestDb db,
            FinalsPortalService svc) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            string judgeName = ctx.User.Identity?.Name ?? "judge";
            try
            {
                await svc.JudgeUpdateTeamAsync(db, judgeName, teamId, req, ctx.RequestAborted);
                return Results.Ok(await svc.GetJudgeOverviewAsync(db, ctx.RequestAborted));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        judge.MapPost("/hotfix-control", async (
            FinalsHotfixControlRequest req,
            HttpContext ctx,
            IAntiforgery csrf,
            ContestDb db,
            FinalsPortalService svc) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            string judgeName = ctx.User.Identity?.Name ?? "judge";
            try
            {
                await svc.ControlHotfixAsync(db, judgeName, req, ctx.RequestAborted);
                return Results.Ok(await svc.GetJudgeOverviewAsync(db, ctx.RequestAborted));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        judge.MapPost("/teams/{teamId}/proxy-upload", async (
            string teamId,
            HttpContext ctx,
            IAntiforgery csrf,
            ContestDb db,
            ContestOperations operations,
            FinalsPortalService svc) =>
        {
            try
            {
                await csrf.ValidateRequestAsync(ctx);
                string judgeName = ctx.User.Identity?.Name ?? "judge";
                var sub = await AcceptSingleOrPackageUploadAsync(ctx, operations, teamId, uploaderUserId: null, ctx.RequestAborted);
                await svc.RecordHotfixAttemptAsync(db, teamId, sub, $"裁判代传:{judgeName}", judgeProxy: true, ctx.RequestAborted);
                return Results.Ok(await svc.GetJudgeOverviewAsync(db, ctx.RequestAborted));
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "请刷新页面后重试。" }); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).DisableAntiforgery();

        judge.MapPost("/replay-pack/bind", async (
            FinalsBindReplayRequest req,
            HttpContext ctx,
            IAntiforgery csrf,
            ContestDb db,
            FinalsPortalService svc) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            try
            {
                await svc.BindReplayPackAsync(req.FileName, req.Note, ctx.RequestAborted);
                return Results.Ok(await svc.GetJudgeOverviewAsync(db, ctx.RequestAborted));
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        judge.MapPost("/replay-pack/upload", async (
            HttpContext ctx,
            IAntiforgery csrf,
            ContestDb db,
            FinalsPortalService svc) =>
        {
            try
            {
                await csrf.ValidateRequestAsync(ctx);
                if (!ctx.Request.HasFormContentType) return Results.BadRequest(new { error = "请使用表单上传回放包。" });
                var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
                var file = form.Files.GetFile("file");
                if (file == null || file.Length <= 0) return Results.BadRequest(new { error = "请选择非空 .zip 或 .tar.gz 回放包。" });
                await using var stream = file.OpenReadStream();
                await svc.SaveUploadedReplayPackAsync(file.FileName, stream, form["note"].ToString(), ctx.RequestAborted);
                return Results.Ok(await svc.GetJudgeOverviewAsync(db, ctx.RequestAborted));
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "请刷新页面后重试。" }); }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        }).DisableAntiforgery();

        judge.MapGet("/export.csv", async (HttpContext ctx, ContestDb db, FinalsPortalService svc) =>
        {
            ctx.Response.Headers.CacheControl = "private, no-store";
            var (csv, _) = await svc.BuildExportsAsync(db, ctx.RequestAborted);
            return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", "finals-2026-roster.csv");
        });

        judge.MapGet("/export.json", async (HttpContext ctx, ContestDb db, FinalsPortalService svc) =>
        {
            ctx.Response.Headers.CacheControl = "private, no-store";
            var (_, payload) = await svc.BuildExportsAsync(db, ctx.RequestAborted);
            return Results.Ok(payload);
        });

        judge.MapGet("/practice-access", (HttpContext ctx, ContestPaths paths) =>
        {
            ctx.Response.Headers.CacheControl = "private, no-store";
            var cfg = PracticeQuotaGuard.ReadFreezeConfig(paths);
            return Results.Ok(new
            {
                mode = PracticeQuotaGuard.DescribePracticeAccessMode(cfg),
                paused = cfg.Paused,
                allowFinalistsPractice = cfg.AllowFinalistsPractice,
                blockSubmissions = cfg.BlockSubmissions,
                message = cfg.Message ?? ""
            });
        });

        judge.MapPost("/practice-access", async (
            FinalsPracticeAccessRequest req,
            HttpContext ctx,
            IAntiforgery csrf,
            ContestPaths paths) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx))
                return Results.BadRequest(new { error = "请刷新页面后重试。" });
            string mode = (req.Mode ?? "").Trim().ToLowerInvariant();
            if (mode is not ("finalists_only" or "lock_all" or "open_all"))
                return Results.BadRequest(new { error = "无效的对局权限模式。" });

            var cfg = PracticeQuotaGuard.ReadFreezeConfig(paths);
            if (mode == "finalists_only")
            {
                cfg.Paused = true;
                cfg.AllowFinalistsPractice = true;
                cfg.BlockSubmissions = true;
                cfg.Message = "当前为总决赛保障时段，仅开放决赛八强队伍进行练习与自测对局；非八强暂暂停对局以保障赛事算力。";
                cfg.SubmissionMessage = "常规代码提交已封板。晋级总决赛四强队伍在中场热修窗口开启后，请通过左侧「总决赛专区」提交热修版本。";
            }
            else if (mode == "lock_all")
            {
                cfg.Paused = true;
                cfg.AllowFinalistsPractice = false;
                cfg.BlockSubmissions = true;
                cfg.Message = "总决赛正式评测进行中，全站已暂时暂停练习与自测对局，全力保障正式赛与四强热修烟测。";
                cfg.SubmissionMessage = "常规代码提交已封板。晋级总决赛四强队伍在中场热修窗口开启后，请通过左侧「总决赛专区」提交热修版本。";
            }
            else
            {
                cfg.Paused = false;
                cfg.AllowFinalistsPractice = true;
                cfg.BlockSubmissions = false;
                cfg.Message = "";
                cfg.SubmissionMessage = "";
            }
            PracticeQuotaGuard.WriteFreezeConfig(paths, cfg);
            return Results.Ok(new
            {
                mode = PracticeQuotaGuard.DescribePracticeAccessMode(cfg),
                paused = cfg.Paused,
                allowFinalistsPractice = cfg.AllowFinalistsPractice,
                blockSubmissions = cfg.BlockSubmissions,
                message = cfg.Message ?? ""
            });
        });
    }

    private static async Task<Submission> AcceptSingleOrPackageUploadAsync(
        HttpContext ctx,
        ContestOperations operations,
        string teamId,
        string? uploaderUserId,
        CancellationToken ct)
    {
        if (!ctx.Request.HasFormContentType)
            throw new ArgumentException("请使用表单上传 ai.cpp 或 ZIP 参赛包。");
        var form = await ctx.Request.ReadFormAsync(ct);
        var file = form.Files.GetFile("file") ?? form.Files.GetFile("source") ?? form.Files.GetFile("package");
        if (form.Files.Count != 1 || file == null || file.Length <= 0)
            throw new ArgumentException("请上传单个非空的 ai.cpp 或 .zip 参赛包。");

        bool isZip = file.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        if (!isZip && file.FileName != "ai.cpp")
            throw new ArgumentException("单文件上传时文件名必须严格为 ai.cpp，或上传 .zip 参赛包。");

        if (isZip)
        {
            if (file.Length > SubmissionPackage.MaximumArchiveBytes)
                throw new ArgumentException("参赛包压缩后最多 544 KiB。");
            await using var input = file.OpenReadStream();
            var parsed = await SubmissionPackage.ReadAsync(input, ct);
            using var source = new MemoryStream(parsed.Source, writable: false);
            return await operations.SubmitAsync(
                teamId,
                parsed.Manifest.Description,
                source,
                ct,
                displayName: parsed.Manifest.Name,
                version: parsed.Manifest.Version,
                uploaderUserId: uploaderUserId);
        }
        else
        {
            if (file.Length > SubmissionPackage.MaximumSourceBytes)
                throw new ArgumentException("ai.cpp 源码最多 512 KiB。");
            string note = form["note"].ToString().Trim();
            await using var input = file.OpenReadStream();
            return await operations.SubmitAsync(
                teamId,
                note,
                input,
                ct,
                uploaderUserId: uploaderUserId);
        }
    }
}
