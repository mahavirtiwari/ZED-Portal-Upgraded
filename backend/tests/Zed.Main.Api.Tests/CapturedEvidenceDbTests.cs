using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Assessment;
using Zed.Core.Data;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-30 (rule 58) on the real tables and procedure (ZED_TEST_SQL; rolled back), main and surveillance: a document the unit did
/// not upload, photographed in the ZED SA app (its answers stored by the app's own statements), and the web's answers lowered and
/// put back to Yes. An NC round's checkpoints have no mandatory document, so nothing holds a Yes there.
/// </summary>
public sealed class CapturedEvidenceDbTests
{
    private const string Zed = "ZEDMCAPTURED1", Level = "Silver";

    private sealed class Undo : Exception;

    [Theory]
    [InlineData("ZEDCS_V2_LIVE")]
    [InlineData("ZED_SURVEILLANCE")]
    public async Task A_photographed_document_carries_the_yes_back(string database)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new SqlConnectionStringBuilder(cs);
        b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", database, StringComparison.Ordinal);
        await Assert.ThrowsAsync<Undo>(() => new SqlExecutor(b.ConnectionString).InTransactionAsync(async db =>
        {
            await db.ExecuteSqlAsync("""
                INSERT dbo.MsmeRequirements (RequirementId, ZedId, SectionCode, SectionName, RequirementCode, RequirementName, OrderNo, SectionType, NcCount)
                VALUES (990001, @Zed, '1', 'S', '1', 'R', 1, @Level, 0), (990001, @Zed, '1', 'S', '1', 'R', 1, @Level, 1);
                INSERT dbo.MsmeOptions (OptionId, ZedId, SectionCode, OptionCode, OptionName, RequirementCode, SectionType, NcCount, PaidActionsNeeded)
                VALUES (1, @Zed, '1', '1', 'Policy on display', '1', @Level, 0, 'Do it'), (2, @Zed, '1', '2', 'Register kept', '1', @Level, 0, 'Do it'),
                       (1, @Zed, '1', '1', 'Policy on display', '1', @Level, 1, 'Do it'), (2, @Zed, '1', '2', 'Register kept', '1', @Level, 1, 'Do it');
                INSERT dbo.MsmeEvidences (EvidenceId, ZedId, SectionCode, RequirementCode, EvidenceCode, SectionType, EvidenceName, EvidenceType, NcCount, RequirementId, PaidOptionCode)
                VALUES (9900011, @Zed, '1', '1', '1', @Level, 'Policy document', 1, 0, 990001, '1'), (9900012, @Zed, '1', '1', '2', @Level, 'Register', 1, 0, 990001, '2');
                INSERT dbo.MsmeEvidences (EvidenceId, ZedId, SectionCode, RequirementCode, EvidenceCode, SectionType, EvidenceName, NcCount, RequirementId)
                VALUES (9900013, @Zed, '1', '1', '91', @Level, 'NC1', 1, 990001);
                """, new { Zed, Level });
            var rows = await db.QuerySqlAsync<long>("SELECT CAST(Id AS bigint) FROM dbo.MsmeRequirements WHERE ZedId = @Zed ORDER BY NcCount;", new { Zed });

            async Task<IReadOnlyList<CheckpointAnswers.Checkpoint>> Load(long row) => await SiteEvidenceChecks.MarkCapturedAsync(db, Zed, Level,
                await CheckpointAnswers.LoadAsync(db, Zed, Level, row, "dbo", NullLogger.Instance, default), NullLogger.Instance, default);
            async Task<string?> Answer(int checkpoint, string value)
            {
                var all = await Load(rows[0]);
                var (decision, one, problem) = CheckpointAnswers.DecideOne(all, new(all[checkpoint].Id, value, value == "Yes" ? null : ["Do it"], null),
                    CheckpointAnswers.Stage.Site, "Seen");
                if (problem is not null) return problem;
                if (decision is null) await CheckpointAnswers.SaveOneAsync(db, Zed, Level, CheckpointAnswers.Stage.Site, one!.Value.Checkpoint, one.Value.Answer, "T", default);
                else await CheckpointAnswers.SaveAsync(db, Zed, Level, CheckpointAnswers.Stage.Site, decision, "T", default,
                    new("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT", new Dictionary<string, object?>
                    {
                        ["Id"] = rows[0].ToString(System.Globalization.CultureInfo.InvariantCulture), ["ZedId"] = Zed, ["Conformance"] = decision.Conformance,
                        ["CertificationType"] = Level, ["AssessorRemark"] = decision.Remarks,
                    }));
                return (await db.QuerySqlAsync<string?>("SELECT SaConformance FROM dbo.MsmeRequirements WHERE Id = @Id;", new { Id = rows[0] }))[0];
            }

            // Not photographed yet: refused.
            Assert.Contains("is not uploaded", await Answer(0, "Yes"));

            // The app's statements: both documents photographed, both checkpoints Yes.
            var listed = (await SiteEvidenceChecks.LoadAsync(db, Zed, Level, "dbo", NullLogger.Instance, default)).Where(e => e.RequirementId == rows[0]).ToList();
            await SiteEvidenceChecks.SaveAsync(db, Zed, listed, listed.Select(e => new SiteEvidenceChecks.Check(e.Id, "Yes", ["p" + e.Id])).ToList(), "T", default);
            Assert.All(await Load(rows[0]), c => Assert.True(Assert.Single(c.Evidences) is { Mandatory: true, Uploaded: false, Captured: true }));
            Assert.Null(await Answer(0, "Yes"));   // the second is not answered yet: pending
            Assert.Equal("Yes", await Answer(1, "Yes"));

            Assert.Equal("No", await Answer(0, "No"));
            Assert.Equal("No", await Answer(1, "Partial"));
            Assert.Equal("No", await Answer(0, "Yes"));
            Assert.Equal("Yes", await Answer(1, "Yes"));

            // "Not available" has no photograph and does not count.
            await SiteEvidenceChecks.SaveAsync(db, Zed, listed, listed.Select(e => new SiteEvidenceChecks.Check(e.Id, "No", null)).ToList(), "T", default);
            Assert.All(await Load(rows[0]), c => Assert.False(Assert.Single(c.Evidences).Captured));

            // The NC round's own rows.
            var round = await Load(rows[1]);
            Assert.Equal(2, round.Count);
            Assert.All(round, c => Assert.Empty(c.Evidences));
            Assert.Null(CheckpointAnswers.DecideOne(round, new(round[0].Id, "Yes", null, null), CheckpointAnswers.Stage.Site, null).Problem);
            throw new Undo();
        }));
    }
}
