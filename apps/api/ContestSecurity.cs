using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed class AccountAdmin(ContestDb db, UserManager<ContestUser> users, RoleManager<IdentityRole> roles)
{
    // The server bootstrap command is the only account-provisioning path for judges.
    public Task<IdentityResult> CreateJudgeAsync(string username, string password) =>
        CreateRoleAccountAsync(username, password, "Judge");

    // Provision a strict read-only big-screen projection account (no Judge control permissions).
    public Task<IdentityResult> CreateScreenAsync(string username, string password) =>
        CreateRoleAccountAsync(username, password, "BroadcastScreen");

    private async Task<IdentityResult> CreateRoleAccountAsync(string username, string password, string roleName)
    {
        if (username.Length is < 3 or > 64 || password.Length > 256)
            return IdentityResult.Failed(new IdentityError { Description = "用户名须为 3–64 个字符。"});
        await using var transaction = await db.Database.BeginTransactionAsync();
        var account = new ContestUser { UserName = username };
        var result = await users.CreateAsync(account, password);
        if (!result.Succeeded) return result;
        if (!await roles.RoleExistsAsync(roleName))
        {
            result = await roles.CreateAsync(new IdentityRole(roleName));
            if (!result.Succeeded) return result;
        }
        result = await users.AddToRoleAsync(account, roleName);
        if (!result.Succeeded) return result;
        await transaction.CommitAsync();
        return result;
    }
}

public sealed class PlayerRegistration(ContestDb db, UserManager<ContestUser> users)
{
    public async Task<(IdentityResult Result, ContestUser? Account)> CreateAsync(
        string username, string password, string? teamName, CancellationToken cancellation)
    {
        teamName = (teamName ?? "").Trim();
        if (teamName.Length > 0)
        {
            var whitelistError = await CheckRegistrationWhitelistAsync(teamName, cancellation);
            if (whitelistError != null) return Fail("UnregisteredTeam", whitelistError);
        }
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation);
        try
        {
            Team? team = null;
            if (teamName.Length > 0)
            {
                if (await db.Teams.MatchingName(teamName).AnyAsync(cancellation))
                    return Fail("DuplicateTeam", "该队伍名已被注册，禁止重复创建。若要加入该队，请留空队名并由队长邀请。");
                team = new Team { Name = teamName };
                db.Teams.Add(team);
                await db.SaveChangesAsync(cancellation);
            }

            // Never accept a role or existing team identifier from the form.
            var account = new ContestUser { UserName = username, TeamId = team?.Id };
            var result = await users.CreateAsync(account, password);
            if (!result.Succeeded) return (result, null);
            if (team != null)
            {
                team.CaptainUserId = account.Id;
                await db.SaveChangesAsync(cancellation);
            }
            await transaction.CommitAsync(cancellation);
            return (result, account);
        }
        catch (DbUpdateException error) when (ContestProvider.IsUniqueViolation(error))
        {
            return Fail("DuplicateRegistration", "该用户名或队名刚被使用，请换一个再试。");
        }
    }

    public async Task<IdentityResult> CreateTeamForAccountAsync(string userId, string? requestedName, CancellationToken cancellation)
    {
        string name = (requestedName ?? "").Trim();
        if (name.Length is < 1 or > 80)
            return IdentityResult.Failed(new IdentityError { Code = "TeamName", Description = "队伍名称须为 1–80 个字符。" });
        var whitelistError = await CheckRegistrationWhitelistAsync(name, cancellation);
        if (whitelistError != null)
            return IdentityResult.Failed(new IdentityError { Code = "UnregisteredTeam", Description = whitelistError });
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellation);
        try
        {
            var account = await db.Users.SingleOrDefaultAsync(x => x.Id == userId, cancellation);
            if (account == null || account.TeamId != null)
                return IdentityResult.Failed(new IdentityError { Code = "HasTeam", Description = "只有尚未加入队伍的选手可以创建队伍。" });
            if (await db.Teams.MatchingName(name).AnyAsync(cancellation))
                return IdentityResult.Failed(new IdentityError { Code = "DuplicateTeam", Description = "该队伍名已被注册，禁止重复创建。若要加入该队，请由队长邀请。" });
            var team = new Team { Name = name, CaptainUserId = account.Id };
            db.Teams.Add(team);
            account.TeamId = team.Id;
            await db.SaveChangesAsync(cancellation);
            await transaction.CommitAsync(cancellation);
            return IdentityResult.Success;
        }
        catch (DbUpdateException error) when (ContestProvider.IsUniqueViolation(error))
        {
            return IdentityResult.Failed(new IdentityError { Code = "DuplicateTeam", Description = "队名刚被使用，请换一个再试。" });
        }
    }

    private static async Task<string?> CheckRegistrationWhitelistAsync(string teamName, CancellationToken cancellation)
    {
        if (!ContestProvider.UsePostgres) return null;
        if (string.Equals(Environment.GetEnvironmentVariable("TSR_REGISTRATION_WHITELIST"), "0", StringComparison.Ordinal))
            return null;
        try
        {
            string regDb = Environment.GetEnvironmentVariable("TSR_REGISTRATION_DB") is { Length: > 0 } configured
                ? configured : "registration";
            var csb = new NpgsqlConnectionStringBuilder(ContestProvider.PostgresConnection()) { Database = regDb };
            await using var conn = new NpgsqlConnection(csb.ConnectionString);
            await conn.OpenAsync(cancellation);
            await using var cmd = new NpgsqlCommand(
                "SELECT 1 FROM public.registrations WHERE btrim(team_name) = @name LIMIT 1", conn);
            cmd.Parameters.AddWithValue("name", teamName);
            object? found = await cmd.ExecuteScalarAsync(cancellation);
            if (found != null) return null;
            return "该队伍名未在官方报名文档中登记，禁止创建。请确保队名与报名表完全一致，或先在官方报名表登记（每分钟自动同步）后再试。";
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return "暂时无法核对官方报名名单，请稍后重试或联系组委会。";
        }
    }

    private static (IdentityResult, ContestUser?) Fail(string code, string message) =>
        (IdentityResult.Failed(new IdentityError { Code = code, Description = message }), null);
}
