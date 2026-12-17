using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;
using Npgsql;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using static Migrate.Guard;

namespace Migrate;

/// <summary>Schema is taken from an empty database built by all eight pinned R3 migrations, never by upgrading the source.</summary>
internal sealed class Baseline : IDisposable
{
    readonly SqliteConnection expected=new("Data Source=:memory:;Foreign Keys=True");
    public Table[] Tables {get;}
    readonly string[] migrationIds;
    public Baseline()
    {
        expected.Open();
        using var model = new ContestDb(new DbContextOptionsBuilder<ContestDb>().UseSqlite(expected).Options);
        model.Database.Migrate();
        migrationIds=model.Database.GetAppliedMigrations().ToArray();
        var entities=model.Model.GetEntityTypes().ToDictionary(t=>t.GetTableName()!);
        Tables=Rows.Order.Select(n=>{
            var e=entities[n];
            return new Table(n,e.GetProperties().OrderBy(p=>p.Name,StringComparer.Ordinal)
                .Select(p=>new Column(p.Name,Nullable.GetUnderlyingType(p.ClrType)??p.ClrType,p.IsNullable)).ToArray(),
                e.FindPrimaryKey()!.Properties.Select(p=>p.Name).ToArray());
        }).ToArray();
        Check(entities.Count==16 && Tables.Sum(t=>t.Columns.Length)==117 && migrationIds.Length==8
            && migrationIds.Last()=="20261216111000_PilotTeamDossierConsent","unexpected-pinned-baseline");
    }
    public void Dispose()=>expected.Dispose();
    static string Shape(SqliteConnection db,string query)
    {
        using var cmd=Query(db,query); using var r=cmd.ExecuteReader();
        var items=new List<string>();
        while(r.Read()) items.Add(string.Join("|",Enumerable.Range(0,r.FieldCount)
            .Select(i=>r.IsDBNull(i)?"<NULL>":r.GetValue(i).ToString())));
        return Hash(string.Join("\n",items.Order(StringComparer.Ordinal)));
    }
    public void CheckSQLite(SqliteConnection c)
    {
        Check(List(c,"PRAGMA integrity_check").SequenceEqual(new[]{"ok"}),"integrity_check");
        using(var q=Query(c,"PRAGMA foreign_key_check"))
        using(var r=q.ExecuteReader()) Check(!r.Read(),"foreign_key_check");
        Check(List(c,"SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\" ORDER BY \"MigrationId\"").SequenceEqual(migrationIds),"migration-id-drift");
        var extras=List(c,"SELECT name FROM sqlite_master WHERE type IN ('table','trigger','view') AND name NOT LIKE 'sqlite_%'")
            .Except(Rows.Order).Except(["__EFMigrationsHistory","__EFMigrationsLock"]);
        Check(!extras.Any(),"unmapped-schema-object");
        // Compare column types, defaults, PK positions, FK actions, index definitions and indexed collations.
        foreach(var table in Tables)
        {
            var q=Q(table.Name);
            foreach(string sql in new[]{
                $"PRAGMA table_xinfo({q})",
                $"PRAGMA foreign_key_list({q})",
                $"SELECT name,\"unique\",origin,partial FROM pragma_index_list('{table.Name}')",
                $"SELECT l.name,i.seqno,i.cid,i.name,i.desc,i.coll,i.key FROM pragma_index_list('{table.Name}') AS l JOIN pragma_index_xinfo(l.name) AS i",
                $"SELECT name,sql FROM sqlite_master WHERE type='index' AND tbl_name='{table.Name}' AND sql IS NOT NULL"})
                Check(Shape(expected,sql)==Shape(c,sql),"schema-drift:"+table.Name);
        }
    }
    // The snapshot includes any committed WAL pages; there is no File.Copy of a live contest.db.
    public SqliteConnection Snapshot(string folder)
    {
        string file=Path.Combine(folder,"contest.db");
        Inventory.Regular(file);
        foreach(var suffix in new[]{"-wal","-shm","-journal"}) if(File.Exists(file+suffix)) Inventory.Regular(file+suffix);
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource=file, Mode=SqliteOpenMode.ReadOnly, Pooling=false, DefaultTimeout=10 }.ToString());
        source.Open();
        Execute(source,"PRAGMA query_only=ON; PRAGMA trusted_schema=OFF");
        var copy=new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        try
        {
            copy.Open(); source.BackupDatabase(copy);
            Execute(copy,"PRAGMA query_only=ON; PRAGMA trusted_schema=OFF");
            CheckSQLite(copy); return copy;
        } catch {copy.Dispose();throw;}
    }
    public void WriteSQLite(string target,Rows data,SqliteConnection? exact)
    {
        Check(!File.Exists(target),"destination-db-exists");
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{
            DataSource=target,Pooling=false, ForeignKeys=true }.ToString());
        db.Open();
        (exact??expected).BackupDatabase(db);
        if(exact==null)
        {
            using var tx=db.BeginTransaction();
            data.Insert(db,tx,Tables);
            data.Compare(Rows.Read(db,Tables,tx));
            tx.Commit();
        }
        CheckSQLite(db);
        data.Compare(Rows.Read(db,Tables));
    }
    public static NpgsqlConnection PG()
    {
        var settings=new NpgsqlConnectionStringBuilder(ContestProvider.PostgresConnection()) {
            Pooling=false, SearchPath="public", Timeout=12, CommandTimeout=120 };
        Check(settings.Database!.StartsWith("r4_",StringComparison.Ordinal),"dedicated-pg-database-required-r4-prefix");
        var pg=new NpgsqlConnection(settings.ConnectionString);
        pg.Open();
        return pg;
    }
    public Rows ReadPG(Ledger? expectedLedger=null)
    {
        using var pg=PG();using var tx=pg.BeginTransaction(IsolationLevel.RepeatableRead);
        Execute(pg,"SET TRANSACTION READ ONLY",tx);
        var tables=List(pg,"SELECT table_name::text FROM information_schema.tables WHERE table_schema='public'",tx);
        Check(tables.Order().SequenceEqual(Rows.Order.Append("R4Migration").Order()),"postgres-table-drift");
        foreach(var table in Tables)
        {
            var cols=List(pg,$"SELECT column_name::text FROM information_schema.columns WHERE table_schema='public' AND table_name='{table.Name}'",tx);
            IEnumerable<string> names=table.Columns.Select(x=>x.Name);
            if(table.Name=="Teams") names=names.Append("NameKey");
            Check(cols.Order().SequenceEqual(names.Order()),"postgres-column-drift:"+table.Name);
        }
        var marker=List(pg,"SELECT \"SnapshotSha256\" FROM public.\"R4Migration\" WHERE \"SchemaVersion\"='r4-pg-1'",tx);
        Check(marker.Count==1 && (expectedLedger==null || expectedLedger.snapshotSha256==marker[0]),"postgres-unrecognized-migration");
        var markerColumns=List(pg,"SELECT column_name::text FROM information_schema.columns WHERE table_schema='public' AND table_name='R4Migration'",tx);
        Check(markerColumns.Order().SequenceEqual(new[]{"SchemaVersion","SnapshotSha256","RunId","Verdict"}.Order()),"postgres-marker-schema-drift");
        Check(List(pg,"SELECT \"RunId\" FROM public.\"R4Migration\"",tx).Count==1,"postgres-ambiguous-marker");
        if(expectedLedger!=null)
        {
            using var query=Query(pg,"SELECT count(*) FROM public.\"R4Migration\" WHERE \"RunId\"=@p0 AND \"Verdict\"=@p1",tx,
                                  expectedLedger.runId,expectedLedger.verdict);
            Check((long)query.ExecuteScalar()! == 1, "postgres-ledger-mismatch");
        }
        var rows=Rows.Read(pg,Tables,tx);
        tx.Commit();return rows;
    }
    public void WritePG(Rows rows,Ledger ledger)
    {
        using var pg=PG();
        using var model=new ContestDb(new DbContextOptionsBuilder<ContestDb>().UseNpgsql(pg).Options);
        string ddl=model.Database.GenerateCreateScript();
        using var tx=pg.BeginTransaction(IsolationLevel.Serializable);
        Execute(pg,"SELECT pg_advisory_xact_lock(1381253684, 1)",tx);
        Check(List(pg,"SELECT relname::text FROM pg_class c JOIN pg_namespace n ON c.relnamespace=n.oid WHERE n.nspname='public'",tx).Count==0,"postgres-target-must-be-empty");
        Execute(pg,ddl,tx);
        Execute(pg,"""
            CREATE TABLE public."R4Migration" (
              "SchemaVersion" text PRIMARY KEY,
              "SnapshotSha256" text NOT NULL,
              "RunId" text NOT NULL,
              "Verdict" text NOT NULL
            )
            """,tx);
        rows.Insert(pg,tx,Tables);
        rows.Compare(Rows.Read(pg,Tables,tx));
        Execute(pg,"""
            INSERT INTO public."R4Migration" VALUES ('r4-pg-1',@p0,@p1,@p2)
            """,tx,ledger.snapshotSha256,ledger.runId,ledger.verdict);
        tx.Commit();
    }
}
