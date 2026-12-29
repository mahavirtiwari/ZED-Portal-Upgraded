using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Incentives.Staff;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-30 (rule 50, migration 0308): the opening of a claim's document kept by the server, on a real database (ZED_TEST_SQL =
/// a connection string of a migrated one, e.g. the local ZEDV4CHK_ZEDCS_V2_LIVE; skipped without it), rolled back.
/// </summary>
public sealed class SchemeDocumentRuleDbTests
{
    private sealed class RolledBack : Exception;

    [Fact]
    public async Task An_opening_is_kept_once_per_file_and_assessor_and_only_for_the_claims_assessor()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await Assert.ThrowsAsync<RolledBack>(() => new SqlExecutor(cs).InTransactionAsync<bool>(async tx =>
        {
            async Task<int> Claim(string status, string? rule) => (await tx.QuerySqlAsync<int>("""
                INSERT dbo.FinancialAssistance (ZedId, SchemeCode, SchemeLevel, CertificationType, SchemeStatus, VerificationStatus, FinancialAssessorId, OnsiteAssessorId, DocumentRule, CreatedDate)
                VALUES ('ZEDMSMERULE50', 'FA', 'Gold', 'FA', @Status, 2, 'DA_R50', 'SA_R50', @Rule, GETDATE()); SELECT CAST(SCOPE_IDENTITY() AS int);
                """, new { Status = status, Rule = rule })).Single();
            async Task<ClaimDocumentRule?> Open(int id, string user, string file)
            {
                var row = (await SchemeCases.LoadAsync(tx, id, default))!.Row;
                await SchemeApplications.NoteOpenedAsync(tx, NullLogger.Instance, row, user, file, default);
                // Again with the row read before the opening (two tabs at once): still one entry.
                await SchemeApplications.NoteOpenedAsync(tx, NullLogger.Instance, row, user, file, default);
                return ClaimDocumentRule.Parse((await SchemeCases.LoadAsync(tx, id, default))!.Row.DocumentRule);
            }
            var rule = ClaimDocumentRule.For(SchemeTemplates.FinancialAssistance("FA").Form);

            var claim = await Claim("Verifying", rule);
            Assert.Empty((await Open(claim, "DA_OTHER", "a.pdf"))!.Opened);
            Assert.Empty((await Open(claim, "SA_R50", "a.pdf"))!.Opened);
            Assert.Single((await Open(claim, "da_r50", "a.pdf"))!.Opened);
            var both = (await Open(claim, "DA_R50", "b.pdf"))!;
            Assert.Equal(["a.pdf", "b.pdf"], both.Opened.Select(o => o.File));
            Assert.Equal(["certificate/certificate_copy"], both.Certificates);
            Assert.True(both.OpenedOn("DA_R50", "b.pdf") > DateTime.Now.AddMinutes(-5));
            Assert.Null(both.OpenedOn("DA_OTHER", "b.pdf"));

            Assert.Single((await Open(await Claim("OnsiteVisit", rule), "SA_R50", "a.pdf"))!.Opened);
            Assert.Empty((await Open(await Claim("OnsiteVisit", rule), "DA_R50", "a.pdf"))!.Opened);
            Assert.Null(await Open(await Claim("Verifying", null), "DA_R50", "a.pdf"));
            throw new RolledBack();
        }));
    }
}
