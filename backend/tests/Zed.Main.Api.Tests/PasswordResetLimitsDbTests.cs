using System.Data;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-29 (the user's rule 42): a unit's "Forgot password" on a real database (ZED_TEST_SQL = a local, migrated ZEDCS_V2_LIVE): three
/// links in an hour, each link works once and until its time is over, a newer one replaces it. Everything is rolled back.
/// </summary>
[Collection(nameof(AgencyLevelSwitchDbTests))]   // changes dbo.Users, as the other tests of that collection
public sealed class PasswordResetLimitsDbTests
{
    [Fact]
    public async Task Three_links_an_hour_and_the_refused_request_leaves_the_last_link_open()
    {
        await RunAsync(async (sql, unit) =>
        {
            var links = new List<byte[]>();
            for (var i = 0; i < 3; i++) links.Add(Assert.IsType<byte[]>(await CreateAsync(sql, unit)));
            Assert.Null(await CreateAsync(sql, unit));
            Assert.Null(await OpenAsync(sql, "FIND", links[0]));   // replaced by the newer one
            Assert.Null(await OpenAsync(sql, "FIND", links[1]));
            Assert.Equal(unit, await OpenAsync(sql, "FIND", links[2]));

            await sql("UPDATE dbo.V4PasswordResets SET CreatedAt = DATEADD(MINUTE, -61, CreatedAt) WHERE UserId = @U", [new("@U", unit)], CommandType.Text);
            Assert.NotNull(await CreateAsync(sql, unit));          // an hour later
        });
    }

    [Fact]
    public async Task A_link_works_once()
    {
        await RunAsync(async (sql, unit) =>
        {
            var link = (await CreateAsync(sql, unit))!;
            Assert.Equal(unit, await OpenAsync(sql, "USE", link));
            Assert.Null(await OpenAsync(sql, "FIND", link));
            Assert.Null(await OpenAsync(sql, "USE", link));
        });
    }

    [Theory]
    [InlineData(59, true)]
    [InlineData(61, false)]
    public async Task A_link_works_for_60_minutes(int minutesLater, bool works)
    {
        await RunAsync(async (sql, unit) =>
        {
            var link = (await CreateAsync(sql, unit))!;
            await sql("UPDATE dbo.V4PasswordResets SET CreatedAt = DATEADD(MINUTE, -@M, CreatedAt), ExpiresAt = DATEADD(MINUTE, -@M, ExpiresAt) WHERE UserId = @U",
                [new("@U", unit), new("@M", minutesLater)], CommandType.Text);
            Assert.Equal(works ? unit : null, await OpenAsync(sql, "FIND", link));
            Assert.Equal(works ? unit : null, await OpenAsync(sql, "USE", link));
        });
    }

    private delegate Task<object?> Sql(string text, SqlParameter[] parameters, CommandType type);

    /// <summary>A request as the app and the portal make it, with their standard limits; the link, or null when refused.</summary>
    private static async Task<byte[]?> CreateAsync(Sql sql, string unit)
    {
        var o = Zed.Core.Security.PasswordResetTokens.MsmeOptions.Read(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        var hash = RandomNumberGenerator.GetBytes(32);
        return await sql("dbo.SP_V4_STAFF_RESET_CREATE", [new("@UserId", unit), new("@TokenHash", hash), new("@ValidMinutes", o.ValidMinutes),
            new("@MaxPerHour", o.MaxRequestsPerHour)], CommandType.StoredProcedure) is true ? hash : null;
    }

    private static async Task<string?> OpenAsync(Sql sql, string step, byte[] hash) =>
        await sql("dbo.SP_V4_MSME_RESET_" + step, [new("@TokenHash", hash)], CommandType.StoredProcedure) as string;

    private static async Task RunAsync(Func<Sql, string, Task> test)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await using var db = new SqlConnection(cs);
        await db.OpenAsync();
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync();
        Sql sql = async (text, parameters, type) =>
        {
            await using var command = new SqlCommand(text, db, tx) { CommandType = type };
            command.Parameters.AddRange(parameters);
            return await command.ExecuteScalarAsync();
        };
        var unit = "RSTL" + Guid.NewGuid().ToString("N")[..10];
        await sql("INSERT dbo.Users (UserId, UserName, RoleId, IsActive) VALUES (@U, 'Reset test', 5, 1)", [new("@U", unit)], CommandType.Text);
        await test(sql, unit);
        await tx.RollbackAsync();
    }
}
