using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives.Agencies;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2027-01-02 (rule 81): who may work for two agencies, and that two agencies cannot give one person the same days.</summary>
public sealed class AssessorPeopleTests : IDisposable
{
    private readonly TestHost _host = new();

    public AssessorPeopleTests()
    {
        UsersMastersLogin.Setup(_host);
        new Zed.TestSupport.FakeStaffResets().Attach(_host.Sql.Procs);
        _host.Sql.Procs["SP_MASTER_GET_SECTORS"] = _ => FakeSql.Sets([new { Id = 1, SectorCode = "24", SectorName = "Basic metals" }]);
        _host.Sql.Procs["SP_MASTER_GET_AREA_OF_KNOWLEDGE"] = _ => FakeSql.Sets([new { AreaOfknowledge = "Quality" }]);
        _host.Sql.Procs["SP_INSERT_USER"] = _ => FakeSql.Sets([new Dictionary<string, object?> { [""] = "ZEDAS0099" }]);
    }

    public void Dispose() => _host.Dispose();

    private const string Cert = "AS123456", Pan = "ABCDE1234F";

    private static AssessorPeople.Other Other(string agency = "AGENCY2", string? cert = Cert, string? pan = Pan, bool bronze = false, bool sameCertificate = true) =>
        new() { UserId = "ZEDAS0777", CreatedBy = agency, Cert = cert, Pan = pan, Bronze = bronze, SameCertificate = sameCertificate };

    private static AssessorPeople.Person Me(bool bronze = false, string? pan = Pan) => new(Cert, pan, bronze, "AGENCY1");

    [Fact]
    public void Silver_and_gold_may_work_for_several_agencies_and_bronze_for_one()
    {
        string? Add(AssessorPeople.Person p, params AssessorPeople.Other[] others) => AssessorPeople.AddRefusal(p, others);
        Assert.Null(Add(Me()));
        Assert.Null(Add(Me(), Other()));
        Assert.Null(Add(Me(), Other(), Other(agency: "AGENCY3")));
        // The same person by certificate number while one of the two has no PAN, and by PAN with another certificate.
        Assert.Null(Add(Me(pan: null), Other()));
        Assert.Null(Add(Me(), Other(pan: null)));
        Assert.Null(Add(Me(), Other(cert: "AS999999", sameCertificate: false)));
        // Bronze, whichever login has the tick.
        Assert.Equal(AssessorPeople.BronzeElsewhere, Add(Me(), Other(bronze: true)));
        Assert.Equal(AssessorPeople.BronzeHere, Add(Me(bronze: true), Other()));
        Assert.Equal(AssessorPeople.BronzeElsewhere, Add(Me(), Other(cert: "BA999999", sameCertificate: false, bronze: true)));
        // Twice in one agency, and somebody else's certificate (the PANs differ).
        Assert.Equal(AssessorPeople.SameAgency("ZEDAS0777"), Add(Me(), Other(agency: "agency1")));
        Assert.Equal(ProfessionalVerification.AlreadyMapped, Add(Me(), Other(pan: "ZZZZZ9999Z")));
    }

    private static Dictionary<string, object?> Body(string email = "typed@zed.test") => new()
    {
        ["assessorType"] = "Assessor", ["certificateNo"] = Cert, ["pan"] = Pan, ["userName"] = "Typed Pro", ["emailId"] = email, ["mobileNo"] = "9222222222",
        ["address"] = "12 Main Rd", ["pinCode"] = "411001", ["idProofType"] = "Aadhaar Card", ["idProofNumber"] = "123412341234",
        ["states"] = new[] { "MAHARASHTRA" }, ["nicSectors"] = new[] { "24" }, ["areasOfKnowledge"] = new[] { "Quality" }, ["sectorActivity"] = "Both",
    };

    private bool Inserted => _host.Sql.Calls.Any(c => c.Name == "SP_INSERT_USER");

