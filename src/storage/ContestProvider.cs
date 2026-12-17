#nullable enable
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using System.Globalization;
using Npgsql;

namespace TuringSignalRelay.Evaluation;

/// <summary>One model and two explicitly separated stores. SQLite remains the R3 compatibility format.</summary>
public static class ContestProvider
{
    public static bool UsePostgres => Environment.GetEnvironmentVariable("TSR_POSTGRES") != null;
    public static string PostgresConnection()
    {
        var raw = Environment.GetEnvironmentVariable("TSR_POSTGRES");
        if (string.IsNullOrWhiteSpace(raw)) throw new InvalidOperationException("TSR_POSTGRES must specify an isolated database.");
        var settings = new NpgsqlConnectionStringBuilder(raw) { IncludeErrorDetail = false, LogParameters = false };
        if (string.IsNullOrWhiteSpace(settings.Host) || string.IsNullOrWhiteSpace(settings.Database))
            throw new InvalidOperationException("Set Host and Database explicitly.");
        return settings.ConnectionString;
    }
    public static void Configure(DbContextOptionsBuilder options, ContestPaths paths)
    {
        if (UsePostgres) options.UseNpgsql(PostgresConnection());
        else options.UseSqlite(paths.ConnectionString);
    }

    public static bool IsUniqueViolation(DbUpdateException error) =>
        error.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 or 1555 }
        or PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
    public static string FoldAscii(string name) => string.Create(name.Length, name, static (dst, src) =>
    {
        for (int i=0; i<src.Length; i++)
            dst[i] = src[i] is >= 'A' and <= 'Z' ? (char)(src[i]+32) : src[i];
    });
    public static IQueryable<Team> MatchingName(this DbSet<Team> teams, string normalized)
    {
        if (teams.GetService<ICurrentDbContext>().Context.Database.IsSqlite())
            return teams.Where(x => EF.Functions.Collate(x.Name,"NOCASE") == normalized);
        string key = FoldAscii(normalized);
        return teams.Where(x => EF.Property<string>(x, "NameKey") == key);
    }
    internal static void ConfigurePostgres(ModelBuilder b)
    {
        // DateTime fields in the contest model are UTC. Do not round to microseconds or use local time.
        var ticks = new ValueConverter<DateTime, long>(
            d => d.Ticks, t => new DateTime(t, DateTimeKind.Utc));
        var lockout = new ValueConverter<DateTimeOffset, string>(
            d => d.ToString("O", CultureInfo.InvariantCulture),
            s => DateTimeOffset.ParseExact(s, "O", CultureInfo.InvariantCulture, DateTimeStyles.None));
        foreach (var p in b.Model.GetEntityTypes().SelectMany(x=>x.GetProperties()))
        {
            var type = Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType;
            if (type == typeof(DateTime)) p.SetValueConverter(ticks);
            else if (type == typeof(DateTimeOffset)) p.SetValueConverter(lockout);
            // R3 max lengths were validation hints on SQLite, not permission to truncate old data.
            else if (type == typeof(string)) { p.SetColumnType("text"); p.SetCollation("C"); }
        }
        b.Entity<Team>().Property<string>("NameKey").HasColumnType("text").UseCollation("C")
            .HasComputedColumnSql("translate(\"Name\", 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz')", stored: true);
        b.Entity<Team>().HasIndex("NameKey").IsUnique();
        b.Entity<Submission>().HasIndex(x=>new {x.TeamId, x.CreatedUtc});
        b.Entity<ContestMatch>().HasIndex(x=>new {x.TeamAId, x.CreatedUtc});
        b.Entity<ContestMatch>().HasIndex(x=>new {x.TeamBId, x.CreatedUtc});
        b.Entity<MatchInvitation>().HasIndex(x=>new {x.Status, x.ExpiresUtc});
    }
}
