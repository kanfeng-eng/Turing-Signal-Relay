using System.Security.Cryptography;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Worker;

internal sealed record RecordedOutput(string Relative,long Bytes,string Sha256);
internal sealed record AttemptSeal(string Schema,string Binding,RecordedOutput[] Files);
internal sealed record PublishedAttempt(List<MatchArtifact> Artifacts,string Diagnostic);

internal sealed class AttemptPublication(ContestPaths paths)
{
    internal const string SealName="attempt.r4.json";
    static readonly string[] RoundFiles=["relay.replay.json","relay.result.json","snapshot.json","ai-0.stderr.txt",
        "ai-1.stderr.txt","ai.report.json","sandbox.audit.json"];
    static readonly string[] MysteryRoundFiles=["ai.report.json","sandbox.audit.json"];
    internal string Stage(ContestMatch m)=>EvaluationAttemptPaths.Stage(paths,m.Id,m.Attempts);
    internal string Final(ContestMatch m)
    {
        var expected=EvaluationAttemptPaths.Relative(m.Id,m.Attempts);
        if(m.ResultDirectory.Replace('\\','/')!=expected) throw new InvalidDataException("Evaluation directory does not match claim.");
        return paths.File(expected);
    }
    static void CheckPath(string path)
    {
        for(string? p=Path.GetFullPath(path);p!=null;p=Path.GetDirectoryName(p)){
            try { if(File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("Redirected attempt path."); }
            catch(FileNotFoundException){}
            catch(DirectoryNotFoundException){}
        }
    }
    static string Bind(ContestMatch m)=>ContestJson.Hash(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {
        m.Id,m.TeamAId,m.TeamBId,m.TeamASubmissionId,m.TeamBSubmissionId,m.Seed,m.SeriesRulesVersion,m.DecisiveAttackerTeam,m.Attempts
    }));
    internal string OpenStage(ContestMatch m)
    {
        var stage=Stage(m);
        CheckPath(stage);CheckPath(Final(m));
        if(Directory.Exists(stage)||File.Exists(stage)||Directory.Exists(Final(m))||File.Exists(Final(m)))
            throw new IOException("Attempt directory already exists.");
        Directory.CreateDirectory(stage);
        return stage;
    }
    static async Task<RecordedOutput> MeasureAsync(string folder,string relative,CancellationToken ct)
    {
        string source=Path.Combine(folder,relative);CheckPath(source);
        await using var stream=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan|FileOptions.Asynchronous);
        return new(relative,stream.Length,Convert.ToHexStringLower(await SHA256.HashDataAsync(stream,ct)));
    }
    static IReadOnlyList<string> Names(ContestMatch m, bool hasDecisive) =>
        PlaygroundKinds.IsMysteryBox(m.Kind)
            ? new[]{"series.result.json","mystery-commentary.json"}.Concat(Enumerable.Range(1,hasDecisive?3:2).SelectMany(n=>MysteryRoundFiles.Select(s=>$"game-{n}/{s}"))).ToArray()
            : new[]{"series.result.json"}.Concat(Enumerable.Range(1,hasDecisive?3:2).SelectMany(n=>RoundFiles.Select(s=>$"game-{n}/{s}"))).ToArray();
    static void CheckSeries(ContestMatch m,RelaySeriesResult s)
    {
        if(s.type!="relay-series-result"||s.games is not {Length:2}||s.games[0]?.result?.config?.seed!=m.Seed||
            s.games[1]?.result?.config?.seed!=m.Seed||s.seriesRulesVersion!=m.SeriesRulesVersion||
            s.decisiveAttackerTeam!=m.DecisiveAttackerTeam||s.status is not ("completed" or "forfeit" or "both-forfeit")||
            s.games[0].teamBySide is not [0,1]||s.games[1].teamBySide is not [1,0]||
            (s.decisiveGame!=null&&(s.decisiveGame.teamBySide is not {Length:2}||s.decisiveGame.teamBySide[0]!=m.DecisiveAttackerTeam||
                s.decisiveGame.teamBySide[1]!=1-m.DecisiveAttackerTeam)))
            throw new InvalidDataException("Result does not match the claimed match.");
    }
    internal async Task SealAsync(ContestMatch m,RelaySeriesResult summary,CancellationToken ct)
    {
        CheckSeries(m,summary);
        string stage=Stage(m);
        CheckPath(stage);
        string marker=Path.Combine(stage,SealName);
        if(File.Exists(marker))throw new IOException("Attempt is already sealed.");
        var entries=new List<RecordedOutput>();
        foreach(var file in Names(m, summary.decisiveGame!=null))entries.Add(await MeasureAsync(stage,file,ct));
        // Every included file has been closed by the sandbox/producer. The marker is
        // flushed before rename, and never served as a public asset.
        var seal=new AttemptSeal("tsr-attempt-r4-v1",Bind(m),entries.ToArray());
        string temporary=marker+".incomplete";
        await using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            await System.Text.Json.JsonSerializer.SerializeAsync(output,seal,cancellationToken:ct);
            output.Flush(true);
        }
        File.Move(temporary,marker);
    }
    async Task<PublishedAttempt?> ReadAsync(ContestMatch m,string folder,CancellationToken ct)
    {
        string marker=Path.Combine(folder,SealName);
        CheckPath(marker);
        if(!File.Exists(marker)) return null;
        if(new FileInfo(marker).Length>65536)throw new InvalidDataException("Oversized attempt evidence.");
        var seal=await ContestJson.ReadAsync<AttemptSeal>(marker,ct);
        if(seal.Schema!="tsr-attempt-r4-v1"||seal.Binding!=Bind(m)||seal.Files is not {Length:>0 and <=30})
            throw new InvalidDataException("Attempt evidence does not match the claim.");
        // Verify the digest before parsing the authoritative series.
        var exact=await MeasureAsync(folder,"series.result.json",ct);
        if(seal.Files[0]!=exact)throw new InvalidDataException("Published series digest mismatch.");
        var summary=await ContestJson.ReadAsync<RelaySeriesResult>(Path.Combine(folder,exact.Relative),ct);
        CheckSeries(m,summary);
        var names=Names(m, summary.decisiveGame!=null);
        if(!seal.Files.Select(x=>x.Relative).SequenceEqual(names))throw new InvalidDataException("Attempt file set mismatch.");
        foreach(var f in seal.Files.Skip(1))
            if(f!=await MeasureAsync(folder,f.Relative,ct))throw new InvalidDataException("Published artifact digest mismatch.");
        var artifacts=new List<MatchArtifact>();
        void Add(string n,RecordedOutput item)=>artifacts.Add(new MatchArtifact {
            MatchId=m.Id,Name=n,RelativePath=m.ResultDirectory.Replace('\\','/')+"/"+item.Relative,Bytes=item.Bytes,Sha256=item.Sha256 });
        Add("result",exact);
        if(PlaygroundKinds.IsMysteryBox(m.Kind))
        {
            Add("mystery-commentary",seal.Files.Single(f=>f.Relative=="mystery-commentary.json"));
            return new(artifacts,"加密盲盒结算完成。");
        }
        for(int game=1;game<=(summary.decisiveGame!=null?3:2);game++)
            Add("replay-"+game,seal.Files.Single(f=>f.Relative==$"game-{game}/relay.replay.json"));
        return new(artifacts,summary.status!="completed"?"评测完成，存在选手故障。":summary.decisiveGame!=null?"攻防决胜完成，已决出胜负。":"双局评测完成。");
    }
    internal async Task<PublishedAttempt?> RecoverAsync(ContestMatch m,CancellationToken ct)
    {
        string target=Final(m), source=Stage(m);
        CheckPath(target);CheckPath(source);
        if(Directory.Exists(target))
        {
            if(Directory.Exists(source)) throw new InvalidDataException("Both staged and published trees exist.");
            return await ReadAsync(m,target,ct);
        }
        if(!Directory.Exists(source))return null;
        var result=await ReadAsync(m,source,ct);
        if(result==null)return null;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        CheckPath(Path.GetDirectoryName(target)!);
        ct.ThrowIfCancellationRequested();
        // Same filesystem under TSR_DATA. EXDEV or an occupied target fails closed.
        Directory.Move(source,target);
        return result;
    }
}
