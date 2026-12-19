using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace TuringSignalRelay.Evaluation;

public sealed class SubmissionReviewService(ContestDb db, ContestPaths paths)
{
    public async Task ReviewAsync(string submissionId, string judgeId, string decision, string reason, CancellationToken cancellation)
    {
        if (decision is not ("approved" or "disqualified") || string.IsNullOrWhiteSpace(reason) || reason.Length > 2000)
            throw new ArgumentException("请选择复核结论并填写1—2000字的理由。");
        var submission = await db.Submissions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == submissionId, cancellation)
            ?? throw new ArgumentException("提交不存在。");
        SourceScan scan;
        try { scan = await SourceScanner.ReadScanAsync(paths, submission, cancellation); }
        catch (IOException error) { throw new ArgumentException("源码文件暂时不可用，请检查存储后再复核。", error); }
        catch (InvalidDataException error) { throw new ArgumentException("源码摘要异常，请检查原始文件。", error); }
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellation);
        db.SubmissionReviews.Add(new SubmissionReview { SubmissionId = submission.Id, SourceHash = submission.SourceHash,
            JudgeId = judgeId, Decision = decision, Reason = reason.Trim(), FindingsJson = JsonSerializer.Serialize(scan, ContestJson.Options) });
        if (decision == "disqualified")
        {
            if (submission.TeamId == OfficialAiOperations.TeamId)
                throw new ArgumentException("不能取消官方 AI 专用队伍的参赛资格。");
            var team = await db.Teams.SingleAsync(x => x.Id == submission.TeamId, cancellation);
            team.Disqualified = true;
            await db.Matches.Where(x => x.TeamAId == team.Id || x.TeamBId == team.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.Status, "disqualified").SetProperty(x => x.Diagnostic, "裁判已取消关联队伍参赛资格，原因见复核记录。"), cancellation);
        }
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
    }
}
