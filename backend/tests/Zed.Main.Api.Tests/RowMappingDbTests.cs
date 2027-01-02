using Zed.Core.Data;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.MsmeProfile;
using Zed.Portal.Features.Staff.FinancialDashboard;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-11-30: Dapper builds a positional record only when every column's type is the parameter's own (an int column for a long
/// parameter throws, and not as a DbException, so the endpoint answers 500). FakeSql maps loosely and never shows it. On a real
/// database (ZED_TEST_SQL = a connection string, e.g. the local ZEDV4CHK_ZEDCS_V2_LIVE) these read the rows as the endpoints do.
/// </summary>
[Collection(nameof(AgencyLevelSwitchDbTests))]   // 2026-12-22: both change dbo.Users in a transaction
public sealed class RowMappingDbTests
{
    private static SqlExecutor? Db() =>
        Environment.GetEnvironmentVariable("ZED_TEST_SQL") is { Length: > 0 } cs ? new SqlExecutor(cs) : null;

    private sealed record IdRow(string? ZedId);

    private static async Task<List<string>> SomeZedIdsAsync(SqlExecutor db) =>
        [.. (await db.QuerySqlAsync<IdRow>("SELECT TOP (20) ZedId FROM dbo.MsmeCertifications WHERE CHARINDEX('_', ZedId) = 0 ORDER BY Id DESC;"))
            .Select(r => r.ZedId!.Trim())];

    /// <summary>
    /// 2026-12-30 (rule 59): every read and write of the evidence rule on the three databases; the pictures of a checkpoint are linked
    /// twice (nothing doubled), then changed, and all is undone.
    /// </summary>
    [Fact]
    public async Task The_evidence_rule_reads_and_writes_on_each_portal_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var main = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        SqlExecutor On(string logical) => new(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + logical }.ConnectionString);
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        foreach (var logical in new[] { "ZEDCS_V2_LIVE", "ZED_SURVEILLANCE" })
        {
            var db = On(logical);
            var none = new { ZedId = "ZEDNONE", Certification = "Silver", NcCount = 0, Id = 1L, PhotoId = "x" };
            Assert.Equal(0, (await db.QuerySqlAsync<int>(Zed.Core.Assessment.YesEvidenceRule.AppliesSql, none)).Single());
            await db.QuerySqlAsync<Zed.Core.Assessment.RemoteSiteTour.CaseRow>(Zed.Core.Assessment.RemoteSiteTour.CaseSql(logical == "ZED_SURVEILLANCE"), none);
            await db.QuerySqlAsync<long>(Zed.Portal.Features.Remote.RemoteAssessmentController.TourPictureIdSql, none);
            foreach (var u in (await db.QuerySqlAsync<UnitLevel>("SELECT TOP (15) ZedId, Certification FROM dbo.MsmeCertifications WHERE ZedId IS NOT NULL AND Certification IS NOT NULL ORDER BY Id DESC;"))
                .Append(new UnitLevel { ZedId = "ZEDNONE", Certification = "Silver" }))
            {
                var args = new { u.ZedId, u.Certification, NcCount = 0 };
                await db.QuerySqlAsync<Zed.Core.Assessment.YesEvidenceRule.PictureRow>(Zed.Core.Assessment.YesEvidenceRule.PicturesSql, args);
                await db.QuerySqlAsync<Zed.Core.Assessment.SitePictures.Row>(Zed.Core.Assessment.SitePictures.ReadSql, args);
                await db.QuerySqlAsync<Zed.Core.Assessment.SiteEvidenceChecks.CapturedRow>(Zed.Core.Assessment.SiteEvidenceChecks.CapturedSql, args);
                await db.QuerySqlAsync<Zed.Core.Assessment.RemoteSiteTour.CaseRow>(Zed.Core.Assessment.RemoteSiteTour.CaseSql(logical == "ZED_SURVEILLANCE"), args);
                var rows = await db.QuerySqlAsync<Zed.Portal.Features.Remote.RemoteAssessmentController.RoundRow>(Zed.Portal.Features.Remote.RemoteAssessmentController.RoundRowsSql, args);
                if (rows.Count > 0) await Zed.Core.Assessment.YesEvidenceRule.RequirementProblemAsync(db, u.ZedId!, u.Certification!, rows[0].Id, "Yes", null, 0, default);
            }
            // A picture sent twice is one row; linked to a checkpoint, linked again, then another chosen instead.
            await Assert.ThrowsAsync<UndoException>(() => db.InTransactionAsync<int>(async tx =>
            {
                const string zed = "ZEDTEST59", level = "Silver";
                foreach (var photo in new[] { "A1", "A1", "A2" })
                    await Zed.Core.Assessment.RemoteSiteTour.InsertAsync(tx, zed, level, photo, "1. Entrance - " + photo, "Dec 30, 2026 11:05 AM", "28.5", "77.2", null, "mobileapi", default);
                var ids = (await tx.QuerySqlAsync<long>("SELECT CAST(Id AS bigint) FROM dbo.SaPhotos WHERE ZedId = 'ZEDTEST59' ORDER BY Id;")).ToList();
                Assert.Equal(2, ids.Count);
                Assert.Equal(ids, (await tx.QuerySqlAsync<long>(Zed.Core.Assessment.SitePictures.TourSql,
                    new { ZedId = zed, Certification = level, Ids = System.Text.Json.JsonSerializer.Serialize(ids.Append(1L)) })).Order());
                async Task<string> LinkAsync(params long[] keep)
                {
                    await tx.ExecuteSqlAsync(Zed.Core.Assessment.SitePictures.LinkSql, new
                    {
                        ZedId = zed, Certification = level, RowId = 7L, OptionCode = "1", Folder = "mobileapi",
                        Keep = System.Text.Json.JsonSerializer.Serialize(keep.Select(Zed.Core.Assessment.SitePictures.IdOf)),
                    });
                    return string.Join(",", (await Zed.Core.Assessment.SitePictures.ReadAsync(tx, zed, level, default)).Select(r => r.PhotoId + "|" + r.Photo?.Contains("/SiteTour/")));
                }
                Assert.Equal($"T{ids[0]}|True", await LinkAsync(ids[0]));
                Assert.Equal($"T{ids[0]}|True,T{ids[1]}|True", await LinkAsync(ids[0], ids[1]));
                Assert.Equal($"T{ids[1]}|True", await LinkAsync(ids[1]));
                Assert.Equal(1, await Zed.Core.Assessment.SitePictures.TieAsync(tx, zed, level, 7, "2", ["T" + ids[1]], default));
                Assert.Equal(1, await tx.ExecuteSqlAsync("UPDATE dbo.SaPhotos SET Name = Name WHERE ZedId = 'ZEDTEST59' AND PhotoId = 'A2';"));
                throw new UndoException();
            }));
            Assert.Empty(await db.QuerySqlAsync<long>("SELECT CAST(Id AS bigint) FROM dbo.SaPhotos WHERE ZedId = 'ZEDTEST59';"));
            // A case paid before the rule (every one of this copy) is not under it; one paid now is.
            Assert.Equal(1, (await db.QuerySqlAsync<int>("SET NOCOUNT ON; DECLARE @Id bigint = (SELECT MAX(Id) FROM dbo.MsmeCertifications); DECLARE @ZedId varchar(50), @Certification varchar(50), @R int; " +
                "BEGIN TRANSACTION; UPDATE dbo.MsmeCertifications SET CreatedDate = DATEADD(day, 1, GETDATE()) WHERE Id = @Id; SELECT @ZedId = ZedId, @Certification = Certification FROM dbo.MsmeCertifications WHERE Id = @Id; " +
                Zed.Core.Assessment.YesEvidenceRule.AppliesSql + " ROLLBACK TRANSACTION;")).Single());
        }
        var hh = On("ZED_CONSULTANT");
        Assert.False(await Zed.Core.Assessment.YesEvidenceRule.AppliesAsync(hh, "ZEDNONE", "Silver", log, default, handholding: true));
        Assert.Equal(0, (await hh.QuerySqlAsync<int>(Zed.Core.Assessment.YesEvidenceRule.HandholdingAppliesSql, new { ZedId = "ZEDNONE", Certification = "Silver" })).Single());
        // Rule 63: the names of a handholding requirement's photos.
        await hh.QuerySqlAsync<Zed.Core.Assessment.HandholdingPhotos.Photo>("SELECT TOP (5) PhotoId, Name FROM dbo.SaRequirementPhotos;");
        await Zed.Core.Assessment.HandholdingPhotos.StoredAsync(hh, "ZEDNONE", "Silver", 1, Zed.Core.Assessment.CheckpointAnswers.Stage.Baseline, default);
        Assert.False(await Zed.Core.Assessment.YesEvidenceRule.HandholdingPhotoFreeAsync(hh, "ZEDNONE", "Silver", 1, [], log, default));
    }

    private sealed class UnitLevel
    {
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
    }

    private sealed class UndoException : Exception;

    /// <summary>2026-12-29: the claims made before the framework, now with the certificate number (Financial Assistance and Technology Upgradation).</summary>
    [Fact]
    public async Task The_earlier_claims_of_a_unit_read()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs || Db() is not { } db) return;
        var prefix = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog.Replace("ZEDCS_V2_LIVE", "");
        var args = new { ZedId = "ZEDNONE" };
        await db.QuerySqlAsync<Zed.Portal.Features.Incentives.SchemeEligibility.LegacyRow>(Zed.Portal.Features.Incentives.SchemeEligibility.LegacyFaSql, args);
        await db.QuerySqlAsync<Zed.Portal.Features.Incentives.SchemeEligibility.LegacyRow>(
            ZedDatabaseNames.Map(Zed.Portal.Features.Incentives.SchemeEligibility.LegacyTuSql, prefix), args);
    }

    /// <summary>2026-12-29 (rule 33): the unit's remote form reads, and the start changes one row once, at status 9 only.</summary>
    [Fact]
    public async Task A_remote_assessment_is_started_once_and_the_unit_s_form_reads()
    {
        if (Db() is not { } db) return;
        await db.QuerySqlAsync<Zed.Portal.Features.Remote.RemoteAssessmentController.UnitRow>(
            Zed.Portal.Features.Remote.RemoteAssessmentController.UnitRowSql, new { ZedId = "ZEDNONE", Certification = "Gold" });
        var start = Zed.Portal.Features.Remote.RemoteAssessmentController.StartSql;
        foreach (var (status, expected) in new[] { (9, "1,0"), (8, "0,0"), (15, "0,0") })
        {
            var rows = (await db.QuerySqlAsync<string>("SET NOCOUNT ON; DECLARE @A int, @B int, @Id bigint = (SELECT MAX(Id) FROM dbo.MsmeCertifications); " +
                "BEGIN TRANSACTION; UPDATE dbo.MsmeCertifications SET CertificationStatus = @Status, JoinRoomStatus = NULL WHERE Id = @Id; " +
                start + " SET @A = @@ROWCOUNT; " + start + " SET @B = @@ROWCOUNT; ROLLBACK TRANSACTION; SELECT CONCAT(@A, ',', @B);", new { Status = status })).Single();
            Assert.Equal(expected, rows);
        }
    }

    /// <summary>2026-12-29 (rule 8): the payments with an invoice number and the finance system's answers read on the three databases.</summary>
    [Fact]
    public async Task The_payments_for_the_finance_system_read_on_each_portal_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var main = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        var since = new { Since = new DateTime(2020, 1, 1) };
        await new SqlExecutor(cs).QuerySqlAsync<Zed.Portal.Features.Payments.InvoicePostings.ResponseRow>(Zed.Portal.Features.Payments.InvoicePostings.ResponsesSql, since);
        foreach (var (logical, milestones) in new[] { ("ZEDCS_V2_LIVE", false), ("ZED_CONSULTANT", true), ("ZED_SURVEILLANCE", false) })
            await new SqlExecutor(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + logical }.ConnectionString)
                .QuerySqlAsync<Zed.Portal.Features.Payments.InvoicePostings.PaymentRow>(Zed.Portal.Features.Payments.InvoicePostings.SqlOf(milestones), since);
    }

    /// <summary>2026-12-29 (rule 19): the unit's registration day and the day noted on the claim read (0296).</summary>
    [Fact]
    public async Task The_registration_day_and_the_day_on_the_claim_read()
    {
        if (Db() is not { } db) return;
        var zed = (await db.QuerySqlAsync<string>("SELECT TOP 1 ZedId FROM dbo.Msme WHERE ZedId IS NOT NULL AND CreatedDate IS NOT NULL ORDER BY CreatedDate DESC")).Single();
        var first = (await db.QuerySqlAsync<DateTime>("SELECT MIN(CreatedDate) FROM dbo.Msme WHERE ZedId = @ZedId", new { ZedId = zed })).Single();
        var day = Assert.Single(await db.QuerySqlAsync<Zed.Portal.Features.Staff.Neft.NeftController.RegistrationRow>(
            Zed.Portal.Features.Staff.Neft.NeftController.RegistrationDaysSql, new { ZedIds = System.Text.Json.JsonSerializer.Serialize(new[] { zed }) }));
        Assert.Equal(first, day.RegisteredOn);
        Assert.Equal(first, (await db.QuerySqlAsync<Zed.Portal.Features.Incentives.Staff.SchemeCases.UnitRow>(Zed.Portal.Features.Incentives.Staff.SchemeCases.UnitSql, new { ZedId = zed })).Single().RegisteredOn);
        await db.QuerySqlAsync<Zed.Portal.Features.Incentives.SchemeApplications.Row>("SELECT TOP 50 " + Zed.Portal.Features.Incentives.SchemeApplications.Columns + " FROM dbo.FinancialAssistance ORDER BY Id DESC");
    }

    /// <summary>2026-12-29: the claims read for the "bill used in another claim" notice, without a draft or a rejected one.</summary>
    [Fact]
    public async Task The_claims_of_the_bill_notice_read()
    {
        if (Db() is not { } db) return;
        var rows = await db.QuerySqlAsync<Zed.Portal.Features.Incentives.Staff.BillUses.ClaimRow>(
            Zed.Portal.Features.Incentives.Staff.BillUses.ClaimsSql.Replace("OPENJSON(@ZedIds) WITH (ZedId varchar(50) '$') J",
                "(SELECT DISTINCT TOP (200) ZedId FROM dbo.FinancialAssistance WHERE ZedId IS NOT NULL ORDER BY ZedId DESC) J"));
        Assert.All(rows, r => Assert.True(r.SchemeCode is not null || !string.IsNullOrWhiteSpace(r.InvoiceNo)));
        Assert.Empty(await db.QuerySqlAsync<Zed.Portal.Features.Incentives.Staff.BillUses.ClaimRow>(
            Zed.Portal.Features.Incentives.Staff.BillUses.ClaimsSql, new { ZedIds = "[\"ZEDNONE\"]" }));
    }

    /// <summary>2026-12-24 (agency audit): the Rejected list's reasons read on main and on Surveillance.</summary>
    [Fact]
    public async Task The_rejection_reasons_of_a_list_read()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var main = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        foreach (var logical in new[] { "ZEDCS_V2_LIVE", "ZED_SURVEILLANCE" })
        {
            var db = new SqlExecutor(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + logical }.ConnectionString);
            List<string> ids;
            try { ids = [.. (await db.QuerySqlAsync<IdRow>("SELECT TOP (50) ZedId FROM dbo.MsmeCertifications WHERE CertificationStatus = 99 ORDER BY Id DESC;")).Select(r => r.ZedId!.Trim())]; }
            catch (System.Data.Common.DbException) { continue; }   // that portal's database is not on this server
            await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPageRejection.ManyHistoryRow>(Zed.Portal.Features.Documents.ReportPageRejection.ManyHistorySql,
                new { ZedIds = ids.DefaultIfEmpty("NONE").ToArray(), Types = new[] { "x" } });
        }
    }

    /// <summary>
    /// 2026-12-10 (To re-allot "Allotted on"): the newest allotment of each unit to each agency, on main, Surveillance and Consultancy
    /// (its milestone lines and main's handholding rows).
    /// </summary>
    [Fact]
    public async Task The_allotment_dates_read_on_each_portal_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var main = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        foreach (var (logical, consultancy) in new[] { ("ZEDCS_V2_LIVE", false), ("ZED_SURVEILLANCE", false), ("ZED_CONSULTANT", true) })
        {
            var db = new SqlExecutor(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + logical }.ConnectionString);
            List<string> ids;
            try { ids = await SomeZedIdsAsync(db); }
            catch (System.Data.Common.DbException) { continue; }   // that portal's database is not on this server
            await db.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.AssessmentAllotmentController.AllottedRow>(
                ZedDatabaseNames.Map(Zed.Portal.Features.Staff.Assessment.AssessmentAllotmentController.AllottedOnSql(consultancy), prefix),
                new { ZedIds = ids.DefaultIfEmpty("NONE").ToArray() });
        }
    }

    /// <summary>
    /// 2026-12-20 (migration 0258): each agency's own and effective sector (main's FN_V4_AGENCY_SECTOR), on main and on Surveillance
    /// (its own copy of the agency's sector, narrowed by the creator kept on main).
    /// </summary>
    [Fact]
    public async Task The_agencies_sector_narrowed_by_their_creator_reads_on_main_and_surveillance()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var main = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        foreach (var logical in new[] { "ZEDCS_V2_LIVE", "ZED_SURVEILLANCE" })
        {
            var db = new SqlExecutor(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + logical }.ConnectionString);
            var rows = await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.UserSectorActivity.AgencyRow>(
                ZedDatabaseNames.Map(Zed.Portal.Features.Staff.Users.UserSectorActivity.AgenciesSql, prefix));
            Assert.All(rows, r => Assert.True(r.Effective is null or "Manufacturing" or "Services" or "Both" or "None", r.Effective));
        }
    }

    private sealed record OwnerIdRow(string? UserId);
    private sealed record OwnerCoversRow(bool? Covers);
    private sealed record UnitIdRow(string? ZedId);

    /// <summary>
    /// 2026-12-20 (migrations 0259 / 0260): the owner chain's reads, on each database's own FN_V4_OWNER_COVERS / FN_V4_AGENCY_COVERS
    /// (main, ZED_SURVEILLANCE, ZED_CONSULTANT); ids and a bit come back for a real unit.
    /// </summary>
    [Fact]
    public async Task The_owner_chain_reads_on_main_surveillance_and_consultancy()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var main = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        SqlExecutor Open(string logical) =>
            new(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + logical }.ConnectionString);
        var unit = (await Open("ZEDCS_V2_LIVE").QuerySqlAsync<UnitIdRow>("SELECT TOP (1) ZedId FROM dbo.Msme ORDER BY ZedId;")).FirstOrDefault()?.ZedId ?? "ZEDNONE";
        var args = new { RoleId = 2, ZedId = unit, Level = "Gold", AgencyId = "ZEDNONE" };
        foreach (var (logical, outside, covers) in new[]
                 {
                     ("ZEDCS_V2_LIVE", Zed.Portal.Features.Staff.Users.OwnerChain.OutsideSql, Zed.Portal.Features.Staff.Users.OwnerChain.AgencyCoversSql),
                     ("ZED_SURVEILLANCE", Zed.Portal.Features.Staff.Users.OwnerChain.OutsideSql, Zed.Portal.Features.Staff.Users.OwnerChain.AgencyCoversSql),
                     ("ZED_CONSULTANT", Zed.Portal.Features.Staff.Users.OwnerChain.OutsideSql, Zed.Portal.Features.Staff.Users.OwnerChain.AgencyCoversSql),
                 })
        {
            var db = Open(logical);
            var ids = await db.QuerySqlAsync<OwnerIdRow>(ZedDatabaseNames.Map(outside, prefix), args);
            Assert.All(ids, r => Assert.False(string.IsNullOrWhiteSpace(r.UserId)));
            // Not an agency / CO: no limit.
            Assert.True(Assert.Single(await db.QuerySqlAsync<OwnerCoversRow>(ZedDatabaseNames.Map(covers, prefix), args)).Covers);
        }
    }

    /// <summary>
    /// 2026-12-21 (a scoped login sees only its agencies and counts; option B sector stops, migration 0261): the scope's reads, the
    /// stops, the stopped agencies of a unit, the timed-stop lift (for no user) and the scoped counts, on each portal database.
    /// </summary>
    [Fact]
    public async Task The_login_scope_and_sector_stop_reads_on_main_surveillance_and_consultancy()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var main = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        SqlExecutor Open(string logical) =>
            new(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + logical }.ConnectionString);
        var unit = (await Open("ZEDCS_V2_LIVE").QuerySqlAsync<UnitIdRow>("SELECT TOP (1) ZedId FROM dbo.Msme ORDER BY ZedId;")).FirstOrDefault()?.ZedId ?? "ZEDNONE";
        var scope = new Zed.Portal.Features.Staff.Users.LoginScope("Services", [], ["9"]);
        foreach (var (logical, system) in new[] { ("ZEDCS_V2_LIVE", Zed.Core.Http.PortalSystem.Main),
                     ("ZED_SURVEILLANCE", Zed.Core.Http.PortalSystem.Surveillance), ("ZED_CONSULTANT", Zed.Core.Http.PortalSystem.Consultancy) })
        {
            var db = Open(logical);
            string Map(string sql) => ZedDatabaseNames.Map(sql, prefix);
            await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.LoginUserScope.StateRow>(Map(Zed.Portal.Features.Staff.Users.LoginUserScope.AgencyStatesSql));
            await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.LoginUserScope.PersonRow>(Map(Zed.Portal.Features.Staff.Users.LoginUserScope.PeopleSql));
            await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.AgencySectorStops.StopRow>(Map(Zed.Portal.Features.Staff.Users.AgencySectorStops.ListSql));
            var stopped = await db.QuerySqlAsync<OwnerIdRow>(Map(Zed.Portal.Features.Staff.Users.OwnerChain.StoppedSql), new { ZedId = unit });
            Assert.All(stopped, r => Assert.False(string.IsNullOrWhiteSpace(r.UserId)));
            Assert.Empty(await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.AgencySectorStops.EndedRow>(
                Map(Zed.Portal.Features.Staff.Users.AgencySectorStops.LiftSql(system)),
                new { UserId = "ZEDNONE-NOBODY", Reason = Zed.Portal.Features.Staff.Users.AgencySectorStops.AutoReason, Actor = "system" }));
            var args = Zed.Portal.Features.Staff.Users.UserLevelCounts.Parameters(null, scope);
            if (system == Zed.Core.Http.PortalSystem.Consultancy)
                await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.UserLevelCounts.Row>(Zed.Portal.Features.Staff.Users.UserLevelCounts.MilestoneSql, args);
            else
            {
                await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.UserLevelCounts.Row>(Zed.Portal.Features.Staff.Users.UserLevelCounts.AgencySql, args);
                await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.UserLevelCounts.Row>(Zed.Portal.Features.Staff.Users.UserLevelCounts.AssessorSql, args);
            }
        }
    }

    private sealed record FullFeeRow(int Id, decimal? AssessmentFee, decimal? Gst, decimal? Total, decimal? Coupon, decimal? SubsidyPer,
        decimal? GstAfterSubsidy, decimal? ApplicantContributionAfterSubsidy, decimal? Tds15, decimal? NetPaybleTds15, decimal? SubsidyPercentage);

    /// <summary>
    /// 2026-12-17 (migration 0195): a rejected unit without a Rejected fee in force is charged the full-fee twin of its own fee row
    /// (dbo.V4_FEE_ROWS, Id = -Id): 0% subsidy, no joining reward, the fee + GST, 2% TDS of the fee; the Admin's rows are unchanged.
    /// </summary>
    [Fact]
    public async Task The_full_fee_twins_charge_the_fee_with_gst()
    {
        if (Db() is not { } db) return;
        var rows = await db.QuerySqlAsync<FullFeeRow>(
            "SELECT Id, AssessmentFee, Gst, Total, Coupon, SubsidyPer, GstAfterSubsidy, ApplicantContributionAfterSubsidy, Tds15, NetPaybleTds15, SubsidyPercentage FROM dbo.V4_FEE_ROWS;");
        var admin = await db.QuerySqlAsync<int>("SELECT COUNT(*) FROM dbo.AssessmentFee;");
        Assert.Equal(admin.Single(), rows.Count(r => r.Id is > 0 and < 100000));   // from 100000: the rows with a state's share (0283)
        Assert.All(rows.Where(r => r.Id < 0), r =>
        {
            Assert.Null(r.Coupon);
            Assert.Equal(0m, r.SubsidyPercentage);
            Assert.Equal(r.AssessmentFee, r.SubsidyPer);
            Assert.Equal(r.Total, r.ApplicantContributionAfterSubsidy);
            Assert.Equal(r.Gst, r.GstAfterSubsidy);
            Assert.Equal(r.Total - Math.Round(r.AssessmentFee!.Value * 0.02m, 2), r.NetPaybleTds15);
        });
    }

    /// <summary>2026-12-18 (QR verification page): the record, its phase reason (migration 0208), mails and level records.</summary>
    [Fact]
    public async Task The_verification_facts_read_on_main()
    {
        if (Db() is not { } db) return;
        var ansi = (string v) => new Dapper.DbString { Value = v, IsAnsi = true, Length = 50 };
        var code = (await db.QuerySqlAsync<string>("SELECT TOP (1) QrCodeSeqNo FROM dbo.MsmeCertifications WHERE QrCodeSeqNo IS NOT NULL AND CertificationStatus IN (6, 16) ORDER BY Id DESC;")).FirstOrDefault() ?? "NONE";
        var levels = await db.QuerySqlAsync<string>(Zed.Portal.Features.Documents.VerifyController.LevelsOfCodeSql, new { Code = ansi(code) });
        var level = levels.FirstOrDefault() ?? "Bronze";
        var record = (await db.QuerySqlAsync<Zed.Portal.Features.Documents.VerifyController.RecordRow>(
            Zed.Portal.Features.Documents.VerifyController.RecordSql, new { Code = ansi(code), Certification = ansi(level) })).FirstOrDefault();
        var zedId = record?.ZedId?.Trim() ?? "NONE";
        await db.QuerySqlAsync<Zed.Portal.Features.Documents.VerifyController.ReasonRow>(Zed.Portal.Features.Documents.VerifyController.ReasonSql,
            new { ZedId = ansi(zedId), Certification = ansi(level), Phase = ansi("SUSPENDED") });
        await db.QuerySqlAsync<Zed.Portal.Features.Documents.VerifyController.MailRow>(Zed.Portal.Features.Documents.VerifyController.MailSql,
            new { ZedId = ansi(zedId), Certification = ansi(level), Type1 = ansi("SUSPENSION"), Type2 = ansi("SUSPENDED") });
        await db.QuerySqlAsync<Zed.Portal.Features.Documents.VerifyController.LevelRecordRow>(Zed.Portal.Features.Documents.VerifyController.LevelRecordsSql,
            new { Unit = ansi(zedId.Split('_')[0]), Kept = ansi(zedId.Split('_')[0] + "[_]R[_]%"), Certification = ansi(level) });
    }

    /// <summary>2026-12-15 (the user): the partial rejections due for the system's rejection, and a case's partial rejection date.</summary>
    [Fact]
    public async Task The_partial_rejection_rows_read_on_main()
    {
        if (Db() is not { } db) return;
        var due = await db.QuerySqlAsync<Zed.Portal.Features.Staff.Monitoring.PartialRejection.DueRow>(
            Zed.Portal.Features.Staff.Monitoring.PartialRejection.DueSql);
        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Monitoring.PartialRejection.LevelDaysRow>(Zed.Portal.Features.Staff.Monitoring.PartialRejection.LevelDaysSql);
        Assert.All(due, r => Assert.Contains(r.CertificationStatus, new int?[] { 7, 17 }));
        // 2026-12-17: the partial rejections to review (the attention tile), every agency's and one agency's.
        var review = await db.QuerySqlAsync<Zed.Portal.Features.Staff.Monitoring.PartialRejection.ReviewRow>(
            Zed.Portal.Features.Staff.Monitoring.PartialRejection.ReviewSql, new { AgencyId = (string?)null });
        Assert.Equal(due.Count, review.Count(r => r.CertificationStatusDate is not null));
        foreach (var agency in review.Select(r => r.CertificationBodyUserId).Where(a => a is not null).Distinct().Take(2))
            Assert.All(await db.QuerySqlAsync<Zed.Portal.Features.Staff.Monitoring.PartialRejection.ReviewRow>(
                Zed.Portal.Features.Staff.Monitoring.PartialRejection.ReviewSql, new { AgencyId = agency }), r => Assert.Equal(agency, r.CertificationBodyUserId));
        foreach (var id in (await db.QuerySqlAsync<long>("SELECT TOP (5) CAST(Id AS bigint) FROM dbo.MsmeCertifications ORDER BY Id DESC;")))
        {
            var r = new Zed.Portal.Features.Staff.Assessment.CertificationRecord { Id = id, CertificationStatus = 17 };
            await Zed.Portal.Features.Staff.Monitoring.PartialRejection.ForAsync(db, r, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, CancellationToken.None);
        }
    }

    /// <summary>2026-12-17 (certification e2e): the unit dashboard's partial rejections read on main.</summary>
    [Fact]
    public async Task The_partial_rejections_read_on_main()
    {
        if (Db() is not { } db) return;
        foreach (var id in await SomeZedIdsAsync(db))
        {
            var partial = await db.QuerySqlAsync<MsmeDashboardController.PartialRow>(MsmeDashboardController.PartialSql, new { ZedId = id });
            Assert.All(partial, r => Assert.False(string.IsNullOrWhiteSpace(r.Level)));
        }
    }

    /// <summary>2026-12-17 (unit dashboard "NC 1 open" marker): the open NC rounds read on main (NcCount is a smallint there).</summary>
    [Fact]
    public async Task The_open_nc_rounds_of_the_unit_dashboard_read_on_main()
    {
        if (Db() is not { } db) return;
        foreach (var id in await SomeZedIdsAsync(db))
        {
            var rows = await db.QuerySqlAsync<MsmeDashboardController.OpenNcRow>(MsmeDashboardController.OpenNcSql, new { ZedId = id });
            Assert.All(rows, r => Assert.True(r.Round > 0));
        }
    }

    /// <summary>2026-12-11 ("Mode of assessment" on Allot Assessment): the case flows read on main's database.</summary>
    [Fact]
    public async Task The_case_flows_of_the_allot_list_read_on_main()
    {
        if (Db() is not { } db) return;
        var rows = await db.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.AssessmentAllotmentController.FlowRow>(
            Zed.Portal.Features.Staff.Assessment.AssessmentAllotmentController.FlowSql, new { ZedIds = (await SomeZedIdsAsync(db)).DefaultIfEmpty("NONE").ToArray() });
        Assert.All(rows, r => Assert.Contains(r.Flow, new[] { "Desktop", "Remote", "Onsite", "DesktopRemote", "DesktopOnsite" }));
    }

    /// <summary>
    /// 2026-12-03: the Certification Requirements PDF: the unit's certified levels (RequirementPdfs.CertifiedSql) and the designed
    /// PDF drawn from the real questionnaire procedures and checkpoint columns.
    /// </summary>
    /// <summary>
    /// 2026-12-09 (migration 0156): the exemption proofs read and saved on the real table — the row type maps, and the save (inside a
    /// transaction rolled back) runs the legacy procedure and fills / withdraws the proof columns.
    /// </summary>
    [Fact]
    public async Task The_exemption_proof_reads_and_saves_on_the_real_sections()
    {
        if (Db() is not { } db) return;
        foreach (var zedId in (await SomeZedIdsAsync(db)).Take(5))
        {
            await db.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.ExemptionProofs.Row>(Zed.Portal.Features.Staff.Assessment.ExemptionProofs.Sql,
                new { ZedId = zedId, Level = "Bronze" });
            await db.QuerySqlAsync<int>(Zed.Portal.Features.Staff.Assessment.DesktopAssessmentController.ValidationRequiredSql,
                new { ZedId = zedId, Level = "Bronze", SectionCode = "1" });
        }
        var section = (await db.QuerySqlAsync<SectionRow>("SELECT TOP (1) CAST(Id AS bigint) AS Id FROM dbo.MsmeSections WHERE ISNULL(NcCount, 0) = 0 ORDER BY Id DESC;")).FirstOrDefault();
        if (section is null) return;
        const string check = " SELECT CAST(Id AS bigint) AS Id, SectionCode, IsAssessmentExcempted, ExemptionUrl, ExemptionRemarks, ExemptionScreenshots, ExemptedBy, " +
            "ExemptedOn, ExemptionWithdrawnBy, ExemptionWithdrawnOn FROM dbo.MsmeSections WHERE Id = @Id;";
        var save = Zed.Portal.Features.Staff.Assessment.ExemptionProofs.SaveSql;
        var yesArgs = new { Id = section.Id, IdText = section.Id.ToString(), Value = "Yes", Url = "https://www.bis.gov.in/c/1", Remarks = "Checked",
            Screenshots = "Screenshot_1.png|Screenshot_2.pdf", UserId = "DAX1" };
        var yes = (await db.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.ExemptionProofs.Row>(
            "SET NOCOUNT ON; BEGIN TRANSACTION; " + save + check + " ROLLBACK TRANSACTION;", yesArgs)).Single();
        Assert.Equal("Yes", yes.IsAssessmentExcempted);
        Assert.Equal("https://www.bis.gov.in/c/1", yes.ExemptionUrl);
        Assert.Equal("DAX1", yes.ExemptedBy);
        Assert.False(yes.Withdrawn);
        var no = (await db.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.ExemptionProofs.Row>(
            "SET NOCOUNT ON; BEGIN TRANSACTION; " + save + save.Replace("@Value", "@Value2").Replace("@UserId", "@UserId2") + check + " ROLLBACK TRANSACTION;",
            new { yesArgs.Id, yesArgs.IdText, yesArgs.Value, yesArgs.Url, yesArgs.Remarks, yesArgs.Screenshots, yesArgs.UserId, Value2 = "No", UserId2 = "MADMINX" })).Single();
        Assert.Equal("No", no.IsAssessmentExcempted);
        Assert.Equal("https://www.bis.gov.in/c/1", no.ExemptionUrl);
        Assert.Equal("Screenshot_1.png|Screenshot_2.pdf", no.ExemptionScreenshots);
        Assert.Equal("MADMINX", no.ExemptionWithdrawnBy);
        Assert.True(no.Withdrawn);
    }

    /// <summary>
    /// 2026-12-30 (rules 51 and 52): the documents checked at their source, on the real tables: the rows map for an application paid
    /// after the rule (none before it), and the save, rolled back, keeps every proof file and replaces the earlier ones.
    /// </summary>
    [Fact]
    public async Task The_document_source_check_reads_and_saves_on_the_real_evidences()
    {
        if (Db() is not { } db) return;
        var e = (await db.QuerySqlAsync<SourceProbe>("SELECT TOP (1) CAST(e.Id AS bigint) AS Id, e.ZedId, e.SectionType FROM dbo.MsmeEvidences e WHERE e.ValidationRequired = 1 AND ISNULL(e.NcCount, 0) = 0 " +
            "AND EXISTS (SELECT 1 FROM dbo.MsmeCertifications c WHERE c.ZedId = e.ZedId AND c.Certification = e.SectionType AND c.CreatedDate IS NOT NULL) ORDER BY e.Id DESC;")).FirstOrDefault();
        if (e is null) return;
        const string rule = "UPDATE dbo.V4Settings SET SettingValue = @From WHERE SettingKey = 'Evidence.SourceRuleFrom'; ";
        async Task<Zed.Core.Assessment.SourceValidation.Row?> Read(string from, string save, IReadOnlyList<string> files)
        {
            var p = Zed.Core.Assessment.SourceValidation.SaveArgs(e.Id, e.ZedId!, e.SectionType!, "Yes", "https://www.bis.gov.in/1", null, files);
            p.Add("From", from);
            return (await db.QuerySqlAsync<Zed.Core.Assessment.SourceValidation.Row>(
                "SET NOCOUNT ON; BEGIN TRANSACTION; " + rule + save + Zed.Core.Assessment.SourceValidation.RowsSql + " ROLLBACK TRANSACTION;", p)).FirstOrDefault(r => r.Id == e.Id);
        }
        Assert.Null(await Read("2999-01-01T00:00:00", "", []));
        Assert.NotNull(await Read("2000-01-01T00:00:00", "", []));
        var given = await Read("2000-01-01T00:00:00", Zed.Core.Assessment.SourceValidation.SaveSql, ["a.pdf", "b.png"]);
        Assert.True(given is { OwnProof: true, Given: true, SourceOfValidation: "https://www.bis.gov.in/1" });
        var args = Zed.Core.Assessment.SourceValidation.SaveArgs(e.Id, e.ZedId!, e.SectionType!, "Yes", "x", null, ["a.pdf", "b.png"]);
        Assert.Equal(["a.pdf", "b.png"], await db.QuerySqlAsync<string>("SET NOCOUNT ON; BEGIN TRANSACTION; " + Zed.Core.Assessment.SourceValidation.SaveSql
            + Zed.Core.Assessment.SourceValidation.SaveSql + Zed.Core.Assessment.SourceValidation.FilesSql + " ROLLBACK TRANSACTION;", args));
    }

    private sealed class SourceProbe { public long Id { get; init; } public string? ZedId { get; init; } public string? SectionType { get; init; } }
    private sealed class SectionRow { public long Id { get; init; } }

    private sealed class AllottedProbe
    {
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public string? CertificationBodyUserId { get; init; }
        public string? SiteAssessorId { get; init; }
    }

    private sealed class BusyProbe
    {
        public string? Source { get; init; }
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public DateTime AssessmentDate { get; init; }
        public int Days { get; init; }
    }

    /// <summary>
    /// 2026-12-17 (certification test): the agency's visit date change, its allocated visits, the send back's status date, the
    /// assessors' busy days (on both databases) and the mail details, on main's real tables (the writes rolled back).
    /// </summary>
    /// <summary>2026-12-17: the sweep's read of the NCs past their date and of the cases it moved map on main's real table.</summary>
    [Fact]
    public async Task The_nc_expiry_mail_queries_run_on_main()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new SqlExecutor(cs);
        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Monitoring.PartialRejectionMails.ExpiringRow>(Zed.Portal.Features.Staff.Monitoring.PartialRejectionMails.ExpiringSql);
        var any = (await db.QuerySqlAsync<long>("SELECT TOP (1) CAST(Id AS bigint) FROM dbo.MsmeCertifications ORDER BY Id")).ToArray();
        var moved = await db.QuerySqlAsync<Zed.Portal.Features.Staff.Monitoring.PartialRejectionMails.MovedRow>(
            Zed.Portal.Features.Staff.Monitoring.PartialRejectionMails.MovedSql, new { Ids = any });
        Assert.Equal(any.Length, moved.Count());
    }

    [Fact]
    public async Task The_visit_date_send_back_and_busy_queries_run_on_main()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var main = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        var db = new SqlExecutor(cs);
        var visit = (await db.QuerySqlAsync<AllottedProbe>(
            "SELECT TOP (1) ZedId, Certification, CertificationBodyUserId, SiteAssessorId FROM dbo.MsmeCertifications " +
            "WHERE CertificationBodyUserId IS NOT NULL AND SiteAssessorId IS NOT NULL AND CHARINDEX('_', ZedId) = 0 ORDER BY Id DESC;")).FirstOrDefault();
        if (visit is null) return;
        var args = new { visit.ZedId, visit.Certification, UserId = visit.CertificationBodyUserId };
        var row = Assert.Single(await db.QuerySqlAsync<Zed.Portal.Features.Staff.SiteAssessment.SiteAssessmentController.VisitRow>(
            Zed.Portal.Features.Staff.SiteAssessment.SiteAssessmentController.VisitSql, args));
        var keys = System.Text.Json.JsonSerializer.Serialize(new[] { new { z = visit.ZedId, c = visit.Certification } });
        var dates = await db.QuerySqlAsync<Zed.Portal.Features.Staff.SiteAssessment.SiteAssessmentController.VisitDateRow>(
            Zed.Portal.Features.Staff.SiteAssessment.SiteAssessmentController.VisitDatesSql, new { Units = keys, UserId = visit.CertificationBodyUserId });
        Assert.Equal(row.CertificationStatus, Assert.Single(dates).CertificationStatus);
        var allocated = await db.QuerySqlAsync<Zed.Portal.Features.Staff.SiteAssessment.SiteAssessmentController.AllocatedVisitRow>(
            Zed.Portal.Features.Staff.SiteAssessment.SiteAssessmentController.AllocatedVisitsSql, new { UserId = visit.CertificationBodyUserId });
        Assert.All(allocated, a => Assert.Equal(9, a.CertificationStatus));

        // The date change moves only an allotted or allocated visit before its opening meeting.
        var changed = (await db.QuerySqlAsync<int>("SET NOCOUNT ON; BEGIN TRANSACTION; " +
            Zed.Portal.Features.Staff.SiteAssessment.SiteAssessmentController.VisitDateSql + " ROLLBACK TRANSACTION;",
            new { args.ZedId, args.Certification, args.UserId, Date = DateTime.Today.AddDays(2) })).Single();
        Assert.Equal(row.CertificationStatus is 8 or 9 && row.OpenMeetings == 0 ? 1 : 0, changed);
        var restamped = (await db.QuerySqlAsync<int>("SET NOCOUNT ON; BEGIN TRANSACTION; " +
            Zed.Portal.Features.Staff.Monitoring.MonitoringReviewController.RestampSql + " SELECT @@ROWCOUNT; ROLLBACK TRANSACTION;",
            new { args.ZedId, args.Certification })).Single();
        Assert.InRange(restamped, 0, 1);

        var busy = await db.QuerySqlAsync<BusyProbe>(ZedDatabaseNames.Map(Zed.Core.Assessment.AssessorBusyDays.Sql, prefix),
            new { UserIds = System.Text.Json.JsonSerializer.Serialize(new[] { visit.SiteAssessorId }), From = DateTime.Today.AddYears(-10), To = DateTime.Today.AddYears(2) });
        Assert.All(busy, b => Assert.Contains(b.Source, new[] { "Assessment", "Surveillance" }));

        var details = (await db.QueryProcMultipleAsync("SP_EMAIL_GET_DETAILS", new { visit.ZedId, visit.Certification }))[0].FirstOrDefault();
        Assert.NotNull(details);
        foreach (var column in new[] { "EmailId", "Address", "AgencyName", "SpocName", "AgencyEmailId", "AgencyMobileNo", "AssessorName", "AssessorEmailId",
                     "CoAssessorUserId", "CoAssessorEmailId", "CoAssessorName" })
            Assert.True(details!.ContainsKey(column), "SP_EMAIL_GET_DETAILS has no " + column);
    }


    /// <summary>
    /// 2026-12-17 (e2e findings 8, 9, 12): a rejected copy's report page on the real tables: the lead's final remark (AssessorComments),
    /// the reason (MsmeHistory), the partial rejection in the journey. Any rejected Bronze copy; the e2e's two where they exist.
    /// </summary>
    [Fact]
    public async Task A_rejected_copy_s_report_reads_its_reason_and_final_remarks()
    {
        if (Db() is not { } db) return;
        foreach (var id in await db.QuerySqlAsync<string>(
            "SELECT TOP (5) ZedId FROM dbo.MsmeCertifications WHERE CertificationStatus = 99 AND CHARINDEX('_', ZedId) > 0 AND Certification = 'Bronze' ORDER BY Id DESC;"))
        {
            await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPageRejection.HistoryRow>(Zed.Portal.Features.Documents.ReportPageRejection.HistorySql,
                new { ZedId = id, Certification = "Bronze" });
            await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPageRejection.ClosureRow>(Zed.Portal.Features.Documents.ReportPageRejection.ClosureSql,
                new { ZedId = id, Certification = "Bronze" });
        }
        var options = Microsoft.Extensions.Options.Options.Create(new Zed.Core.Http.PortalOptions());
        var pages = new Zed.Portal.Features.Documents.ReportPages(new TestWebHost(Path.GetTempPath()), options,
            new Zed.Portal.Features.Documents.ReportLinks(Microsoft.AspNetCore.DataProtection.DataProtectionProvider.Create("t"), options),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Zed.Portal.Features.Documents.ReportPages>.Instance);
        foreach (var (id, cause) in new[] { ("ZEDMSME998371_D_48", "notAnswered"), ("ZEDMSME998371_D_47", "stillOpen") })
        {
            if ((await db.QuerySqlAsync<string>("SELECT ZedId FROM dbo.MsmeCertifications WHERE ZedId = @Id AND CertificationStatus = 99;", new { Id = id })).Count == 0) continue;
            var page = await pages.AssessmentAsync(db, id, "Bronze", surveillance: false, draft: false, default);
            Assert.True(page.Rejected);
            Assert.Equal((cause, "system"), (page.Rejection!.Cause, page.Rejection.Decision));
            Assert.Contains(page.Steps!, s => s.Kind == "partial" && s.Date.Length > 0);
            Assert.All(page.Steps!.Where(s => s.Kind == "nc"), s => Assert.NotEqual("", s.Date));
            Assert.NotEqual("", Assert.Single(page.FinalRemarks!, f => f.Step == "Onsite").Text);
            Assert.Contains(page.Facts, f => f.Label == "Not conformed");
            var last = page.NcRounds[^1].Items;
            Assert.All(last, i => Assert.Equal("n", i.Tone));
            if (cause == "notAnswered") Assert.All(last, i => Assert.StartsWith("Not answered by ", i.Status));
            else Assert.All(page.NcRounds.SelectMany(n => n.Items), i => Assert.NotEqual("", i.Remarks));
        }
    }

    /// <summary>2026-12-17: My Documents' rejected applications (MsmeDocumentDates.RejectedSql) map onto their row type.</summary>
    [Fact]
    public async Task My_documents_reads_the_rejected_applications()
    {
        if (Db() is not { } db) return;
        foreach (var zedId in (await SomeZedIdsAsync(db)).Take(5))
            await db.QuerySqlAsync<Zed.Portal.Features.Msme.MsmeDocumentDates.RejectedRow>(Zed.Portal.Features.Msme.MsmeDocumentDates.RejectedSql,
                new { ZedId = zedId, Kept = zedId + "[_]%" });
        var rows = await db.QuerySqlAsync<Zed.Portal.Features.Msme.MsmeDocumentDates.RejectedRow>(
            Zed.Portal.Features.Msme.MsmeDocumentDates.RejectedSql.Replace("WHERE (ZedId = @ZedId OR ZedId LIKE @Kept) AND", "WHERE", StringComparison.Ordinal), new { });
        Assert.All(rows, r => Assert.False(string.IsNullOrEmpty(r.RecordId)));
    }

    /// <summary>
    /// 2026-12-17 (no lower level after a higher certificate): the valid certificates read on main; the seeded units come out at
    /// their highest level (998331 Silver over an UPGRADED Bronze, 998361 ZED-X over a CERTIFIED Bronze) while the seed stands.
    /// </summary>
    [Fact]
    public async Task The_highest_certificate_reads_on_main()
    {
        if (Db() is not { } db) return;
        foreach (var zedId in (await SomeZedIdsAsync(db)).Take(5))
            await db.QuerySqlAsync<Zed.Portal.Features.Payments.Certifications.CertifiedLevel>(Zed.Portal.Features.Payments.Certifications.ValidCertificatesSql, new { ZedId = zedId });
        // 998351: Gold re-certified today, its Gold certificate kept as ZEDMSME998351_R_44 while the new Gold case runs.
        var seeded = new Dictionary<string, string> { ["ZEDMSME998331"] = "Silver", ["ZEDMSME998351"] = "Gold", ["ZEDMSME998361"] = "ZEDX" };
        foreach (var (zedId, level) in seeded)
        {
            // Other runs re-certify these units; the check holds while the level's row is the unit's own and certified.
            var rows = await db.QuerySqlAsync<Zed.Portal.Features.Payments.Certifications.CertifiedLevel>(Zed.Portal.Features.Payments.Certifications.ValidCertificatesSql, new { ZedId = zedId });
            if (rows.Any(r => r.Certification?.Trim() == level && r.CertificationStatus == 16))
                Assert.Equal(level, await Zed.Portal.Features.Payments.Certifications.HighestCertificateAsync(db, zedId, default));
        }
    }

    /// <summary>
    /// 2026-12-17 (renewal: the certificate kept as ZedId_R_n stands while the level is renewed): the reads that count it map onto
    /// their row types on main: My Documents' certified levels and renewed certificates, the incentive certificates, the renewal
    /// gate. 998351 (Gold renewed, its certificate kept as ZEDMSME998351_R_44) shows Gold from the kept record while the seed stands.
    /// </summary>
    [Fact]
    public async Task The_renewal_copy_reads_as_the_units_certificate_on_main()
    {
        if (Db() is not { } db) return;
        foreach (var zedId in (await SomeZedIdsAsync(db)).Take(5).Append("ZEDMSME998351"))
        {
            await db.QuerySqlAsync<Zed.Portal.Features.Msme.MsmeDocumentDates.CertifiedRow>(Zed.Portal.Features.Msme.MsmeDocumentDates.CertifiedSql, new { ZedId = zedId });
            await Zed.Core.Assessment.CurrentCertificates.FindAsync(db, zedId, null, default);
            await db.QuerySqlAsync<Zed.Portal.Features.Incentives.SchemeEligibility.CertifiedRow>(Zed.Portal.Features.Incentives.SchemeEligibility.CertifiedSql, new { ZedId = zedId });
            foreach (var level in new[] { "Bronze", "Silver", "Gold", "ZEDX" })
                await db.QuerySqlAsync<int>(Zed.Portal.Features.Payments.Certifications.RenewalOpenSql, new { ZedId = zedId, Level = level });
        }
        var kept = await db.QuerySqlAsync<string>("SELECT ZedId FROM dbo.MsmeCertifications WHERE ZedId LIKE 'ZEDMSME998351[_]R[_]%' AND Certification = 'Gold' AND CertificationStatus = 16;", new { });
        var own = await db.QuerySqlAsync<int>("SELECT 1 FROM dbo.MsmeCertifications WHERE ZedId = 'ZEDMSME998351' AND Certification = 'Gold' AND CertificationStatus = 16;", new { });
        if (kept.Count > 0 && own.Count == 0)
        {
            var dates = await db.QuerySqlAsync<Zed.Portal.Features.Msme.MsmeDocumentDates.CertifiedRow>(Zed.Portal.Features.Msme.MsmeDocumentDates.CertifiedSql, new { ZedId = "ZEDMSME998351" });
            Assert.Contains(dates, d => d.Certification == "Gold" && kept.Contains(d.RecordId));
            // 2026-12-29: while Gold is renewed its kept certificate is the current one, not the older Silver.
            var current = await Zed.Core.Assessment.CurrentCertificates.FindAsync(db, "ZEDMSME998351", null, default);
            Assert.Equal(("Gold", kept[0]), (current?.Level, current?.RecordId));
            Assert.Contains(await db.QuerySqlAsync<Zed.Portal.Features.Incentives.SchemeEligibility.CertifiedRow>(Zed.Portal.Features.Incentives.SchemeEligibility.CertifiedSql,
                new { ZedId = "ZEDMSME998351" }), c => c.Certification == "Gold");
            Assert.Equal("Gold", await Zed.Portal.Features.Payments.Certifications.HighestCertificateAsync(db, "ZEDMSME998351", default));
        }
    }

    /// <summary>2026-12-17: the web entry's stage (with "basic information saved") reads on main for every level.</summary>
    [Fact]
    public async Task The_entry_stage_reads_basic_info_saved_on_main()
    {
        if (Db() is not { } db) return;
        foreach (var zedId in (await SomeZedIdsAsync(db)).Take(5))
            foreach (var level in new[] { "Bronze", "Silver", "Gold", "ZEDX" })
                await db.QuerySqlAsync<Zed.Portal.Features.Msme.Entry.MsmeEntry.StageRow>(Zed.Portal.Features.Msme.Entry.MsmeEntry.StageSql(level),
                    new { ZedId = zedId, Level = level });
    }

    private sealed record PaidCaseRow(int Rows, int? Status, string? Flow, int History);

    /// <summary>
    /// 2026-12-17 (the user: "If anyone is paid for bronze, automatically a bronze application should be created"): after a Bronze
    /// payment (SP_MSME_ZERO_PAYMENT_DETAILS, then SP_V4_CERTIFICATION_PAID and SP_V4_PAID_APPLICATION as the portal runs them)
    /// the unit has its Bronze row at once, at 1 (paid, basic information pending), once only. Rolled back.
    /// </summary>
    [Fact]
    public async Task A_paid_level_gets_its_application_at_once()
    {
        if (Db() is not { } db) return;
        var fresh = await db.QuerySqlAsync<IdRow>(
            "SELECT TOP (1) M.ZedId FROM dbo.Msme M WHERE ISNULL(M.IsBronzePaymentDone, 0) = 0 AND CHARINDEX('_', M.ZedId) = 0 " +
            "AND NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications C WHERE C.ZedId LIKE M.ZedId + '%') " +
            "AND NOT EXISTS (SELECT 1 FROM dbo.MsmePaymentInfo P WHERE P.ZedId LIKE M.ZedId + '%') AND M.TwoDigitActivity IS NOT NULL ORDER BY M.ZedId DESC;");
        if (fresh.Count == 0) return;
        var rows = await db.QuerySqlAsync<PaidCaseRow>(
            "SET XACT_ABORT ON; BEGIN TRAN; " +
            "EXEC dbo.SP_MSME_ZERO_PAYMENT_DETAILS @ZedId = @ZedId, @Certification = 'Bronze', @UseCoupon = 'No', @UnitGstin = NULL, @Gstin = 'No', " +
            "  @TdsDeductible = 'No', @Tds = NULL, @Tan = NULL, @PaymentRefId = '13'; " +
            $"EXEC dbo.{Zed.Portal.Features.Payments.CertificationPaid.Procedure} @ZedId = @ZedId, @Certification = 'Bronze'; " +
            $"EXEC dbo.{Zed.Portal.Features.Payments.CertificationPaid.ApplicationProcedure} @ZedId = @ZedId, @Certification = 'Bronze'; " +
            $"EXEC dbo.{Zed.Portal.Features.Payments.CertificationPaid.ApplicationProcedure} @ZedId = @ZedId, @Certification = 'Bronze'; " +
            "DECLARE @R TABLE (Rows int, Status int NULL, Flow varchar(50) NULL, History int); " +
            "INSERT @R SELECT COUNT(*), MAX(CertificationStatus), MAX(AssessmentFlow), " +
            "  (SELECT COUNT(*) FROM dbo.MsmeHistory H WHERE H.ZedId = @ZedId AND H.StatusType = 'V4PaidApplication') " +
            "FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = 'Bronze'; " +
            "ROLLBACK; SELECT Rows, Status, Flow, History FROM @R;", new { ZedId = fresh[0].ZedId!.Trim() });
        Assert.Equal(new PaidCaseRow(1, 1, null, 1), Assert.Single(rows));
    }

    private sealed record PaidCopyRow(int Options, int OptionsCopied, int Evidences, int EvidencesCopied, int TourCopied, int FormsCopied);

    /// <summary>
    /// 2026-12-19 (migration 0253, the user: "Whatever I am adding in between will not be applicable for the application paid"): the
    /// readers of the case's copies (actions needed, evidence ties, site tour sections, App Forms rows) run on real units, and a
    /// payment as the portal runs it (then dbo.SP_V4_PAID_COPY, twice) leaves every checkpoint, evidence and the case's record with
    /// its copy. Rolled back.
    /// </summary>
    [Fact]
    public async Task A_paid_case_keeps_its_copy_of_the_admins_settings()
    {
        if (Db() is not { } db) return;
        foreach (var zedId in (await SomeZedIdsAsync(db)).Take(5))
            foreach (var level in new[] { "Bronze", "Silver", "Gold" })
            {
                var args = new { ZedId = zedId, Certification = level, RequirementId = (long?)null };
                await db.QuerySqlAsync<Zed.Core.Assessment.CheckpointAnswers.CheckpointRow>(Zed.Core.Assessment.CheckpointAnswers.CheckpointSql("dbo"), args);
                await db.QuerySqlAsync<Zed.Core.Assessment.CheckpointAnswers.EvidenceRow>(Zed.Core.Assessment.CheckpointAnswers.EvidenceSql("dbo"), args);
                await db.QuerySqlAsync<Zed.Core.Assessment.CheckpointAnswers.EvidenceRow>(Zed.Core.Assessment.CheckpointAnswers.UntiedEvidenceSql("dbo"), args);
                await db.QuerySqlAsync<Zed.Core.Assessment.SiteEvidenceChecks.Row>(Zed.Core.Assessment.SiteEvidenceChecks.Sql("dbo"), args);
                await db.QuerySqlAsync<string?>(Zed.Core.Assessment.SiteTourSections.PaidSql, new { ZedId = zedId, Certification = level });
                var unit = await Zed.Core.Forms.AppFormUnit.ForAsync(db, zedId, level, default);
                if (unit.PaidFields is null)
                    Assert.Null((await db.QuerySqlAsync<string?>(Zed.Core.Forms.AppFormUnit.PaidFieldsSql, new { ZedId = zedId, Certification = level })).FirstOrDefault());
            }

        var fresh = await db.QuerySqlAsync<IdRow>(
            "SELECT TOP (1) M.ZedId FROM dbo.Msme M WHERE ISNULL(M.IsBronzePaymentDone, 0) = 0 AND CHARINDEX('_', M.ZedId) = 0 " +
            "AND NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications C WHERE C.ZedId LIKE M.ZedId + '%') " +
            "AND NOT EXISTS (SELECT 1 FROM dbo.MsmePaymentInfo P WHERE P.ZedId LIKE M.ZedId + '%') AND M.TwoDigitActivity IS NOT NULL ORDER BY M.ZedId DESC;");
        if (fresh.Count == 0) return;
        var rows = await db.QuerySqlAsync<PaidCopyRow>(
            "SET XACT_ABORT ON; BEGIN TRAN; " +
            "EXEC dbo.SP_MSME_ZERO_PAYMENT_DETAILS @ZedId = @ZedId, @Certification = 'Bronze', @UseCoupon = 'No', @UnitGstin = NULL, @Gstin = 'No', " +
            "  @TdsDeductible = 'No', @Tds = NULL, @Tan = NULL, @PaymentRefId = '13'; " +
            $"EXEC dbo.{Zed.Portal.Features.Payments.CertificationPaid.Procedure} @ZedId = @ZedId, @Certification = 'Bronze'; " +
            $"EXEC dbo.{Zed.Portal.Features.Payments.CertificationPaid.ApplicationProcedure} @ZedId = @ZedId, @Certification = 'Bronze'; " +
            $"EXEC dbo.{Zed.Portal.Features.Payments.CertificationPaid.CopyProcedure} @ZedId = @ZedId, @Certification = 'Bronze'; " +
            $"EXEC dbo.{Zed.Portal.Features.Payments.CertificationPaid.CopyProcedure} @ZedId = @ZedId, @Certification = 'Bronze'; " +
            "DECLARE @R TABLE (Options int, OptionsCopied int, Evidences int, EvidencesCopied int, TourCopied int, FormsCopied int); " +
            "INSERT @R SELECT (SELECT COUNT(*) FROM dbo.MsmeOptions WHERE ZedId = @ZedId AND SectionType = 'Bronze'), " +
            "  (SELECT COUNT(*) FROM dbo.MsmeOptions WHERE ZedId = @ZedId AND SectionType = 'Bronze' AND PaidActionsNeeded IS NOT NULL), " +
            "  (SELECT COUNT(*) FROM dbo.MsmeEvidences WHERE ZedId = @ZedId AND SectionType = 'Bronze'), " +
            "  (SELECT COUNT(*) FROM dbo.MsmeEvidences WHERE ZedId = @ZedId AND SectionType = 'Bronze' AND PaidOptionCode IS NOT NULL), " +
            "  (SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = 'Bronze' AND PaidSiteTour IS NOT NULL), " +
            "  (SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = 'Bronze' AND PaidAppForms IS NOT NULL); " +
            "ROLLBACK; SELECT * FROM @R;", new { ZedId = fresh[0].ZedId!.Trim() });
        var r = Assert.Single(rows);
        Assert.True(r.Options > 0, "the paid unit has its checkpoints");
        Assert.Equal((r.Options, r.Evidences, 1, 1), (r.OptionsCopied, r.EvidencesCopied, r.TourCopied, r.FormsCopied));
    }

    private sealed class RolledBack : Exception;

    private sealed record CaseView(string Actions, string EvidenceCheckpoints, string Tour, string Fields);

    private static async Task<CaseView> ViewAsync(Zed.Core.Data.ISqlExecutor tx, string zedId, string level)
    {
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        var checkpoints = await Zed.Core.Assessment.CheckpointAnswers.LoadAsync(tx, zedId, level, null, "dbo", log, default);
        var evidences = await tx.QuerySqlAsync<Zed.Core.Assessment.CheckpointAnswers.EvidenceRow>(Zed.Core.Assessment.CheckpointAnswers.EvidenceSql("dbo"),
            new { ZedId = zedId, Certification = level, RequirementId = (long?)null });
        var settings = new Zed.Core.Data.PortalSettings(tx, Microsoft.Extensions.Logging.Abstractions.NullLogger<Zed.Core.Data.PortalSettings>.Instance);
        var tour = await Zed.Core.Assessment.SiteTourSections.CaseAsync(settings, tx, zedId, level, default);
        var forms = new Zed.Core.Forms.AppForms(new Zed.Core.Forms.SqlAppFormStore(tx, Microsoft.Extensions.Logging.Abstractions.NullLogger<Zed.Core.Forms.SqlAppFormStore>.Instance));
        var form = await forms.GetEveryLevelAsync(Zed.Core.Http.PortalSystem.Main, Zed.Core.Forms.AppFormCatalogue.MsmeBasicInfo,
            await Zed.Core.Forms.AppFormUnit.ForAsync(tx, zedId, level, default));
        return new CaseView(string.Join("|", checkpoints.Select(c => string.Join(";", c.Actions)).Distinct()),
            string.Join("|", evidences.Select(e => e.OptionCode ?? "").Distinct()),
            string.Join("|", tour.Select(t => t.Id)), string.Join("|", form!.Fields.Where(f => f.Custom).Select(f => f.Key)));
    }

    /// <summary>
    /// 2026-12-19 (migration 0253) end to end: a case paid earlier, then the Admin changes a checkpoint's actions needed, ties the
    /// evidences to a checkpoint, saves site tour sections and adds an App Forms field (through the Admin's own writes); the case
    /// paid earlier reads what it had, a unit paid afterwards reads the new values. Inside a transaction that is rolled back.
    /// </summary>
    [Fact]
    public async Task Admin_changes_reach_only_applications_paid_afterwards()
    {
        if (Db() is not { } db) return;
        var old = (await db.QuerySqlAsync<IdRow>(
            "SELECT TOP (1) o.ZedId FROM dbo.MsmeOptions o WHERE o.SectionType = 'Bronze' AND CHARINDEX('_', o.ZedId) = 0 AND o.PaidActionsNeeded IS NOT NULL " +
            "AND EXISTS (SELECT 1 FROM dbo.MsmeEvidences e WHERE e.ZedId = o.ZedId AND e.SectionType = 'Bronze' AND e.PaidOptionCode IS NOT NULL) ORDER BY o.ZedId;"))
            .FirstOrDefault()?.ZedId?.Trim();
        var fresh = (await db.QuerySqlAsync<IdRow>(
            "SELECT TOP (1) M.ZedId FROM dbo.Msme M WHERE ISNULL(M.IsBronzePaymentDone, 0) = 0 AND CHARINDEX('_', M.ZedId) = 0 " +
            "AND NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications C WHERE C.ZedId LIKE M.ZedId + '%') " +
            "AND NOT EXISTS (SELECT 1 FROM dbo.MsmePaymentInfo P WHERE P.ZedId LIKE M.ZedId + '%') AND M.TwoDigitActivity IS NOT NULL ORDER BY M.ZedId DESC;"))
            .FirstOrDefault()?.ZedId?.Trim();
        if (old is null || fresh is null) return;
        CaseView? before = null, oldAfter = null, freshAfter = null;
        await Assert.ThrowsAsync<RolledBack>(() => db.InTransactionAsync<bool>(async tx =>
        {
            before = await ViewAsync(tx, old, "Bronze");
            // The Admin's changes, through the Admin pages' own writes where there are some.
            await tx.ExecuteSqlAsync("UPDATE dbo.Options SET ActionsNeeded = N'E2E actions added later' WHERE SectionType = 'Bronze';");
            await tx.ExecuteSqlAsync("UPDATE e SET OptionCode = (SELECT TOP (1) o.OptionCode FROM dbo.Options o WHERE o.SectionType = e.SectionType " +
                "AND o.SectionCode = e.SectionCode AND o.RequirementCode = e.RequirementCode ORDER BY o.Id) FROM dbo.Evidences e WHERE e.SectionType = 'Bronze';");
            var settings = new Zed.Core.Data.PortalSettings(tx, Microsoft.Extensions.Logging.Abstractions.NullLogger<Zed.Core.Data.PortalSettings>.Instance);
            await settings.SetAsync(Zed.Core.Assessment.SiteTourSections.Key,
                """[{"id":"e2e","title":"Added later","min":1,"max":2,"levels":[],"nicSectors":[],"active":true}]""", "ADMIN");
            await new Zed.Core.Forms.SqlAppFormStore(tx, Microsoft.Extensions.Logging.Abstractions.NullLogger<Zed.Core.Forms.SqlAppFormStore>.Instance).SaveFieldAsync(
                new Zed.Core.Forms.AppFormFieldRow(Zed.Core.Forms.AppFormCatalogue.MsmeBasicInfo, "e2eAddedLater", true, "Added later", null, "text", false, true, 900,
                    "basic", null, "ADMIN", DateTime.UtcNow), "ADMIN");
            // A unit pays afterwards, as the portal runs it.
            await tx.ExecuteSqlAsync(
                "EXEC dbo.SP_MSME_ZERO_PAYMENT_DETAILS @ZedId = @ZedId, @Certification = 'Bronze', @UseCoupon = 'No', @UnitGstin = NULL, @Gstin = 'No', " +
                "  @TdsDeductible = 'No', @Tds = NULL, @Tan = NULL, @PaymentRefId = '13'; " +
                $"EXEC dbo.{Zed.Portal.Features.Payments.CertificationPaid.Procedure} @ZedId = @ZedId, @Certification = 'Bronze'; " +
                $"EXEC dbo.{Zed.Portal.Features.Payments.CertificationPaid.ApplicationProcedure} @ZedId = @ZedId, @Certification = 'Bronze'; " +
                $"EXEC dbo.{Zed.Portal.Features.Payments.CertificationPaid.CopyProcedure} @ZedId = @ZedId, @Certification = 'Bronze';", new { ZedId = fresh });
            oldAfter = await ViewAsync(tx, old, "Bronze");
            freshAfter = await ViewAsync(tx, fresh, "Bronze");
            throw new RolledBack();
        }));
        Console.WriteLine($"E2E old {old}: before {before} / after {oldAfter}; new {fresh}: {freshAfter}");
        Assert.Equal(before, oldAfter);
        Assert.DoesNotContain("E2E actions added later", before!.Actions);
        Assert.Equal("E2E actions added later", freshAfter!.Actions);
        Assert.NotEqual("", freshAfter.EvidenceCheckpoints);
        Assert.Equal("e2e", freshAfter.Tour);
        Assert.Contains("e2eAddedLater", freshAfter.Fields);
        Assert.DoesNotContain("e2eAddedLater", oldAfter!.Fields);
    }

    [Fact]
    public async Task The_requirements_pdf_reads_the_real_questionnaire()
    {
        if (Db() is not { } db) return;
        foreach (var zedId in (await SomeZedIdsAsync(db)).Take(5))
            await db.QuerySqlAsync<Zed.Core.Content.RequirementPdfs.CertifiedRow>(Zed.Core.Content.RequirementPdfs.CertifiedSql, new { ZedId = zedId });
        var controller = new Zed.Portal.Features.Staff.Questionnaire.QuestionnaireController(db,
            new TestWebHost(Path.GetTempPath()), Microsoft.Extensions.Options.Options.Create(new Zed.Core.Http.PortalOptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Zed.Portal.Features.Staff.Questionnaire.QuestionnaireController>.Instance);
        var pdf = await controller.DesignedPdfAsync("Bronze", "10", default);
        Assert.NotNull(pdf);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Value.Bytes, 0, 4));
    }

    /// <summary>
    /// 2026-12-09 (Expenditure rates: "When each rate applies"): the sweep's statements with the Admin's rules run on the real tables
    /// (inside a transaction that is rolled back). With the standard rules they count the same cases as before the change.
    /// </summary>
    [Fact]
    public async Task The_expenditure_sweep_follows_the_count_rules()
    {
        if (Db() is not { } db) return;
        var catalog = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ZED_TEST_SQL")).InitialCatalog;
        var surveillance = catalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase) + ".dbo.";
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        var flows = await Zed.Portal.Features.Staff.Expenditure.ExpenditureSweep.LevelFlowsAsync(db, log, default);
        static string Counted(string update) => "SET NOCOUNT ON; BEGIN TRAN; " + update.TrimEnd(';') + "; SELECT @@ROWCOUNT; ROLLBACK;";
        async Task<int> MainAsync(Zed.Portal.Features.Staff.Expenditure.ExpenditureCountRules rules) =>
            (await db.QuerySqlAsync<int>(Counted(Zed.Portal.Features.Staff.Expenditure.ExpenditureSweep.MainSql),
                Zed.Portal.Features.Staff.Expenditure.ExpenditureSweep.MainArgs(rules, flows))).Single();

        // Before 2026-12-09 (the level's desktop flow decided which assessor a rejection needed; the case's own flow now).
        const string before =
            "UPDATE C SET ExpCountedOn = GETDATE() FROM dbo.MsmeCertifications C WHERE C.ExpCountedOn IS NULL AND ISNULL(C.CertificationBodyUserId, '') <> '' " +
            "AND (" + Zed.Portal.Features.Staff.Expenditure.ExpenditureSweep.MainCertified + " OR (C.CertificationStatus = 99 AND " +
            "(CASE WHEN dbo.FN_V4_FLOW_OF(C.AssessmentFlow, C.Certification) = 'Desktop' THEN C.DesktopAssessorId ELSE C.SiteAssessorId END) IS NOT NULL));";
        var standard = await MainAsync(Zed.Portal.Features.Staff.Expenditure.ExpenditureCountRules.Defaults);
        Assert.Equal((await db.QuerySqlAsync<int>(Counted(before))).Single(), standard);

        // Counting earlier (the onsite quality check) and any rejection can only add cases.
        var early = new Zed.Portal.Features.Staff.Expenditure.ExpenditureCountRules
        {
            Completed = new() { ["DesktopOnsite"] = 15, ["Onsite"] = 13 },
            Rejected = new() { ["DesktopOnsite"] = "any", ["Desktop"] = "desktop" },
        };
        Assert.True(await MainAsync(early) >= standard);

        var survRules = new Zed.Portal.Features.Staff.Expenditure.ExpenditureCountRules { SurveillanceAt = 13, SurveillanceRejected = false };
        var survSql = Counted(Zed.Portal.Features.Staff.Expenditure.ExpenditureSweep.SurveillanceSql.Replace("ZED_SURVEILLANCE.dbo.", surveillance));
        await db.QuerySqlAsync<int>(survSql, Zed.Portal.Features.Staff.Expenditure.ExpenditureSweep.SurveillanceArgs(survRules));
        await db.QuerySqlAsync<int>(survSql, Zed.Portal.Features.Staff.Expenditure.ExpenditureSweep.SurveillanceArgs(Zed.Portal.Features.Staff.Expenditure.ExpenditureCountRules.Defaults));
        // The rules' setting reads (none stored: the standard rules).
        var host = new Zed.Core.Http.PortalHost(Zed.Core.Http.PortalSystem.Main);
        Assert.NotNull(await Zed.Portal.Features.Staff.Expenditure.ExpenditureCountRules.ReadAsync(db, host, log, default));
    }

    private sealed class TestWebHost(string root) : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = root;
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ApplicationName { get; set; } = "test";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ContentRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Development";
    }

    private sealed record DescribedColumn(string? Name, string? SystemTypeName);

    /// <summary>
    /// 2026-12-04: the help on the applicant's open NC (MsmeNcHelp) on main and ZED_SURVEILLANCE: the statements run for real units
    /// and each column's declared type (sp_describe_first_result_set, read-only) is the row property's type, so the rows map even
    /// on a database whose units have no NC round yet.
    /// </summary>
    [Fact]
    public async Task The_nc_help_rows_map()
    {
        if (Db() is not { } db) return;
        var catalog = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ZED_TEST_SQL")).InitialCatalog;
        var surveillance = catalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase) + ".dbo";
        var ids = (await SomeZedIdsAsync(db)).Take(8).ToList();
        foreach (var schema in new[] { "dbo", surveillance })
        {
            foreach (var level in new[] { "Silver", "Gold" })
                foreach (var zedId in ids)
                {
                    var args = new { ZedId = zedId, Certification = level };
                    await db.QuerySqlAsync<MsmeNcHelp.RequirementRow>(MsmeNcHelp.RequirementsSql(schema), args);
                    await db.QuerySqlAsync<MsmeNcHelp.CheckpointRow>(MsmeNcHelp.CheckpointsSql(schema), args);
                }
            await db.QuerySqlAsync<MsmeNcHelp.SampleRow>(MsmeNcHelp.SamplesSql(schema), new { Certification = "Silver" });

            foreach (var (sql, row) in new[]
                     {
                         (MsmeNcHelp.RequirementsSql(schema), typeof(MsmeNcHelp.RequirementRow)),
                         (MsmeNcHelp.CheckpointsSql(schema), typeof(MsmeNcHelp.CheckpointRow)),
                         (MsmeNcHelp.SamplesSql(schema), typeof(MsmeNcHelp.SampleRow)),
                     })
            {
                var columns = await db.QuerySqlAsync<DescribedColumn>(
                    "SELECT name AS Name, system_type_name AS SystemTypeName FROM sys.dm_exec_describe_first_result_set(@Sql, N'@ZedId varchar(50), @Certification varchar(50)', 0);",
                    new { Sql = sql });
                var properties = row.GetProperties();
                Assert.Equal(properties.Length, columns.Count);
                foreach (var c in columns)
                {
                    var p = properties.Single(x => x.Name == c.Name);
                    var type = c.SystemTypeName!.Split('(')[0];
                    var expected = type switch { "bigint" => typeof(long), "int" => typeof(int), "varchar" or "nvarchar" => typeof(string), _ => null };
                    Assert.True(expected == p.PropertyType, $"{row.Name}.{c.Name}: column {c.SystemTypeName}, property {p.PropertyType.Name}");
                }
            }
        }
    }

    /// <summary>
    /// 2026-12-22 (the applicant's web NC page, approved design msme-web-nc-design.html): the checkpoint replies and their photos read on
    /// main and, from the main portal, on ZED_SURVEILLANCE (<see cref="Zed.Core.Assessment.NcCheckpointReplies.In"/>), and the replies'
    /// last day (<see cref="MsmeNcReplies.DueSql"/>): each column's declared type is the row property's type, and the reads run for real units.
    /// </summary>
    [Fact]
    public async Task The_msme_web_nc_reply_rows_map()
    {
        if (Db() is not { } db) return;
        var catalog = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ZED_TEST_SQL")).InitialCatalog;
        var surveillance = catalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase) + ".dbo";
        foreach (var schema in new[] { "dbo", surveillance })
        {
            var replies = Zed.Core.Assessment.NcCheckpointReplies.In(Zed.Core.Assessment.NcCheckpointReplies.RepliesSql, schema);
            var photos = Zed.Core.Assessment.NcCheckpointReplies.In(Zed.Core.Assessment.NcCheckpointReplies.PhotosSql, schema);
            if (schema != "dbo") Assert.DoesNotContain(" dbo.", replies + photos);
            foreach (var (sql, row) in new[]
                     {
                         (replies, typeof(Zed.Core.Assessment.NcCheckpointReplies.ReplyRow)),
                         (photos, typeof(Zed.Core.Assessment.NcCheckpointReplies.PhotoRow)),
                         (MsmeNcReplies.DueSql(schema), typeof(MsmeNcReplies.DueRow)),
                     })
            {
                var columns = await db.QuerySqlAsync<DescribedColumn>(
                    "SELECT name AS Name, system_type_name AS SystemTypeName FROM sys.dm_exec_describe_first_result_set(@Sql, N'@ZedId varchar(50), @Certification varchar(50)', 0);",
                    new { Sql = sql });
                var properties = row.GetProperties();
                Assert.Equal(properties.Length, columns.Count);
                foreach (var c in columns)
                {
                    var p = properties.Single(x => x.Name == c.Name);
                    var type = c.SystemTypeName!.Split('(')[0];
                    var expected = type switch
                    {
                        "bigint" => typeof(long), "int" => typeof(int), "varchar" or "nvarchar" => typeof(string),
                        "datetime" or "datetime2" or "date" => typeof(DateTime?), _ => null,
                    };
                    Assert.True(expected == p.PropertyType, $"{row.Name}.{c.Name}: column {c.SystemTypeName}, property {p.PropertyType.Name}");
                }
            }

            var units = await db.QuerySqlAsync<NcRoundRow>(
                $"SELECT DISTINCT TOP (10) LTRIM(RTRIM(ZedId)) AS ZedId, LTRIM(RTRIM(SectionType)) AS SectionType, CAST(NcCount AS int) AS NcCount FROM {schema}.MsmeRequirements WHERE NcCount > 0;");
            foreach (var u in units)
            {
                var args = new { ZedId = Zed.Core.Assessment.NcCheckpointReplies.Ansi(u.ZedId!), Certification = Zed.Core.Assessment.NcCheckpointReplies.Ansi(u.SectionType!) };
                var r = await db.QuerySqlAsync<Zed.Core.Assessment.NcCheckpointReplies.ReplyRow>(replies, args);
                var ph = await db.QuerySqlAsync<Zed.Core.Assessment.NcCheckpointReplies.PhotoRow>(photos, args);
                Assert.All(Zed.Core.Assessment.NcCheckpointReplies.Combine(r, ph), x => Assert.NotNull(x.RepliedOn));
                await db.QuerySqlAsync<MsmeNcReplies.DueRow>(MsmeNcReplies.DueSql(schema), args);
            }
        }
    }

    private sealed record NcRoundRow(string? ZedId, string? SectionType, int NcCount);

    /// <summary>
    /// 2026-12-20: the checkpoints an NC round raised (NcRaisedCheckpoints, the ZED MSME app's NC screens) on main and
    /// ZED_SURVEILLANCE: each column's declared type is the row property's type, and the statement runs for the units' real rounds
    /// (a raised checkpoint is one the round's answers found No or Partial).
    /// </summary>
    [Fact]
    public async Task The_nc_raised_checkpoint_rows_map()
    {
        if (Db() is not { } db) return;
        var catalog = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ZED_TEST_SQL")).InitialCatalog;
        var surveillance = catalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase) + ".dbo";
        foreach (var schema in new[] { "dbo", surveillance })
        {
            var columns = await db.QuerySqlAsync<DescribedColumn>(
                "SELECT name AS Name, system_type_name AS SystemTypeName FROM sys.dm_exec_describe_first_result_set(@Sql, N'@ZedId varchar(50), @Certification varchar(50), @NcCount int', 0);",
                new { Sql = Zed.Core.Assessment.NcRaisedCheckpoints.Sql(schema) });
            var properties = typeof(Zed.Core.Assessment.NcRaisedCheckpoints.Row).GetProperties();
            Assert.Equal(properties.Length, columns.Count);
            foreach (var c in columns)
            {
                var p = properties.Single(x => x.Name == c.Name);
                var type = c.SystemTypeName!.Split('(')[0];
                var expected = type switch { "bigint" => typeof(long), "int" => typeof(int), "varchar" or "nvarchar" => typeof(string), _ => null };
                Assert.True(expected == p.PropertyType, $"NcRaisedCheckpoints.Row.{c.Name}: column {c.SystemTypeName}, property {p.PropertyType.Name}");
            }

            var rounds = await db.QuerySqlAsync<NcRoundRow>(
                $"SELECT DISTINCT TOP (20) LTRIM(RTRIM(ZedId)) AS ZedId, LTRIM(RTRIM(SectionType)) AS SectionType, CAST(NcCount AS int) AS NcCount FROM {schema}.MsmeRequirements WHERE NcCount > 0;");
            foreach (var r in rounds)
            {
                var rows = await db.QuerySqlAsync<Zed.Core.Assessment.NcRaisedCheckpoints.Row>(Zed.Core.Assessment.NcRaisedCheckpoints.Sql(schema),
                    new { r.ZedId, Certification = r.SectionType, r.NcCount });
                var raised = Zed.Core.Assessment.NcRaisedCheckpoints.Build(rows);
                Assert.All(rows.Where(x => raised.IsRaised(x.SectionCode, x.RequirementCode, x.OptionCode)),
                    x => Assert.Contains(Zed.Core.Assessment.CheckpointAnswers.Normalise(x.SaAnswer) ?? Zed.Core.Assessment.CheckpointAnswers.Normalise(x.DaAnswer), new[] { "No", "Partial" }));
            }
        }
    }

    /// <summary>
    /// 2026-12-21 (migration 0263): an NC reply per checkpoint on the real tables of main and Surveillance, inside a transaction that is
    /// rolled back: the photo (with its checkpoint), the comment, the requirement's reply, then the reads of the round, the replies and
    /// the photos into their row types.
    /// </summary>
    [Fact]
    public async Task The_nc_checkpoint_reply_writes_and_rows_map()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var main = b.InitialCatalog;
        var checkedRounds = 0;
        foreach (var catalog in new[] { main, main.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase) }.Distinct())
        {
            b.InitialCatalog = catalog;
            await using var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString);
            try { await conn.OpenAsync(); }
            catch (Microsoft.Data.SqlClient.SqlException) { continue; }   // that portal's database is not on this server
            // The newest open round of each level that has a requirement with checkpoints.
            var rounds = (await Dapper.SqlMapper.QueryAsync<(string ZedId, string Certification, int RequirementId, int NcCount)>(conn, """
                SELECT TOP (4) LTRIM(RTRIM(r.ZedId)), LTRIM(RTRIM(r.SectionType)), CAST(r.RequirementId AS int), CAST(r.NcCount AS int)
                FROM dbo.MsmeRequirements r
                JOIN dbo.MsmeCertifications c ON c.ZedId = r.ZedId AND c.Certification = r.SectionType AND ISNULL(c.NcCount, 0) = r.NcCount
                WHERE r.NcCount BETWEEN 1 AND 5 AND EXISTS (SELECT 1 FROM dbo.MsmeOptions o WHERE o.ZedId = r.ZedId AND o.SectionType = r.SectionType
                    AND o.NcCount = r.NcCount AND LTRIM(RTRIM(o.SectionCode)) = LTRIM(RTRIM(r.SectionCode)) AND LTRIM(RTRIM(o.RequirementCode)) = LTRIM(RTRIM(r.RequirementCode)))
                ORDER BY CASE WHEN r.SectionType = 'Bronze' THEN 0 ELSE 1 END, r.Id DESC;
                """)).ToList();
            foreach (var round in rounds.GroupBy(r => r.Certification == "Bronze").Select(g => g.First()))
            {
                await using var tx = conn.BeginTransaction();
                var key = new { ZedId = Zed.Core.Assessment.NcCheckpointReplies.Ansi(round.ZedId), Certification = Zed.Core.Assessment.NcCheckpointReplies.Ansi(round.Certification) };
                var requirement = (await Dapper.SqlMapper.QueryAsync<Zed.Core.Assessment.NcCheckpointReplies.RequirementRow>(conn,
                    Zed.Core.Assessment.NcCheckpointReplies.RequirementSql, new { key.ZedId, key.Certification, round.RequirementId }, tx)).Single();
                Assert.Equal(round.NcCount, requirement.NcCount);
                var before = (await Dapper.SqlMapper.QueryAsync<Zed.Core.Assessment.NcCheckpointReplies.RoundRow>(conn,
                    Zed.Core.Assessment.NcCheckpointReplies.RoundSql, new { key.ZedId, key.Certification, RequirementId = (int?)round.RequirementId }, tx)).ToList();
                var option = before[0].OptionCode!;
                var write = new
                {
                    key.ZedId, key.Certification, round.RequirementId, round.NcCount, SectionCode = requirement.SectionCode, RequirementCode = requirement.RequirementCode,
                    OptionCode = option, IsFirst = true, PhotoId = "rowmap0263", Name = "rowmap0263", TimeStamp = "Dec 21, 2026 4:05 PM", Latitude = "22.3",
                    Longitude = "70.8", Extension = "jpg", Comment = "row mapping check", Remarks = "Checkpoint 1: row mapping check",
                    Complete = true,
                };
                await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Core.Assessment.NcCheckpointReplies.PhotoSql, write, tx);
                await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Core.Assessment.NcCheckpointReplies.PhotoSql, write with { }, tx);   // IsFirst again: replaced, not added
                await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Core.Assessment.NcCheckpointReplies.CommentSql, write, tx);
                await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Core.Assessment.NcCheckpointReplies.RequirementReplySql, write, tx);

                var after = (await Dapper.SqlMapper.QueryAsync<Zed.Core.Assessment.NcCheckpointReplies.RoundRow>(conn,
                    Zed.Core.Assessment.NcCheckpointReplies.RoundSql, new { key.ZedId, key.Certification, RequirementId = (int?)null }, tx)).ToList();
                var mine = after.First(r => r.RequirementId == round.RequirementId && r.OptionCode == option);
                Assert.True(mine.Replied);
                Assert.Equal("row mapping check", mine.Comment);
                var replies = (await Dapper.SqlMapper.QueryAsync<Zed.Core.Assessment.NcCheckpointReplies.ReplyRow>(conn,
                    Zed.Core.Assessment.NcCheckpointReplies.RepliesSql, key, tx)).ToList();
                Assert.Contains(replies, r => r.NcCount == round.NcCount && r.OptionCode == option && r.RepliedOn is not null);
                var photos = (await Dapper.SqlMapper.QueryAsync<Zed.Core.Assessment.NcCheckpointReplies.PhotoRow>(conn,
                    Zed.Core.Assessment.NcCheckpointReplies.PhotosSql, key, tx)).Where(p => p.PhotoId == "rowmap0263").ToList();
                var photo = Assert.Single(photos);
                Assert.Equal((round.NcCount, option, "22.3"), (photo.NcCount, photo.OptionCode, photo.Latitude));
                var remarks = await Dapper.SqlMapper.ExecuteScalarAsync<string>(conn,
                    "SELECT TOP (1) MsmeRemarks FROM dbo.MsmeRequirements WHERE ZedId = @ZedId AND SectionType = @Certification AND RequirementId = @RequirementId AND NcCount = @NcCount;",
                    write, tx);
                Assert.Equal("Checkpoint 1: row mapping check", remarks);
                checkedRounds++;
                await tx.RollbackAsync();
            }
        }
        Assert.True(checkedRounds > 0 || Environment.GetEnvironmentVariable("ZED_TEST_SQL_ALLOW_EMPTY") is not null, "no open NC round with checkpoints on this database");
    }

    /// <summary>
    /// 2026-12-22 (migration 0264): the assessor's views of an NC reply's files on the real tables of main and Surveillance, inside a
    /// transaction that is rolled back: a checkpoint reply photo written as the app does, then the files of the requirement row's
    /// reply (none viewed), the view recorded on the photo (and the reply document, where the round has one), and the reads again.
    /// </summary>
    [Fact]
    public async Task The_nc_reply_views_write_and_rows_map()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var main = b.InitialCatalog;
        var checkedRounds = 0;
        foreach (var catalog in new[] { main, main.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase) }.Distinct())
        {
            b.InitialCatalog = catalog;
            await using var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString);
            try { await conn.OpenAsync(); }
            catch (Microsoft.Data.SqlClient.SqlException) { continue; }   // that portal's database is not on this server
            var rounds = (await Dapper.SqlMapper.QueryAsync<(string ZedId, string Certification, int RequirementId, int NcCount, long RowId)>(conn, """
                SELECT TOP (4) LTRIM(RTRIM(r.ZedId)), LTRIM(RTRIM(r.SectionType)), CAST(r.RequirementId AS int), CAST(r.NcCount AS int), CAST(r.Id AS bigint)
                FROM dbo.MsmeRequirements r
                JOIN dbo.MsmeCertifications c ON c.ZedId = r.ZedId AND c.Certification = r.SectionType AND ISNULL(c.NcCount, 0) = r.NcCount
                WHERE r.NcCount BETWEEN 1 AND 5 AND EXISTS (SELECT 1 FROM dbo.MsmeOptions o WHERE o.ZedId = r.ZedId AND o.SectionType = r.SectionType
                    AND o.NcCount = r.NcCount AND LTRIM(RTRIM(o.SectionCode)) = LTRIM(RTRIM(r.SectionCode)) AND LTRIM(RTRIM(o.RequirementCode)) = LTRIM(RTRIM(r.RequirementCode)))
                ORDER BY CASE WHEN r.SectionType = 'Bronze' THEN 0 ELSE 1 END, r.Id DESC;
                """)).ToList();
            foreach (var round in rounds.GroupBy(r => r.Certification == "Bronze").Select(g => g.First()))
            {
                await using var tx = conn.BeginTransaction();
                var key = new { ZedId = Zed.Core.Assessment.NcCheckpointReplies.Ansi(round.ZedId), Certification = Zed.Core.Assessment.NcCheckpointReplies.Ansi(round.Certification) };
                var requirement = (await Dapper.SqlMapper.QueryAsync<Zed.Core.Assessment.NcCheckpointReplies.RequirementRow>(conn,
                    Zed.Core.Assessment.NcCheckpointReplies.RequirementSql, new { key.ZedId, key.Certification, round.RequirementId }, tx)).Single();
                var option = (await Dapper.SqlMapper.QueryAsync<Zed.Core.Assessment.NcCheckpointReplies.RoundRow>(conn,
                    Zed.Core.Assessment.NcCheckpointReplies.RoundSql, new { key.ZedId, key.Certification, RequirementId = (int?)round.RequirementId }, tx)).First().OptionCode!;
                var write = new
                {
                    key.ZedId, key.Certification, round.RequirementId, round.NcCount, requirement.SectionCode, requirement.RequirementCode,
                    OptionCode = option, IsFirst = true, PhotoId = "rowmap0264", Name = "rowmap0264", TimeStamp = "Dec 22, 2026 4:05 PM", Latitude = "22.3",
                    Longitude = "70.8", Extension = "jpg", Comment = "row mapping check", Remarks = "Checkpoint 1: row mapping check", Complete = true,
                };
                await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Core.Assessment.NcCheckpointReplies.PhotoSql, write, tx);
                await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Core.Assessment.NcCheckpointReplies.CommentSql, write, tx);
                await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Core.Assessment.NcCheckpointReplies.RequirementReplySql, write, tx);

                var args = new { Id = round.RowId, key.ZedId, key.Certification, UserId = Zed.Core.Assessment.NcCheckpointReplies.Ansi("ROWMAP0264") };
                var files = Zed.Core.Assessment.NcReplyViews.Shown(await Dapper.SqlMapper.QueryAsync<Zed.Core.Assessment.NcReplyViews.FileRow>(conn,
                    Zed.Core.Assessment.NcReplyViews.FilesSql, args, tx));
                var photo = Assert.Single(files, f => f.Kind == Zed.Core.Assessment.NcReplyViews.Photo && f.OptionCode == option);
                Assert.All(files, f => Assert.False(f.Viewed));
                Assert.True(Zed.Core.Assessment.NcReplyViews.For(files, option).Locked);

                foreach (var f in files)
                    Assert.Equal(1, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Core.Assessment.NcReplyViews.MarkSql,
                        new { Kind = Zed.Core.Assessment.NcCheckpointReplies.Ansi(f.Kind), f.Id, key.ZedId, key.Certification, args.UserId }, tx));
                // Not a reply file of this unit: nothing changes.
                Assert.Equal(0, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Core.Assessment.NcReplyViews.MarkSql,
                    new { Kind = Zed.Core.Assessment.NcCheckpointReplies.Ansi("photo"), Id = photo.Id, ZedId = Zed.Core.Assessment.NcCheckpointReplies.Ansi("ZEDNOSUCH0264"), key.Certification, args.UserId }, tx));

                files = Zed.Core.Assessment.NcReplyViews.Shown(await Dapper.SqlMapper.QueryAsync<Zed.Core.Assessment.NcReplyViews.FileRow>(conn,
                    Zed.Core.Assessment.NcReplyViews.FilesSql, args, tx));
                Assert.All(files, f => Assert.True(f.Viewed));
                Assert.False(Zed.Core.Assessment.NcReplyViews.For(files, option).Locked);
                // Another user has not opened them.
                Assert.All(Zed.Core.Assessment.NcReplyViews.Shown(await Dapper.SqlMapper.QueryAsync<Zed.Core.Assessment.NcReplyViews.FileRow>(conn,
                    Zed.Core.Assessment.NcReplyViews.FilesSql, args with { UserId = Zed.Core.Assessment.NcCheckpointReplies.Ansi("ROWMAPOTHER") }, tx)), f => Assert.False(f.Viewed));

                var viewed = (await Dapper.SqlMapper.QueryAsync<Zed.Core.Assessment.NcReplyViews.ViewedRow>(conn,
                    Zed.Core.Assessment.NcReplyViews.ViewedSql, new { key.ZedId, key.Certification, args.UserId }, tx)).ToList();
                Assert.Contains(viewed, v => v.Kind == Zed.Core.Assessment.NcReplyViews.Photo && v.Id == photo.Id);
                Assert.Equal(files.Count, viewed.Count);
                checkedRounds++;
                await tx.RollbackAsync();
            }
        }
        Assert.True(checkedRounds > 0 || Environment.GetEnvironmentVariable("ZED_TEST_SQL_ALLOW_EMPTY") is not null, "no open NC round with checkpoints on this database");
    }

    /// <summary>2026-12-02: a procedure that selects nothing (ZED_CONSULTANT's SP_INSERT_USER) reads as no result sets, not a 500.</summary>
    [Fact]
    public async Task A_procedure_without_a_result_set_reads_empty()
    {
        if (Db() is not { } db) return;
        var sets = await db.QueryProcMultipleAsync("sp_executesql", new { stmt = "SET NOCOUNT ON; DECLARE @x int = 1;" });
        Assert.Equal(0, sets.Count);
        Assert.Null(sets.Scalar(0));
        Assert.Empty(sets[0]);
    }

    /// <summary>2026-12-03: the ZED SA app's site exterior photos with their coordinates (shown on one line under each photo).</summary>
    [Fact]
    public async Task The_app_site_photo_rows_map()
    {
        if (Db() is not { } db) return;
        foreach (var id in await SomeZedIdsAsync(db))
            await db.QuerySqlAsync<Zed.Portal.Features.Staff.SiteReview.SiteReviewController.AppSitePhotoRow>(
                Zed.Portal.Features.Staff.SiteReview.SiteReviewController.AppSitePhotosSql, new { ZedId = id, Certification = "Silver" });
    }

    /// <summary>2026-12-04 (migration 0133): the ZED SA app's own answers, read as the onsite review reads them (SiteAppAnswers).</summary>
    [Fact]
    public async Task The_site_app_answer_rows_map()
    {
        if (Db() is not { } db) return;
        foreach (var id in (await SomeZedIdsAsync(db)).Take(5))
        {
            var args = new { ZedId = id, Certification = "Silver" };
            await db.QuerySqlAsync<Zed.Core.Assessment.SiteAppAnswers.Row>(Zed.Core.Assessment.SiteAppAnswers.CheckpointsSql, args);
            await db.QuerySqlAsync<Zed.Core.Assessment.SiteAppAnswers.Row>(Zed.Core.Assessment.SiteAppAnswers.RequirementsSql, args);
        }
    }

    /// <summary>
    /// 2026-12-04: the ESG checklist served to a unit: its sector, NIC sector (Msme) and the type of its NIC sector (dbo.Sectors).
    /// The surveillance database has the same columns (ZED_TEST_SQL on ZEDV4CHK_ZED_SURVEILLANCE runs it there).
    /// </summary>
    [Fact]
    public async Task The_esg_unit_rows_map()
    {
        if (Db() is not { } db) return;
        var ids = (await db.QuerySqlAsync<IdRow>("SELECT TOP (20) ZedId FROM dbo.Msme WHERE ZedId IS NOT NULL ORDER BY ZedId DESC;")).Select(r => r.ZedId!.Trim()).ToList();
        Assert.NotEmpty(ids);
        var read = 0;
        foreach (var id in ids)
            read += (await db.QuerySqlAsync<Zed.Core.Forms.EsgUnitRow>(Zed.Core.Forms.EsgUnit.Sql, new { ZedId = id })).Count;
        Assert.True(read > 0);
        var unit = await Zed.Core.Forms.EsgUnit.ForAsync(db, ids[0], "BronzeSurveillance", Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, default);
        Assert.Equal("Bronze", unit.Level);
    }

    /// <summary>2026-12-10: the lists' "E-mail ID" search reads the units of a registered e-mail (each portal's dbo.Msme).</summary>
    [Fact]
    public async Task The_unit_email_search_rows_map()
    {
        if (Db() is not { } db) return;
        var email = (await db.QuerySqlAsync<EmailRow>("SELECT TOP (1) PledgeEmailId AS Email FROM dbo.Msme WHERE PledgeEmailId LIKE '%@%' ORDER BY ZedId DESC;"))
            .FirstOrDefault()?.Email;
        if (email is null) return;
        var part = email.Trim()[..Math.Min(email.Trim().Length, 8)].ToUpperInvariant();
        var ids = await Zed.Portal.Features.Staff.Search.UnitEmailSearch.ZedIdsAsync(db, part, default);
        Assert.NotEmpty(ids);
        Assert.Empty(await Zed.Portal.Features.Staff.Search.UnitEmailSearch.ZedIdsAsync(db, "_%[no-such-mail@", default));
    }

    private sealed record EmailRow(string? Email);

    [Fact]
    public async Task The_same_pan_status_rows_map()
    {
        if (Db() is not { } db) return;
        var ids = await SomeZedIdsAsync(db);
        Assert.NotEmpty(await db.QuerySqlAsync<SamePanUnits.StatusRow>(SamePanUnits.StatusSql, new { Ids = ids }));
    }

    /// <summary>
    /// 2026-12-10: Handholding's same-PAN reads of the main database's registrations (ZEDCS_V2_LIVE.dbo, same server), run from
    /// ZED_TEST_SQL's ZED_CONSULTANT namesake as the Consultancy host runs them: the PAN, the units, the counts and the certifications.
    /// </summary>
    [Fact]
    public async Task The_handholding_same_pan_reads_of_the_main_registrations_map()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var consultant = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase);
        if (consultant == b.InitialCatalog) return;
        b.InitialCatalog = consultant;
        var db = new SqlExecutor(b.ConnectionString);
        var m = SamePanUnits.MainMaster;
        var ids = (await db.QuerySqlAsync<IdRow>($"SELECT TOP (20) ZedId FROM {m}.MsmeBasicInformation WHERE NULLIF(LTRIM(RTRIM(PanNo)), '') IS NOT NULL ORDER BY ZedId DESC;"))
            .Select(r => r.ZedId!.Trim()).ToList();
        Assert.NotEmpty(ids);
        var p = new { ZedId = new Dapper.DbString { Value = ids[0], IsAnsi = true, Length = 50 } };
        Assert.NotEmpty(await db.QuerySqlAsync<PanOnly>(SamePanUnits.In(Zed.Portal.Features.Staff.MsmeProfile.StaffMsmeProfileController.PanSql, m), p));
        Assert.NotEmpty(await db.QuerySqlAsync<Zed.Portal.Features.Staff.MsmeProfile.StaffMsmeProfileController.SamePanRow>(
            SamePanUnits.In(Zed.Portal.Features.Staff.MsmeProfile.StaffMsmeProfileController.SamePanSql, m), p));
        Assert.NotEmpty(await db.QuerySqlAsync<SamePanUnits.CountRow>(SamePanUnits.In(SamePanUnits.CountsSql, m), new { Ids = ids }));
        await db.QuerySqlAsync<SamePanUnits.StatusRow>(SamePanUnits.In(SamePanUnits.StatusSql, m), new { Ids = ids });
        // The Handholding cases themselves, in the Consultancy database.
        await db.QuerySqlAsync<SamePanUnits.StatusRow>(SamePanUnits.StatusSql, new { Ids = ids });
    }

    private sealed record PanOnly(string? PanNo);

    /// <summary>2026-12-04 (zedv3 server logs: "Incorrect syntax near the keyword 'By'" since 17 Nov): the submission checklists
    /// ticked with a case, read with the column alias bracketed.</summary>
    [Fact]
    public async Task The_submission_checklist_records_read()
    {
        if (Db() is not { } db) return;
        var row = (await db.QuerySqlAsync<IdRow>("SELECT TOP (1) ZedId FROM dbo.MsmeCertifications ORDER BY Id DESC;")).First();
        await db.QuerySqlAsync<Zed.Core.Assessment.SubmissionChecklists.Record>(Zed.Core.Assessment.SubmissionChecklists.UnitSql,
            new { ZedId = row.ZedId!.Trim(), Certification = "Silver" });
    }

    [Fact]
    public async Task The_dashboard_path_and_certified_rows_map()
    {
        if (Db() is not { } db) return;
        foreach (var id in await SomeZedIdsAsync(db))
        {
            await db.QuerySqlAsync<MsmeDashboardController.DesktopPathRow>(MsmeDashboardController.DesktopPathSql, new { ZedId = id });
            await db.QuerySqlAsync<MsmeDashboardController.CertifiedRow>(MsmeDashboardController.CertifiedOnSql, new { ZedId = id });
        }
    }

    /// <summary>
    /// 2026-12-03: the registration contact person (migration 0131): the profile's read of the four columns, and the save
    /// after registration with the longest values inside a rolled-back transaction (column sizes and types).
    /// </summary>
    [Fact]
    public async Task The_registration_contact_person_rows_map_and_save()
    {
        if (Db() is not { } db) return;
        var ids = await SomeZedIdsAsync(db);
        foreach (var id in ids)
            await db.QuerySqlAsync<RegistrationContactPerson.Row>(RegistrationContactPerson.ReadSql,
                new { ZedId = new Dapper.DbString { Value = id, IsAnsi = true, Length = 50 } });
        var name = new string('अ', RegistrationContactPerson.NameMax);
        var email = new string('a', 100) + "@example.com";
        // No pledge e-mail: the address given at registration; with one: the current pledge e-mail (the owner, 2026-12-03).
        var saved = await db.QuerySqlAsync<RegistrationContactPerson.Row>("SET NOCOUNT ON; BEGIN TRAN; UPDATE dbo.Msme SET PledgeEmailId = NULL WHERE ZedId = @ZedId; "
            + RegistrationContactPerson.SaveSql + " " + RegistrationContactPerson.ReadSql + " ROLLBACK;", new
        {
            Name = new Dapper.DbString { Value = name, IsAnsi = false, Length = RegistrationContactPerson.NameMax },
            Designation = new Dapper.DbString { Value = name, IsAnsi = false, Length = RegistrationContactPerson.DesignationMax },
            Mobile = new Dapper.DbString { Value = "9876543210", IsAnsi = true, Length = 10 },
            Email = new Dapper.DbString { Value = email, IsAnsi = true, Length = 200 },
            ZedId = new Dapper.DbString { Value = ids[0], IsAnsi = true, Length = 50 },
        });
        var row = Assert.Single(saved);
        Assert.Equal(name, row.ContactPersonName);
        Assert.Equal("9876543210", row.ContactPersonMobile);
        Assert.Equal(email, row.ContactPersonEmail);
        var pledge = await db.QuerySqlAsync<RegistrationContactPerson.Row>("SET NOCOUNT ON; BEGIN TRAN; UPDATE dbo.Msme SET PledgeEmailId = 'pledge@example.com' WHERE ZedId = @ZedId; "
            + RegistrationContactPerson.SaveSql + " " + RegistrationContactPerson.ReadSql + " ROLLBACK;", new
        {
            Name = new Dapper.DbString { Value = "R Sharma", IsAnsi = false, Length = RegistrationContactPerson.NameMax },
            Designation = new Dapper.DbString { Value = "Director", IsAnsi = false, Length = RegistrationContactPerson.DesignationMax },
            Mobile = new Dapper.DbString { Value = "9876543210", IsAnsi = true, Length = 10 },
            Email = new Dapper.DbString { Value = email, IsAnsi = true, Length = 200 },
            ZedId = new Dapper.DbString { Value = ids[0], IsAnsi = true, Length = 50 },
        });
        Assert.Equal("pledge@example.com", Assert.Single(pledge).ContactPersonEmail);
        Assert.Empty(await db.QuerySqlAsync<RegistrationContactPerson.Row>(RegistrationContactPerson.ReadSql.TrimEnd(';') + " AND ContactPersonName = @Name;",
            new { ZedId = new Dapper.DbString { Value = ids[0], IsAnsi = true, Length = 50 }, Name = new Dapper.DbString { Value = name, IsAnsi = false, Length = 150 } }));
    }

    /// <summary>2026-12-03: the levels' Open to (migration 0124) and a save inside a rolled-back transaction (the check constraint).</summary>
    [Fact]
    public async Task The_level_open_to_rows_map_and_save()
    {
        if (Db() is not { } db) return;
        Assert.NotEmpty(await db.QuerySqlAsync<Zed.Portal.Features.CertLevels.LevelOpenTo.Row>(Zed.Portal.Features.CertLevels.LevelOpenTo.ReadSql));
        await db.ExecuteSqlAsync("BEGIN TRAN; " + Zed.Portal.Features.CertLevels.LevelOpenTo.SaveSql + " ROLLBACK;", new { Code = "ZEDX", OpenTo = "Services" });
    }

    /// <summary>
    /// 2026-12-03: the joining reward switch: the Admin page's row (with a saved row inside a rolled-back transaction) and the
    /// other portals' rows as the main host reads them (their database names carry the test set's prefix).
    /// </summary>
    [Fact]
    public async Task The_joining_reward_switch_rows_map()
    {
        if (Db() is not { } db) return;
        var saved = await db.QuerySqlAsync<Zed.Portal.Features.Staff.Fees.JoiningRewardSwitchController.SettingRow>(
            "SET NOCOUNT ON; BEGIN TRAN; DELETE FROM dbo.V4Settings WHERE SettingKey = @SettingKey; INSERT INTO dbo.V4Settings (SettingKey, SettingValue, UpdatedBy) VALUES (@SettingKey, N'2026-12-29', 'TEST'); " +
            Zed.Portal.Features.Staff.Fees.JoiningRewardSwitchController.ReadSql + " ROLLBACK;", new { SettingKey = Zed.Core.Payments.JoiningRewardSwitch.FromKey });
        Assert.Equal("TEST", Assert.Single(saved, r => r is { SettingKey: Zed.Core.Payments.JoiningRewardSwitch.FromKey, SettingValue: "2026-12-29" }).UpdatedBy);
        var catalog = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ZED_TEST_SQL")).InitialCatalog;
        var prefix = catalog.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? catalog[..^"ZEDCS_V2_LIVE".Length] : "";
        foreach (var portal in new[] { Zed.Core.Http.PortalSystem.Consultancy, Zed.Core.Http.PortalSystem.Surveillance })
        {
            var database = Zed.Core.Payments.JoiningRewardSwitch.DatabaseOf(portal);
            await db.QuerySqlAsync<Zed.Core.Data.PortalSettings.SettingRow>(Zed.Core.Payments.JoiningRewardSwitch.OtherSql(portal).Replace(database + ".", prefix + database + ".", StringComparison.Ordinal));
        }
        // 2026-12-29: the unit's registration date (one row of nulls for an unknown ZED ID).
        var unitSql = Zed.Core.Payments.JoiningRewardSwitch.UnitSql.Replace("ZEDCS_V2_LIVE.", prefix + "ZEDCS_V2_LIVE.", StringComparison.Ordinal);
        Assert.Null(Assert.Single(await db.QuerySqlAsync<Zed.Core.Payments.JoiningRewardSwitch.UnitRow>(unitSql, new { ZedId = "NO-SUCH-ID" })).RegisteredOn);
        foreach (var id in await db.QuerySqlAsync<string>("SELECT TOP (5) ZedId FROM dbo.Msme WHERE ZedId IS NOT NULL AND CreatedDate IS NOT NULL ORDER BY CreatedDate DESC;"))
            Assert.NotNull(Assert.Single(await db.QuerySqlAsync<Zed.Core.Payments.JoiningRewardSwitch.UnitRow>(unitSql, new { ZedId = id })).RegisteredOn);
    }

    /// <summary>2026-12-02: the Allot list's site-stage rows (rejected, or waiting at the agency for the site assessor; ZEDM000005).</summary>
    [Fact]
    public async Task The_allot_list_site_rows_map()
    {
        if (Db() is not { } db) return;
        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.SiteRejections.Row>(Zed.Portal.Features.Staff.Assessment.SiteRejections.Sql,
            new { ZedId = (string?)null, Certification = (string?)null, State = (string?)null, MsmeSize = (string?)null, Gender = (string?)null });
    }

    [Fact]
    public async Task The_assessors_states_and_sectors_map()
    {
        if (Db() is not { } db) return;
        var ids = (await db.QuerySqlAsync<IdRow>("SELECT TOP (50) UserId AS ZedId FROM dbo.Users WHERE RoleId = 3;")).Select(r => r.ZedId!.Trim()).ToList();
        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.AssessorAreas.Row>(Zed.Portal.Features.Staff.Users.AssessorAreas.Sql, new { Ids = ids });
    }

    /// <summary>2026-12-01: the assessor's Completed list (DA / SA / both), for every assessor with records, with and without the filters.</summary>
    [Fact]
    public async Task The_assessor_completed_rows_map()
    {
        if (Db() is not { } db) return;
        var ids = (await db.QuerySqlAsync<IdRow>(
            "SELECT DISTINCT TOP (50) X.Id AS ZedId FROM dbo.MsmeCertifications P CROSS APPLY (VALUES (P.DesktopAssessorId), (P.SiteAssessorId), (P.CoAssessorId)) X(Id) " +
            "WHERE X.Id IS NOT NULL;")).Select(r => r.ZedId!.Trim()).ToList();
        foreach (var id in ids)
        {
            await db.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.AssessmentResultsController.AssessorRow>(
                Zed.Portal.Features.Staff.Assessment.AssessmentResultsController.AssessorCompletedSql,
                new { UserId = id, State = (int?)null, Level = (string?)null, Size = (string?)null, ZedId = (string?)null, UnitName = (string?)null, Udyam = (string?)null });
            await db.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.AssessmentResultsController.AssessorRow>(
                Zed.Portal.Features.Staff.Assessment.AssessmentResultsController.AssessorCompletedSql,
                new { UserId = id, State = (int?)27, Level = "Silver", Size = "Small", ZedId = "ZED", UnitName = "a", Udyam = "UDYAM" });
        }
    }

    /// <summary>2026-12-05 (Operation Admin audit): the phase and surveillance due date added to a scoped login's Completed list.</summary>
    [Fact]
    public async Task The_scoped_completed_record_columns_map()
    {
        if (Db() is not { } db) return;
        var ids = (await db.QuerySqlAsync<IdRow>("SELECT TOP (200) ZedId FROM dbo.MsmeCertifications WHERE ZedId IS NOT NULL ORDER BY Id DESC;"))
            .Select(r => r.ZedId!.Trim()).ToArray();
        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.AssessmentResultsController.RecordColumns>(
            Zed.Portal.Features.Staff.Assessment.AssessmentResultsController.RecordColumnsSql, new { ZedIds = ids });
    }

    /// <summary>
    /// 2026-12-01: the milestone page's owner video byte row (ZED_CONSULTANT: the ZED_TEST_SQL database with ZEDCS_V2_LIVE read as
    /// ZED_CONSULTANT, e.g. ZEDV4CHK_ZED_CONSULTANT). Migration 0123's columns and a milestone 3 video and photo are added inside a
    /// transaction that is rolled back, so the row is read with values in every column.
    /// </summary>
    [Fact]
    public async Task The_owner_video_byte_row_maps()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var consultant = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase);
        if (consultant == b.InitialCatalog) return;
        b.InitialCatalog = consultant;

        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();
        foreach (var column in new[] { "OwnerName", "OwnerDesignation" })
            await Dapper.SqlMapper.ExecuteAsync(conn,
                $"IF COL_LENGTH('dbo.MsmeCertifications', '{column}') IS NULL ALTER TABLE dbo.MsmeCertifications ADD {column} nvarchar(200) NULL;", transaction: tx);
        var unit = (await Dapper.SqlMapper.QueryAsync<(string ZedId, string Certification)>(conn,
            "SELECT TOP (1) ZedId, Certification FROM dbo.MsmeCertifications WHERE NcCount = 3 ORDER BY Id DESC;", transaction: tx)).ToList();
        if (unit.Count == 0) return;
        var args = new { unit[0].ZedId, unit[0].Certification, NcCount = Zed.Portal.Features.Consultancy.Milestones.MilestoneOwnerVideo.Milestone };
        await Dapper.SqlMapper.ExecuteAsync(conn,
            "UPDATE dbo.MsmeCertifications SET OwnerName = N'Owner', OwnerDesignation = N'Proprietor' WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @NcCount; " +
            "INSERT dbo.SaPhotos (ZedId, Certification, PhotoId, Name, [TimeStamp], Latitude, Longitude, PhotoType, NcCount, PhotoExtension, CreatedDate) VALUES " +
            "(@ZedId, @Certification, 'OV1', '58', 'Dec 01, 2026 10:15 AM', '28.6', '77.2', 'OwnerVideo', @NcCount, '.mp4', GETDATE()), " +
            "(@ZedId, @Certification, 'OP1', 'Owner', 'Dec 01, 2026 10:16 AM', '28.6', '77.2', 'OwnerPhoto', @NcCount, '.jpg', GETDATE());", args, tx);

        var row = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Consultancy.Milestones.MilestoneOwnerVideo.Row>(conn,
            Zed.Portal.Features.Consultancy.Milestones.MilestoneOwnerVideo.Sql, args, tx)).Single();
        Assert.Equal("Owner", row.OwnerName);
        Assert.Equal("Proprietor", row.OwnerDesignation);
        Assert.Equal("OV1", row.VideoId);
        Assert.Equal("58", row.VideoSeconds);
        Assert.NotNull(row.VideoCreatedDate);
        Assert.Equal("OP1", row.PhotoId);
        await tx.RollbackAsync();
    }

    /// <summary>
    /// 2026-12-17 (handholding case study): the rows the case study reads from ZED_CONSULTANT (the ZED_TEST_SQL database with
    /// ZEDCS_V2_LIVE read as ZED_CONSULTANT, e.g. ZEDV4CHK_ZED_CONSULTANT) map to their record types.
    /// </summary>
    [Fact]
    public async Task The_case_study_rows_map()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var consultant = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase);
        if (consultant == b.InitialCatalog) return;
        b.InitialCatalog = consultant;
        var db = new SqlExecutor(b.ConnectionString);

        var latest = (await db.QuerySqlAsync<Zed.Portal.Features.Documents.CaseStudySettingsController.CaseRow>(
            Zed.Portal.Features.Documents.CaseStudySettingsController.LatestCaseSql, new { Last = 3 })).FirstOrDefault();
        var unit = (await db.QuerySqlAsync<(string ZedId, string Certification)>(
            "SELECT TOP (1) C.ZedId, C.Certification FROM dbo.MsmeCertifications C WHERE C.NcCount = 3 " +
            "AND EXISTS (SELECT 1 FROM dbo.ConsultancyBasicInformation B WHERE B.ZedId = C.ZedId AND B.CertificationType = C.Certification) ORDER BY C.Id DESC;")).ToList();
        if (unit.Count == 0) return;
        var args = new { unit[0].ZedId, unit[0].Certification };
        Assert.NotEmpty(await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.BasicRow>(Zed.Portal.Features.Documents.ReportPages.BasicInfoSql, new { args.ZedId, args.Certification, Last = 3 }));
        var milestones = await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.MilestoneRow>(Zed.Portal.Features.Documents.ReportPages.MilestonesSql, args);
        Assert.NotEmpty(milestones);
        _ = await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.PhotoRow>(Zed.Portal.Features.Documents.ReportPages.PhotosSql, args);
        Assert.NotEmpty(await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.CaseUnitRow>(Zed.Portal.Features.Documents.ReportPages.CaseUnitSql, args));

        // 2026-12-23: the unit's products are read from main, those of its latest certification.
        var main = new SqlExecutor(cs);
        var maker = (await main.QuerySqlAsync<(string ZedId, int Products)>(
            "SELECT TOP (1) ZedId, COUNT(*) AS Products FROM dbo.MsmeProducts WHERE ISNULL(NcCount, 0) = 0 AND ProductName <> '' GROUP BY ZedId ORDER BY MAX(Id) DESC;")).ToList();
        if (maker.Count > 0)
            Assert.NotEmpty(await main.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.CaseProductRow>(
                Zed.Portal.Features.Documents.ReportPages.CaseProductsSql, new { maker[0].ZedId }));
        Assert.True(latest is null || latest.ZedId is { Length: > 0 });
    }

    /// <summary>2026-12-23: the handholding milestone report reads its own rows; each must map against the real columns.</summary>
    [Fact]
    public async Task The_milestone_report_rows_map()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var consultant = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase);
        if (consultant == b.InitialCatalog) return;
        b.InitialCatalog = consultant;
        var db = new SqlExecutor(b.ConnectionString);
        var unit = (await db.QuerySqlAsync<(string ZedId, string Certification)>(
            "SELECT TOP (1) C.ZedId, C.Certification FROM dbo.MsmeCertifications C WHERE C.NcCount = 1 " +
            "AND EXISTS (SELECT 1 FROM dbo.TrainingInfo T WHERE T.ZedId = C.ZedId AND T.CertificationType = C.Certification AND T.NcCount = 1) ORDER BY C.Id DESC;")).ToList();
        if (unit.Count == 0) return;
        var args = new { unit[0].ZedId, unit[0].Certification, UnitId = unit[0].ZedId, Milestone = 1 };

        var row = (await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.MilestoneCaseRow>(Zed.Portal.Features.Documents.ReportPages.MilestoneRowSql, args))[0];
        Assert.True(row is { Id: > 0, NcCount: 1 });
        Assert.NotEmpty(await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.MilestoneTrainingRow>(Zed.Portal.Features.Documents.ReportPages.MilestoneTrainingsSql, args));
        _ = await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.MilestoneNameRow>(Zed.Portal.Features.Documents.ReportPages.MilestoneNamesSql, new { Ids = new[] { row.SiteAssessorId ?? "" } });
        _ = await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.MilestoneBulletRow>(Zed.Portal.Features.Documents.ReportPages.MilestoneBulletsSql, args);
        _ = await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.MilestoneMeetingRow>(Zed.Portal.Features.Documents.ReportPages.MilestoneMeetingsSql, args);
        _ = await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.MilestoneTextRow>(Zed.Portal.Features.Documents.ReportPages.MilestoneClosingSql, args);
        _ = await db.QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.MilestoneHistoryRow>(Zed.Portal.Features.Documents.ReportPages.MilestoneHistorySql, args);
        _ = await new SqlExecutor(cs).QuerySqlAsync<Zed.Portal.Features.Documents.ReportPages.MilestoneTextRow>(Zed.Portal.Features.Documents.ReportPages.MilestoneMaterialsSql, new { args.ZedId });
    }

    /// <summary>
    /// 2026-12-03: the new ZED SA app's two site exterior photos, saved as SP_SA_APP_INSERT_OPEN_MEETING saves them (Name
    /// "Site Exterior Photo 1 / 2", PhotoFileName Name_PhotoId, NcCount from the record), inside a transaction that is rolled back.
    /// </summary>
    [Fact]
    public async Task The_app_site_exterior_photo_rows_map()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(cs);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();
        var unit = (await Dapper.SqlMapper.QueryAsync<(string ZedId, string Certification)>(conn,
            "SELECT TOP (1) ZedId, Certification FROM dbo.MsmeCertifications ORDER BY Id DESC;", transaction: tx)).ToList();
        if (unit.Count == 0) return;
        var args = new { unit[0].ZedId, unit[0].Certification };
        await Dapper.SqlMapper.ExecuteAsync(conn,
            "INSERT dbo.SaPhotos (ZedId, AssessorId, Certification, PhotoType, PhotoId, Name, [TimeStamp], Latitude, Longitude, PhotoExtension, NcCount, PhotoFileName) VALUES " +
            "(@ZedId, 'SA1', @Certification, 'Open Meeting', 'u1', 'Site Exterior Photo 1', 'Dec 02, 2026 5:40 PM', '21.17', '72.83', NULL, NULL, 'Site Exterior Photo 1_u1'), " +
            "(@ZedId, 'SA1', @Certification, 'Open Meeting', 'u2', 'Site Exterior Photo 2', 'Dec 02, 2026 5:41 PM', '21.17', '72.83', NULL, 0, 'Site Exterior Photo 2_u2'), " +
            "(@ZedId, 'SA1', @Certification, 'Open Meeting', 'u3', 'Opening Meeting Photo', 'Dec 02, 2026 5:45 PM', '21.17', '72.83', NULL, 0, 'Opening Meeting Photo_u3');", args, tx);

        var rows = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.SiteReview.SiteReviewController.AppSitePhotoRow>(conn,
            Zed.Portal.Features.Staff.SiteReview.SiteReviewController.AppSitePhotosSql, args, tx)).ToList();
        Assert.Equal(["Site Exterior Photo 1_u1", "Site Exterior Photo 2_u2"], rows.Select(r => r.PhotoFileName).Where(f => f!.EndsWith("_u1") || f.EndsWith("_u2")));
        Assert.DoesNotContain(rows, r => r.Name == "Opening Meeting Photo");

        // 2026-12-30 (migration 0318): only an outside picture takes the mark "not confirmed as real".
        foreach (var photo in new[] { "u2", "u3" })
            await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Core.Assessment.OutsidePictures.MarkSql, new { args.ZedId, PhotoId = photo }, tx);
        var marked = (await Dapper.SqlMapper.QueryAsync<long>(conn, Zed.Core.Assessment.OutsidePictures.MarkedSql, args, tx)).ToList();
        Assert.Equal([rows.Single(r => r.PhotoFileName!.EndsWith("_u2")).Id], marked);
        await tx.RollbackAsync();
    }

    /// <summary>2026-12-30: the outside pictures and their mark on ZED_TEST_SQL's surveillance and consultancy namesakes.</summary>
    [Fact]
    public async Task The_outside_pictures_read_on_the_other_portals()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        foreach (var name in new[] { "ZED_SURVEILLANCE", "ZED_CONSULTANT" })
        {
            var other = new SqlExecutor(cs.Replace("ZEDCS_V2_LIVE", name));
            _ = await Zed.Core.Assessment.OutsidePictures.MarkedAsync(other, "ZEDMSME000001", "Silver");
            if (name == "ZED_SURVEILLANCE")
                _ = await other.QuerySqlAsync<Zed.Portal.Features.Staff.SiteReview.SiteReviewController.AppSitePhotoRow>(
                    Zed.Portal.Features.Staff.SiteReview.SiteReviewController.SurveillanceSitePhotosSql, new { ZedId = "ZEDMSME000001", Certification = "Silver" });
        }
    }

    /// <summary>
    /// 2026-12-03 (migration 0125): the surveillance fee per round on ZED_TEST_SQL's ZED_SURVEILLANCE namesake, inside a
    /// transaction that is rolled back: Set Separate Fee's copy, the rows read back with their round, a new fee set copying the
    /// round, the paid check and the delete; the column refuses round 0.
    /// </summary>
    [Fact]
    public async Task The_surveillance_round_fee_rows_copy_read_and_delete()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase);
        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString);
        try { await conn.OpenAsync(); }
        catch (Microsoft.Data.SqlClient.SqlException) { return; }
        if (await Dapper.SqlMapper.ExecuteScalarAsync<int?>(conn, "SELECT COL_LENGTH('dbo.AssessmentFee', 'SurveillanceNo');") is null) return;
        await using var tx = conn.BeginTransaction();
        var ids = (await Dapper.SqlMapper.QueryAsync<int>(conn,
            "INSERT INTO dbo.AssessmentFee (EnterpriseTypee, Certification, SpecialCategory, IsActive, SubsidyPercentage, AssessmentFee, Coupon) OUTPUT inserted.Id " +
            "VALUES ('V4TEST', 'Silver', 0, 1, 80, 20000, NULL), ('V4TEST', 'Silver', 0, 1, 80, 20000, 1000);", transaction: tx)).ToList();
        var columns = (await Dapper.SqlMapper.QueryAsync<string>(conn, Zed.Portal.Features.Staff.Fees.FeeSets.ColumnsSql, transaction: tx)).ToList();
        Assert.Contains("SurveillanceNo", columns);
        await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Fees.FeeSets.RoundCopySql(columns, ids).Replace("BEGIN TRANSACTION;", "").Replace("COMMIT;", ""),
            new { Round = 2 }, tx);
        var rows = (await Dapper.SqlMapper.QueryAsync(conn, "EXEC dbo.SP_MASTER_GET_ASSESSMENT_FEE @MsmeType = 'V4TEST';", transaction: tx))
            .Select(r => Zed.Portal.Features.Staff.Fees.FeeRow.From((IDictionary<string, object?>)r)).ToList();
        Assert.Equal([null, null, 2, 2], rows.Select(r => r.SurveillanceNo));
        Assert.Equal([null, 1000m, null, 1000m], rows.Select(r => r.Coupon));
        var own = rows.Where(r => r.SurveillanceNo == 2).Select(r => r.Id).ToList();

        // A new fee set copies the column with the others.
        var from = DateTime.Today.AddYears(50);
        await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Fees.FeeSets.CopySql(columns).Replace("BEGIN TRANSACTION;", "").Replace("COMMIT;", ""),
            new { From = from, Next = (DateTime?)null }, tx);
        Assert.Equal(2, await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn,
            "SELECT COUNT(*) FROM dbo.AssessmentFee WHERE EnterpriseTypee = 'V4TEST' AND EffectiveFrom = @From AND SurveillanceNo = 2;", new { From = from }, tx));

        Assert.Equal(0, (await Dapper.SqlMapper.QueryAsync<int>(conn, Zed.Portal.Features.Staff.Fees.AssessmentFeesController.RoundPaidSql(own), transaction: tx)).Single());
        Assert.Equal(2, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Fees.AssessmentFeesController.RoundDeleteSql(own), new { Round = 2 }, tx));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Dapper.SqlMapper.ExecuteAsync(conn,
            "UPDATE dbo.AssessmentFee SET SurveillanceNo = 0 WHERE Id = @Id;", new { Id = ids[0] }, tx));
        await tx.RollbackAsync();
    }

    /// <summary>
    /// 2026-12-02: "My profile" (GET api/staff/profile/me) on the three databases (ZED_TEST_SQL's, and its ZED_CONSULTANT and
    /// ZED_SURVEILLANCE namesakes): the account row of users of every role there, with two sign-ins added inside a transaction that is
    /// rolled back (so the previous sign-in has a value), and the states / NIC sectors rows.
    /// </summary>
    [Fact]
    public async Task The_staff_profile_rows_map()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var main = b.InitialCatalog;
        var read = 0;
        foreach (var catalog in new[] { main, main.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase),
                     main.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase) }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            b.InitialCatalog = catalog;
            await using var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString);
            try { await conn.OpenAsync(); }
            catch (Microsoft.Data.SqlClient.SqlException) when (catalog != main) { continue; }
            await using var tx = conn.BeginTransaction();
            var users = (await Dapper.SqlMapper.QueryAsync<(string UserId, int RoleId)>(conn,
                "SELECT UserId, RoleId FROM (SELECT UserId, RoleId, ROW_NUMBER() OVER (PARTITION BY RoleId ORDER BY CASE WHEN CreatedBy IS NULL THEN 1 ELSE 0 END, Id DESC) AS N " +
                "FROM dbo.Users WHERE UserId IS NOT NULL) X WHERE N <= 3;", transaction: tx)).ToList();
            foreach (var (userId, roleId) in users)
            {
                var args = new { UserId = userId, RoleId = roleId };
                await Dapper.SqlMapper.ExecuteAsync(conn,
                    "INSERT dbo.UserLoginsWeb (UserId, IpAddress, RoleId, CreatedDate) VALUES (@UserId, '127.0.0.1', @RoleId, DATEADD(day, -1, GETDATE())), (@UserId, '127.0.0.1', @RoleId, GETDATE());",
                    args, tx);
                var row = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Profile.StaffProfileController.AccountRow>(conn,
                    Zed.Portal.Features.Staff.Profile.StaffProfileController.AccountSql, args, tx)).Single();
                Assert.Equal(roleId, row.RoleId);
                Assert.NotNull(row.PreviousSignIn);
                await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Profile.StaffProfileController.AccountRow>(conn,
                    Zed.Portal.Features.Staff.Profile.StaffProfileController.AccountSqlWithoutSignIns, args, tx);
                await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Profile.StaffProfileController.AreaRow>(conn,
                    Zed.Portal.Features.Staff.Profile.StaffProfileController.AreasSql, args, tx);
                // The Expenditure tax-details PAN (0100: main and ZED_CONSULTANT; the profile skips it on Surveillance).
                if (!catalog.EndsWith("ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase))
                    await Dapper.SqlMapper.QueryAsync<string?>(conn, Zed.Portal.Features.Staff.Profile.StaffProfileController.TaxPanSql, args, tx);
                read++;
            }
            await tx.RollbackAsync();
        }
        Assert.True(read > 0);
    }

    /// <summary>
    /// 2026-12-03 (approved TAT dashboard, migration 0127): the dashboard's cases of the three databases and the incentive applications
    /// read and evaluated as the page does; the incentive TAT (days and a relation, the Module check constraint) and a Master Admin's
    /// dashboard access saved and read back inside a transaction that is rolled back.
    /// </summary>
    [Fact]
    public async Task The_tat_dashboard_rows_map_and_save()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var main = b.InitialCatalog;
        var since = DateTime.Today.AddMonths(-13);
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        var read = 0;
        foreach (var (system, catalog) in new[]
                 {
                     (Zed.Core.Http.PortalSystem.Main, main),
                     (Zed.Core.Http.PortalSystem.Consultancy, main.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase)),
                     (Zed.Core.Http.PortalSystem.Surveillance, main.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase)),
                 })
        {
            if (system != Zed.Core.Http.PortalSystem.Main && catalog == main) continue;
            b.InitialCatalog = catalog;
            var db = new SqlExecutor(b.ConnectionString);
            IReadOnlyList<Zed.Portal.Features.Staff.TatDashboard.TatDashboardData.CaseRow> rows;
            try { rows = await db.QuerySqlAsync<Zed.Portal.Features.Staff.TatDashboard.TatDashboardData.CaseRow>(Zed.Portal.Features.Staff.TatDashboard.TatDashboardData.CasesSql(system), new { Since = since }); }
            catch (Microsoft.Data.SqlClient.SqlException) when (system != Zed.Core.Http.PortalSystem.Main) { continue; }
            var rules = await Zed.Portal.Features.Staff.Tat.TatStore.RulesAsync(db, log, default);
            foreach (var r in rows) Zed.Portal.Features.Staff.TatDashboard.TatDashboardData.FromCase(system, r, rules, DateTime.Now);
            read += rows.Count;
        }
        Assert.True(read > 0);

        b.InitialCatalog = main;
        var mainDb = new SqlExecutor(b.ConnectionString);
        var incentiveRules = await Zed.Portal.Features.Staff.Tat.IncentiveTatStore.RulesAsync(mainDb, log, default);
        foreach (var r in await mainDb.QuerySqlAsync<Zed.Portal.Features.Staff.TatDashboard.TatDashboardData.IncentiveRow>(
                     Zed.Portal.Features.Staff.TatDashboard.TatDashboardData.IncentivesSql, new { Since = since }))
            Zed.Portal.Features.Staff.TatDashboard.TatDashboardData.FromIncentive(r, new Dictionary<string, string>(), incentiveRules, DateTime.Now);
        await mainDb.QuerySqlAsync<Zed.Portal.Features.Staff.Users.StaffAccountsController.DashboardRow>(Zed.Portal.Features.Staff.Users.StaffAccountsController.DashboardsSql);

        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();
        await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Tat.IncentiveTatStore.SaveStatusDaySql,
            new { Certification = "TESTSCHEME", StatusCode = "WithAgency", Days = 7, UpdatedBy = "TEST" }, tx);
        await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Tat.IncentiveTatStore.InsertRelationSql,
            new { Name = "Test relation", Certification = (string?)null, FromStatus = "Submitted", ToStatus = "Paid", Days = 90, IsActive = true, UpdatedBy = "TEST" }, tx);
        var days = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Tat.IncentiveTatStore.StatusRow>(conn, Zed.Portal.Features.Staff.Tat.IncentiveTatStore.StatusDaysSql, transaction: tx)).ToList();
        Assert.Contains(days, d => d.Certification == "TESTSCHEME" && d.StatusCode == "WithAgency" && d.Days == 7);
        var relations = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Tat.IncentiveTatStore.RelationRow>(conn, Zed.Portal.Features.Staff.Tat.IncentiveTatStore.RelationsSql, transaction: tx)).ToList();
        Assert.Contains(relations, r => r.Name == "Test relation" && r.Days == 90 && r.IsActive);
        // The assessment's readers keep their own rows only (the incentive rows are told apart by their codes).
        var all = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Tat.IncentiveTatStore.StatusRow>(conn, Zed.Portal.Features.Staff.Tat.TatStore.StatusDaysSql, transaction: tx)).ToList();
        Assert.All(all.Where(d => d.Certification == "TESTSCHEME"), d => Assert.True(Zed.Portal.Features.Staff.Tat.TatCatalog.IsIncentiveCode(d.StatusCode)));
        // The Module column refuses anything but 'Incentives'.
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Dapper.SqlMapper.ExecuteAsync(conn,
            "UPDATE dbo.TatStatusDays SET Module = 'Other' WHERE Certification = 'TESTSCHEME';", transaction: tx));

        var master = await Dapper.SqlMapper.QueryFirstOrDefaultAsync<string?>(conn, "SELECT TOP (1) UserId FROM dbo.Users WHERE RoleId = 7 ORDER BY Id;", transaction: tx);
        if (master is not null)
        {
            await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Users.StaffAccountsController.SaveDashboardsSql,
                new { UserId = master, RoleId = 7, DashboardAccess = Zed.Portal.Features.Staff.TatDashboard.TatDashboardAccess.Stored, DashboardStates = "9,27" }, tx);
            var access = await Dapper.SqlMapper.QuerySingleAsync<Zed.Portal.Features.Staff.TatDashboard.TatDashboardAccess.AccessRow>(conn,
                Zed.Portal.Features.Staff.TatDashboard.TatDashboardAccess.AccessSql, new { UserId = master, RoleId = 7 }, tx);
            Assert.True(Zed.Portal.Features.Staff.TatDashboard.TatDashboardAccess.HasTick(access.DashboardAccess));
            Assert.Equal("9,27", access.DashboardStates);
        }
        await tx.RollbackAsync();
    }

    /// <summary>
    /// 2026-12-15 (migration 0168): the Handholding TAT days per milestone on ZED_CONSULTANT, and main's days (Milestone 0): saved
    /// through the store's SQL, read back as the evaluator reads them (milestone first, then the days for every milestone), the key
    /// (Certification, StatusCode, Milestone) and the 0-3 check, inside a transaction that is rolled back.
    /// </summary>
    [Fact]
    public async Task The_tat_days_per_milestone_save_and_read()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var main = b.InitialCatalog;
        foreach (var catalog in new[] { main.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase), main })
        {
            b.InitialCatalog = catalog;
            await using var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString);
            await conn.OpenAsync();
            await using var tx = conn.BeginTransaction();
            async Task Save(string status, int? days, int milestone) => await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Tat.TatStore.SaveStatusDaySql,
                new { Certification = "TESTLEVEL", StatusCode = status, Days = days, UpdatedBy = "TEST", Milestone = (byte)milestone }, tx);
            await Save("15", 3, 0);
            await Save("15", 10, 2);
            await Save("15", 12, 3);
            await Save("15", 11, 2);      // replaces its own milestone's day only
            await Save("15", null, 3);    // cleared: same as Milestone 1 again
            var rows = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Tat.TatStore.StatusRow>(conn, Zed.Portal.Features.Staff.Tat.TatStore.StatusDaysSql, transaction: tx))
                .Where(r => r.Certification == "TESTLEVEL").ToList();
            Assert.Equal(2, rows.Count);
            var rules = new Zed.Portal.Features.Staff.Tat.TatRules(rows.Select(r => new Zed.Portal.Features.Staff.Tat.TatStatusRule(r.Certification!, r.StatusCode!, r.Days, r.Milestone)), []);
            Assert.Equal(3, rules.DaysFor("TESTLEVEL", "15", 1));
            Assert.Equal(11, rules.DaysFor("TESTLEVEL", "15", 2));
            Assert.Equal(3, rules.DaysFor("TESTLEVEL", "15", 3));
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Dapper.SqlMapper.ExecuteAsync(conn,
                "INSERT INTO dbo.TatStatusDays (Certification, StatusCode, Days, Milestone) VALUES ('TESTLEVEL', '15', 5, 2);", transaction: tx));
            await tx.RollbackAsync();
        }
        b.InitialCatalog = main;
        await using (var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString))
        {
            await conn.OpenAsync();
            await using var tx = conn.BeginTransaction();
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Dapper.SqlMapper.ExecuteAsync(conn,
                "INSERT INTO dbo.TatStatusDays (Certification, StatusCode, Days, Milestone) VALUES ('TESTLEVEL', '15', 5, 4);", transaction: tx));
            await tx.RollbackAsync();
        }
    }

    /// <summary>
    /// 2026-12-04: the agency acceptance window (migration 0136) on main and Surveillance: a unit made to wait for its agency, the
    /// window cleared, stamped and read (WaitingRow), a reminder claimed, the unit taken back (LapsedAgencies), the agency's count and
    /// a level's days saved, all inside a transaction that is rolled back.
    /// </summary>
    [Fact]
    public async Task The_agency_acceptance_rows_map_and_the_window_sql_runs()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var main = b.InitialCatalog;
        foreach (var surveillance in new[] { false, true })
        {
            var catalog = surveillance ? main.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase) : main;
            if (surveillance && catalog == main) continue;
            b.InitialCatalog = catalog;
            await using var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString);
            await conn.OpenAsync();
            await using var tx = conn.BeginTransaction();
            var agency = await Dapper.SqlMapper.QueryFirstOrDefaultAsync<string?>(conn,
                "SELECT TOP (1) LTRIM(RTRIM(UserId)) FROM dbo.Users WHERE RoleId = 2 AND LEN(LTRIM(RTRIM(UserId))) BETWEEN 1 AND 50 ORDER BY Id;", transaction: tx);
            Assert.NotNull(agency);
            var id = await Dapper.SqlMapper.QuerySingleAsync<int>(conn, "SELECT MAX(Id) FROM dbo.MsmeCertifications;", transaction: tx);
            await Dapper.SqlMapper.ExecuteAsync(conn,
                "UPDATE dbo.MsmeCertifications SET CertificationStatus = @Status, CertificationBodyUserId = @Agency, DesktopAssessorId = NULL, " +
                "AcceptOrRejectDate = NULL, ReasonForRejection = NULL, LapsedAgencies = NULL" + (surveillance ? ", IdDisabled = NULL" : "") + " WHERE Id = @Id;",
                new { Status = surveillance ? 1 : 2, Agency = agency, Id = id }, tx);

            var now = DateTime.Now;
            var waitingSql = surveillance ? Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.SurveillanceWaitingSql : Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.MainWaitingSql;
            var stampSql = surveillance ? Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.SurveillanceStampSql : Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.MainStampSql;
            var lapseSql = surveillance ? Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.SurveillanceLapseSql : Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.MainLapseSql;
            await Dapper.SqlMapper.ExecuteAsync(conn, surveillance ? Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.SurveillanceClearSql
                : Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.MainClearSql, transaction: tx);
            await Dapper.SqlMapper.ExecuteAsync(conn, stampSql, new { Now = now, Start = now.AddDays(-1) }, tx);
            var row = Assert.Single(await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.WaitingRow>(conn, waitingSql, transaction: tx),
                w => w.Id == id);
            Assert.Equal(agency, row.Agency);
            Assert.True(row.AgencyWindowAuto);
            Assert.Equal((byte)0, row.AgencyWindowReminders);
            Assert.InRange(row.AgencyWindowFrom!.Value, now.AddMinutes(-1), now.AddMinutes(1));
            // A later sweep leaves the window as it is.
            await Dapper.SqlMapper.ExecuteAsync(conn, stampSql, new { Now = now.AddHours(1), Start = now.AddDays(-1) }, tx);
            var again = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.WaitingRow>(conn, waitingSql, transaction: tx)).Single(w => w.Id == id);
            Assert.Equal(row.AgencyWindowFrom, again.AgencyWindowFrom);

            Dapper.DbString Ansi(string v, int len) => new() { Value = v, IsAnsi = true, Length = len };
            var remind = new { Reminders = (byte)1, Id = id, Agency = Ansi(agency!, 50) };
            Assert.Equal(1, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ReminderSql, remind, tx));
            Assert.Equal(0, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ReminderSql, remind, tx));
            var lapse = new { Reason = Ansi(Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ReasonText, 5000), Agency = Ansi(agency!, 100), Id = id };
            Assert.Equal(1, await Dapper.SqlMapper.ExecuteAsync(conn, lapseSql, lapse, tx));
            // Taken back once only: it no longer waits.
            Assert.Equal(0, await Dapper.SqlMapper.ExecuteAsync(conn, lapseSql, lapse, tx));
            var zed = await Dapper.SqlMapper.QuerySingleAsync<IdRow>(conn, "SELECT LTRIM(RTRIM(ZedId)) AS ZedId FROM dbo.MsmeCertifications WHERE Id = @Id;", new { Id = id }, tx);
            var level = await Dapper.SqlMapper.QuerySingleAsync<string>(conn, "SELECT LTRIM(RTRIM(Certification)) FROM dbo.MsmeCertifications WHERE Id = @Id;", new { Id = id }, tx);
            var lapsed = await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.LapsedAgenciesRow>(conn,
                Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.LapsedAgenciesSql, new { ZedId = Ansi(zed.ZedId!, 50), Certification = Ansi(level, 50) }, tx);
            Assert.Equal(agency, Assert.Single(lapsed).LapsedAgencies);

            Assert.Equal(1, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.LapseCountSql, new { Agency = Ansi(agency!, 50) }, tx));
            Assert.Contains(await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.AgencyLapsesRow>(conn,
                Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.AgencyLapsesSql, transaction: tx), l => l.UserId == agency && l.AcceptanceLapses >= 1);
            await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.SaveDaysSql, new { Code = Ansi("Bronze", 100), Days = (int?)4 }, tx);
            Assert.Contains(await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.LevelDaysRow>(conn,
                Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.LevelDaysSql, transaction: tx),
                d => string.Equals(d.Code?.Trim(), "Bronze", StringComparison.OrdinalIgnoreCase) && d.AgencyAcceptDays == 4);
            await tx.RollbackAsync();
        }
    }

    /// <summary>
    /// 2026-12-15 (0179, the Consultant Organisation's window): on ZED_CONSULTANT a paid milestone allotted to a CO waits; its window
    /// starts at the milestone's 'CoAlloted' line; the lapse takes it back once, writes the history line on the milestone and lists the
    /// CO as lapsed. Inside a rolled-back transaction.
    /// </summary>
    [Fact]
    public async Task The_consultancy_acceptance_window_sql_runs_per_milestone()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var catalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase);
        if (catalog == b.InitialCatalog) return;
        b.InitialCatalog = catalog;
        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();
        var co = await Dapper.SqlMapper.QueryFirstOrDefaultAsync<string?>(conn,
            "SELECT TOP (1) LTRIM(RTRIM(UserId)) FROM dbo.Users WHERE RoleId = 2 AND LEN(LTRIM(RTRIM(UserId))) BETWEEN 1 AND 50 ORDER BY Id;", transaction: tx);
        Assert.NotNull(co);
        var id = await Dapper.SqlMapper.QuerySingleAsync<int>(conn, "SELECT MAX(Id) FROM dbo.MsmeCertifications;", transaction: tx);
        await Dapper.SqlMapper.ExecuteAsync(conn,
            "UPDATE dbo.MsmeCertifications SET CertificationStatus = 6, Certification = 'Silver', NcCount = 2, CertificationBodyUserId = @Co, SiteAssessorId = NULL, " +
            "AcceptOrRejectDate = NULL, ReasonForRejection = NULL, LapsedAgencies = NULL, IdDisabled = NULL, AgencyWindowAgency = NULL, AgencyWindowFrom = NULL WHERE Id = @Id;",
            new { Co = co, Id = id }, tx);
        var zedId = await Dapper.SqlMapper.QuerySingleAsync<string>(conn, "SELECT LTRIM(RTRIM(ZedId)) FROM dbo.MsmeCertifications WHERE Id = @Id;", new { Id = id }, tx);
        var now = DateTime.Now;
        var allotted = now.AddHours(-2);
        await Dapper.SqlMapper.ExecuteAsync(conn,
            "INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType, NcCount) VALUES (@ZedId, 'DA for Silver Alotted to Agency ' + @Co, @At, 'Silver', 'CoAlloted', 2);",
            new { ZedId = zedId, Co = co, At = allotted }, tx);

        await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ConsultancyClearSql, transaction: tx);
        await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ConsultancyStampSql, new { Now = now, Start = now.AddDays(-1) }, tx);
        var row = Assert.Single(await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.WaitingRow>(conn,
            Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ConsultancyWaitingSql, transaction: tx), w => w.Id == id);
        Assert.Equal(co, row.Agency);
        Assert.Equal(2, row.NcCount);
        Assert.True(row.AgencyWindowAuto);
        Assert.InRange(row.AgencyWindowFrom!.Value, allotted.AddSeconds(-1), allotted.AddSeconds(1));

        Dapper.DbString Ansi(string v, int len) => new() { Value = v, IsAnsi = true, Length = len };
        var lapse = new { Reason = Ansi(Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ReasonText, 5000), Agency = Ansi(co!, 100), Id = id };
        Assert.Equal(1, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ConsultancyLapseSql, lapse, tx));
        Assert.Equal(0, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ConsultancyLapseSql, lapse, tx));
        Assert.Equal(1, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ConsultancyHistorySql, new
        {
            ZedId = Ansi(zedId, 50), Certification = Ansi("Silver", 50), StatusType = Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.HistoryType,
            Descrip = Ansi("Handholding milestone 2 for Silver ... not accepted", 2000), Milestone = (int?)2,
        }, tx));
        Assert.Equal(1, await Dapper.SqlMapper.QuerySingleAsync<int>(conn,
            "SELECT COUNT(*) FROM dbo.MsmeHistory WHERE ZedId = @ZedId AND StatusType = 'AgencyNotAccepted' AND NcCount = 2;", new { ZedId = zedId }, tx));
        var lapsed = await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.LapsedAgenciesRow>(conn,
            Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.LapsedAgenciesSql, new { ZedId = Ansi(zedId, 50), Certification = Ansi("Silver", 50) }, tx);
        Assert.Contains(co, Assert.Single(lapsed).LapsedAgencies ?? "");
        Assert.Equal(1, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.LapseCountSql, new { Agency = Ansi(co!, 50) }, tx));
        // Lapsed: not waiting any more, its window cleared.
        await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ConsultancyClearSql, transaction: tx);
        Assert.DoesNotContain(await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.WaitingRow>(conn,
            Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ConsultancyWaitingSql, transaction: tx), w => w.Id == id);

        // The round robin's allotment (the legacy procedure, as AgencyRejections calls it): the milestone waits again, for the new
        // organisation, with a new window; the earlier allotment line is renamed "_DEL" by the procedure (the ratings still count it).
        var next = await Dapper.SqlMapper.QueryFirstOrDefaultAsync<string?>(conn,
            "SELECT TOP (1) LTRIM(RTRIM(UserId)) FROM dbo.Users WHERE RoleId = 2 AND LEN(LTRIM(RTRIM(UserId))) BETWEEN 1 AND 50 AND LTRIM(RTRIM(UserId)) <> @Co ORDER BY Id;",
            new { Co = co }, tx) ?? co;
        await Dapper.SqlMapper.ExecuteAsync(conn, "SP_ASSESSMENT_ALLOT_TO_AGENCY", new { ZedId = zedId, Certification = "Silver", CertificationBodyUserId = next }, tx,
            commandType: System.Data.CommandType.StoredProcedure);
        Assert.Equal(1, await Dapper.SqlMapper.QuerySingleAsync<int>(conn,
            "SELECT COUNT(*) FROM dbo.MsmeHistory WHERE ZedId = @ZedId + '_DEL' AND StatusType = 'CoAlloted' AND NcCount = 2;", new { ZedId = zedId }, tx));
        var later = now.AddMinutes(5);
        await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ConsultancyStampSql, new { Now = later, Start = now.AddDays(-1) }, tx);
        var again = Assert.Single(await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.WaitingRow>(conn,
            Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.ConsultancyWaitingSql, transaction: tx), w => w.Id == id);
        Assert.Equal(next, again.Agency);
        Assert.True(again.AgencyWindowFrom > allotted.AddHours(1));
        await tx.RollbackAsync();
    }

    /// <summary>
    /// 2026-12-05 (daily overdue mail): the owners' e-mails and the claim of the day, inside a rolled-back transaction (claimed once a day).
    /// </summary>
    [Fact]
    public async Task The_overdue_mail_reads_its_owners_and_claims_the_day_once()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(cs);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();
        var ids = (await Dapper.SqlMapper.QueryAsync<string>(conn, "SELECT TOP (5) LTRIM(RTRIM(UserId)) FROM dbo.Users WHERE RoleId IN (2, 3);", transaction: tx)).ToArray();
        var owners = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.TatDashboard.TatOverdueMail.OwnerRow>(conn,
            Zed.Portal.Features.Staff.TatDashboard.TatOverdueMail.OwnersSql, new { Ids = ids }, tx)).ToList();
        Assert.All(owners, o => Assert.Contains(o.UserId, ids, StringComparer.OrdinalIgnoreCase));
        var key = new { SettingKey = "Tat.OverdueMail.TestDay", SettingValue = "2026-12-05" };
        Assert.Equal(1, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.TatDashboard.TatOverdueMail.ClaimSql, key, tx));
        Assert.Equal(0, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.TatDashboard.TatOverdueMail.ClaimSql, key, tx));
        Assert.Equal(1, await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.TatDashboard.TatOverdueMail.ClaimSql, key with { SettingValue = "2026-12-06" }, tx));
        var day = Assert.Single(await Dapper.SqlMapper.QueryAsync<Zed.Core.Data.PortalSettings.SettingRow>(conn,
            Zed.Portal.Features.Staff.TatDashboard.TatOverdueMail.DaySql, new { key.SettingKey }, tx));
        Assert.Equal("2026-12-06", day.SettingValue);
        await tx.RollbackAsync();
    }

    /// <summary>
    /// 2026-12-05: Administration → Data health on the migrated database (0140): every check reads (a mapping error throws; a SQL
    /// error is a check marked Error), the test-record reads and the round robins' list of ticked logins.
    /// </summary>
    [Fact]
    public async Task The_data_health_checks_read_the_real_tables()
    {
        if (Db() is not { } db) return;
        var controller = new Zed.Portal.Features.Staff.DataHealth.DataHealthController(db, new Zed.Core.Http.PortalHost(Zed.Core.Http.PortalSystem.Main),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Zed.Portal.Features.Staff.DataHealth.DataHealthController>.Instance);
        var summary = await controller.Get(default);
        Assert.Equal(6, summary.Checks.Count);
        Assert.All(summary.Checks, c => Assert.False(c.Error, c.Key));
        Assert.True((await controller.GetTestRecord("po", "1", null, default)).Value is not null);
        var someone = summary.Checks.SelectMany(c => c.Items).FirstOrDefault(i => i.Kind == "login");
        if (someone is not null) Assert.True((await controller.GetTestRecord("user", someone.Id, null, default)).Value!.Found);
        await Zed.Portal.Features.Staff.DataHealth.TestRecords.UserIdsAsync(db, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, default);
    }

    /// <summary>
    /// 2026-12-09 (migration 0151): App Forms rows with the condition and limits of the Admin's own fields (WhenField varchar,
    /// WhenEquals nvarchar, MaxLength int, MinValue / MaxValue decimal) read into AppFormFieldRow on every form of the database.
    /// </summary>
    [Fact]
    public async Task App_form_rows_read_with_their_conditions_and_limits()
    {
        if (Db() is not { } db) return;
        var store = new Zed.Core.Forms.SqlAppFormStore(db, Microsoft.Extensions.Logging.Abstractions.NullLogger<Zed.Core.Forms.SqlAppFormStore>.Instance);
        foreach (var form in new[] { Zed.Core.Forms.AppFormCatalogue.MsmeBasicInfo, Zed.Core.Forms.AppFormCatalogue.AssessorBasicInfo, Zed.Core.Forms.AppFormCatalogue.MsmeRemoteAssessment })
            await db.QuerySqlAsync<Zed.Core.Forms.AppFormFieldRow>(Zed.Core.Forms.SqlAppFormStore.FieldsSql, new { FormKey = form });
        Assert.NotNull(await store.FieldsAsync(Zed.Core.Forms.AppFormCatalogue.MsmeBasicInfo));
    }

    /// <summary>
    /// 2026-12-23 (migrations 0270, 0271): the handholding form's rows and answers on ZED_CONSULTANT: a section and a saving saved and read
    /// back with their milestone, milestone 1's and 3's answers side by side, and the case's open milestone. Rolled back.
    /// </summary>
    [Fact]
    public async Task The_handholding_form_keeps_sections_and_the_answers_of_each_milestone()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase);
        var db = new SqlExecutor(b.ConnectionString);
        const string Form = Zed.Core.Forms.AppFormCatalogue.ConsultantBasicInfo;
        await Assert.ThrowsAsync<OperationCanceledException>(() => db.InTransactionAsync(async tx =>
        {
            var store = new Zed.Core.Forms.SqlAppFormStore(tx, Microsoft.Extensions.Logging.Abstractions.NullLogger<Zed.Core.Forms.SqlAppFormStore>.Instance);
            await store.SaveFieldAsync(new Zed.Core.Forms.AppFormFieldRow(Form, "section:sec_dbtest", true, "Savings", null, Zed.Core.Forms.AppFormSections.Type, null, true, 900,
                null, null, null, null, Milestones: "3"), "DBTEST", default);
            await store.SaveFieldAsync(new Zed.Core.Forms.AppFormFieldRow(Form, "cf_dbtest", true, "Savings from energy", null, "number", false, true, 10,
                "sec_dbtest", null, null, null, Milestones: "3", CaseStudy: "saving", CaseStudyFigure: "TotalCost"), "DBTEST", default);
            var form = (await new Zed.Core.Forms.AppForms(store).GetAsync(Zed.Core.Http.PortalSystem.Consultancy, Form, default))!;
            Assert.Equal(3, form.Sections.Single(s => s.Key == "sec_dbtest").Milestone);
            Assert.Equal((3, "saving", "TotalCost"), form.Find("cf_dbtest") is { } f ? (f.Milestone, f.CaseStudy, f.CaseStudyFigure) : default);

            Assert.False(await store.HasAnswersAsync(Form, ["cf_dbtest"]));
            foreach (var (milestone, value) in new[] { (1, "10"), (3, "20"), (3, "30") })
                await store.SaveMilestoneValuesAsync(Form, "ZEDDBTEST1", "Silver", milestone, new Dictionary<string, string?> { ["cf_dbtest"] = value }, "DBTEST");
            Assert.Equal([(1, "10"), (3, "30")], (await store.MilestoneValuesAsync("ZEDDBTEST1", "Silver")).OrderBy(v => v.Milestone).Select(v => (v.Milestone, v.Value!)));
            Assert.True(await store.HasAnswersAsync(Form, ["cf_dbtest"]));
            await Zed.Core.Forms.AppFormUnit.AtMilestoneAsync(tx, "ZEDDBTEST1", "Silver", default);
            throw new OperationCanceledException();   // nothing is kept
        }, default));
    }

    /// <summary>
    /// 2026-12-09 (approved Financial dashboard): the fee payments, claims, TU claims, counted cases, approved invoices and agency names
    /// read as the dashboard reads them, on ZED_TEST_SQL's database and its ZED_CONSULTANT and ZED_SURVEILLANCE namesakes.
    /// </summary>
    [Fact]
    public async Task The_financial_dashboard_rows_map()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var main = b.InitialCatalog;
        foreach (var (system, catalog) in new[]
                 {
                     (Zed.Core.Http.PortalSystem.Main, main),
                     (Zed.Core.Http.PortalSystem.Consultancy, main.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase)),
                     (Zed.Core.Http.PortalSystem.Surveillance, main.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase)),
                 })
        {
            if (system != Zed.Core.Http.PortalSystem.Main && catalog == main) continue;
            b.InitialCatalog = catalog;
            var db = new SqlExecutor(b.ConnectionString);
            foreach (var r in await db.QuerySqlAsync<FinancialDashboardData.FeeRow>(FinancialDashboardData.FeesSql(system)))
                if (!string.IsNullOrWhiteSpace(r.ZedId)) FinancialDashboardData.FromFee(FinancialDashboardSettings.FeeAssessment, r);
            var claims = system switch
            {
                Zed.Core.Http.PortalSystem.Main => FinancialDashboardData.ClaimsSql,
                Zed.Core.Http.PortalSystem.Consultancy => FinancialDashboardData.TuSql,
                _ => null,
            };
            if (claims is not null)
                foreach (var r in await db.QuerySqlAsync<FinancialDashboardData.ClaimRow>(claims))
                    if (!string.IsNullOrWhiteSpace(r.ZedId)) FinancialDashboardData.FromClaim(null, r);
            await db.QuerySqlAsync<FinancialDashboardData.CaseRow>(system == Zed.Core.Http.PortalSystem.Consultancy
                ? FinancialDashboardData.ConsultantCasesSql : FinancialDashboardData.AgencyCasesSql);
            // ZED_SURVEILLANCE's payouts are invoiced on main (its agencies are main's).
            if (system == Zed.Core.Http.PortalSystem.Surveillance) continue;
            await db.QuerySqlAsync<FinancialDashboardData.InvoiceRow>(FinancialDashboardData.InvoicesSql);
            await db.QuerySqlAsync<FinancialDashboardData.PartyRow>(FinancialDashboardData.PartiesSql);
        }
    }
    /// <summary>
    /// 2026-12-10 (zedv3 server log: "History of … not read with its details" on every History panel): the recorded history reads
    /// with its details on the real table, with no warning, and every recorded line comes back.
    /// </summary>
    [Fact]
    public async Task The_account_history_reads_its_recorded_lines()
    {
        if (Db() is not { } db) return;
        var users = (await db.QuerySqlAsync<string>("SELECT TOP (5) UserId FROM dbo.UserBlockHistory GROUP BY UserId ORDER BY COUNT(*) DESC;")).ToList();
        foreach (var userId in users)
        {
            var log = new WarningLog();
            var entries = await Zed.Portal.Features.Staff.Users.UserBlockHistory.ListAsync(db, userId, log, CancellationToken.None);
            Assert.Empty(log.Warnings);
            var count = (await db.QuerySqlAsync<int>("SELECT COUNT(*) FROM dbo.UserBlockHistory WHERE UserId = @UserId;", new { UserId = userId })).Single();
            Assert.Equal(count, entries.Count);
        }
    }

    /// <summary>
    /// 2026-12-10 (approved redesign of Payments Received): the payments as the page reads them (PaymentsReceivedList.Sql), on
    /// ZED_TEST_SQL's database and its ZED_CONSULTANT and ZED_SURVEILLANCE namesakes, with every filter set and one payment by Id,
    /// the handholding milestone mapping and the invoice number.
    /// </summary>
    [Fact]
    public async Task The_payments_received_rows_map_on_every_portal()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var main = b.InitialCatalog;
        foreach (var (system, catalog) in new[]
                 {
                     (Zed.Core.Http.PortalSystem.Main, main),
                     (Zed.Core.Http.PortalSystem.Consultancy, main.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase)),
                     (Zed.Core.Http.PortalSystem.Surveillance, main.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase)),
                 })
        {
            if (system != Zed.Core.Http.PortalSystem.Main && catalog == main) continue;
            b.InitialCatalog = catalog;
            var db = new SqlExecutor(b.ConnectionString);
            var sql = Zed.Portal.Features.Staff.Dashboard.PaymentsReceivedList.Sql(system);
            var all = await db.QuerySqlAsync<Zed.Portal.Features.Staff.Dashboard.PaymentsReceivedList.Row>(sql, new
            {
                Id = (int?)null, From = (DateTime?)null, To = (DateTime?)null, State = (int?)null, Level = (string?)null, Size = (string?)null, Gender = (string?)null,
            });
            await db.QuerySqlAsync<Zed.Portal.Features.Staff.Dashboard.PaymentsReceivedList.Row>(sql, new
            {
                Id = (int?)null, From = (DateTime?)new DateTime(2026, 4, 1), To = (DateTime?)new DateTime(2026, 12, 11), State = (int?)9, Level = (string?)"Silver",
                Size = (string?)"Micro", Gender = (string?)"Female",
            });
            Assert.Equal(all.Count, all.Select(r => r.Id).Distinct().Count());
            foreach (var r in all.Take(5))
            {
                var one = await db.QuerySqlAsync<Zed.Portal.Features.Staff.Dashboard.PaymentsReceivedList.Row>(sql, new
                {
                    Id = (int?)r.Id, From = (DateTime?)null, To = (DateTime?)null, State = (int?)null, Level = (string?)null, Size = (string?)null, Gender = (string?)null,
                });
                Assert.Equal(r.Id, Assert.Single(one).Id);
                Zed.Portal.Features.Staff.Dashboard.PaymentsReceivedList.Breakdown(r);
                await db.QuerySqlAsync<string?>(Zed.Portal.Features.Staff.Dashboard.PaymentsDashboardController.InvoiceNoSql, new { r.Id });
            }
            Zed.Portal.Features.Staff.Dashboard.PaymentsReceivedList.Totals(all, system == Zed.Core.Http.PortalSystem.Consultancy);
            if (system == Zed.Core.Http.PortalSystem.Consultancy && all.Count > 0)
                await db.QuerySqlAsync<Zed.Portal.Features.Staff.Dashboard.PaymentsDashboardController.HandholdingMilestoneRow>(
                    Zed.Portal.Features.Staff.Dashboard.PaymentsDashboardController.HandholdingMilestoneSql, new { Ids = all.Select(r => r.Id).ToArray() });
        }
    }

    /// <summary>
    /// 2026-12-17 (handholding once per certified level): the eligibility columns (certificate date, finished dates, rounds)
    /// read into their record on main, the rounds count and the staff cards (earlier rounds under their level) on ZED_CONSULTANT.
    /// </summary>
    [Fact]
    public async Task Handholding_rounds_columns_read_into_their_records()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var main = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        var db = new SqlExecutor(cs);
        var consultancy = new SqlExecutor(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + "ZED_CONSULTANT" }.ConnectionString);
        foreach (var zedId in await SomeZedIdsAsync(db))
        {
            await db.QuerySqlAsync<Zed.Portal.Features.Msme.Handholding.HandholdingEligibility.Extra>(
                ZedDatabaseNames.Map(Zed.Portal.Features.Msme.Handholding.HandholdingEligibility.ExtraSql, prefix), new { ZedId = zedId });
            foreach (var level in Zed.Core.Handholding.HandholdingRounds.Levels)
                await consultancy.QuerySqlAsync<Zed.Core.Handholding.HandholdingRounds.RoundsRow>(
                    Zed.Core.Handholding.HandholdingRounds.RoundsSql("dbo."), new { ZedId = zedId, Pattern = Zed.Core.Handholding.HandholdingRounds.Pattern(level) });
        }
        var cards = await consultancy.QuerySqlAsync<Zed.Portal.Features.Staff.Dashboard.StaffDashboardController.HandholdingCardRow>(
            Zed.Portal.Features.Staff.Dashboard.StaffDashboardController.HandholdingCardsSql,
            new { State = (int?)null, IncludeTestUnits = true, AgencyId = (string?)null, ConsultantId = (string?)null });
        Assert.All(cards, c => Assert.Contains(c.Level, new[] { "Silver", "Gold", "ZEDX" }));

        // 2026-12-24 (migration 0284): the dashboard's cards (SP_V4_DASHBOARD_ANALYTICS) are these figures: a milestone stays
        // completed once the unit paid for the next one (they fell back to 0).
        var sets = await consultancy.QueryProcMultipleAsync("SP_V4_DASHBOARD_ANALYTICS", new { RoleId = "7", IncludeTestUnits = true });
        var shown = Enumerable.Range(0, sets.Count).Select(i => sets[i]).Single(rows => rows.Count == 1 && rows[0].ContainsKey("SilverM1PaymentDone"))[0];
        foreach (var level in new[] { "Silver", "Gold", "ZEDX" })
            foreach (var (column, value) in Zed.Portal.Features.Staff.Dashboard.StaffDashboardController.HandholdingCardColumns(
                level, cards.FirstOrDefault(c => c.Level == level)))
                Assert.Equal((column, Convert.ToInt32(value)), (column, Convert.ToInt32(shown[column])));
    }

    /// <summary>
    /// 2026-12-17: the staff dashboard's own-cases stamp (agency and assessor figures read again when a case changes) and the
    /// counts of the Admin's levels (now with a site assessor's cases) read into their records on a real main database.
    /// </summary>
    [Fact]
    public async Task Dashboard_own_cases_stamp_and_added_levels_read_into_their_records()
    {
        if (Db() is not { } db) return;
        foreach (var (user, role) in new[] { ("AGENCYX", "2"), ("DAX1", "3"), ("NOBODY", "3") })
        {
            var stamp = Assert.Single(await db.QuerySqlAsync<Zed.Portal.Features.Staff.Dashboard.StaffDashboardController.OwnCasesStamp>(
                Zed.Portal.Features.Staff.Dashboard.StaffDashboardController.OwnCasesStampSql, new { UserId = user, RoleId = role }));
            Assert.True(stamp.Cases >= 0);
        }
        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Dashboard.StaffDashboardController.LevelCountRow>(
            Zed.Portal.Features.Staff.Dashboard.StaffDashboardController.OtherLevelsSql, new { OwnUserId = "SAX1" });
    }

    /// <summary>
    /// 2026-12-30 (rules 55 and 56) on the real tables, rolled back: a case its desktop assessor declined leaves the Rejected list, the
    /// dashboard cards and the profile (the agency keeps it); the documents not opened yet are read.
    /// </summary>
    [Fact]
    public async Task A_declined_case_leaves_the_assessors_lists_and_unopened_documents_are_read()
    {
        if (Db() is not { } db) return;
        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(Environment.GetEnvironmentVariable("ZED_TEST_SQL"));
        await conn.OpenAsync();
        var c = (await Dapper.SqlMapper.QueryAsync<DeclinedProbe>(conn, "SELECT TOP (1) CAST(c.Id AS bigint) AS Id, c.ZedId, c.Certification, c.DesktopAssessorId, c.CertificationBodyUserId " +
            "FROM dbo.MsmeCertifications c JOIN dbo.Msme m ON m.ZedId = c.ZedId JOIN dbo.MsmeBasicInformation b ON b.ZedId = c.ZedId " +
            "WHERE c.DesktopAssessorId <> '' AND c.CertificationBodyUserId <> '' AND ISNULL(c.SiteAssessorId, '') = '' AND ISNULL(c.CoAssessorId, '') = '' ORDER BY c.Id DESC")).FirstOrDefault();
        if (c is null) return;
        await using var tx = await conn.BeginTransactionAsync();
        async Task Set(string? reason, int accepted) => await Dapper.SqlMapper.ExecuteAsync(conn,
            "UPDATE dbo.MsmeCertifications SET CertificationStatus = 99, DesktopReasonForRejection = @reason, DesktopAccepted = @accepted WHERE Id = @Id", new { c.Id, reason, accepted }, tx);
        async Task<(bool Listed, int Profile, string Cards)> Seen(string user, int role)
        {
            var args = new { UserId = user, Status = 99, CertificationType = c.Certification, c.ZedId, RoleId = role.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            var listed = false;
            using (var r = await Dapper.SqlMapper.QueryMultipleAsync(conn, "dbo.SP_MONITORING_GET_LIST_PAGINATION", args, tx, commandType: System.Data.CommandType.StoredProcedure))
                listed = r.Read().Cast<IDictionary<string, object>>().Any(x => x.TryGetValue("RejectedZedId", out var z) && string.Equals(z?.ToString()?.Trim(), c.ZedId!.Trim(), StringComparison.OrdinalIgnoreCase));
            var rows = await Dapper.SqlMapper.QueryAsync<DeclinedProbe>(conn, Zed.Portal.Features.Staff.MsmeProfile.StaffMsmeProfileController.AllotmentsSql, new { c.ZedId, Copies = c.ZedId + "[_]%" }, tx);
            var cards = Dapper.SqlMapper.Query(conn, "dbo.SP_DASHBOARD_GET_DETAILS", new { UserId = user, RoleId = args.RoleId }, tx, commandType: System.Data.CommandType.StoredProcedure).FirstOrDefault();
            return (listed, rows.Count(x => x.Certification == c.Certification && string.Equals(role == 3 ? x.DesktopAssessorId : x.CertificationBodyUserId, user, StringComparison.OrdinalIgnoreCase)),
                cards is null ? "" : string.Join("|", ((IDictionary<string, object>)cards).Select(k => k.Key + "=" + k.Value)));
        }
        await Set(null, 1);
        var mine = await Seen(c.DesktopAssessorId!, 3);
        await Set("On leave", 0);
        var after = await Seen(c.DesktopAssessorId!, 3);
        var agency = await Seen(c.CertificationBodyUserId!, 2);
        Assert.True(mine.Listed);
        Assert.False(after.Listed);
        Assert.True(agency.Listed);
        Assert.Equal((mine.Profile - 1, 1), (after.Profile, Math.Min(1, agency.Profile)));
        if (c.Certification is "Bronze" or "Silver" or "Gold") Assert.NotEqual(mine.Cards, after.Cards);
        await tx.RollbackAsync();

        var doc = (await db.QuerySqlAsync<SourceProbe>("SELECT TOP (1) CAST(r.Id AS bigint) AS Id, r.ZedId, r.SectionType FROM dbo.MsmeRequirements r JOIN dbo.MsmeEvidences e ON e.ZedId = r.ZedId " +
            "AND e.SectionType = r.SectionType AND e.SectionCode = r.SectionCode AND e.RequirementCode = r.RequirementCode WHERE ISNULL(r.NcCount, 0) = 0 AND ISNULL(e.NcCount, 0) = 0 " +
            "AND e.SyncedDate IS NOT NULL AND e.EvidenceId IS NOT NULL AND e.DocumentOpenedTime IS NULL ORDER BY r.Id DESC;")).FirstOrDefault();
        if (doc is not null) Assert.NotEmpty(await Zed.Core.Assessment.OpenedDocuments.UnopenedAsync(db, doc.ZedId!, doc.SectionType!, doc.Id, default));
    }

    private sealed class DeclinedProbe
    {
        public long Id { get; init; }
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public string? DesktopAssessorId { get; init; }
        public string? CertificationBodyUserId { get; init; }
    }

    /// <summary>
    /// 2026-12-17: a finished handholding kept aside as an earlier round (<see cref="Zed.Core.Handholding.HandholdingRounds.ArchiveSql"/>)
    /// on a real ZED_CONSULTANT, inside a transaction that is rolled back: every table of the list exists or is skipped, the
    /// level's rows move to the label, nothing of the level is left, and a second call finds nothing to do.
    /// </summary>
    [Fact]
    public async Task A_finished_handholding_is_kept_aside_as_a_round()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var main = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(
            new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + "ZED_CONSULTANT" }.ConnectionString);
        await connection.OpenAsync();
        async Task<object?> Scalar(Microsoft.Data.SqlClient.SqlTransaction? tx, string sql, params (string, object)[] args)
        {
            await using var cmd = new Microsoft.Data.SqlClient.SqlCommand(sql, connection, tx);
            foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
            return await cmd.ExecuteScalarAsync();
        }
        if (await Scalar(null, "SELECT TOP (1) RTRIM(ZedId) + '|' + RTRIM(Certification) FROM dbo.MsmeCertifications WHERE NcCount = 3 AND CertificationStatus = 100 " +
                "AND Certification IN ('Silver', 'Gold', 'ZEDX') AND CHARINDEX('_', ZedId) = 0 ORDER BY Id DESC;") is not string pick) return;
        var (zedId, level) = (pick.Split('|')[0], pick.Split('|')[1]);
        await using var tx = (Microsoft.Data.SqlClient.SqlTransaction)await connection.BeginTransactionAsync();
        try
        {
            var archive = Zed.Core.Handholding.HandholdingRounds.ArchiveSql("dbo.");
            var label = await Scalar(tx, archive, ("@ZedId", zedId), ("@Level", level)) as string;
            Assert.Matches("^" + level + "R[0-9]+$", label);
            foreach (var (table, column) in Zed.Core.Handholding.HandholdingRounds.Tables)
                if (await Scalar(tx, $"SELECT OBJECT_ID(N'dbo.{table}')") is not DBNull)
                    Assert.Equal(0, await Scalar(tx, $"SELECT COUNT(*) FROM dbo.[{table}] WHERE ZedId = @ZedId AND [{column}] = @Level;", ("@ZedId", zedId), ("@Level", level)));
            Assert.True((int)(await Scalar(tx, "SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Label;", ("@ZedId", zedId), ("@Label", label!)))! >= 1);
            Assert.True(await Scalar(tx, archive, ("@ZedId", zedId), ("@Level", level)) is null or DBNull);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }

    private sealed class WarningLog : Microsoft.Extensions.Logging.ILogger
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning) Warnings.Add(formatter(state, exception) + " " + exception?.Message);
        }
    }

    /// <summary>
    /// 2026-12-10 (migration 0157): block durations on the real tables — the history, latest-block, end-day and sub-user reads map;
    /// a refused sign-in finds a timed block with its end day; and an ended block (inside a rolled-back transaction) is lifted on
    /// main and on its ZED_SURVEILLANCE copy, with the automatic 'Unblocked' entry waiting for its mail ('auto-mail').
    /// </summary>
    [Fact]
    public async Task Block_durations_read_and_lift_on_the_real_tables()
    {
        if (Db() is not { } db) return;
        var catalog = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ZED_TEST_SQL")).InitialCatalog;
        if (!catalog.Contains("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase)) return;
        var surveillance = catalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase);
        var userId = (await db.QuerySqlAsync<string>(
            $"SELECT TOP (1) m.UserId FROM dbo.Users m JOIN {surveillance}.dbo.Users s ON s.UserId = m.UserId COLLATE DATABASE_DEFAULT " +
            "WHERE m.IsActive = 1 AND s.IsActive = 1 AND m.Password IS NOT NULL ORDER BY m.UserId;")).FirstOrDefault();
        if (userId is null) return;

        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.UserBlockHistory.RecordedRow>(Zed.Portal.Features.Staff.Users.UserBlockHistory.ListSql, new { UserId = userId });
        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.UserBlockHistory.LatestRow>(Zed.Portal.Features.Staff.Users.UserBlockHistory.LatestBlocksSql);
        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.UserBlockHistory.LatestRow>(Zed.Portal.Features.Staff.Users.UserBlockHistory.LegacyLatestBlocksSql);
        // 2026-12-22: the day each agency level was turned off (Agency Level Allocation).
        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.AgencyLevels.SwitchRow>(Zed.Portal.Features.Staff.Users.AgencyLevels.OffDatesSql);
        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.StaffBlockStore.UntilRow>(Zed.Portal.Features.Staff.Users.StaffBlockStore.UntilSql);
        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.StaffBlockStore.UntilRow>(Zed.Portal.Features.Staff.SubUsers.SubUserStore.BlockEndsSql, new { OwnerUserId = userId });

        // A timed block: the refused sign-in reads it (with the password the procedures compare) and its end day.
        var blocked = (await db.QuerySqlAsync<BlockedCheck>(
            "SET NOCOUNT ON; BEGIN TRANSACTION; UPDATE dbo.Users SET IsActive = 0, BlockedUntil = '2099-01-01' WHERE UserId = @UserId; " +
            Zed.Core.Security.BlockExpiry.BlockedSql.Replace("@Password", "(SELECT TOP (1) Password FROM dbo.Users WHERE UserId = @UserId)") +
            " ROLLBACK TRANSACTION;", new { UserId = userId })).Single();
        Assert.True(blocked.Blocked);
        Assert.Equal(new DateTime(2099, 1, 1), blocked.BlockedUntil);

        // An ended block: lifted on main and on the surveillance copy (same end), one 'auto-mail' entry on main, 'auto' on the copy.
        var lift = ZedDatabaseNames.Map(Zed.Core.Security.BlockExpiry.LiftSql(Zed.Core.Http.PortalSystem.Main), surveillance[..^"ZED_SURVEILLANCE".Length]);
        Assert.EndsWith("SELECT DISTINCT UserId FROM #Lifted;", lift);
        lift = lift[..^"SELECT DISTINCT UserId FROM #Lifted;".Length];
        var after = (await db.QuerySqlAsync<LiftCheck>(
            "SET NOCOUNT ON; BEGIN TRANSACTION; " +
            "UPDATE dbo.Users SET IsActive = 0, BlockedUntil = '2000-01-01' WHERE UserId = @UserId; " +
            $"UPDATE {surveillance}.dbo.Users SET IsActive = 0, BlockedUntil = '2000-01-01' WHERE UserId = @UserId; " +
            lift +
            "SELECT (SELECT COUNT(DISTINCT UserId) FROM #Lifted WHERE UserId = @UserId) AS Lifted, " +
            "(SELECT MIN(CAST(IsActive AS int)) FROM dbo.Users WHERE UserId = @UserId) AS MainActive, " +
            $"(SELECT MIN(CAST(IsActive AS int)) FROM {surveillance}.dbo.Users WHERE UserId = @UserId) AS CopyActive, " +
            "(SELECT TOP (1) BlockPeriod FROM dbo.UserBlockHistory WHERE UserId = @UserId ORDER BY Id DESC) AS MainPeriod, " +
            "(SELECT TOP (1) Reason FROM dbo.UserBlockHistory WHERE UserId = @UserId ORDER BY Id DESC) AS MainReason, " +
            $"(SELECT TOP (1) BlockPeriod FROM {surveillance}.dbo.UserBlockHistory WHERE UserId = @UserId ORDER BY Id DESC) AS CopyPeriod; " +
            "ROLLBACK TRANSACTION;",
            new { UserId = userId, Reason = Zed.Core.Security.BlockExpiry.AutoReason, Actor = Zed.Core.Security.BlockExpiry.Actor })).Single();
        Assert.Equal(1, after.Lifted);
        Assert.Equal(1, after.MainActive);
        Assert.Equal(1, after.CopyActive);
        Assert.Equal(Zed.Core.Security.BlockExpiry.MailPeriod, after.MainPeriod);
        Assert.Equal(Zed.Core.Security.BlockExpiry.AutoReason, after.MainReason);
        Assert.Equal(Zed.Core.Security.BlockExpiry.AutoPeriod, after.CopyPeriod);

        // A lifetime block (no end) is never lifted.
        var lifetime = (await db.QuerySqlAsync<int>(
            "SET NOCOUNT ON; BEGIN TRANSACTION; UPDATE dbo.Users SET IsActive = 0, BlockedUntil = NULL WHERE UserId = @UserId; " + lift +
            "SELECT COUNT(*) FROM #Lifted; ROLLBACK TRANSACTION;",
            new { UserId = userId, Reason = Zed.Core.Security.BlockExpiry.AutoReason, Actor = Zed.Core.Security.BlockExpiry.Actor })).Single();
        Assert.Equal(0, lifetime);
    }

    /// <summary>2026-12-14: the agency's open send back to the assessor (SentBackNote), on main and Surveillance.</summary>
    [Fact]
    public async Task The_open_send_backs_read_on_main_and_surveillance()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var main = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        foreach (var logical in new[] { "ZEDCS_V2_LIVE", "ZED_SURVEILLANCE" })
        {
            var db = new SqlExecutor(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + logical }.ConnectionString);
            List<string> ids;
            try { ids = await SomeZedIdsAsync(db); }
            catch (System.Data.Common.DbException) { continue; }
            await db.QuerySqlAsync<Zed.Portal.Features.Staff.Monitoring.SentBackNote.OpenRow>(
                Zed.Portal.Features.Staff.Monitoring.SentBackNote.OpenSql, new { ZedIds = ids.DefaultIfEmpty("NONE").ToArray() });
            // 2026-12-15: the remarks history of the desktop stage.
            foreach (var id in ids.Take(5))
                await db.QuerySqlAsync<Zed.Portal.Features.Staff.Monitoring.SentBackNote.TrailRow>(
                    Zed.Portal.Features.Staff.Monitoring.SentBackNote.TrailSql, new { ZedId = id, Certification = "Bronze" });
        }
    }

    /// <summary>
    /// 2026-12-15 (Purchase orders side panel, migration 0168): on main's and ZED_CONSULTANT's PurchaseOrders, two POs saved by the bulk
    /// insert (copy and remarks, the change rows "Added" and "NewPo") inside a transaction that is rolled back, read back as the panel
    /// reads them (ListSql / FindSql into PoRow), edited with remarks kept and then changed, and a PO copy recorded by FileSql.
    /// </summary>
    [Fact]
    public async Task The_purchase_orders_save_in_bulk_with_copy_and_remarks()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var main = b.InitialCatalog;
        var saved = 0;
        foreach (var catalog in new[] { main, main.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase) }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            b.InitialCatalog = catalog;
            await using var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString);
            try { await conn.OpenAsync(); }
            catch (Microsoft.Data.SqlClient.SqlException) when (catalog != main) { continue; }
            await using var tx = conn.BeginTransaction();
            const string party = "ZEDPOTEST01";
            foreach (var (number, type, reason, file) in new[] { ("QCI/ZED/PO/2026/118", "Added", (string?)null, (string?)"Uploads/PurchaseOrders/ZEDPOTEST01/PO_1.pdf"),
                         ("QCI/ZED/PO/2026/119", "NewPo", "Second PO of the year", (string?)null) })
                await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Expenditure.PurchaseOrdersController.BulkInsertSql, new
                {
                    PartyId = party, Level = "ZEDX", PoNumber = number, PoDate = new DateTime(2026, 12, 12), Cases = 25, By = "MASTER1", ByName = "Master",
                    PoFile = file, Remarks = new string('r', Zed.Portal.Features.Staff.Expenditure.PurchaseOrdersController.MaxRemarks), Type = type, Reason = reason,
                    Details = number + " of 12 Dec 2026",
                }, tx);
            var rows = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Expenditure.PurchaseOrdersController.PoRow>(conn,
                Zed.Portal.Features.Staff.Expenditure.PurchaseOrdersController.ListSql, new { PartyId = party }, tx)).ToList();
            Assert.Equal(2, rows.Count);
            Assert.Equal("Uploads/PurchaseOrders/ZEDPOTEST01/PO_1.pdf", rows[0].PoFile);
            Assert.Null(rows[1].PoFile);
            Assert.Equal(500, rows[0].Remarks!.Length);
            var types = (await Dapper.SqlMapper.QueryAsync<string>(conn,
                "SELECT ChangeType FROM dbo.PurchaseOrderChanges WHERE PartyId = @PartyId ORDER BY Id;", new { PartyId = party }, tx)).ToList();
            Assert.Equal(["Added", "NewPo"], types);

            var id = rows[1].Id;
            var edit = new { Id = id, PoNumber = "QCI/ZED/PO/2026/120", PoDate = new DateTime(2026, 12, 13), Cases = 30, Type = "Edited", Reason = (string?)null,
                Details = "Was", By = "MASTER1", ByName = "Master", KeepRemarks = 1, Remarks = (string?)null };
            await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Expenditure.PurchaseOrdersController.EditSql, edit, tx);
            var kept = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Expenditure.PurchaseOrdersController.PoRow>(conn,
                Zed.Portal.Features.Staff.Expenditure.PurchaseOrdersController.FindSql, new { Id = id }, tx)).Single();
            Assert.Equal((30, 500), (kept.Cases, kept.Remarks!.Length));
            await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Expenditure.PurchaseOrdersController.EditSql, edit with { KeepRemarks = 0, Remarks = "Amended" }, tx);
            await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Expenditure.PurchaseOrdersController.FileSql,
                new { Id = id, PoFile = "Uploads/PurchaseOrders/ZEDPOTEST01/PO_2.pdf", Details = "PO copy", By = "MASTER1", ByName = "Master" }, tx);
            var after = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Expenditure.PurchaseOrdersController.PoRow>(conn,
                Zed.Portal.Features.Staff.Expenditure.PurchaseOrdersController.FindSql, new { Id = id }, tx)).Single();
            Assert.Equal(("Amended", "Uploads/PurchaseOrders/ZEDPOTEST01/PO_2.pdf"), (after.Remarks, after.PoFile));
            await tx.RollbackAsync();
            saved++;
        }
        Assert.True(saved > 0);
    }

    /// <summary>
    /// 2026-12-15 (invoice flow fixes, migration 0170; approved design "Monthly invoices: built for many records"): on main, inside a
    /// transaction that is rolled back, two invoices uploaded and approved with their history (ReviewLog) and read back as the lists read
    /// them; a case certified in October, whose October and November invoices are approved, counts on 1 December (the first month not
    /// approved); the paged list's, the agency's financial years' and the invoice mails' statements map. On ZED_CONSULTANT the milestone
    /// count with the same rule runs.
    /// </summary>
    [Fact]
    public async Task The_invoices_keep_their_history_and_a_late_case_counts_after_the_approved_months()
    {
        if (Db() is not { } db || Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        var flows = await Zed.Portal.Features.Staff.Expenditure.ExpenditureSweep.LevelFlowsAsync(db, log, default);
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        await using (var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString))
        {
            await conn.OpenAsync();
            await using var tx = conn.BeginTransaction();
            const string party = "ZEDINVTEST1";
            foreach (var month in new[] { new DateTime(2026, 10, 1), new DateTime(2026, 11, 1) })
            {
                var upload = new Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.ReviewStep("Uploaded", DateTime.UtcNow, "Agency", "INV/" + month.Month, 1180m);
                await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.InsertSql, new
                {
                    PartyId = party, Month = month, InvoiceNo = "INV/" + month.Month, InvoiceDate = month.AddMonths(1), InvoiceAmount = 1180m,
                    FilePath = "Uploads/ExpenditureInvoices/x.pdf", Completed = 1, Rejected = 0, Surveillance = 0, Milestones = 0, Amount = 1000m, Gst = 18m,
                    Total = 1180m, By = party, Log = Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.LogWith(null, upload),
                }, tx);
                var row = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.Row>(conn,
                    Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.PeriodSql, new { PartyId = party, From = month, To = month.AddMonths(1) }, tx)).Single();
                Assert.Equal(["Uploaded"], Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.History(row).Select(h => h.Step));
                await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.ApproveSql, new
                {
                    row.Id, Remarks = (string?)null, By = "MASTER1", ByName = "Master", Completed = 1, Rejected = 0, Surveillance = 0, Milestones = 0, Amount = 1000m,
                    Gst = 18m, Total = 1180m,
                    Log = Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.LogWith(row,
                        new Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.ReviewStep("Approved", DateTime.UtcNow, "Master", Amount: 1180m)),
                }, tx);
                var approved = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.Row>(conn,
                    Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.FindSql, new { row.Id }, tx)).Single();
                Assert.Equal(["Uploaded", "Approved"], Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.History(approved).Select(h => h.Step));
            }
            Assert.Empty(await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.Row>(conn,
                Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.OpenSql, new { PartyId = party }, tx));
            Assert.Equal(new DateTime(2026, 10, 1), (await Dapper.SqlMapper.QueryAsync<DateTime?>(conn,
                Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoices.FirstSql, new { PartyId = party }, tx)).Single());

            // A Bronze case of the party certified on 15 October and not counted yet.
            var unit = (await Dapper.SqlMapper.QueryAsync<string>(conn,
                "SELECT TOP (1) ZedId FROM dbo.MsmeCertifications WHERE Certification = 'Bronze' ORDER BY ZedId;", null, tx)).FirstOrDefault();
            if (unit is not null)
            {
                await Dapper.SqlMapper.ExecuteAsync(conn, "UPDATE dbo.MsmeCertifications SET CertificationBodyUserId = @Party, CertificationStatus = 16, " +
                    "CertificationStatusDate = '20261015', ExpCountedOn = NULL WHERE ZedId = @Unit AND Certification = 'Bronze';", new { Party = party, Unit = unit }, tx);
                await Dapper.SqlMapper.ExecuteAsync(conn, Zed.Portal.Features.Staff.Expenditure.ExpenditureSweep.MainSql,
                    Zed.Portal.Features.Staff.Expenditure.ExpenditureSweep.MainArgs(Zed.Portal.Features.Staff.Expenditure.ExpenditureCountRules.Defaults, flows), tx);
                var counted = (await Dapper.SqlMapper.QueryAsync<DateTime?>(conn,
                    "SELECT ExpCountedOn FROM dbo.MsmeCertifications WHERE ZedId = @Unit AND Certification = 'Bronze';", new { Unit = unit }, tx)).Single();
                Assert.Equal(new DateTime(2026, 12, 1), counted);
                var months = (await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Expenditure.ExpenditureQueries.PartyMonth>(conn,
                    Zed.Portal.Features.Staff.Expenditure.ExpenditureQueries.MainPartyMonthSql,
                    new { PartyId = party, From = new DateTime(2026, 4, 1), To = new DateTime(2027, 4, 1) }, tx)).ToList();
                Assert.Equal((party, new DateTime(2026, 12, 1), 1), (months.Single().PartyId, months.Single().Month, months.Single().Cases));
                Assert.Equal(new DateTime(2026, 12, 1), (await Dapper.SqlMapper.QueryAsync<DateTime?>(conn,
                    Zed.Portal.Features.Staff.Expenditure.ExpenditureQueries.MainFirstSql, new { PartyId = party }, tx)).Single());
            }
            await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoiceMails.UserRow>(conn,
                Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoiceMails.MastersSql, null, tx);
            await Dapper.SqlMapper.QueryAsync<Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoiceMails.UserRow>(conn,
                Zed.Portal.Features.Staff.Expenditure.ExpenditureInvoiceMails.PartySql, new { Id = party }, tx);
            await tx.RollbackAsync();
        }
        var surveillance = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase) + ".dbo.";
        foreach (var sql in new[] { Zed.Portal.Features.Staff.Expenditure.ExpenditureQueries.SurveillancePartyMonthSql,
                     Zed.Portal.Features.Staff.Expenditure.ExpenditureQueries.SurveillanceFirstSql })
            await db.QuerySqlAsync<object>(sql.Replace("ZED_SURVEILLANCE.dbo.", surveillance),
                new { PartyId = "ZEDINVTEST1", From = new DateTime(2026, 4, 1), To = new DateTime(2027, 4, 1) });

        // ZED_CONSULTANT: a milestone counts by the same rule (the statement runs; rolled back).
        b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase);
        await using var cons = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString);
        try { await cons.OpenAsync(); }
        catch (Microsoft.Data.SqlClient.SqlException) { return; }
        await using var ctx = cons.BeginTransaction();
        var milestones = Zed.Core.Data.LevelRegistry.All.ToDictionary(l => l.Code, _ => 3, StringComparer.OrdinalIgnoreCase);
        for (var n = 1; n <= 3; n++)
            await Dapper.SqlMapper.ExecuteAsync(cons, Zed.Portal.Features.Staff.Expenditure.ExpenditureSweep.MilestoneSql(n)
                    .Replace("ZEDCS_V2_LIVE.dbo.", new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog + ".dbo."),
                Zed.Portal.Features.Staff.Expenditure.ExpenditureSweep.MilestoneArgs(milestones, n), ctx);
        foreach (var sql in new[] { Zed.Portal.Features.Staff.Expenditure.ExpenditureQueries.MilestonePartyMonthSql,
                     Zed.Portal.Features.Staff.Expenditure.ExpenditureQueries.MilestoneFirstSql })
            await Dapper.SqlMapper.QueryAsync<object>(cons, sql, new { PartyId = "ZEDINVTEST1", From = new DateTime(2026, 4, 1), To = new DateTime(2027, 4, 1) }, ctx);
        await ctx.RollbackAsync();
    }

    private sealed class BlockedCheck
    {
        public bool Blocked { get; init; }
        public DateTime? BlockedUntil { get; init; }
    }

    private sealed class LiftCheck
    {
        public int Lifted { get; init; }
        public int? MainActive { get; init; }
        public int? CopyActive { get; init; }
        public string? MainPeriod { get; init; }
        public string? MainReason { get; init; }
        public string? CopyPeriod { get; init; }
    }

    /// <summary>
    /// 2026-12-18 (Admin settings review): the rows the new reads take, on main and Surveillance (and the window on Consultancy):
    /// Monitoring's facts and waiting rows, a level's acceptance days (0250) and the allotment-mail sweep's claim (0251, main;
    /// inside a transaction that is rolled back).
    /// </summary>
    [Fact]
    public async Task The_settings_review_reads_map_on_each_portal_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var main = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        foreach (var (logical, system) in new[] { ("ZEDCS_V2_LIVE", Zed.Core.Http.PortalSystem.Main), ("ZED_SURVEILLANCE", Zed.Core.Http.PortalSystem.Surveillance),
                     ("ZED_CONSULTANT", Zed.Core.Http.PortalSystem.Consultancy) })
        {
            var db = new SqlExecutor(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + logical }.ConnectionString);
            var days = await db.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.LevelWindowRow>(
                Zed.Portal.Features.Staff.Assessment.AgencyAcceptance.LevelWindowSql, new { Level = "Silver" });
            Assert.InRange(Assert.Single(days).Days ?? 0, 1, 30);
            if (system == Zed.Core.Http.PortalSystem.Consultancy) continue;
            var levels = new[] { "Bronze", "Silver", "Gold", "ZEDX" };
            var facts = await db.QuerySqlAsync<Zed.Portal.Features.Staff.Monitoring.MonitoringInsights.Fact>(
                Zed.Portal.Features.Staff.Monitoring.MonitoringInsights.FactsSql(system), new { Levels = levels, AgencyId = (string?)null });
            var ids = (await db.QuerySqlAsync<IdOnly>("SELECT TOP (20) Id FROM dbo.MsmeCertifications ORDER BY Id DESC;")).Select(r => r.Id).ToArray();
            var waiting = await db.QuerySqlAsync<Zed.Portal.Features.Staff.Monitoring.MonitoringInsights.WaitingRow>(
                Zed.Portal.Features.Staff.Monitoring.MonitoringInsights.WaitingRowsSql, new { Ids = ids.Length == 0 ? [0] : ids });
            Assert.True(waiting.Count <= ids.Length && facts is not null);
        }
        var mainDb = new SqlExecutor(cs);
        IReadOnlyList<Zed.Portal.Features.Staff.Assessment.AllotmentMails.PendingRow>? claimed = null;
        await Assert.ThrowsAsync<RollBack>(() => mainDb.InTransactionAsync<int>(async tx =>
        {
            await tx.ExecuteSqlAsync(
                "INSERT dbo.AgencyAllotmentHistory (AgencyId, ZedId, CertificationType, AllotType, CreatedDate, MailPending) VALUES ('AGENCYT', 'ZEDTEST0251', 'Silver', 'Auto', GETDATE(), 1);");
            claimed = await tx.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.AllotmentMails.PendingRow>(
                Zed.Portal.Features.Staff.Assessment.AllotmentMails.ClaimSql);
            throw new RollBack();
        }));
        Assert.Contains(claimed!, r => r.ZedId == "ZEDTEST0251" && r.AgencyId == "AGENCYT" && r.Certification == "Silver");
    }

    private sealed record IdOnly(int Id);

    /// <summary>
    /// 2026-12-18 (the user: "Please follow the admin as set"; migration 0215): the surveillance round's own steps
    /// (MsmeCertifications.AssessmentFlow on ZED_SURVEILLANCE) read as the site allotment, the payment completion and the
    /// staff pages read them, into their record types.
    /// </summary>
    [Fact]
    public async Task Surveillance_round_flows_read_from_the_real_tables()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs || Db() is not { } db) return;
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        if (!builder.InitialCatalog.Contains("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase)) return;
        var surveillance = builder.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.OrdinalIgnoreCase);
        if ((await db.QuerySqlAsync<int?>($"SELECT COL_LENGTH('{surveillance}.dbo.MsmeCertifications', 'AssessmentFlow');")).FirstOrDefault() is null) return;
        builder.InitialCatalog = surveillance;
        var surv = new SqlExecutor(builder.ConnectionString);

        var round = (await surv.QuerySqlAsync<Zed.Portal.Features.CertLevels.SurveillanceRounds.FlowRow>(
            "SELECT TOP (1) ZedId, Certification, AssessmentFlow FROM dbo.MsmeCertifications WHERE CHARINDEX('_', ZedId) = 0 ORDER BY Id DESC;")).FirstOrDefault();
        if (round is null) return;
        var units = System.Text.Json.JsonSerializer.Serialize(new[] { new { z = round.ZedId, c = round.Certification } });
        var rows = await surv.QuerySqlAsync<Zed.Portal.Features.CertLevels.SurveillanceRounds.FlowRow>(
            Zed.Portal.Features.CertLevels.SurveillanceRounds.FlowsSql, new { Units = new Dapper.DbString { Value = units, IsAnsi = false, Length = -1 } });
        Assert.Contains(rows, r => r.ZedId == round.ZedId && r.AssessmentFlow == round.AssessmentFlow);

        var flow = (await db.QuerySqlAsync<string?>(Zed.Portal.Features.Payments.LevelSurveillance.RoundFlowSql.Replace("ZED_SURVEILLANCE.dbo.", surveillance + ".dbo."),
            new { round.ZedId, round.Certification })).FirstOrDefault();
        Assert.Equal(round.AssessmentFlow, flow);

        var record = (await surv.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.CertificationRecord>(
            Zed.Portal.Features.Staff.Assessment.AssessmentRecords.CertificationSqlWithoutPhase, new { round.ZedId, round.Certification })).Single();
        Assert.Equal(round.AssessmentFlow, record.AssessmentFlow);
        Assert.Equal(Zed.Portal.Features.CertLevels.SurveillanceRounds.IsDesktop(round.AssessmentFlow), record.SurveillanceDesktop);
    }

    /// <summary>2026-12-24 (Admin audit): the LG Directory's Export Excel failed: its row type did not match the query's order.</summary>
    [Fact]
    public async Task The_lg_directory_export_reads_the_real_districts()
    {
        if (Db() is not { } db) return;
        var rows = (await db.QuerySqlAsync<Zed.Portal.Features.Staff.Masters.LgdDirectoryController.ExportRow>(
            Zed.Portal.Features.Staff.Masters.LgdDirectoryController.ExportSql)).ToList();
        Assert.All(rows, r => Assert.False(string.IsNullOrWhiteSpace(r.DistrictCode)));
    }

    private sealed class RollBack : Exception;
}
