using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;
using static Migrate.Guard;

namespace Migrate;

internal sealed class Rejected(string condition) : Exception(condition);
internal static class Guard
{
    public static void Check(bool ok,string why) { if (!ok) throw new Rejected(why); }
    public static string Q(string id) => "\"" + id.Replace("\"","\"\"") + "\"";
    public static string Digest(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    public static string Hash(string value) => Digest(Encoding.UTF8.GetBytes(value));
    public static DbCommand Query(DbConnection connection,string sql,DbTransaction? tx=null,params object?[] values)
    {
        var cmd = connection.CreateCommand(); cmd.Transaction=tx; cmd.CommandText=sql;
        for(int i=0;i<values.Length;i++)
        {
            var p=cmd.CreateParameter(); p.ParameterName="p"+i; p.Value=values[i]??DBNull.Value; cmd.Parameters.Add(p);
        }
        return cmd;
    }
    public static int Execute(DbConnection c,string sql,DbTransaction? tx=null,params object?[] values)
    {
        using var cmd=Query(c,sql,tx,values); return cmd.ExecuteNonQuery();
    }
    public static List<string> List(DbConnection c,string sql,DbTransaction? tx=null)
    {
        using var cmd=Query(c,sql,tx); using var r=cmd.ExecuteReader();
        var rows = new List<string>();
        while(r.Read()) rows.Add(r.GetString(0));
        return rows;
    }
}
internal record Column(string Name,Type Type,bool Nullable)
{
    public object? Read(DbDataReader r,int i, bool pg, string table)
    {
        var raw=r.GetValue(i);
        if(raw is DBNull){Check(Nullable,$"null-required:{table}.{Name}");return null;}
        if(Type==typeof(bool))
        {
            if(pg && raw is bool b) return b;
            if(!pg && raw is long n && (n==0 || n==1)) return n==1;
        }
        if(Type==typeof(int) && raw is int or long) return checked(Convert.ToInt32(raw));
        if(Type==typeof(long) && raw is long l) return l;
        if(Type==typeof(DateTime))
        {
            if(pg && raw is long ticks) return new DateTime(ticks, DateTimeKind.Utc);
            if(!pg && raw is string s &&
                DateTime.TryParseExact(s,["yyyy-MM-dd HH:mm:ss.FFFFFFF","yyyy-MM-ddTHH:mm:ss.FFFFFFF'Z'","yyyy-MM-dd HH:mm:ss.FFFFFFF'Z'","yyyy-MM-ddTHH:mm:ss.FFFFFFF"],
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var time)) return time;
        }
        if(Type==typeof(DateTimeOffset) && raw is string offset &&
           DateTimeOffset.TryParseExact(offset,["O","yyyy-MM-dd HH:mm:ss.FFFFFFFzzz","yyyy-MM-ddTHH:mm:ss.FFFFFFFzzz","yyyy-MM-ddTHH:mm:ss.FFFFFFF'Z'"],
              CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var dto)) return dto;
        if(Type==typeof(string) && raw is string str)
        {
            Check(!str.Contains('\0') && !str.Contains('\ufffd'),$"invalid-text:{table}.{Name}");
            return str;
        }
        throw new Rejected($"value-type:{table}.{Name}");
    }
    public static object? Encode(object? value,bool pg) => value switch
    {
        DateTime dt when pg => dt.Ticks,
        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString(pg?"O":"yyyy-MM-dd HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
        bool b when !pg => b?1:0,
        _=>value
    };
}
internal sealed record Table(string Name,Column[] Columns,string[] Keys)
{
    public int Pos(string name) => Array.FindIndex(Columns,x=>x.Name==name);
    public string ColumnNames=>string.Join(',',Columns.Select(x=>Q(x.Name)));
}
internal sealed record Row(Table Table,object?[] Fields)
{
    public object? this[string column] => Fields[Table.Pos(column)];
    public string Text(string column) => (string)(this[column]??"");
    // BinaryWriter length-prefixes UTF-8 strings; a separate tag distinguishes null and empty.
    public string Identity=>Fingerprint(Table.Keys.Select(k=>this[k]));
    public string Digest=>Fingerprint(Fields);
    static string Fingerprint(IEnumerable<object?> fields)
    {
        using var buffer = new MemoryStream(); using var w=new BinaryWriter(buffer);
        foreach(var value in fields) switch(value)
        {
            case null:w.Write((byte)0);break;
            case string s:w.Write((byte)1);w.Write(s);break;
            case int n:w.Write((byte)2);w.Write(n);break;
            case long l:w.Write((byte)3);w.Write(l);break;
            case bool b:w.Write((byte)4);w.Write(b);break;
            case DateTime d:w.Write((byte)5);w.Write(d.Ticks);break;
            case DateTimeOffset dto:w.Write((byte)6);w.Write(dto.Ticks);w.Write(dto.Offset.Ticks);break;
            default:throw new Rejected("unsupported-column-type");
        }
        return Guard.Digest(buffer.ToArray());
    }
}
internal sealed class Rows
{
    internal static readonly string[] Order = ["AspNetRoles","AspNetUsers","Teams","AspNetRoleClaims","AspNetUserClaims",
        "AspNetUserLogins","AspNetUserRoles","AspNetUserTokens","TeamMemberInvitations","Submissions",
        "PersonalHiddenAiVersions","SubmissionReviews","Matches","Artifacts","MatchInvitations","TeamDossierContacts"];
    readonly Dictionary<string,List<Row>> tables=new();
    public List<Row> this[string table]=>tables[table];
    public string Digest=>Hash(string.Join("\n",Order.Select(t=>t+":"+Hash(string.Join("",this[t].Select(x=>x.Identity+x.Digest).Order(StringComparer.Ordinal))))));
    public object Summary=>new {
        tables=Order.ToDictionary(n=>n,n=>this[n].Count),
        statuses=new[]{"Matches","Submissions","MatchInvitations"}.ToDictionary(t=>t,
            t=>this[t].GroupBy(x=>x.Text("Status")).ToDictionary(g=>g.Key,g=>g.Count())),
        earliestUtc=tables.Values.SelectMany(t=>t).SelectMany(r=>r.Fields).OfType<DateTime>().Cast<DateTime?>().Min(),
        latestUtc=tables.Values.SelectMany(t=>t).SelectMany(r=>r.Fields).OfType<DateTime>().Cast<DateTime?>().Max(),
        officialAi=this["Submissions"].Count(x=>x.Text("TeamId")==OfficialAiOperations.TeamId && x.Text("Status")=="ready" && x["ArchivedUtc"]==null)
    };
    public static Rows Read(DbConnection c, Table[] spec, DbTransaction? tx=null)
    {
        bool pg = c is not SqliteConnection;
        var result=new Rows();
        foreach(var table in spec)
        {
            var cells=result.tables[table.Name]=new();
            using var cmd=Query(c,$"SELECT {table.ColumnNames} FROM {Q(table.Name)}",tx);
            using var reader=cmd.ExecuteReader();
            while(reader.Read()) cells.Add(new(table,table.Columns.Select((col,i)=>col.Read(reader,i,pg,table.Name)).ToArray()));
            Check(cells.Select(x=>x.Identity).Distinct().Count()==cells.Count,"duplicate-key:"+table.Name);
        }
        result.Validate();
        return result;
    }

