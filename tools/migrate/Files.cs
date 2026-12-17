using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TuringSignalRelay.Evaluation;
using static Migrate.Guard;

namespace Migrate;

internal record Entry(string path,long bytes,string sha256);
internal sealed class Inventory
{
    readonly SortedDictionary<string,Entry> map=new(StringComparer.Ordinal);
    readonly HashSet<string> aliases=new(StringComparer.OrdinalIgnoreCase);
    readonly string data,sandbox;
    readonly bool fixture;
    public string Digest=>Hash(string.Join("\n",map.Values.Select(e=>JsonSerializer.Serialize(e))));
    public int Count=>map.Count;
    public long Bytes=>map.Values.Sum(e=>e.bytes);
    public void WriteManifest(string folder) =>
        File.WriteAllLines(Path.Combine(folder,"manifest.private.jsonl"),map.Values.Select(e=>JsonSerializer.Serialize(e)));

    public void VerifyManifest(string folder)
    {
        string manifest=Path.Combine(folder,"manifest.private.jsonl");
        Regular(manifest);
        Check(File.ReadLines(manifest).SequenceEqual(map.Values.Select(e=>JsonSerializer.Serialize(e))),"manifest-mismatch");
    }
    public static string Root(string path)
    {
        var full=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        DirectoryInfo? dir=new(full);
        for(;dir!=null;dir=dir.Parent)
        {
            Check(dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint)==0,"missing-or-linked-directory");
        }
        return full;
    }
    public static void Regular(string file)
    {
        Check(File.Exists(file) && (File.GetAttributes(file)&(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Device))==0,"missing-or-linked-file");
    }
    static void Segment(string value) =>
        Check(value.Length>0 && value is not "." and not ".." && !value.EndsWith('.') && !value.EndsWith(' ') &&
              value.IndexOfAny(['\\','/',':','\0'])<0 && !value.Any(char.IsControl),"unsafe-path");
    static string Relative(string path)
    {
        string normalized=path.Replace('\\','/');
        foreach(var part in normalized.Split('/')) Segment(part);
        return normalized;
    }
    static string Local(string data,string sandbox,string name)
    {
        bool isData=name.StartsWith("data/",StringComparison.Ordinal);
        Check(isData || name.StartsWith("sandbox/",StringComparison.Ordinal),"unexpected-root");
        return Path.Combine(isData?data:sandbox,Relative(name[(isData?5:8)..]));
    }
    static string FileHash(string path)
    {
        Regular(path);
        using var stream=File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
    Entry Require(string path,string? sha=null)
    {
        Check(map.ContainsKey(path),"required-file-missing:"+Path.GetFileName(path));
        var entry=map[path];
        if(sha!=null) Check(string.Equals(sha,entry.sha256,StringComparison.OrdinalIgnoreCase),"file-digest-mismatch:"+Path.GetFileName(path));
        return entry;
    }
    JsonElement Json(string name)
    {
        Check(Require(name).bytes<=64*1024*1024,"metadata-too-large");
        using var stream=File.OpenRead(Local(data,sandbox,name));using var doc=JsonDocument.Parse(stream);
        return doc.RootElement.Clone();
    }
    void Walk(string folder, string prefix, HashSet<string>? ids=null,int depth=0)
    {
        Check(depth<=16,"folder-depth");
        Root(folder);
        foreach(var path in Directory.EnumerateFileSystemEntries(folder))
        {
            string n=Path.GetFileName(path);
            Segment(n);
            string key=prefix+"/"+n;
            // No automatic resurrection of removed teams' submissions or abandoned folders.
            Check(aliases.Add(key),"case-collision");
            if(ids!=null) Check(ids.Contains(n)&&Directory.Exists(path),"orphan:"+prefix);
            Check(!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint),"symbolic-link");
            if(Directory.Exists(path)) {Walk(path,key,null,depth+1);continue;}
            Regular(path);
            map.Add(key,new Entry(key,new FileInfo(path).Length,FileHash(path)));
        }
    }
    public Inventory(string dataRoot,string sandboxRoot,Rows rows,bool fixtureMode,bool includeKeyring)
    {
        data=Root(dataRoot);sandbox=Root(sandboxRoot);fixture=fixtureMode;
        var ss=rows["Submissions"].Select(x=>x.Text("Id")).ToHashSet(StringComparer.Ordinal);
        var ms=rows["Matches"].Select(x=>x.Text("Id")).ToHashSet(StringComparer.Ordinal);
        foreach(string id in ss.Concat(ms)) Segment(id);
        foreach(var (path,tag,keys) in new[]{
            (Path.Combine(data,"submissions"),"data/submissions",ss),
            (Path.Combine(data,"matches"),"data/matches",ms),
            (Path.Combine(sandbox,"submissions"),"sandbox/submissions",ss)})
        {
            if(Directory.Exists(path)) Walk(path,tag,keys);
            else Check(!File.Exists(path),"missing-directory");
        }
        if(includeKeyring)
        {
            Walk(Path.Combine(data,"keys"),"data/keys");
            Check(map.Keys.Any(x=>x.StartsWith("data/keys/",StringComparison.Ordinal)),"empty-keyring");
            VerifyContacts(Path.Combine(data,"keys"),rows);
        }
        else Check(!rows["TeamDossierContacts"].Any(x=>x["ProtectedEmail"]!=null),"encrypted-data-needs-keyring");
        foreach(var v in rows["Submissions"]) CheckSubmission(v);
        var matches=rows["Matches"].ToDictionary(x=>x.Text("Id"));
        foreach(var a in rows["Artifacts"])
        {
            var id=a.Text("MatchId");
            string rel=Relative(a.Text("RelativePath"));
            Check(matches.TryGetValue(id,out var m)&&rel.StartsWith("matches/"+id+"/",StringComparison.Ordinal)
                  && rel.StartsWith(Relative(m.Text("ResultDirectory"))+"/",StringComparison.Ordinal),"artifact-owner-path");
            Check(Require("data/"+rel,a.Text("Sha256")).bytes==(long)a["Bytes"]!,"artifact-length");
        }
        foreach(var m in matches.Values) CheckMatch(m,rows["Artifacts"].Where(a=>a.Text("MatchId")==m.Text("Id")).ToList());
    }
    // The operator supplies only a trusted, separately protected R3 key ring, never participant files.
    // Validation never generates a key or displays, logs or persists a recovered address.
    static void VerifyContacts(string folder, Rows rows)
    {
        var encrypted=rows["TeamDossierContacts"].Where(x=>x["ProtectedEmail"]!=null).ToList();
        if(encrypted.Count==0) return;
        var services=new ServiceCollection();
        services.AddDataProtection().SetApplicationName("TuringSignalRelay.Contest")
            .PersistKeysToFileSystem(new DirectoryInfo(folder)).DisableAutomaticKeyGeneration();
        using var provider=services.BuildServiceProvider();
        var protector=provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("TSR.DossierContact.v1");
        try
        {
            foreach(var contact in encrypted)
                Check(!string.IsNullOrWhiteSpace(protector.Unprotect(contact.Text("ProtectedEmail"))),"protected-value-blank");
        } catch(Exception) { throw new Rejected("keyring-decryption-failed"); }
    }
    void CheckSubmission(Row v)
    {
        string id=v.Text("Id"),dir="data/submissions/"+id+"/",bin="sandbox/submissions/"+id+"/";
        var source=Require(dir+"ai.cpp",v.Text("SourceHash"));
        Check(source.bytes>0,"empty-source");
        if(v.Text("Status")!="ready") return;
        Check(Require(bin+"ai",v.Text("BinaryHash")).bytes>0,"empty-binary");
        var info=Json(dir+"compilation.json");
        Check(info.GetProperty("Success").GetBoolean()&&info.GetProperty("SourceHash").GetString()==v.Text("SourceHash")
            &&info.GetProperty("BinaryHash").GetString()==v.Text("BinaryHash")
            &&info.GetProperty("Compiler").GetString()==v.Text("Compiler"),"compilation-mismatch");
        if(fixture && !map.ContainsKey(bin+"compilation.json")) return;
        var compiled=Json(bin+"compilation.json");
        Check(compiled.GetProperty("success").GetBoolean()&&compiled.GetProperty("sourceHash").GetString()==v.Text("SourceHash")
            &&compiled.GetProperty("binaryHash").GetString()==v.Text("BinaryHash")
            &&compiled.GetProperty("compiler").GetString()==v.Text("Compiler")
            &&compiled.GetProperty("sdkHash").GetString()==info.GetProperty("SdkHash").GetString(),"sandbox-compiler-mismatch");
        foreach(string f in new[]{"sdkHash","compilePolicyHash","runPolicyHash"})
            Check(Regex.IsMatch(compiled.GetProperty(f).GetString()??"","^[a-fA-F0-9]{64}$"),"invalid-sandbox-digest");
        using var stream=File.OpenRead(Local(data,sandbox,bin+"ai")); var magic=new byte[4];
        Check(stream.Read(magic)==4 && magic.AsSpan().SequenceEqual(new byte[]{127,69,76,70}),"not-elf");
    }
    void CheckMatch(Row m,List<Row> artifacts)
    {
        string rel=m.Text("ResultDirectory");
        if(rel!="") Check(Relative(rel).StartsWith("matches/"+m.Text("Id")+"/",StringComparison.Ordinal),"match-path");
        if(m.Text("Status")!="completed") return;
        string dir="data/"+Relative(rel)+"/";
        var series=Json(dir+"series.result.json");
        Check(series.GetProperty("games").GetArrayLength()==2,"series-length");
        if(series.TryGetProperty("seriesRulesVersion",out var rules))
            Check(rules.GetString()==m.Text("SeriesRulesVersion"),"rules-version");
        bool third=series.TryGetProperty("decisiveGame",out var duel)&&duel.ValueKind==JsonValueKind.Object;
        void Registered(string name,string sub)
        {
            Check(artifacts.Any(a=>a.Text("Name")==name && "data/"+Relative(a.Text("RelativePath"))==dir+sub),"unregistered-artifact:"+name);
        }
        Registered("result","series.result.json");
        for(int n=1;n<=(third?3:2);n++)
        {
            string sub=$"game-{n}/";
            Registered("replay-"+n,sub+"relay.replay.json");
            foreach(string file in new[]{"relay.replay.json","relay.result.json","ai-0.stderr.txt","ai-1.stderr.txt"}) Require(dir+sub+file);
        }
    }
    public void CopyTo(string dstData,string dstSandbox)
    {
        foreach(string folder in new[]{"submissions","matches"}) Directory.CreateDirectory(Path.Combine(dstData,folder));
        Directory.CreateDirectory(Path.Combine(dstSandbox,"submissions"));
        foreach(var entry in map.Values)
        {
            var src=Local(data,sandbox,entry.path); var dst=Local(dstData,dstSandbox,entry.path);
            var parent=Path.GetDirectoryName(dst)!; Directory.CreateDirectory(parent);
            Root(Path.GetDirectoryName(src)!);Root(parent);Regular(src);
            // Do not preserve suid bits, ADS, ACLs or executable bits from the input. No binary is executed.
            using(var input=File.OpenRead(src))
            using(var output=new FileStream(dst,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {input.CopyTo(output);output.Flush(true);}
            if(!OperatingSystem.IsWindows()) File.SetUnixFileMode(dst,UnixFileMode.UserRead|UnixFileMode.UserWrite);
            Check(FileHash(dst)==entry.sha256,"copy-digest-mismatch");
        }
    }
    public void Compare(Inventory other)
    {
        int missing=map.Keys.Except(other.map.Keys).Count(),added=other.map.Keys.Except(map.Keys).Count();
        int modified=map.Keys.Intersect(other.map.Keys).Count(k=>map[k]!=other.map[k]);
        Check(missing+added+modified==0,$"files-diff:missing={missing}:extra={added}:changed={modified}");
    }
}
