using Zed.Core.Data;
using Zed.Core.Forms;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-30 (migration 0309, the user on rule 47): the "ESG Checklist" report shows every question and answer, whatever its wording.
/// ZED_TEST_SQL = a migrated ZEDCS database; skipped without it. Rolled back.
/// </summary>
public sealed class EsgReportDbTests
{
    private const string Old = "ZEDMSME994721", New = "ZEDMSME994722";

    private sealed class UndoException : Exception;

    [Fact]
    public async Task Every_question_and_answer_is_in_the_report()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await Assert.ThrowsAsync<UndoException>(() => new SqlExecutor(cs).InTransactionAsync<int>(async db =>
        {
            await RunAsync(db);
            throw new UndoException();
        }));
    }

    private static async Task RunAsync(ISqlExecutor db)
    {
        await db.ExecuteSqlAsync("DELETE FROM dbo.EsgCheckList; INSERT dbo.Msme (ZedId, PUnitName, PStateName) VALUES (@Old, 'Old unit', 'KERALA'), (@New, 'New unit', 'ASSAM');", new { Old, New });

        Task AnswerAsync(string zedId, string level, string section, int code, string question, string answer, string? yes = null, string? yesAnswer = null, string? no = null, string? noAnswer = null) =>
            db.ExecuteSqlAsync("INSERT dbo.EsgCheckList (ZedId, Certification, CheckListType, Code, Question, Answer, IfYesQuestion, IfYesAnswer, IfNoQuestion, IfNoAnswer) " +
                "VALUES (@zedId, @level, @section, @code, @question, @answer, @yes, @yesAnswer, @no, @noAnswer);",
                new { zedId, level, section, code = code.ToString(), question, answer, yes = yes ?? "", yesAnswer = yesAnswer ?? "", no = no ?? "", noAnswer = noAnswer ?? "" });

        async Task<List<IDictionary<string, object?>>> ReportAsync() =>
            [.. (await db.QueryProcMultipleAsync("SP_DYNAMIC_REPORT_ESG_CHECK_LIST", new { RoleId = "1", Userid = "ADMIN1", UlbCode = (string?)null }))[0]];

        // The standard checklist as the app sends it: every question of it has a column with its answer (they were blank before).
        var standard = EsgChecklistFormat.Standard.Sections;
        for (var s = 0; s < 2; s++)
            foreach (var q in standard[s].Questions)
                await AnswerAsync(New, "Silver", s == 0 ? "ESG" : "SOCIAL/OHS", q.Id!.Value, q.Question, "Yes");
        var row = Assert.Single(await ReportAsync());
        Assert.Equal(("ASSAM", "New unit", New, "Silver"), (row["PStateName"], row["PUnitName"], row["ZedId"], row["Certification"]));
        Assert.Equal(standard[0].Questions.Select((q, i) => $"ESG {i + 1}. {q.Question}").Concat(standard[1].Questions.Select((q, i) => $"OHS {i + 1}. {q.Question}")), row.Keys.Skip(6));
        Assert.All(row.Skip(6), c => Assert.Equal("Yes", c.Value));

        // An older application with the old numbered wording, rejected since (its answers renamed), and the unit's new one with follow-ups,
        // an edited question, an added one in brackets and quotes, and a follow-up as long as the Admin page allows.
        var longText = "Explain " + new string('w', EsgChecklistRules.MaxFollowUpLength - 8);
        await AnswerAsync(Old + "_D_77", "Bronze", "ESG", 1, "1. Are you registered under the Factories Act, 1948?", "No");
        await AnswerAsync(Old + "_D_77", "Bronze", "SOCIAL/OHS", 21, "7. Is there a separate toilet for women workers?", "Not Applicable");
        await AnswerAsync(Old, "Bronze", "ESG", 1, "Is the factory licence valid?", "Yes", yes: "Valid until?", yesAnswer: "March 2028");
        await AnswerAsync(Old, "Bronze", "ESG", 2, standard[0].Questions[1].Question, "Yes", yes: "If yes, have you acquired the Certificate?", yesAnswer: "Applied");
        await AnswerAsync(Old, "Bronze", "ESG", 30, "Is [waste] kept in the unit's \"own\" yard?", "No", no: longText, noAnswer: "On the road");
        var rows = await ReportAsync();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Contains(r["ZedId"], new object[] { Old, New }));
        var columns = rows[0].Keys.Skip(6).ToList();
        string Column(string text) => Assert.Single(columns, c => c.Contains(text, StringComparison.Ordinal));
        IDictionary<string, object?> With(string text, string answer) => Assert.Single(rows, r => (string?)r[Column(text)] == answer && (string?)r["ZedId"] == Old);

        // The old number in front and the last "?" make no second column; the changed wording has its own.
        var rejected = With("Factories Act", "No");
        Assert.Equal("Not Applicable", rejected[Column("separate toilet")]);
        var now = With("licence valid", "Yes");
        Assert.Null(now[Column("Factories Act")]);
        Assert.Equal("March 2028", now[Column("If Yes: Valid until?")]);
        Assert.Equal("Applied", now[Column(". If yes, have you acquired")]);
        Assert.Equal("No", now[Column("Is [waste] kept in the unit's \"own\" yard?")]);
        Assert.Equal("On the road", now[Column("If No: Explain www")]);

        // Nothing is lost: as many filled cells as answers given.
        Assert.Equal(standard.Sum(s => s.Questions.Count) + 2 + 3 + 3, rows.Sum(r => r.Skip(6).Count(c => c.Value is string { Length: > 0 })));

        // No answers at all: an empty report, not an error.
        await db.ExecuteSqlAsync("DELETE FROM dbo.EsgCheckList;");
        Assert.Empty(await ReportAsync());
    }
}
