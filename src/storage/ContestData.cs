#nullable enable
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TuringSignalRelay.Evaluation;

public sealed class ContestUser : IdentityUser
{
    public string? TeamId { get; set; }
}

public sealed class Team
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public bool Disqualified { get; set; }
    public string? CaptainUserId { get; set; }
}

public sealed class TeamMemberInvitation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string TeamId { get; set; } = "";
    public string UserId { get; set; } = "";
    public string InviterUserId { get; set; } = "";
    public string Status { get; set; } = "pending";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresUtc { get; set; } = DateTime.UtcNow.AddHours(24);
}

public sealed class MatchInvitation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FromTeamId { get; set; } = "";
    public string ToTeamId { get; set; } = "";
    public string FromSubmissionId { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public string? SenderUserId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string? RecipientUserId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string? ResponderUserId { get; set; }
    public string? ToSubmissionId { get; set; }
    public int? RequestedSeed { get; set; }
    public string? MatchId { get; set; }
    public string Status { get; set; } = "pending";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresUtc { get; set; } = DateTime.UtcNow.AddHours(24);
}

public sealed class SubmissionReview
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SubmissionId { get; set; } = "";
    public string SourceHash { get; set; } = "";
    public string JudgeId { get; set; } = "";
    public string Decision { get; set; } = "";
    public string Reason { get; set; } = "";
    public string FindingsJson { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class Submission
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string? UploaderUserId { get; set; }
    public DateTime? ArchivedUtc { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string TeamId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Version { get; set; } = "";
    public string Note { get; set; } = "";
    public string SourceHash { get; set; } = "";
    public string BinaryHash { get; set; } = "";
    public string Compiler { get; set; } = "";
    public string Status { get; set; } = "queued";
    public string Diagnostic { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public int Attempts { get; set; }
}

public sealed class ContestMatch
{
    public const string SelfTestKind = "self-test";

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string TeamASubmissionId { get; set; } = "";
    public string TeamBSubmissionId { get; set; } = "";
    public string TeamAId { get; set; } = "";
    public string TeamBId { get; set; } = "";
    public int Seed { get; set; }
    public string SeriesRulesVersion { get; set; } = RelayFrontlineDefinition.SeriesVersion;
    public int DecisiveAttackerTeam { get; set; }
    public string RequestKey { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public string? InitiatorUserId { get; set; }
    public string Status { get; set; } = "queued";
    public string Diagnostic { get; set; } = "";
    public string ResultDirectory { get; set; } = "";
    public string Kind { get; set; } = "official";
    public DateTime? ScheduledUtc { get; set; }
    public string EventName { get; set; } = "";
    public string RoundName { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public int Attempts { get; set; }
}

public sealed class MatchArtifact
{
    public string MatchId { get; set; } = "";
    public string Name { get; set; } = "";
    public string RelativePath { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Bytes { get; set; }
}

public sealed class ContestDb(DbContextOptions<ContestDb> options) : IdentityDbContext<ContestUser>(options)
{
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<Submission> Submissions => Set<Submission>();
    public DbSet<ContestMatch> Matches => Set<ContestMatch>();
    public DbSet<MatchArtifact> Artifacts => Set<MatchArtifact>();
    public DbSet<SubmissionReview> SubmissionReviews => Set<SubmissionReview>();
    public DbSet<TeamMemberInvitation> TeamMemberInvitations => Set<TeamMemberInvitation>();
    public DbSet<MatchInvitation> MatchInvitations => Set<MatchInvitation>();
    public DbSet<PersonalHiddenAiVersion> PersonalHiddenAiVersions => Set<PersonalHiddenAiVersion>();
    public DbSet<TeamDossierContact> TeamDossierContacts => Set<TeamDossierContact>();
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        // Hide private finals matches & artifacts from all normal portal/contestant/legacy queries.
        // Worker, Bridge, Fixture (and explicitly IgnoreQueryFilters internal bridge endpoints) can access them.
        if (System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name is not ("Worker" or "Bridge" or "Fixture")
            || Environment.GetEnvironmentVariable("LIVE_QA_FILTER") == "1")
        {
            builder.Entity<ContestMatch>().HasQueryFilter(row => row.Kind != "finals");
            builder.Entity<MatchArtifact>().HasQueryFilter(row => Matches.Any(m => m.Id == row.MatchId && m.Kind != "finals"));
        }
        builder.Entity<TeamDossierContact>().HasKey(x => x.TeamId);
        builder.Entity<TeamDossierContact>().HasOne<Team>().WithMany().HasForeignKey(x => x.TeamId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PersonalHiddenAiVersion>().HasKey(x => new { x.UserId, x.SubmissionId });
        builder.Entity<PersonalHiddenAiVersion>().HasOne<ContestUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PersonalHiddenAiVersion>().HasOne<Submission>().WithMany().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Team>().HasIndex(x => x.Name).IsUnique();
        builder.Entity<Team>().HasOne<ContestUser>().WithMany().HasForeignKey(x => x.CaptainUserId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SubmissionReview>().HasOne<Submission>().WithMany().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ContestUser>().HasOne<Team>().WithMany().HasForeignKey(x => x.TeamId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Submission>().HasOne<Team>().WithMany().HasForeignKey(x => x.TeamId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Submission>().HasIndex(x => new { x.Status, x.CreatedUtc });
        builder.Entity<ContestMatch>().HasIndex(x => x.RequestKey).IsUnique();
        builder.Entity<ContestMatch>().HasIndex(x => new { x.InitiatorUserId, x.CreatedUtc });
        builder.Entity<ContestMatch>().HasOne<Submission>().WithMany().HasForeignKey(x => x.TeamASubmissionId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ContestMatch>().HasOne<Submission>().WithMany().HasForeignKey(x => x.TeamBSubmissionId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<MatchArtifact>().HasKey(x => new { x.MatchId, x.Name });
        builder.Entity<MatchArtifact>().HasOne<ContestMatch>().WithMany().HasForeignKey(x => x.MatchId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ContestMatch>().Property(x => x.Kind).HasDefaultValue("official");
        builder.Entity<ContestMatch>().Property(x => x.SeriesRulesVersion).HasDefaultValue("signal-relay-series-1");
        builder.Entity<ContestMatch>().Property(x => x.DecisiveAttackerTeam).HasDefaultValue(0);
        builder.Entity<ContestMatch>().HasIndex(x => new { x.Kind, x.Status, x.ScheduledUtc });
        builder.Entity<TeamMemberInvitation>().HasOne<Team>().WithMany().HasForeignKey(x => x.TeamId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<TeamMemberInvitation>().HasOne<ContestUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<TeamMemberInvitation>().HasOne<ContestUser>().WithMany().HasForeignKey(x => x.InviterUserId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<TeamMemberInvitation>().HasIndex(x => new { x.TeamId, x.Status, x.ExpiresUtc });
        builder.Entity<MatchInvitation>().HasOne<Team>().WithMany().HasForeignKey(x => x.FromTeamId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<MatchInvitation>().HasOne<Team>().WithMany().HasForeignKey(x => x.ToTeamId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<MatchInvitation>().HasOne<Submission>().WithMany().HasForeignKey(x => x.FromSubmissionId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<MatchInvitation>().HasOne<Submission>().WithMany().HasForeignKey(x => x.ToSubmissionId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<MatchInvitation>().HasOne<ContestMatch>().WithMany().HasForeignKey(x => x.MatchId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<MatchInvitation>().HasIndex(x => new { x.FromTeamId, x.Status, x.ExpiresUtc });
        builder.Entity<MatchInvitation>().HasIndex(x => new { x.SenderUserId, x.CreatedUtc });
        builder.Entity<MatchInvitation>().HasIndex(x => new { x.RecipientUserId, x.CreatedUtc });
        builder.Entity<MatchInvitation>().HasIndex(x => new { x.ResponderUserId, x.CreatedUtc });
        builder.Entity<MatchInvitation>().HasIndex(x => new { x.ToTeamId, x.Status, x.ExpiresUtc });
        if (Database.IsNpgsql()) ContestProvider.ConfigurePostgres(builder);
    }
}

public sealed class ContestPaths
{
    public string Data { get; } = Path.GetFullPath(Environment.GetEnvironmentVariable("TSR_DATA") ?? "runtime-data/contest");
    public string Repository { get; } = Path.GetFullPath(Environment.GetEnvironmentVariable("TSR_REPOSITORY") ?? ".");
    public string SandboxHelper { get; } = Environment.GetEnvironmentVariable("TSR_SANDBOX_HELPER") ?? "/usr/local/libexec/tsr-sandbox";
    public string Database => Path.Combine(Data, "contest.db");
    public string ConnectionString => new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Database, DefaultTimeout = 30 }.ToString();
    public string File(params string[] parts) => Path.Combine(new[] { Data }.Concat(parts).ToArray());
    public void Initialize() { Directory.CreateDirectory(Data); Directory.CreateDirectory(File("submissions")); Directory.CreateDirectory(File("matches")); }
    public void ShareDatabaseFiles()
    {
        if (!OperatingSystem.IsLinux()) return;
        var permissions = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite;
        foreach (string suffix in new[] { "", "-wal", "-shm" })
        {
            string path = Database + suffix;
            if (System.IO.File.Exists(path) && System.IO.File.GetUnixFileMode(path) != permissions) System.IO.File.SetUnixFileMode(path, permissions);
        }
    }
}

public static class ContestJson
{
    public static readonly JsonSerializerOptions Options = new() { IncludeFields = true };
    public static T Read<T>(string path) => JsonSerializer.Deserialize<T>(System.IO.File.ReadAllText(path), Options) ?? throw new InvalidDataException("Missing JSON data.");
    public static async Task<T> ReadAsync<T>(string path, CancellationToken cancellation)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
        return await JsonSerializer.DeserializeAsync<T>(stream, Options, cancellation) ?? throw new InvalidDataException("Missing JSON data.");
    }
    public static void Write(string path, object value)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                JsonSerializer.Serialize(stream, value, value.GetType(), Options);
            System.IO.File.Move(temporary, path, true);
        }
        finally { if (System.IO.File.Exists(temporary)) System.IO.File.Delete(temporary); }
    }
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}

public sealed class ContestOperations(ContestDb db, ContestPaths paths, IConfiguration? configuration = null)
{
    public async Task<Submission> SubmitAsync(string teamId, string note, Stream input, CancellationToken cancellation, string displayName = "", string version = "", string? uploaderUserId = null)
    {
        if (note.Length > 200) throw new ArgumentException("版本说明最多200字。");
        if (displayName.Length > 80 || version.Length > 40) throw new ArgumentException("AI名称最多80字，版本最多40字。");
        SourceScanner.ValidateMetadata(displayName, version);
        using var memory = new MemoryStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = await input.ReadAsync(buffer, cancellation)) > 0)
        {
            if (memory.Length + count > SubmissionPackage.MaximumSourceBytes) throw new ArgumentException("源码最多512 KiB。");
            memory.Write(buffer, 0, count);
        }
        byte[] bytes = memory.ToArray();
        if (bytes.Length == 0 || bytes.Contains((byte)0)) throw new ArgumentException("请上传非空UTF-8源码。");
        string sourceText;
        try { sourceText = new UTF8Encoding(false, true).GetString(bytes); } catch (DecoderFallbackException) { throw new ArgumentException("源码必须使用UTF-8编码。"); }
        SourceScanner.ValidateSubmissionSource(sourceText);
        var scan = SourceScanner.Scan(bytes);
        var submission = new Submission { TeamId = teamId, UploaderUserId = uploaderUserId, DisplayName = displayName.Trim(), Version = version.Trim(), Note = note, SourceHash = scan.SourceHash };
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellation);
        if (!await db.Teams.AnyAsync(x => x.Id == teamId && !x.Disqualified, cancellation))
            throw new ArgumentException("本队参赛资格已取消，请联系裁判。");
        if (uploaderUserId != null && !await db.Users.AnyAsync(x => x.Id == uploaderUserId && x.TeamId == teamId, cancellation))
            throw new ArgumentException("账号已不属于原队伍，请刷新后重试。");
        if (await db.Submissions.CountAsync(x => x.TeamId == teamId && (x.Status == "queued" || x.Status == "compiling"), cancellation) >= 5)
            throw new ArgumentException("本队最多同时保留5个待编译提交。");
        if (teamId != OfficialAiOperations.TeamId)
        {
            var recentCutoff = DateTime.UtcNow.AddMinutes(-1);
            if (await db.Submissions.CountAsync(x => x.TeamId == teamId && x.CreatedUtc >= recentCutoff, cancellation) >= 6)
                throw new ArgumentException("提交过于频繁，请 1 分钟后再试。");
        }
        string directory = paths.File("submissions", submission.Id);
        Directory.CreateDirectory(directory);
        await System.IO.File.WriteAllBytesAsync(Path.Combine(directory, "ai.cpp"), bytes, cancellation);
        ContestJson.Write(Path.Combine(directory, "source-scan.json"), scan);
        db.Submissions.Add(submission);
        await db.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return submission;
    }

    public Task<ContestMatch> CreateMatchAsync(string firstId, string secondId, int seed, string requestKey, CancellationToken cancellation) =>
        CreateMatchAsync(firstId, secondId, seed, requestKey, "official", cancellation);

    public int MaxActivePerTeam => Math.Max(1, configuration?.GetValue<int>("MatchQueue:MaxActivePerTeam", 2) ?? 2);

    public IQueryable<ContestMatch> ActivePracticeMatches(params string[] teamIds) =>
        db.Matches.Where(x =>
            x.EventName != OfficialAiOperations.EvoHuntEvent &&
            (x.Status == "queued" || x.Status == "running") &&
            (
                ((x.Kind == "practice" || x.Kind == ContestMatch.SelfTestKind || x.Kind == OfficialAiOperations.Kind) &&
                    (teamIds.Contains(x.TeamAId) || teamIds.Contains(x.TeamBId))) ||
                ((x.Kind == PlaygroundKinds.OpenChallenge || x.Kind == PlaygroundKinds.PlayerNpc || x.Kind == PlaygroundKinds.MysteryBox) &&
                    teamIds.Contains(x.TeamAId))
            ));

    public async Task<ContestMatch> CreateMatchAsync(
        string firstId,
        string secondId,
        int? seed,
        string requestKey,
        string kind,
        CancellationToken cancellation,
        string? initiatorUserId = null,
        string? eventName = null,
        string? roundName = null,
        bool allowArchivedSecond = false)
    {
        if (!Guid.TryParseExact(requestKey, "N", out var requestId)) throw new ArgumentException("比赛请求编号无效，请刷新页面后重试。");
        requestKey = requestId.ToString("N");
        await using var transaction = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellation) : null;
        var existing = await db.Matches.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.RequestKey == requestKey, cancellation);
        if (existing != null)
        {
            if (existing.InitiatorUserId != null && initiatorUserId != existing.InitiatorUserId)
                throw new ArgumentException("该比赛请求已由其他账号提交。");
            return VerifySameRequest(existing, firstId, secondId, seed, kind);
        }
        var first = await db.Submissions.SingleOrDefaultAsync(x => x.Id == firstId && x.Status == "ready" && x.ArchivedUtc == null, cancellation);
        var second = allowArchivedSecond
            ? await db.Submissions.SingleOrDefaultAsync(x => x.Id == secondId && x.Status == "ready", cancellation)
            : await db.Submissions.SingleOrDefaultAsync(x => x.Id == secondId && x.Status == "ready" && x.ArchivedUtc == null, cancellation);
        bool selfTest = kind == ContestMatch.SelfTestKind;
        if (first == null || second == null || first.Id == second.Id || (first.TeamId == second.TeamId) != selfTest)
            throw new ArgumentException(selfTest ? "请选择本队两个不同的已编译 AI 版本。" : "请选择两支不同队伍已编译的提交。");
        bool officialAi = kind == OfficialAiOperations.Kind;
        bool playground = PlaygroundKinds.IsPlayground(kind);
        bool reserved = first.TeamId == OfficialAiOperations.TeamId || second.TeamId == OfficialAiOperations.TeamId;
        if (officialAi ? first.TeamId == OfficialAiOperations.TeamId || second.TeamId != OfficialAiOperations.TeamId : reserved)
            throw new ArgumentException("官方 AI 仅可通过挑战入口使用。");
        if (await db.Teams.AnyAsync(x => (x.Id == first.TeamId || x.Id == second.TeamId) && x.Disqualified, cancellation))
            throw new ArgumentException("存在已取消参赛资格的队伍。");
        if (kind != "official" && kind != "finals")
        {
            int teamLimit = MaxActivePerTeam;
            var participants = (officialAi || playground) ? [first.TeamId] : new[] { first.TeamId, second.TeamId };
            foreach (string teamId in participants.Distinct())
            {
                if (await ActivePracticeMatches(teamId).CountAsync(cancellation) >= teamLimit)
                    throw new ArgumentException($"相关队伍已达到 {teamLimit} 场练习名额（等待评测和正在比赛合计）。");
            }
        }

        int attacker;
        if (PlaygroundKinds.IsOpenChallenge(kind) || PlaygroundKinds.IsMysteryBox(kind))
        {
            attacker = RandomNumberGenerator.GetInt32(0, 2);
        }
        else
        {
            var priorSeries = db.Matches.AsNoTracking().Where(x => x.Kind == kind &&
                x.EventName != OfficialAiOperations.EvoHuntEvent &&
                (x.SeriesRulesVersion == RelayDuelDefinition.SeriesVersion || x.SeriesRulesVersion == RelayFrontlineDefinition.SeriesVersion));
            var rematches = selfTest
                ? priorSeries.Where(x => (x.TeamASubmissionId == first.Id && x.TeamBSubmissionId == second.Id) ||
                    (x.TeamASubmissionId == second.Id && x.TeamBSubmissionId == first.Id))
                : priorSeries.Where(x => (x.TeamAId == first.TeamId && x.TeamBId == second.TeamId) ||
                    (x.TeamAId == second.TeamId && x.TeamBId == first.TeamId));
            var previous = await rematches
                .OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id).FirstOrDefaultAsync(cancellation);
            attacker = 0;
            if (previous != null)
            {
                bool firstWasA = selfTest ? previous.TeamASubmissionId == first.Id : previous.TeamAId == first.TeamId;
                attacker = previous.DecisiveAttackerTeam == (firstWasA ? 0 : 1) ? 1 : 0;
            }
        }
        var match = new ContestMatch
        {
            TeamASubmissionId = first.Id,
            TeamBSubmissionId = second.Id,
            TeamAId = first.TeamId,
            TeamBId = second.TeamId,
            SeriesRulesVersion = RelayFrontlineDefinition.SeriesVersion,
            DecisiveAttackerTeam = attacker,
            Seed = seed ?? PlaygroundKinds.SampleSafeSeed(),
            RequestKey = requestKey,
            Kind = kind,
            EventName = eventName ?? "",
            RoundName = roundName ?? "",
            InitiatorUserId = initiatorUserId
        };
        db.Matches.Add(match);
        await db.SaveChangesAsync(cancellation);
        if (transaction != null) await transaction.CommitAsync(cancellation);
        return match;
    }

    private static ContestMatch VerifySameRequest(ContestMatch match, string first, string second, int? seed, string kind)
    {
        if (match.Kind != kind || match.TeamASubmissionId != first || match.TeamBSubmissionId != second || (seed.HasValue && match.Seed != seed.Value))
            throw new ArgumentException("该请求编号已用于其他比赛，请刷新页面后重试。");
        return match;
    }
}
