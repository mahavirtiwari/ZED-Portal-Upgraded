using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Core.Data;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2027-01-02 (rule 80) on the real tables and procedures (ZED_TEST_SQL; rolled back): the training portal's lookup of a new
/// assessor (BA and AS certificates) and consultant (CO), and the query that reads a person already added again.
/// </summary>
public sealed class TrainingRegisterDbTests
{
    private const string Email = "register80@zed.test";

    private sealed class Undo : Exception;

    [Theory]
    [InlineData("ZEDCS_V2_LIVE", "BronzeAssessor", "BA80800001", "ZED_CENTER_AUDIT_PROFESSIONAL", "Assessor")]
    [InlineData("ZEDCS_V2_LIVE", "Assessor", "AS80800001", "ZED_CENTER_AUDIT_V2", "Assessor")]
    [InlineData("ZED_CONSULTANT", "3", "CO80800001", "ZED_CENTER_AUDIT_V2", "ZedConsultant")]
    public async Task The_lookup_and_the_later_check_read_the_same_record(string portal, string type, string certificate, string register, string applyingFor)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new SqlConnectionStringBuilder(cs);
        var prefix = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "", StringComparison.Ordinal);
        b.InitialCatalog = prefix + portal;
        var consultancy = portal == "ZED_CONSULTANT";
        await Assert.ThrowsAsync<Undo>(() => new SqlExecutor(b.ConnectionString).InTransactionAsync(async db =>
        {
            await db.ExecuteSqlAsync($"""
                INSERT dbo.Users (UserId, RoleId, IsActive) VALUES ('ZEDAG8080', 2, 1);
                INSERT {prefix}{register}.dbo.Registrations (Name, Email, ContactNumber, ApplyingFor, data)
                VALUES ('Register Person', @Email, '+91 91234 56780', @applyingFor, @data);
                INSERT {prefix}{register}.dbo.Candidates (RegistrationId, ZEDTAC, EmailId, IsActive, BatchNo, CandidateId)
                VALUES (CAST(SCOPE_IDENTITY() AS varchar(20)), @certificate, @Email, 1, '8080', '80808080');
                """, new { Email, applyingFor, certificate, data = "{\"Address\":{\"Street\":\"Street 1\",\"City\":\"City\",\"PinCode\":\"560001\"}}" });
            if (type == "BronzeAssessor")
                await db.ExecuteSqlAsync($"INSERT {prefix}{register}.dbo.SelfiePhotos (BatchNo, CandidateId, PhotoPath) VALUES ('8080', '80808080', '/p.jpg');");

            var agency = new ZedUser("ZEDAG8080", "Agency", 2, null, null, null, null);
            Task<(StaffUserRules.Professional? Found, string? Error)> Lookup(string cert, string email) =>
                StaffUserRules.LookupProfessionalAsync(db, agency, type, cert, email, default);
            var (found, error) = await Lookup(certificate, Email);
            Assert.Null(error);
            Assert.Equal(("Register Person", Email, "9123456780", "560001"), (found!.Name, found.Email, found.MobileNo, found.PinCode));
            // An unknown certificate and another person's e-mail.
            Assert.Null((await Lookup(certificate[..2] + "99999999", Email)).Found);
            Assert.StartsWith("No certified professional was found in the training portal", (await Lookup(certificate, "someone@zed.test")).Error);

            async Task<ProfessionalVerification.RegisterRow?> Register(string cert, string email) =>
                (await db.QuerySqlAsync<ProfessionalVerification.RegisterRow>(ZedDatabaseNames.Map(ProfessionalVerification.RegisterSql(certificate, consultancy)!, prefix),
                    new { CertificateNo = new DbString { Value = cert, IsAnsi = true, Length = 100 }, RegisteredEmail = new DbString { Value = email, IsAnsi = true, Length = 100 },
                        Email = new DbString { Value = "", IsAnsi = true, Length = 100 } })).FirstOrDefault();
            var row = await Register(certificate, Email);
            Assert.Equal(("Register Person", Email, "+91 91234 56780"), (row!.Name, row.Email, row.MobileNo));
            Assert.Null(await Register(certificate, "someone@zed.test"));
            Assert.Null(await Register(certificate[..2] + "99999999", Email));
            throw new Undo();
        }, default));
    }
}