    void Validate()
    {
        Check(this["Teams"].GroupBy(x=>ContestProvider.FoldAscii(x.Text("Name").Trim()),StringComparer.Ordinal).All(g=>g.Count()==1),"duplicate-team-nocase-or-trim");
        var users=this["AspNetUsers"].ToDictionary(x=>x.Text("Id"));
        var teams=this["Teams"].ToDictionary(x=>x.Text("Id"));
        Check(!users.Values.Any(x=>x.Text("TeamId")==OfficialAiOperations.TeamId),"official-team-has-account");
        foreach(var team in teams.Values)
            if(team["CaptainUserId"] is string id) Check(users.TryGetValue(id,out var captain)&&captain.Text("TeamId")==team.Text("Id"),"captain-team-mismatch");
        var submissions=this["Submissions"].ToDictionary(x=>x.Text("Id"));
        var matches=this["Matches"].ToDictionary(x=>x.Text("Id"));
        foreach(var match in matches.Values)
            foreach(string side in new[]{"A","B"})
                Check(submissions.TryGetValue(match.Text("Team"+side+"SubmissionId"),out var sub)&&sub.Text("TeamId")==match.Text("Team"+side+"Id"),"match-team-version-mismatch");
        foreach(var inv in this["MatchInvitations"])
        {
            Check(submissions.TryGetValue(inv.Text("FromSubmissionId"),out var a)&&a.Text("TeamId")==inv.Text("FromTeamId"),"invitation-sender-team-mismatch");
            if(inv["ToSubmissionId"] is string bId) Check(submissions.TryGetValue(bId,out var b)&&b.Text("TeamId")==inv.Text("ToTeamId"),"invitation-recipient-team-mismatch");
            if(inv.Text("Status")=="accepted") Check(matches.TryGetValue(inv.Text("MatchId"),out var game)&&
                game.Text("TeamASubmissionId")==inv.Text("FromSubmissionId")&&game.Text("TeamBSubmissionId")==inv.Text("ToSubmissionId"),"accepted-invitation-mismatch");
        }
        Check(!this["Matches"].Any(m=>m.Text("Status")=="running")&&!this["Submissions"].Any(s=>s.Text("Status")=="compiling"),"not-drained");
    }
    public void Compare(Rows other)
    {
        foreach(var t in Order)
        {
            var src=this[t].ToDictionary(x=>x.Identity,x=>x.Digest);
            var dst=other[t].ToDictionary(x=>x.Identity,x=>x.Digest);
            int missing=src.Keys.Except(dst.Keys).Count(), extra=dst.Keys.Except(src.Keys).Count();
            int changed=src.Keys.Intersect(dst.Keys).Count(k=>src[k]!=dst[k]);
            Check(missing+extra+changed==0,$"row-diff:{t}:missing={missing}:extra={extra}:changed={changed}");
        }
    }
    public void Insert(DbConnection db, DbTransaction tx, Table[] spec)
    {
        bool pg=db is not SqliteConnection;
        foreach(var t in spec)
        {
            string sql=$"INSERT INTO {Q(t.Name)} ({t.ColumnNames}) VALUES ({string.Join(",",t.Columns.Select((_,i)=>"@p"+i))})";
            foreach(var row in this[t.Name])
            {
                var values=row.Fields.Select(v=>Column.Encode(v,pg)).ToArray();
                // Preserve all user fields, but insert the nullable team association after its captain exists.
                if(t.Name=="AspNetUsers") values[t.Pos("TeamId")]=null;
                Check(Execute(db,sql,tx,values)==1,"insert:"+t.Name);
            }
            if(t.Name=="Teams")
                foreach(var user in this["AspNetUsers"].Where(x=>x["TeamId"] is not null))
                    Check(Execute(db,"UPDATE \"AspNetUsers\" SET \"TeamId\"=@p0 WHERE \"Id\"=@p1",tx,user["TeamId"], user["Id"])==1,"user-team-restore");
        }
        if(pg) foreach(string t in new[]{"AspNetRoleClaims","AspNetUserClaims"})
            Execute(db,$"SELECT setval(pg_get_serial_sequence('{Q(t)}','Id'),GREATEST(1,COALESCE(MAX(\"Id\"),0)+1),false) FROM {Q(t)}",tx);
    }
}
