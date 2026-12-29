using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;
using Zed.Core.Forms;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-30 (migration 0307, the user on rule 47, asked whether changed ESG questions should apply only to units that pay after the
/// change: "Yes, please go ahead."): on real databases, certification and surveillance. ZED_TEST_SQL = a migrated ZEDCS database with its
/// surveillance database beside it; skipped without it. Rolled back.
/// </summary>
public sealed class EsgChecklistPaidCopyDbTests
{
    private const string First = "ZEDMSME994711", Later = "ZEDMSME994712", Unpaid = "ZEDMSME994713";

    private sealed class UndoException : Exception;

    [Theory]
    [InlineData("ZEDCS_V2_LIVE", "SP_V4_PAID_COPY")]
    [InlineData("ZED_SURVEILLANCE", "SP_V4_SURVEILLANCE_PAID")]
    public async Task A_paid_unit_keeps_the_questions_of_its_payment(string database, string paidProcedure)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } main) return;
        var cs = main.Replace("ZEDCS_V2_LIVE", database);
        await Assert.ThrowsAsync<UndoException>(() => new SqlExecutor(cs).InTransactionAsync<int>(async db =>
        {
            await RunAsync(db, paidProcedure);
            throw new UndoException();
        }));
        Assert.Equal(0, (await new SqlExecutor(cs).QuerySqlAsync<int>("SELECT COUNT(*) FROM dbo.Msme WHERE ZedId LIKE 'ZEDMSME99471[1-3]';")).Single());
    }

    private static async Task RunAsync(ISqlExecutor db, string paidProcedure)
    {
        await db.ExecuteSqlAsync("DELETE FROM dbo.V4EsgChecklist; INSERT dbo.Msme (ZedId, Activity, TwoDigitActivity) VALUES " +
            "(@First, 'Manufacturing', '24 - Manufacture of basic metals'), (@Later, 'Manufacturing', '24 - Manufacture of basic metals'), (@Unpaid, 'Manufacturing', '24 - Manufacture of basic metals');",
            new { First, Later, Unpaid });
        var store = new SqlEsgChecklistStore(db, NullLogger<SqlEsgChecklistStore>.Instance);
        var checklists = new EsgChecklists(store, NullLogger<EsgChecklists>.Instance);

        async Task PayAsync(string zedId, string level)
        {
            await db.ExecuteSqlAsync("INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, NcCount) VALUES (@zedId, @level, 1, 0);", new { zedId, level });
            await db.ExecuteProcAsync(paidProcedure, new { ZedId = zedId, Certification = level });
        }

        // Question 1 as the unit is asked it ("-" = not asked), read as the app reads it.
        async Task<string> FirstQuestionAsync(string zedId, string level)
        {
            var unit = await EsgUnit.OfRequestAsync(db, zedId, level, NullLogger.Instance, default);
            var fields = JsonDocument.Parse(await checklists.AppJsonAsync(unit)).RootElement.GetProperty("sections").EnumerateArray().SelectMany(s => s.GetProperty("fields").EnumerateArray());
            return fields.Where(f => f.GetProperty("id").GetString() == "1").Select(f => f.GetProperty("question").GetString()!).FirstOrDefault() ?? "-";
        }

        Task AdminAsync(Func<EsgQuestion, EsgQuestion> change) => store.SaveAsync(EsgChecklistFormat.ToStore(
            new EsgChecklistDefinition([.. EsgChecklistFormat.Standard.Sections.Select(s => s with { Questions = [.. s.Questions.Select(change)] })])), "ADMIN1");

        var standard = EsgChecklistFormat.Standard.Sections[0].Questions.Single(q => q.Id == 1).Question;

        // Paid on the standard checklist; then the Admin edits question 1.
        await PayAsync(First, "Silver");
        await AdminAsync(q => q.Id == 1 ? q with { Question = "Wording 2" } : q);
        Assert.Equal(standard, await FirstQuestionAsync(First, "Silver"));
        Assert.Equal("Wording 2", await FirstQuestionAsync(Unpaid, "Silver"));

        // Paid after the change: the changed question. The copy is the unit's own payment's, per level, and a second call changes nothing.
        await PayAsync(Later, "Silver");
        await PayAsync(First, "Gold");
        await AdminAsync(q => q.Id == 1 ? q with { Question = "Wording 3", Levels = ["Gold"] } : q with { Disabled = true });
        await db.ExecuteProcAsync(paidProcedure, new { ZedId = First, Certification = "Silver" });
        Assert.Equal(standard, await FirstQuestionAsync(First, "Silver"));
        Assert.Equal("Wording 2", await FirstQuestionAsync(First, "Gold"));
        Assert.Equal("Wording 2", await FirstQuestionAsync(Later, "Silver"));
        Assert.Equal("-", await FirstQuestionAsync(Unpaid, "Silver"));
        Assert.Equal("Wording 3", await FirstQuestionAsync(Unpaid, "Gold"));

        // Sending nothing: refused for a unit whose own checklist has questions, though today's has none for it.
        Assert.Equal(EsgChecklists.AnswerAll, await checklists.RefusalAsync(db, Later, "Silver", []));
        Assert.Null(await checklists.RefusalAsync(db, Unpaid, "Silver", []));

        // Back to the standard checklist: still the unit's own. The level paid again (a new record): the checklist of the new payment.
        await store.ResetAsync();
        Assert.Equal("Wording 2", await FirstQuestionAsync(Later, "Silver"));
        await PayAsync(Later, "Silver");
        Assert.Equal(standard, await FirstQuestionAsync(Later, "Silver"));
    }
}
