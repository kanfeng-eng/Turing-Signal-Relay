using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform.Features;

public sealed record MatchInvitationRecord(
    string Id,
    string FromTeamId,
    string ToTeamId,
    string FromSubmissionId,
    string? SourceMatchId,
    string Status,
    string? CreatedMatchId,
    DateTime CreatedUtc,
    DateTime UpdatedUtc);

public sealed record RematchOutcome(
    string Kind,
    string Message,
    string? MatchId = null,
    string? InvitationId = null);

/// <summary>
/// One-click Rematch ("再来一次") service backed by an isolated sidecar SQLite database
/// (Data/features/rematch.db) so ContestDb requires zero schema migrations.
/// Supports Judge direct rematch, Team vs Official AI immediate re-challenge (same examiner submission),
/// and Team vs Human invitation creation with strict pending-duplicate guard.
/// </summary>
public sealed class RematchService(
    ContestDb db,
    ContestOperations operations,
    ContestPaths paths,
    OfficialTrialService trials)
{
    private static readonly SemaphoreSlim InitGate = new(1, 1);
    private static volatile bool _initialized;

    private string DbPath => paths.File("features", "rematch.db");
    private string ConnectionString => new SqliteConnectionStringBuilder { DataSource = DbPath, DefaultTimeout = 15 }.ToString();

    private async Task EnsureSchemaAsync(CancellationToken ct)
    {
        if (_initialized) return;
        await InitGate.WaitAsync(ct);
        try
        {
            if (_initialized) return;
            Directory.CreateDirectory(paths.File("features"));
            await using var conn = new SqliteConnection(ConnectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode=WAL;
                CREATE TABLE IF NOT EXISTS MatchInvitations (
                    Id TEXT PRIMARY KEY,
                    FromTeamId TEXT NOT NULL,
                    ToTeamId TEXT NOT NULL,
                    FromSubmissionId TEXT NOT NULL,
                    SourceMatchId TEXT NULL,
                    Status TEXT NOT NULL,
                    CreatedMatchId TEXT NULL,
                    CreatedUtc TEXT NOT NULL,
                    UpdatedUtc TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_MatchInvitations_PairStatus
                    ON MatchInvitations (FromTeamId, ToTeamId, Status);
                CREATE INDEX IF NOT EXISTS IX_MatchInvitations_ToStatus
                    ON MatchInvitations (ToTeamId, Status, CreatedUtc);
                """;
            await cmd.ExecuteNonQueryAsync(ct);
            _initialized = true;
        }
        finally { InitGate.Release(); }
    }

    public async Task<IReadOnlyList<MatchInvitationRecord>> ListPendingForTeamAsync(string? teamId, bool isJudge, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        if (!isJudge && string.IsNullOrWhiteSpace(teamId)) return [];

        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        if (isJudge)
        {
            cmd.CommandText = """
                SELECT Id, FromTeamId, ToTeamId, FromSubmissionId, SourceMatchId, Status, CreatedMatchId, CreatedUtc, UpdatedUtc
                FROM MatchInvitations
                WHERE Status = 'pending'
                ORDER BY CreatedUtc DESC
                LIMIT 50;
                """;
        }
        else
        {
            cmd.CommandText = """
                SELECT Id, FromTeamId, ToTeamId, FromSubmissionId, SourceMatchId, Status, CreatedMatchId, CreatedUtc, UpdatedUtc
                FROM MatchInvitations
                WHERE Status = 'pending' AND (FromTeamId = $team OR ToTeamId = $team)
                ORDER BY CreatedUtc DESC
                LIMIT 50;
                """;
            cmd.Parameters.AddWithValue("$team", teamId!);
        }

        var list = new List<MatchInvitationRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            list.Add(ReadRow(reader));
        return list;
    }

    public async Task<RematchOutcome> RematchFromMatchAsync(
        string matchId,
        string? actorTeamId,
        bool isJudge,
        CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        var match = await db.Matches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == matchId, ct)
            ?? throw new ArgumentException("未找到该历史对局。");

        if (!isJudge && actorTeamId != match.TeamAId && actorTeamId != match.TeamBId)
            throw new UnauthorizedAccessException("无权对该场对局发起再来一次。");

        // 1. Judge: immediately schedule a fresh match using latest ready submissions (fallback to original).
        if (isJudge)
        {
            string subA = await ResolveLatestReadyAsync(match.TeamAId, match.TeamASubmissionId, ct);
            string subB = await ResolveLatestReadyAsync(match.TeamBId, match.TeamBSubmissionId, ct);
            var created = await operations.CreateMatchAsync(subA, subB, NextSeed(), Guid.NewGuid().ToString("N"), ct);
            return new RematchOutcome("match", $"已以双方最新可用版本重新安排对局 {created.Id}。", MatchId: created.Id);
        }

        string ownTeamId = actorTeamId!;
        bool actorIsA = match.TeamAId == ownTeamId;
        string opponentTeamId = actorIsA ? match.TeamBId : match.TeamAId;
        string opponentOriginalSubId = actorIsA ? match.TeamBSubmissionId : match.TeamASubmissionId;

        var ownLatest = await db.Submissions.AsNoTracking()
            .Where(x => x.TeamId == ownTeamId && x.Status == "ready")
            .OrderByDescending(x => x.CreatedUtc)
            .FirstOrDefaultAsync(ct)
            ?? throw new ArgumentException("本队暂无已通过编译的可用版本，请先上传 ai.cpp。");

        // 2. Team vs Official AI: immediately re-challenge the exact same official examiner submission!
        if (trials.IsOfficialTeam(opponentTeamId, opponentOriginalSubId))
        {
            int activeCount = await db.Matches.CountAsync(
                x => (x.TeamAId == ownTeamId || x.TeamBId == ownTeamId) && (x.Status == "queued" || x.Status == "running"),
                ct);
            if (activeCount >= 2)
                throw new ArgumentException("本队当前已有 2 场正在排队或评测中的对局，请等待完成后再发起再来一次。");

            var oppSub = await db.Submissions.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == opponentOriginalSubId && x.Status == "ready", ct)
                ?? throw new ArgumentException("该官方基准体当前未处于可评测状态。");

            var created = await operations.CreateMatchAsync(ownLatest.Id, oppSub.Id, NextSeed(), Guid.NewGuid().ToString("N"), ct);
            return new RematchOutcome("match", $"已使用我方最新版本向同一官方考官发起再来一次（对局 {created.Id}）。", MatchId: created.Id);
        }

        // 3. Team vs Human Opponent: create MatchInvitation with strict pending-duplicate guard.
        if (await db.Teams.AnyAsync(x => x.Id == opponentTeamId && x.Disqualified, ct))
            throw new ArgumentException("对方队伍当前不可约战。");

        string? existingId = await FindPendingPairAsync(ownTeamId, opponentTeamId, ct);
        if (existingId != null)
            throw new ArgumentException($"你与对方之间已有一条待处理的约战邀请（{existingId[..8]}），请勿重复发起。");

        string invId = Guid.NewGuid().ToString("N");
        string now = DateTime.UtcNow.ToString("O");
        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO MatchInvitations (Id, FromTeamId, ToTeamId, FromSubmissionId, SourceMatchId, Status, CreatedMatchId, CreatedUtc, UpdatedUtc)
            VALUES ($id, $from, $to, $sub, $src, 'pending', NULL, $now, $now);
            """;
        cmd.Parameters.AddWithValue("$id", invId);
        cmd.Parameters.AddWithValue("$from", ownTeamId);
        cmd.Parameters.AddWithValue("$to", opponentTeamId);
        cmd.Parameters.AddWithValue("$sub", ownLatest.Id);
        cmd.Parameters.AddWithValue("$src", matchId);
        cmd.Parameters.AddWithValue("$now", now);
        await cmd.ExecuteNonQueryAsync(ct);

        return new RematchOutcome("invitation", "已预选我方最新可用版本并向对手发出再来一次约战邀请，待对方接受后自动开赛。", InvitationId: invId);
    }

    public async Task<RematchOutcome> AcceptInvitationAsync(string invitationId, string actorTeamId, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        var inv = await GetByIdAsync(invitationId, ct) ?? throw new ArgumentException("未找到该约战邀请。");
        if (inv.ToTeamId != actorTeamId) throw new UnauthorizedAccessException("仅受邀队伍可接受该约战。");
        if (inv.Status != "pending") throw new ArgumentException("该约战邀请已处理。");

        string fromSub = await ResolveLatestReadyAsync(inv.FromTeamId, inv.FromSubmissionId, ct);
        var toLatest = await db.Submissions.AsNoTracking()
            .Where(x => x.TeamId == actorTeamId && x.Status == "ready")
            .OrderByDescending(x => x.CreatedUtc)
            .FirstOrDefaultAsync(ct)
            ?? throw new ArgumentException("本队暂无已通过编译的可用版本，请先上传 ai.cpp。");

        var created = await operations.CreateMatchAsync(fromSub, toLatest.Id, NextSeed(), Guid.NewGuid().ToString("N"), ct);
        await UpdateStatusAsync(invitationId, "accepted", created.Id, ct);
        return new RematchOutcome("match", $"已接受约战并排队开赛（对局 {created.Id}）。", MatchId: created.Id, InvitationId: invitationId);
    }

    public async Task DeclineOrCancelInvitationAsync(string invitationId, string actorTeamId, bool isCancel, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        var inv = await GetByIdAsync(invitationId, ct) ?? throw new ArgumentException("未找到该约战邀请。");
        if (isCancel && inv.FromTeamId != actorTeamId) throw new UnauthorizedAccessException("仅发起方可撤回邀请。");
        if (!isCancel && inv.ToTeamId != actorTeamId) throw new UnauthorizedAccessException("仅受邀方可拒绝邀请。");
        if (inv.Status != "pending") throw new ArgumentException("该约战邀请已处理。");
        await UpdateStatusAsync(invitationId, isCancel ? "cancelled" : "declined", null, ct);
    }

    private async Task<string> ResolveLatestReadyAsync(string teamId, string fallbackSubmissionId, CancellationToken ct)
    {
        var latest = await db.Submissions.AsNoTracking()
            .Where(x => x.TeamId == teamId && x.Status == "ready")
            .OrderByDescending(x => x.CreatedUtc)
            .Select(x => x.Id)
            .FirstOrDefaultAsync(ct);
        if (!string.IsNullOrEmpty(latest)) return latest;
        bool fallbackReady = await db.Submissions.AsNoTracking().AnyAsync(x => x.Id == fallbackSubmissionId && x.Status == "ready", ct);
        if (fallbackReady) return fallbackSubmissionId;
        throw new ArgumentException("参赛队伍缺少已编译通过的可用版本。");
    }

    private async Task<string?> FindPendingPairAsync(string teamA, string teamB, CancellationToken ct)
    {
        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id FROM MatchInvitations
            WHERE Status = 'pending'
              AND ((FromTeamId = $a AND ToTeamId = $b) OR (FromTeamId = $b AND ToTeamId = $a))
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$a", teamA);
        cmd.Parameters.AddWithValue("$b", teamB);
        var result = await cmd.ExecuteScalarAsync(ct);
        return result as string;
    }

    private async Task<MatchInvitationRecord?> GetByIdAsync(string id, CancellationToken ct)
    {
        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, FromTeamId, ToTeamId, FromSubmissionId, SourceMatchId, Status, CreatedMatchId, CreatedUtc, UpdatedUtc
            FROM MatchInvitations WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadRow(reader) : null;
    }

    private async Task UpdateStatusAsync(string id, string status, string? matchId, CancellationToken ct)
    {
        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE MatchInvitations
            SET Status = $status, CreatedMatchId = COALESCE($mid, CreatedMatchId), UpdatedUtc = $now
            WHERE Id = $id AND Status = 'pending';
            """;
        cmd.Parameters.AddWithValue("$status", status);
        cmd.Parameters.AddWithValue("$mid", (object?)matchId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static MatchInvitationRecord ReadRow(SqliteDataReader r) => new(
        Id: r.GetString(0),
        FromTeamId: r.GetString(1),
        ToTeamId: r.GetString(2),
        FromSubmissionId: r.GetString(3),
        SourceMatchId: r.IsDBNull(4) ? null : r.GetString(4),
        Status: r.GetString(5),
        CreatedMatchId: r.IsDBNull(6) ? null : r.GetString(6),
        CreatedUtc: DateTime.Parse(r.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind),
        UpdatedUtc: DateTime.Parse(r.GetString(8), null, System.Globalization.DateTimeStyles.RoundtripKind));

    private static int NextSeed() => RandomNumberGenerator.GetInt32(100_000, int.MaxValue);
}
