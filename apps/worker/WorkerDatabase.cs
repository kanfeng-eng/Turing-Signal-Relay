using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Worker;

internal static class WorkerDatabase
{
    // PostgreSQL advisory locks are scoped to a database and one physical session.
    private const long OwnershipKey = 0x5453525F52345F57; // TSR_R4_W

    internal static async Task<NpgsqlConnection> OpenVerifiedPostgresAsync(
        WorkerAdmission admission, CancellationToken cancellation)
    {
        var settings = new NpgsqlConnectionStringBuilder(ContestProvider.PostgresConnection())
        {
            Pooling = false, Multiplexing = false, KeepAlive = 5
        };
        var connection = new NpgsqlConnection(settings.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellation);
            await using var check = connection.CreateCommand();
            check.CommandText = """
                SELECT count(*) FROM public."R4Migration"
                WHERE "SchemaVersion" = 'r4-pg-1'
                  AND "SnapshotSha256" = @snapshot AND "Verdict" = 'verified'
                """;
            check.Parameters.AddWithValue("snapshot", admission.SnapshotSha256);
            if (await check.ExecuteScalarAsync(cancellation) is not long n || n != 1)
                throw new InvalidDataException("PostgreSQL has no verified migration marker for this admission.");
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    internal static async Task<int> AcquirePostgresOwnershipAsync(
        NpgsqlConnection connection, CancellationToken cancellation)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT pg_try_advisory_lock(@key)";
        command.Parameters.AddWithValue("key", OwnershipKey);
        if (await command.ExecuteScalarAsync(cancellation) is not true)
            throw new InvalidOperationException("Another Worker already owns this PostgreSQL database.");
        return connection.ProcessID;
    }

    internal static async Task VerifySqliteReadOnlyAsync(ContestPaths paths, CancellationToken cancellation)
    {
        var readonlyConnection = new SqliteConnectionStringBuilder(paths.ConnectionString)
        {
            Mode = SqliteOpenMode.ReadOnly, Pooling = false
        };
        var options = new DbContextOptionsBuilder<ContestDb>().UseSqlite(readonlyConnection.ConnectionString).Options;
        using var readOnly = new ContestDb(options);
        if (!await readOnly.Database.CanConnectAsync(cancellation) ||
            (await readOnly.Database.GetPendingMigrationsAsync(cancellation)).Any())
            throw new InvalidOperationException("目标 SQLite 数据库未就绪。先完成迁移与核验。");
    }
}
