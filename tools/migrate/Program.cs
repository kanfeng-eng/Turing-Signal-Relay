using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Npgsql;
using static Migrate.Guard;

namespace Migrate;

internal sealed record Ledger(
    string schema,string runId,string provider,string verdict,string snapshotSha256,
    string rowsSha256,string filesSha256,int files,long bytes,string operation,bool keyring,string sourceProvider);
internal sealed class Program
{
    const string Usage = """
        Migrate inspect --source <data root> --sandbox <sandbox root> [--postgres] [--fixture] [--include-keyring]
        Migrate import  --source <R3 data> --sandbox <sandbox root> --dest <new directory> [--postgres]
        Migrate verify  --source <R3 data> --sandbox <sandbox root> --dest <previous destination> [--postgres]
        Migrate reverse --source <R4 data> --sandbox <R4 sandbox> --dest <new R3 directory> [--postgres]
        --postgres uses TSR_POSTGRES (dedicated database named r4_*). It is the SOURCE for inspect, reverse or verify --reverse.
        For non-fixture import/reverse specify --expect-sha256 <snapshotSha256 from the reviewed source inspection>.
        --fixture is for synthetic data only; results CANNOT admit a worker. --include-keyring is explicit and private.
        Never pass a live writable source. No command updates the source, deploys, launches a worker or runs AI.
        """;
    static readonly JsonSerializerOptions json=new(){WriteIndented=true};
    static readonly StringComparison fs=OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
    static bool Overlaps(string a,string b)=>a.Equals(b,fs)||a.StartsWith(b+Path.DirectorySeparatorChar,fs)||b.StartsWith(a+Path.DirectorySeparatorChar,fs);
    static int Main(string[] args)
    {
        if(args.Length==0||args[0] is "-h" or "--help") {Console.WriteLine(Usage);return 0;}
        try {Run(args);return 0;}
        catch(Exception e)
        {
            // Do not echo SQL, paths, connection details, identifiers, field values or builder exception messages.
            var message=e switch {
                Rejected rejected=>rejected.Message,
                PostgresException pg=>"postgres-"+pg.SqlState,
                SqliteException sql=>"sqlite-"+sql.SqliteExtendedErrorCode,
                _=>e.GetType().Name
            };
            var call=new StackTrace(e,true).GetFrames().FirstOrDefault(f=>f.GetMethod()?.DeclaringType?.Namespace=="Migrate");
            Console.Error.WriteLine(JsonSerializer.Serialize(new { ok=false,code=message, location=call?.GetMethod()?.Name,line=call?.GetFileLineNumber()}));
            return 2;
        }
    }
    static void Run(string[] args)
    {
        string op=args[0];
        Check(op is "inspect" or "import" or "verify" or "reverse","unknown-command");
        var parsed=new Dictionary<string,string>();
        for(int i=1;i<args.Length;i++)
        {
            var k=args[i];
            Check(!parsed.ContainsKey(k),"duplicate-argument");
            if(k is "--postgres" or "--fixture" or "--include-keyring" or "--reverse") parsed[k]="true";
            else if(k is "--source" or "--sandbox" or "--dest" or "--expect-sha256")
            {
                Check(++i<args.Length&&!args[i].StartsWith("--",StringComparison.Ordinal),"missing-value");
                parsed[k]=args[i];
            }
            else throw new Rejected("unknown-argument");
        }
        string Arg(string k)=>parsed.TryGetValue(k,out var name)?name:throw new Rejected("missing:"+k);
        bool reverse=op=="reverse"||parsed.ContainsKey("--reverse");
        Check(!parsed.ContainsKey("--reverse")||op=="verify","reverse-flag-only-for-verify");
        bool pg=parsed.ContainsKey("--postgres"),fromPg=(reverse||op=="inspect")&&pg,toPg=!fromPg&&pg;
        bool fixture=parsed.ContainsKey("--fixture"),keys=parsed.ContainsKey("--include-keyring");
        Check(op!="inspect" || !parsed.ContainsKey("--dest")&&!parsed.ContainsKey("--expect-sha256"),"inspect-source-only");
        Check(fixture || (op is not "import" and not "reverse") || parsed.ContainsKey("--expect-sha256"), "source-fingerprint-required");
        string source=Inventory.Root(Arg("--source")),sandbox=Inventory.Root(Arg("--sandbox"));
        Check(!Overlaps(source,sandbox),"overlapping-roots");
        var watch=Stopwatch.StartNew();
        using var baseline=new Baseline();
        using var db=fromPg?null:baseline.Snapshot(source);
        Rows ReadSource() => fromPg?baseline.ReadPG():Rows.Read(db!,baseline.Tables);
        var rows=ReadSource();var files=new Inventory(source,sandbox,rows,fixture,keys);
        string fingerprint=Hash("tsr-migration-v1\n"+rows.Digest+"\n"+files.Digest);
        if(parsed.TryGetValue("--expect-sha256",out var pinned))
            Check(string.Equals(pinned,fingerprint,StringComparison.OrdinalIgnoreCase),"source-fingerprint-changed");
        var report=new Ledger("tsr-migration-v1",Guid.NewGuid().ToString("N"),toPg?"postgresql":"sqlite",fixture?"fixture":"verified",
            fingerprint,rows.Digest,files.Digest,files.Count,files.Bytes,reverse?"reverse":"import",keys,fromPg?"postgresql":"sqlite");
        void Print(string result) => Console.WriteLine(JsonSerializer.Serialize(new{
            ok=true,operation=op,result,sourceProvider=report.sourceProvider,
            targetProvider=op=="inspect"?null:report.provider,snapshotSha256=fingerprint,fixture,
            elapsedMs=watch.ElapsedMilliseconds,sourceSummary=rows.Summary,files=files.Count,bytes=files.Bytes,
            keyringCopied=op!="inspect"&&keys,sourceModified=false
        },json));
        if(op=="inspect"){Print("inspected");return;}
        var dest=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Arg("--dest")));
        var parent=Inventory.Root(Path.GetDirectoryName(dest)??throw new Rejected("destination-parent-required"));
        Check(!Overlaps(dest,source)&&!Overlaps(dest,sandbox),"overlapping-destination");
        void Verify(string root, bool checkReport)
        {
            Inventory.Root(root);
            var active=report;
            if(checkReport)
            {
                string ledger=Path.Combine(root,"migration-ledger.json");Inventory.Regular(ledger);
                var prior=JsonSerializer.Deserialize<Ledger>(File.ReadAllText(ledger));
                Check(prior!=null && prior==report with{runId=prior.runId},"destination-ledger-mismatch");
                active=prior!;
                files.VerifyManifest(root);
            }
            string data=Path.Combine(root,"data"),area=Path.Combine(root,"sandbox");
            using var destDb=toPg?null:baseline.Snapshot(Inventory.Root(data));
            var newRows=toPg?baseline.ReadPG(active):Rows.Read(destDb!,baseline.Tables);
            rows.Compare(newRows);
            files.Compare(new Inventory(data,area,newRows,fixture,keys));
        }
        if(Directory.Exists(dest)||op=="verify")
        {
            Check(Directory.Exists(dest),"destination-missing");
            Verify(dest,true);Print(op=="verify"?"identical":"already-identical");return;
        }
        Check(!File.Exists(dest),"destination-exists");
        var work=Path.Combine(parent,".r4-import-"+report.runId);
        Check(!Directory.Exists(work)&&!File.Exists(work),"staging-exists");
        if(OperatingSystem.IsWindows()) Directory.CreateDirectory(work);
        else Directory.CreateDirectory(work,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        var dstData=Path.Combine(work,"data");var dstSandbox=Path.Combine(work,"sandbox");
        files.CopyTo(dstData,dstSandbox);
        files.WriteManifest(work);
        // Source must still match the very same read-only snapshot before publishing.
        using(var fresh=fromPg?null:baseline.Snapshot(source))
        {
            var newSource=fromPg?baseline.ReadPG():Rows.Read(fresh!,baseline.Tables);
            rows.Compare(newSource);
            files.Compare(new Inventory(source,sandbox,newSource,fixture,keys));
        }
        if(toPg) baseline.WritePG(rows,report);
        else baseline.WriteSQLite(Path.Combine(dstData,"contest.db"),rows,db);
        Verify(work,false);
        // No verified ledger is visible at the desired path until all checks pass.
        File.WriteAllText(Path.Combine(work,"migration-ledger.json"),JsonSerializer.Serialize(report,json));
        Directory.Move(work,dest);
        Print("identical");
    }
}
