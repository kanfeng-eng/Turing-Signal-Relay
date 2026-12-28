using System.Data;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Worker;

internal sealed record WorkClaim(Submission? Submission, ContestMatch? Match);
internal sealed class EvaluationQueue(ContestDb db)
{
    internal async Task<WorkClaim?> ClaimAsync(DateTime now, CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var due=db.Matches.AsNoTracking().Where(m=>m.Status=="queued"&&m.Attempts<2&&(m.ScheduledUtc==null||m.ScheduledUtc<=now));
        DateTime yieldCutoff=now.AddSeconds(-45);
        var match=await Order(due.Where(m=>m.Kind=="finals"||m.Kind=="official"),yieldCutoff).FirstOrDefaultAsync(ct);
        if(match==null)
        {
            var build=await db.Submissions.AsNoTracking().Where(s=>s.Status=="queued"&&s.Attempts<2)
                .OrderBy(s=>s.CreatedUtc).ThenBy(s=>s.Id).FirstOrDefaultAsync(ct);
            if(build!=null)
            {
                if(!EvaluationAttemptPaths.HasSafeId(build.Id)) throw new InvalidDataException("Unsafe submission ID.");
                int claimed=await db.Submissions.Where(s=>s.Id==build.Id&&s.Status=="queued"&&s.Attempts==build.Attempts)
                    .ExecuteUpdateAsync(x=>x.SetProperty(y=>y.Status,"compiling").SetProperty(y=>y.Attempts,y=>y.Attempts+1),ct);
                if(claimed!=1)return null;
                await tx.CommitAsync(ct);
                build.Attempts++;build.Status="compiling";return new(build,null);
            }
            match=await Order(due,yieldCutoff).FirstOrDefaultAsync(ct);
        }
        if(match==null)return null;
        string relative=EvaluationAttemptPaths.Relative(match.Id,match.Attempts+1);
        var count=await db.Matches.Where(m=>m.Id==match.Id&&m.Status=="queued"&&m.Attempts==match.Attempts)
            .ExecuteUpdateAsync(x=>x.SetProperty(y=>y.Status,"running").SetProperty(y=>y.Attempts,y=>y.Attempts+1)
                .SetProperty(y=>y.ResultDirectory,relative),ct);
        if(count!=1)return null;
        await tx.CommitAsync(ct);
        match.Attempts++;match.Status="running";match.ResultDirectory=relative;
        return new(null,match);
    }

    static IOrderedQueryable<ContestMatch> Order(IQueryable<ContestMatch> query, DateTime yieldCutoff) =>
        query.OrderBy(x=>x.EventName!="finals-hotfix-smoke")
            .ThenBy(x=>x.EventName==OfficialAiOperations.EvoHuntEvent&&x.CreatedUtc>yieldCutoff)
            .ThenBy(x=>x.ScheduledUtc??x.CreatedUtc).ThenBy(x=>x.CreatedUtc).ThenBy(x=>x.Id);

    IQueryable<ContestMatch> Live(ContestMatch match)=>db.Matches.Where(x=>x.Id==match.Id && x.Status=="running" &&
        x.Attempts==match.Attempts && x.ResultDirectory==match.ResultDirectory);
    internal Task<bool> IneligibleAsync(ContestMatch m,CancellationToken ct)=>db.Teams.AnyAsync(
        x=>(x.Id==m.TeamAId||x.Id==m.TeamBId)&&x.Disqualified,ct);
    internal Task<int> ProgressAsync(ContestMatch match,string message,CancellationToken ct)=>
        Live(match).ExecuteUpdateAsync(x=>x.SetProperty(y=>y.Diagnostic,message),ct);
    internal async Task<bool> FinishAsync(ContestMatch match, PublishedAttempt? publication, string diagnostic,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        string status=publication!=null?"completed":match.Attempts<2?"queued":"failed";
        if(await IneligibleAsync(match,ct)) {
            status="disqualified"; diagnostic="关联队伍已被裁判取消参赛资格。";
        } else if(publication!=null) diagnostic=publication.Diagnostic;
        int affected=await Live(match).ExecuteUpdateAsync(x=>x.SetProperty(y=>y.Status,status)
            .SetProperty(y=>y.Diagnostic,diagnostic),ct);
        if(affected!=1) return false;
        if(status=="completed" && publication!=null)
        {
            db.Artifacts.AddRange(publication.Artifacts);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return true;
    }

    internal Task<int> FinishCompilationAsync(Submission job, CompilationResult? result,string fault,CancellationToken ct)
    {
        var active=db.Submissions.Where(x=>x.Id==job.Id&&x.Status=="compiling"&&x.Attempts==job.Attempts&&x.SourceHash==job.SourceHash);
        if(result==null)
        {
            string status=job.Attempts<2?"queued":"failed";
            return active.ExecuteUpdateAsync(x=>x.SetProperty(y=>y.Status,status).SetProperty(y=>y.Diagnostic,fault),ct);
        }
        string message=result.TimedOut?"编译超过30秒限制。\n"+result.Diagnostic:result.Diagnostic;
        string terminal=result.Success?"ready":"failed";
        return active.ExecuteUpdateAsync(x=>x.SetProperty(y=>y.Status,terminal).SetProperty(y=>y.BinaryHash,result.BinaryHash)
            .SetProperty(y=>y.Compiler,result.Compiler).SetProperty(y=>y.Diagnostic,message),ct);
    }
}
