using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed class AccountAdmin(ContestDb db, UserManager<ContestUser> users, RoleManager<IdentityRole> roles)
{
    // The server bootstrap command is the only account-provisioning path for judges.
    public async Task<IdentityResult> CreateJudgeAsync(string username, string password)
    {
        if (username.Length is < 3 or > 64 || password.Length > 256)
            return IdentityResult.Failed(new IdentityError { Description = "用户名须为 3–64 个字符。"});
        await using var transaction = await db.Database.BeginTransactionAsync();
        var account = new ContestUser { UserName = username };
        var result = await users.CreateAsync(account, password);
        if (!result.Succeeded) return result;
        if (!await roles.RoleExistsAsync("Judge"))
        {
            result = await roles.CreateAsync(new IdentityRole("Judge"));
            if (!result.Succeeded) return result;
        }
        result = await users.AddToRoleAsync(account, "Judge");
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
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation);
        try
        {
            Team? team = null;
            if (teamName.Length > 0)
            {
                if (await db.Teams.AnyAsync(x => EF.Functions.Collate(x.Name, "NOCASE") == teamName, cancellation))
                    return Fail("DuplicateTeam", "队名已被使用。若要加入该队，请留空并由队长邀请。");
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
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            return Fail("DuplicateRegistration", "该用户名或队名刚被使用，请换一个再试。");
        }
    }

    public async Task<IdentityResult> CreateTeamForAccountAsync(string userId, string? requestedName, CancellationToken cancellation)
    {
        string name = (requestedName ?? "").Trim();
        if (name.Length is < 1 or > 80)
            return IdentityResult.Failed(new IdentityError { Code = "TeamName", Description = "队伍名称须为 1–80 个字符。" });
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellation);
        try
        {
            var account = await db.Users.SingleOrDefaultAsync(x => x.Id == userId, cancellation);
            if (account == null || account.TeamId != null)
                return IdentityResult.Failed(new IdentityError { Code = "HasTeam", Description = "只有尚未加入队伍的选手可以创建队伍。" });
            if (await db.Teams.AnyAsync(x => EF.Functions.Collate(x.Name, "NOCASE") == name, cancellation))
                return IdentityResult.Failed(new IdentityError { Code = "DuplicateTeam", Description = "队名已被使用，请换一个。" });
            var team = new Team { Name = name, CaptainUserId = account.Id };
            db.Teams.Add(team);
            account.TeamId = team.Id;
            await db.SaveChangesAsync(cancellation);
            await transaction.CommitAsync(cancellation);
            return IdentityResult.Success;
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            return IdentityResult.Failed(new IdentityError { Code = "DuplicateTeam", Description = "队名刚被使用，请换一个再试。" });
        }
    }

    private static (IdentityResult, ContestUser?) Fail(string code, string message) =>
        (IdentityResult.Failed(new IdentityError { Code = code, Description = message }), null);
}
