using System.Data;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Zed.Portal.Features.Staff.PasswordReset;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-24 (migration 0274): reset links used in the same second ended as deadlock victims (HTTP 500), because closing an account's
/// other links read the whole of dbo.V4PasswordResets. On a real database (ZED_TEST_SQL = a connection string to a local, migrated
/// ZEDCS_V2_LIVE): 32 links at once all work, and one link used twice at once works exactly once. Its own rows are removed at the end.
/// </summary>
[Collection(nameof(AgencyLevelSwitchDbTests))]   // changes dbo.Users, as the other tests of that collection
public sealed class PasswordResetDeadlockDbTests
{
    private const int Links = 32;

    public static TheoryData<string, string> Cases => new()
    {
        { "ZEDCS_V2_LIVE", "staff" }, { "ZEDCS_V2_LIVE", "msme" }, { "ZEDCS_V2_LIVE", "sub-user" },
        { "ZED_CONSULTANT", "staff" }, { "ZED_SURVEILLANCE", "staff" },
    };

    [Theory, MemberData(nameof(Cases))]
    public async Task Links_used_at_the_same_moment_all_work(string database, string kind)
    {
        if (Connection(database) is not { } cs) return;
        await WithLinksAsync(cs, kind, Links, async links =>
        {
            var results = await UseTogetherAsync(cs, kind, links);
            Assert.Equal(links.Select(l => l.UserId), results);
        });
    }

    [Theory, MemberData(nameof(Cases))]
    public async Task A_link_used_twice_at_the_same_moment_works_once(string database, string kind)
    {
        if (Connection(database) is not { } cs) return;
        await WithLinksAsync(cs, kind, 8, async links =>
        {
            var results = await UseTogetherAsync(cs, kind, [.. links, .. links]);
            for (var i = 0; i < links.Count; i++)
                Assert.Equal([links[i].UserId], new[] { results[i], results[i + links.Count] }.OfType<string>());
        });
    }

    private sealed record Link(string UserId, byte[] TokenHash);

    /// <summary>The logical database next to ZED_TEST_SQL's (same prefix); null when there is none on this server.</summary>
    private static string? Connection(string database)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return null;
        var b = new SqlConnectionStringBuilder(cs) { MaxPoolSize = 100 };
        if (!b.InitialCatalog.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase)) return null;
        b.InitialCatalog = b.InitialCatalog[..^"ZEDCS_V2_LIVE".Length] + database;
        return b.ConnectionString;
    }

    /// <summary>All calls start together, each on its own open connection; the account each one returned (null: refused).</summary>
    private static async Task<string?[]> UseTogetherAsync(string cs, string kind, IReadOnlyList<Link> links)
    {
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connections = new List<SqlConnection>();
        try
        {
            foreach (var _ in links)
            {
                var c = new SqlConnection(cs);
                connections.Add(c);
                await c.OpenAsync();
            }
            var calls = links.Select(async (link, i) =>
            {
                await using var use = connections[i].CreateCommand();
                (use.CommandText, use.CommandType) = kind switch
                {
                    "staff" => ("dbo.SP_V4_STAFF_RESET_USE", CommandType.StoredProcedure),
                    "msme" => ("dbo.SP_V4_MSME_RESET_USE", CommandType.StoredProcedure),
                    _ => (StaffPasswordResets.UseSubUserSql, CommandType.Text),
                };
                use.Parameters.Add("@TokenHash", SqlDbType.Binary, 32).Value = link.TokenHash;
                await go.Task;
                return await use.ExecuteScalarAsync() as string;
            }).ToArray();
            go.SetResult();
            return await Task.WhenAll(calls);
        }
        finally
        {
            foreach (var c in connections) await c.DisposeAsync();
        }
    }

    private static async Task WithLinksAsync(string cs, string kind, int count, Func<IReadOnlyList<Link>, Task> test)
    {
        var run = "RSTT" + Guid.NewGuid().ToString("N")[..8];
        var links = Enumerable.Range(0, count).Select(i => new Link($"{run}{i:000}", RandomNumberGenerator.GetBytes(32))).ToList();
        await using var db = new SqlConnection(cs);
        await db.OpenAsync();
        try
        {
            foreach (var link in links)
                await ExecuteAsync(db, (kind == "sub-user"
                    ? "INSERT dbo.V4SubUsers (UserId, OwnerUserId, OwnerRoleId, UserName, IsActive) VALUES (@UserId, 'RSTTOWNER', 7, 'Reset test', 1); "
                    : $"INSERT dbo.Users (UserId, UserName, RoleId, IsActive) VALUES (@UserId, 'Reset test', {(kind == "msme" ? 5 : 1)}, 1); ") +
                    // The link that is used, and an older open one that must be closed with it.
                    "INSERT dbo.V4PasswordResets (UserId, TokenHash, ExpiresAt) VALUES (@UserId, CRYPT_GEN_RANDOM(32), DATEADD(MINUTE, 30, SYSUTCDATETIME())), " +
                    "(@UserId, @TokenHash, DATEADD(MINUTE, 30, SYSUTCDATETIME()));",
                    new("@UserId", link.UserId), new("@TokenHash", link.TokenHash));
            // A new plan for what the table holds now, not one kept from when it was larger or smaller.
            await ExecuteAsync(db, "EXEC sys.sp_recompile N'dbo.V4PasswordResets';");
            await test(links);
            await using var open = db.CreateCommand();
            open.CommandText = "SELECT COUNT(*) FROM dbo.V4PasswordResets WHERE UserId LIKE @Run AND UsedAt IS NULL AND InvalidatedAt IS NULL;";
            open.Parameters.AddWithValue("@Run", run + "%");
            Assert.Equal(0, (int)(await open.ExecuteScalarAsync())!);
        }
        finally
        {
            await ExecuteAsync(db, $"DELETE dbo.V4PasswordResets WHERE UserId LIKE @Run; DELETE dbo.{(kind == "sub-user" ? "V4SubUsers" : "Users")} WHERE UserId LIKE @Run;",
                new SqlParameter("@Run", run + "%"));
        }
    }

    private static async Task ExecuteAsync(SqlConnection db, string sql, params SqlParameter[] parameters)
    {
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync();
    }
}