    [Fact]
    public async Task A_second_agency_adds_the_same_person_with_the_same_email_and_mobile()
    {
        _host.Sql.Queries[AssessorPeople.OthersSql] = _ => [Other()];
        _host.Sql.Queries[StaffContacts.Sql] = _ => [new { UserId = "ZEDAS0777", CreatedBy = "AGENCY2", SameEmail = true }];
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body());
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        Assert.True(Inserted);
    }

    [Fact]
    public async Task The_email_or_mobile_of_a_different_person_stays_refused()
    {
        _host.Sql.Queries[StaffContacts.Sql] = _ => [new { UserId = "ZEDAS0888", CreatedBy = "AGENCY2", SameEmail = true }];
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/staff/users/assessors", Body())).StatusCode);
        Assert.False(Inserted);
    }

    [Fact]
    public async Task A_bronze_assessor_of_another_agency_is_refused()
    {
        _host.Sql.Queries[AssessorPeople.OthersSql] = _ => [Other(bronze: true)];
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(AssessorPeople.BronzeElsewhere, await (await client.PostAsJsonAsync("/api/staff/users/assessors", Body())).ProblemTitle());
        Assert.False(Inserted);
    }

    [Fact]
    public async Task The_incentive_agencies_officers_are_left_out()
    {
        _host.Sql.Queries[AssessorPeople.OthersSql] = _ => [Other(bronze: true)];
        _host.Sql.Queries[IncentiveAgencies.IdsSql] = _ => [new { UserId = "AGENCY2" }];
        Assert.Null(AssessorPeople.AddRefusal(Me(), await AssessorPeople.OthersAsync(_host.Sql, Me(), null, NullLogger.Instance, default)));
    }

    [Fact]
    public async Task The_allotment_names_no_unit_of_the_other_agency_and_the_list_shows_the_days()
    {
        var day = DateTime.Today.AddDays(1);
        _host.Sql.Queries[AssessorBusyDays.DaysSql] = _ => [2];
        _host.Sql.Queries[AssessorBusyDays.Sql] = _ => [new { Assessor = "ASR1", Login = "OTHER9", Source = "Assessment", ZedId = "ZEDMSME000777", Certification = "Gold", AssessmentDate = day, Days = 2 }];
        var all = await AssessorBusyDays.ForManyAsync(_host.Sql, ["ASR1", "ASR2"], day, day.AddDays(1), null, null, null, NullLogger.Instance, default);
        var busy = Assert.Single(all["asr1"]);
        Assert.False(all.ContainsKey("ASR2"));
        Assert.Equal(("OTHER9", day, day.AddDays(1)), (busy.OtherLogin, busy.From, busy.To));
        var text = AssessorBusyDays.AllotRefusal("ASR1", busy);
        Assert.StartsWith("ASR1 already has an onsite assessment with another agency on ", text);
        Assert.DoesNotContain("ZEDMSME000777", text);
        // The assessor's own app names the other login.
        Assert.Contains("with your login OTHER9", AssessorBusyDays.StartRefusal(busy));
    }

    private sealed class Undo : Exception;
    private sealed class Seen { public string? Assessor { get; init; } public string? Login { get; init; } public string? Source { get; init; } public string? ZedId { get; init; } }

    /// <summary>
    /// The real tables (ZED_TEST_SQL; rolled back): two agencies with the same Gold person. Who is the same person, the days of both
    /// logins on main and on surveillance, lead and co-assessor, and that an ended block does not bring a Bronze login back.
    /// </summary>
    [Fact]
    public async Task On_the_real_tables_two_logins_of_one_person_share_their_days()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var prefix = new SqlConnectionStringBuilder(cs).InitialCatalog.Replace("ZEDCS_V2_LIVE", "", StringComparison.Ordinal);
        string Map(string sql) => ZedDatabaseNames.Map(sql, prefix);
        await Assert.ThrowsAsync<Undo>(() => new SqlExecutor(cs).InTransactionAsync(async db =>
        {
            await db.ExecuteSqlAsync(Map("""
                INSERT dbo.Users (UserId, RoleId, IsActive) VALUES ('T81AG1', 2, 1), ('T81AG2', 2, 1);
                INSERT dbo.Users (UserId, RoleId, IsActive, CreatedBy, CertificateNo, PanNo, IdProofType, IdProofNumber, AssessorType, AssessmentModes) VALUES
                    ('T81A', 3, 1, 'T81AG1', 'AS81810001', 'PQRST8181K', NULL, NULL, 'Assessor', 'Silver=O;Gold=O'),
                    ('T81B', 3, 1, 'T81AG2', 'as81810001 ', NULL, NULL, NULL, 'Assessor', 'Silver=O'),
                    ('T81C', 3, 1, 'T81AG2', 'AS81810003', NULL, 'PAN Card', 'pqrst8181k', 'Assessor', 'Gold=O'),
                    ('T81D', 3, 1, 'T81AG2', 'AS81810001', 'ZZZZZ8181Z', NULL, NULL, 'Assessor', 'Gold=O'),
                    ('T81E', 3, 1, 'T81AG2', 'NA', 'N/A', NULL, NULL, 'Assessor', 'Gold=O'),
                    ('T81F', 3, 1, 'T81AG1', 'NA', 'N/A', NULL, NULL, 'Assessor', 'Gold=O');
                INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, SiteAssessorId, CoAssessorId, AssessmentDate, ModeOfAssessment) VALUES
                    ('ZEDT81000001', 'Gold', 8, 'T81B', NULL, CAST(GETDATE() + 3 AS date), 'Onsite Assessment'),
                    ('ZEDT81000002', 'Silver', 9, 'XNOBODY', 'T81C', CAST(GETDATE() + 5 AS date), 'Onsite Assessment'),
                    ('ZEDT81000003', 'Gold', 8, 'T81D', NULL, CAST(GETDATE() + 3 AS date), 'Onsite Assessment'),
                    ('ZEDT81000004', 'Gold', 8, 'T81E', NULL, CAST(GETDATE() + 3 AS date), 'Onsite Assessment');
                INSERT ZED_SURVEILLANCE.dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, SiteAssessorId, AssessmentDate, AssessmentVisit) VALUES
                    ('ZEDT81000005', 'Gold', 8, 'T81B', CAST(GETDATE() + 7 AS date), 'Onsite');
                """));
            var rows = await db.QuerySqlAsync<Seen>(Map(AssessorBusyDays.Sql),
                new { UserIds = JsonSerializer.Serialize(new[] { "T81A", "T81F" }), From = DateTime.Today, To = DateTime.Today.AddDays(30) });
            Assert.Equal(["T81A T81B Assessment ZEDT81000001", "T81A T81B Surveillance ZEDT81000005", "T81A T81C Assessment ZEDT81000002"],
                rows.Select(r => $"{r.Assessor} {r.Login} {r.Source} {r.ZedId}").Order(StringComparer.Ordinal));
            // A surveillance-only login, unknown on main, keeps its own days.
            Assert.Empty(await db.QuerySqlAsync<Seen>(Map(AssessorBusyDays.Sql), new { UserIds = "[\"T81NONE\"]", From = DateTime.Today, To = DateTime.Today.AddDays(30) }));

            static DbString Text(string? v) => new() { Value = v, IsAnsi = true, Length = 50 };
            async Task<IReadOnlyList<AssessorPeople.Other>> Others(string? cert, string? pan, string? except) =>
                await db.QuerySqlAsync<AssessorPeople.Other>(Map(AssessorPeople.OthersSql), new { CertificateNo = Text(cert), Pan = Text(pan), Except = Text(except) });
            Assert.Equal(["T81B", "T81C", "T81D"], (await Others("AS81810001", "PQRST8181K", "T81A")).Select(o => o.UserId!).Order(StringComparer.Ordinal));
            Assert.Equal(["T81A", "T81B", "T81D"], (await Others("AS81810001", null, null)).Select(o => o.UserId!).Order(StringComparer.Ordinal));
            var me = (await db.QuerySqlAsync<Me81>(Map(AssessorPeople.OfLoginSql), new { UserId = Text("T81C") })).Single();
            Assert.Equal(("AS81810003", "PQRST8181K", false, "T81AG2"), (me.CertificateNo, me.Pan?.ToUpperInvariant(), me.Bronze, me.Agency));

            // The end of a timed block: back while nobody is Bronze, not back once the other login is ticked for Bronze.
            async Task<bool> Lifted(string otherModes, string? agencyKind)
            {
                await db.ExecuteSqlAsync("""
                    UPDATE dbo.Users SET AssessmentModes = @otherModes WHERE UserId = 'T81B';
                    UPDATE dbo.Users SET AgencyKind = @agencyKind WHERE UserId = 'T81AG2';
                    UPDATE dbo.Users SET IsActive = 0, BlockedUntil = '2000-01-01' WHERE UserId = 'T81A';
                    """, new { otherModes, agencyKind });
                return (await db.QuerySqlAsync<string>(Map(BlockExpiry.LiftSql(PortalSystem.Main)),
                    new { UserId = "T81A", Reason = BlockExpiry.AutoReason, Actor = BlockExpiry.Actor })).Contains("T81A");
            }
            Assert.True(await Lifted("Silver=O", null));
            Assert.False(await Lifted("Bronze=D;Silver=O", null));
            Assert.True(await Lifted("Bronze=D;Silver=O", "SchemeOnsite"));
            throw new Undo();
        }, default));
    }

    private sealed class Me81 { public string? CertificateNo { get; init; } public string? Pan { get; init; } public bool Bronze { get; init; } public string? Agency { get; init; } }
}
