using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-29 (the user's rule 21: "at present it is limited to 5 registration. You make it 3"): SP_MSME_VALIDATE_UDYAM_DETAILS
/// with migration 0298 on a local copy (ZED_TEST_SQL; rolled back).</summary>
[Collection("NC procedures")]
public sealed class RegistrationsPerEmailDbTests
{
    [Fact]
    public async Task One_email_registers_three_units_counted_by_their_current_address()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        const string mail = "three@example.invalid", other = "other@example.invalid";
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();

        async Task<(string, string)> CheckAsync(string email)
        {
            using var sets = await conn.QueryMultipleAsync("dbo.SP_MSME_VALIDATE_UDYAM_DETAILS", new { EmailId = email }, tx, commandType: CommandType.StoredProcedure);
            _ = await sets.ReadAsync();
            _ = await sets.ReadAsync();
            var r = (IDictionary<string, object?>)(await sets.ReadAsync()).Single();
            return (r["EmailCountStatus"]!.ToString()!, r["ErrorMessage"]!.ToString()!);
        }
        Task AddAsync(int n) => conn.ExecuteAsync("INSERT dbo.Msme (ZedId, EmailId, PledgeEmailId) VALUES (@id, @mail, @mail);", new { id = $"ZEDMMAIL{n}", mail }, tx);

        await AddAsync(1);
        await AddAsync(2);
        Assert.Equal(("0", ""), await CheckAsync(mail));   // the third registration is open
        await AddAsync(3);
        Assert.Equal(("1", "This e-mail ID is already used for 3 registrations. Please use another e-mail ID."), await CheckAsync(mail));
        Assert.Equal("1", (await CheckAsync(mail.ToUpperInvariant())).Item1);

        // One unit changes its e-mail in the profile: it counts for the new address, no longer for the old one.
        await conn.ExecuteAsync("UPDATE dbo.Msme SET PledgeEmailId = @other WHERE ZedId IN ('ZEDMMAIL1', 'ZEDMMAIL2', 'ZEDMMAIL3');", new { other }, tx);
        Assert.Equal("0", (await CheckAsync(mail)).Item1);
        Assert.Equal("1", (await CheckAsync(other)).Item1);
        await tx.RollbackAsync();
    }
}
