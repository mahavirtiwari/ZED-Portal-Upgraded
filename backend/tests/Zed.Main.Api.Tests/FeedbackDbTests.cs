using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Core.Feedback;
using Zed.Portal.Features.Feedback;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-03 (Feedback module, migration 0128): every query of the module read on a real database (ZED_TEST_SQL, the local
/// ZEDV4CHK_ZEDCS_V2_LIVE with 0128 applied) into its record, with a row in every table: the rows are written inside a
/// transaction that is rolled back. The sweep's scans read the three databases (their names get the test set's prefix).
/// 2026-12-09 (migration 0152): the step forms (dbo.FeedbackFormFields) and the answers column; no tickets.
/// </summary>
public sealed class FeedbackDbTests
{
    private static string? Cs => Environment.GetEnvironmentVariable("ZED_TEST_SQL") is { Length: > 0 } cs ? cs : null;

    /// <summary>The three-part names with the test set's prefix (ZEDV4CHK_ZED_CONSULTANT.dbo.X ...), as the host's Database:Prefix does.</summary>
    private static string Prefixed(string sql, string catalog)
    {
        var prefix = catalog.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? catalog[..^"ZEDCS_V2_LIVE".Length] : "";
        if (prefix.Length == 0) return sql;
        foreach (var name in new[] { "ZEDCS_V2_LIVE", "ZED_CONSULTANT", "ZED_SURVEILLANCE" })
            sql = sql.Replace(name + ".dbo.", prefix + name + ".dbo.", StringComparison.Ordinal);
        return sql;
    }

    [Fact]
    public async Task The_feedback_rows_map_and_save()
    {
        if (Cs is not { } cs) return;
        var catalog = new SqlConnectionStringBuilder(cs).InitialCatalog;
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        if (await conn.ExecuteScalarAsync<int?>("SELECT CASE WHEN OBJECT_ID(N'dbo.FeedbackDue', N'U') IS NULL THEN 0 ELSE 1 END;") != 1) return;
        await using var tx = conn.BeginTransaction();

        var zedId = await conn.ExecuteScalarAsync<string>("SELECT TOP (1) RTRIM(ZedId) FROM dbo.Msme WHERE CHARINDEX('_', ZedId) = 0 ORDER BY ZedId DESC;", transaction: tx) ?? "ZEDTEST000001";

        // A due item with its subjects (as the recorder writes them), answered (the store's answer).
        var dueId = (await conn.QueryAsync<int>(Prefixed(FeedbackRecorder.InsertDueSql, catalog), new
        {
            ZedId = zedId, StepKey = FeedbackSteps.Assessment, SourceSystem = "Main", SourceId = -99, Level = "Silver", Milestone = (int?)null,
            SchemeCode = (string?)null, Topic = (string?)"Topic", EventOn = DateTime.Now,
        }, tx)).Single();
        await conn.ExecuteAsync(Prefixed(FeedbackRecorder.InsertSubjectSql, catalog),
            new[] { new { DueId = dueId, Kind = FeedbackSubjectKinds.AssessmentAgency, System = "Main", UserId = "AGENCY1", UserName = "Agency" },
                    new { DueId = dueId, Kind = FeedbackSubjectKinds.Assessor, System = "Main", UserId = "ASSESSOR1", UserName = "Assessor" } }, tx);
        // A second insert of the same source is refused by NOT EXISTS (no row, no error).
        Assert.Empty(await conn.QueryAsync<int>(Prefixed(FeedbackRecorder.InsertDueSql, catalog), new
        {
            ZedId = zedId, StepKey = FeedbackSteps.Assessment, SourceSystem = "Main", SourceId = -99, Level = "Silver", Milestone = (int?)null,
            SchemeCode = (string?)null, Topic = (string?)null, EventOn = DateTime.Now,
        }, tx));
        Assert.True(await conn.ExecuteScalarAsync<bool>(Prefixed(FeedbackRecorder.StepEnabledSql, catalog), new { StepKey = FeedbackSteps.Assessment }, tx));

        var steps = (await conn.QueryAsync<FeedbackStepRow>(FeedbackStore.StepsSql, transaction: tx)).ToList();
        Assert.Equal(5, steps.Count);
        var pending = (await conn.QueryAsync<FeedbackDueRow>(FeedbackStore.PendingSql, new { ZedId = zedId }, tx)).ToList();
        Assert.Contains(pending, p => p.Id == dueId);
        Assert.Single(await conn.QueryAsync<FeedbackDueRow>(FeedbackStore.DueSql, new { Id = dueId }, tx));
        Assert.Single(await conn.QueryAsync<FeedbackDueRow>(FeedbackMailer.UnmailedSql, transaction: tx), d => d.Id == dueId);
        await conn.ExecuteAsync(FeedbackMailer.MarkMailedSql, new { Id = dueId }, tx);
        // The step forms (0152 seeds each step's from its question and reason ticks) and an answer of the form.
        var fields = (await conn.QueryAsync<FeedbackFieldRow>(FeedbackForms.FieldsSql, transaction: tx)).ToList();
        if (fields.Count(f => f.StepKey == FeedbackSteps.Assessment) == 0) return;   // 0152 not applied
        Assert.Contains(fields, f => f.StepKey == FeedbackSteps.Assessment && f.FieldType == FeedbackFieldTypes.Rating && f.Required);
        var answers = FeedbackForms.Serialize([new FeedbackAnswer("overall", "How was it?", "rating", "4"), new FeedbackAnswer("reasons", "Why?", "multichoice", null, ["A", "B"])]);
        Assert.Equal(1, (await conn.QueryAsync<int>(FeedbackStore.AnswerSql, new { Id = dueId, Stars = (byte?)4, Reasons = "A\nB", Comment = "Fine", Channel = "Web", Answers = answers }, tx)).Single());
        Assert.Equal(0, (await conn.QueryAsync<int>(FeedbackStore.AnswerSql, new { Id = dueId, Stars = (byte?)null, Reasons = (string?)null, Comment = (string?)null, Channel = "Web", Answers = (string?)null }, tx)).Single());
        // A form without a star rating: an answer without stars (Stars nullable since 0152).
        var due2 = (await conn.QueryAsync<int>(Prefixed(FeedbackRecorder.InsertDueSql, catalog), new
        {
            ZedId = zedId, StepKey = FeedbackSteps.Certificate, SourceSystem = "Main", SourceId = -98, Level = "Silver", Milestone = (int?)null,
            SchemeCode = (string?)null, Topic = (string?)null, EventOn = DateTime.Now,
        }, tx)).Single();
        Assert.Equal(1, (await conn.QueryAsync<int>(FeedbackStore.AnswerSql, new { Id = due2, Stars = (byte?)null, Reasons = (string?)null, Comment = (string?)null, Channel = "App", Answers = "[]" }, tx)).Single());
        await conn.ExecuteAsync(FeedbackStore.SkipSql, new { Id = dueId, ZedId = zedId }, tx);
        await conn.QueryAsync<FeedbackMailer.UnitRow>(FeedbackMailer.UnitSql, new { ZedId = zedId }, tx);

        // The Admin's responses with every filter, and the filter lists.
        var all = string.Concat(FeedbackAdminController.ResponsesHead, FeedbackAdminController.StepFilter, FeedbackAdminController.StarsFilter,
            FeedbackAdminController.AnsweredFilter, FeedbackAdminController.FromFilter, FeedbackAdminController.ToFilter, FeedbackAdminController.LevelFilter,
            FeedbackAdminController.EntityFilter, FeedbackAdminController.ResponsesTail);
        var row = Assert.Single(await conn.QueryAsync<FeedbackAdminController.ResponseRow>(all, new
        {
            Step = FeedbackSteps.Assessment, Stars = (byte)4, Status = "Answered", From = DateTime.Today.AddDays(-1), To = DateTime.Today.AddDays(1),
            Level = "Silver", Entity = "AGENCY1", EntitySystem = "Main",
        }, tx));
        Assert.Equal((dueId, (byte?)4), (row.Id, row.Stars));
        Assert.Equal(["overall", "reasons"], FeedbackForms.Parse(row.Answers).Select(a => a.Key));
        Assert.Contains("AssessmentAgency|Main|AGENCY1|Agency", row.Subjects);
        await conn.QueryAsync<FeedbackAdminController.ResponseRow>(FeedbackAdminController.ResponsesHead + FeedbackAdminController.StateFilter + FeedbackAdminController.ResponsesTail,
            new { State = "Delhi" }, tx);
        await conn.QueryAsync<string>(FeedbackAdminController.StatesSql, transaction: tx);
        Assert.Contains("Silver", await conn.QueryAsync<string>(FeedbackAdminController.LevelsSql, transaction: tx));
        Assert.Contains(await conn.QueryAsync<FeedbackAdminController.EntityRow>(FeedbackAdminController.EntitiesSql, transaction: tx), e => e.UserId == "AGENCY1");

        // Settings writes (constraints and types).
        await conn.ExecuteAsync(FeedbackAdminController.UpdateStepSql, new { Step = FeedbackSteps.Milestone, Enabled = true, Question = "Q", By = "ADMIN1" }, tx);
        var form = System.Text.Json.JsonSerializer.Serialize(new object[]
        {
            new { k = "overall", l = "How helpful?", t = "rating", o = (string?)null, r = true, e = true, s = 1 },
            new { k = "best", l = "Best part", t = "choice", o = "Visits\nGuidance", r = false, e = true, s = 2 },
            new { k = "old", l = "Old", t = "comment", o = (string?)null, r = false, e = false, s = 3 },
        });
        await conn.ExecuteAsync(FeedbackForms.SaveSql, new { StepKey = FeedbackSteps.Milestone, UpdatedBy = "ADMIN1", Fields = form }, tx);
        var milestone = (await conn.QueryAsync<FeedbackFieldRow>(FeedbackForms.FieldsSql, transaction: tx)).Where(f => f.StepKey == FeedbackSteps.Milestone).ToList();
        Assert.Equal(["overall", "best", "old"], milestone.Select(f => f.FieldKey));
        Assert.Equal(("Visits\nGuidance", false), (milestone[1].Options, milestone[2].Enabled));
        // Saved again: replaced, not added to.
        await conn.ExecuteAsync(FeedbackForms.SaveSql, new { StepKey = FeedbackSteps.Milestone, UpdatedBy = "ADMIN1", Fields = "[]" }, tx);
        Assert.DoesNotContain(await conn.QueryAsync<FeedbackFieldRow>(FeedbackForms.FieldsSql, transaction: tx), f => f.StepKey == FeedbackSteps.Milestone);

        // The sweep's scans of the three databases, and the incentive payment rows (main FA; Consultancy TU read as main's FA here).
        var since = new DateTime(2000, 1, 1);
        foreach (var sql in new[] { FeedbackSweep.MainCasesSql, FeedbackSweep.MilestonesSql, FeedbackSweep.SurveillancesSql })
            await conn.QueryAsync<FeedbackSweep.CaseRow>(Prefixed(sql, catalog), new { Since = since }, tx);
        var fa = await conn.ExecuteScalarAsync<int?>("SELECT TOP (1) Id FROM dbo.FinancialAssistance ORDER BY Id DESC;", transaction: tx);
        if (fa is { } faId)
        {
            Assert.Single(await conn.QueryAsync<FeedbackRecorder.PaymentRow>(FeedbackRecorder.MainPaymentSql, new { Id = faId }, tx));
            Assert.Single(await conn.QueryAsync<FeedbackRecorder.PaymentRow>(FeedbackRecorder.ConsultancyPaymentSql, new { Id = faId }, tx));
        }
        await tx.RollbackAsync();
    }
}
