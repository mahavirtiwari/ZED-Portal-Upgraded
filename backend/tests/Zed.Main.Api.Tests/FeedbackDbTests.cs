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
/// 2026-12-09 (migration 0153): the forms the Admin adds (their key, one per trigger, deleted), their sweeps.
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
            SchemeCode = (string?)null, Topic = (string?)"Topic", EventOn = DateTime.Now, StageStatus = (string?)"13", StageName = (string?)"Submitted by the assessor",
        }, tx)).Single();
        await conn.ExecuteAsync(Prefixed(FeedbackRecorder.InsertSubjectSql, catalog),
            new[] { new { DueId = dueId, Kind = FeedbackSubjectKinds.AssessmentAgency, System = "Main", UserId = "AGENCY1", UserName = "Agency" },
                    new { DueId = dueId, Kind = FeedbackSubjectKinds.Assessor, System = "Main", UserId = "ASSESSOR1", UserName = "Assessor" } }, tx);
        // A second insert of the same source is refused by NOT EXISTS (no row, no error).
        Assert.Empty(await conn.QueryAsync<int>(Prefixed(FeedbackRecorder.InsertDueSql, catalog), new
        {
            ZedId = zedId, StepKey = FeedbackSteps.Assessment, SourceSystem = "Main", SourceId = -99, Level = "Silver", Milestone = (int?)null,
            SchemeCode = (string?)null, Topic = (string?)null, EventOn = DateTime.Now, StageStatus = (string?)null, StageName = (string?)null,
        }, tx));
        Assert.True(await conn.ExecuteScalarAsync<bool>(Prefixed(FeedbackRecorder.StepEnabledSql, catalog), new { StepKey = FeedbackSteps.Assessment }, tx));

        var steps = (await conn.QueryAsync<FeedbackStepRow>(FeedbackStore.StepsSql, transaction: tx)).ToList();
        Assert.Equal(5, steps.Count);
        var pending = (await conn.QueryAsync<FeedbackDueRow>(FeedbackStore.PendingSql, new { ZedId = zedId }, tx)).ToList();
        Assert.Contains(pending, p => p.Id == dueId);
        Assert.Single(await conn.QueryAsync<FeedbackDueRow>(FeedbackStore.DueSql, new { Id = dueId }, tx));
        Assert.Single(await conn.QueryAsync<FeedbackDueRow>(FeedbackMailer.UnmailedSql, new { Days = 3 }, transaction: tx), d => d.Id == dueId);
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
            SchemeCode = (string?)null, Topic = (string?)null, EventOn = DateTime.Now, StageStatus = (string?)null, StageName = (string?)null,
        }, tx)).Single();
        Assert.Equal(1, (await conn.QueryAsync<int>(FeedbackStore.AnswerSql, new { Id = due2, Stars = (byte?)null, Reasons = (string?)null, Comment = (string?)null, Channel = "App", Answers = "[]" }, tx)).Single());
        // 2026-12-22 (migration 0266): the stage kept with the item; the feedback the unit gave (its answers as asked) and the cards
        // still to answer, a skipped one too (the Feedback page), read into their records.
        Assert.Equal(("13", "Submitted by the assessor"), Assert.Single(await conn.QueryAsync<FeedbackDueRow>(FeedbackStore.DueSql, new { Id = dueId }, tx)) is var d ? (d.StageStatus, d.StageName) : default);
        var given = (await conn.QueryAsync<GivenFeedbackRow>(FeedbackStore.GivenSql, new { ZedId = zedId }, tx)).ToList();
        var mine = Assert.Single(given, g => g.Id == dueId);
        Assert.Equal(("Submitted by the assessor", "Web", (byte?)4), (mine.StageName, mine.Channel, mine.Stars));
        Assert.Equal(["overall", "reasons"], FeedbackStore.Given(mine, steps.Single(s => s.StepKey == FeedbackSteps.Assessment)).Answers.Select(a => a.Key));
        Assert.Null(Assert.Single(given, g => g.Id == due2).Stars);
        var due3 = (await conn.QueryAsync<int>(Prefixed(FeedbackRecorder.InsertDueSql, catalog), new
        {
            ZedId = zedId, StepKey = FeedbackSteps.Assessment, SourceSystem = "Main", SourceId = -96, Level = "Gold", Milestone = (int?)null,
            SchemeCode = (string?)null, Topic = (string?)null, EventOn = DateTime.Now, StageStatus = (string?)"16", StageName = (string?)null,
        }, tx)).Single();
        // 2026-12-22 (the user: "Please do not put 'Not Now' button. Keep listed in his login."): an item put off before ("Skipped")
        // is open again: on the dashboard and the Feedback page until answered (0267 turns it back to Pending), and can be answered.
        await conn.ExecuteAsync("UPDATE dbo.FeedbackDue SET Status = 'Skipped', ClosedOn = SYSUTCDATETIME() WHERE Id = @Id;", new { Id = due3 }, tx);
        Assert.Contains(await conn.QueryAsync<FeedbackDueRow>(FeedbackStore.PendingSql, new { ZedId = zedId }, tx), x => x.Id == due3);
        Assert.Contains(await conn.QueryAsync<FeedbackDueRow>(FeedbackStore.WaitingSql, new { ZedId = zedId }, tx), x => x.Id == due3);
        await conn.ExecuteAsync(MigrationText("0267_feedback_no_not_now.sql"), transaction: tx);
        Assert.Equal("Pending", Assert.Single(await conn.QueryAsync<FeedbackDueRow>(FeedbackStore.DueSql, new { Id = due3 }, tx)).Status);
        Assert.Equal(1, (await conn.QueryAsync<int>(FeedbackStore.AnswerSql, new { Id = due3, Stars = (byte?)5, Reasons = (string?)null, Comment = (string?)null, Channel = "Web", Answers = (string?)null }, tx)).Single());
        Assert.DoesNotContain(await conn.QueryAsync<FeedbackDueRow>(FeedbackStore.WaitingSql, new { ZedId = zedId }, tx), x => x.Id == due3);
        await conn.QueryAsync<FeedbackMailer.UnitRow>(FeedbackMailer.UnitSql, new { ZedId = zedId }, tx);
        // 2026-12-09 (Feedback forms redesign): each form's answers, stars and this month's, read into its record.
        var stats = (await conn.QueryAsync<FeedbackAdminController.StepStats>(FeedbackAdminController.StatsSql,
            new { MonthStart = FeedbackAdminController.MonthStartUtc(DateTime.UtcNow) }, tx)).ToDictionary(x => x.StepKey);
        Assert.True(stats[FeedbackSteps.Assessment] is { Answered: >= 1, Rated: >= 1, AnsweredThisMonth: >= 1, Average: not null });
        Assert.True(stats[FeedbackSteps.Certificate].Answered >= stats[FeedbackSteps.Certificate].Rated + 1);   // the answer without stars

        // The responses with every filter, and the filter lists. 2026-12-11: one module's forms, a login's people and states.
        var all = string.Concat(FeedbackViewController.ResponsesHead, FeedbackViewController.ModuleFilter, FeedbackViewController.PeopleFilter,
            FeedbackViewController.ScopeStatesFilter, FeedbackViewController.StepFilter, FeedbackViewController.StarsFilter,
            FeedbackViewController.AnsweredFilter, FeedbackViewController.FromFilter, FeedbackViewController.ToFilter, FeedbackViewController.LevelFilter,
            FeedbackViewController.EntityFilter, FeedbackViewController.ResponsesTail);
        var unitState = await conn.ExecuteScalarAsync<int?>("SELECT TOP (1) StateId FROM dbo.Msme WHERE ZedId = @ZedId;", new { ZedId = zedId }, tx);
        var rows = await conn.QueryAsync<FeedbackViewController.ResponseRow>(all, new
        {
            Steps = new[] { FeedbackSteps.Assessment, FeedbackSteps.Certificate }, PeopleSystem = "Main", People = new[] { "AGENCY1", "ASSESSOR1" },
            ScopeStates = FeedbackViewAccess.StateIds([(unitState ?? 9).ToString(System.Globalization.CultureInfo.InvariantCulture), "-"]),
            Step = FeedbackSteps.Assessment, Stars = (byte)4, Status = "Answered", From = DateTime.Today.AddDays(-1), To = DateTime.Today.AddDays(1),
            Level = "Silver", Entity = "AGENCY1", EntitySystem = "Main",
        }, tx);
        if (unitState is not null)
        {
            var row = Assert.Single(rows);
            Assert.Equal((dueId, (byte?)4), (row.Id, row.Stars));
            Assert.Equal(["overall", "reasons"], FeedbackForms.Parse(row.Answers).Select(a => a.Key));
            Assert.Contains("AssessmentAgency|Main|AGENCY1|Agency", row.Subjects);
        }
        await conn.QueryAsync<FeedbackViewController.ResponseRow>(FeedbackViewController.ResponsesHead + FeedbackViewController.StateFilter + FeedbackViewController.ResponsesTail,
            new { State = "Delhi" }, tx);
        var forms = new[] { FeedbackSteps.Assessment, FeedbackSteps.Certificate };
        await conn.QueryAsync<string>(FeedbackViewController.StatesSql + FeedbackViewController.StatesTail, new { Steps = forms }, tx);
        await conn.QueryAsync<string>(FeedbackViewController.StatesSql + FeedbackViewController.StatesScopeFilter + FeedbackViewController.StatesTail,
            new { Steps = forms, ScopeStates = new[] { 9, 7 } }, tx);
        Assert.Contains("Silver", await conn.QueryAsync<string>(FeedbackViewController.LevelsSql, new { Steps = forms }, tx));
        Assert.Contains(await conn.QueryAsync<FeedbackViewController.EntityRow>(FeedbackViewController.EntitiesSql,
            new { Kinds = FeedbackViewAccess.SubjectKindsOf("Certification").ToArray(), System = "Main" }, tx), e => e.UserId == "AGENCY1");
        // An organisation's team and the operation admins with their owners (the ratings' scope).
        await conn.QueryAsync<string>(FeedbackViewAccess.TeamSql, new { Owners = new[] { "AGENCY1" } }, tx);
        await conn.QueryAsync<Zed.Portal.Features.Ratings.RatingsViewScope.OperationAdminRow>(Zed.Portal.Features.Ratings.RatingsViewScope.OperationAdminsSql, transaction: tx);

        // Settings writes (constraints and types).
        await conn.ExecuteAsync(FeedbackAdminController.UpdateStepSql, new { Step = FeedbackSteps.Milestone, Enabled = true, Question = "Q", SendMail = (bool?)null, By = "ADMIN1" }, tx);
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

    [Fact]
    public async Task An_added_form_saves_maps_is_one_per_status_and_its_sweeps_read()
    {
        if (Cs is not { } cs) return;
        var catalog = new SqlConnectionStringBuilder(cs).InitialCatalog;
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        if (await conn.ExecuteScalarAsync<int?>("SELECT CASE WHEN COL_LENGTH(N'dbo.FeedbackSteps', N'TriggerStatus') IS NULL THEN 0 ELSE 1 END;") != 1) return;
        await using var tx = conn.BeginTransaction();

        var before = (await conn.QueryAsync<FeedbackStepRow>(FeedbackStore.StepsSql, transaction: tx)).ToList();
        Assert.All(before.Where(s => FeedbackSteps.IsStep(s.StepKey)), s => Assert.Equal(FeedbackModules.Of(s.StepKey), s.Module));
        object Form(string name, string? level) => new
        {
            Enabled = true, Question = "How was it?", SendMail = false, By = "ADMIN1", Name = name, Module = FeedbackModules.Certification, Level = level, Status = "15",
        };
        var key = (await conn.QueryAsync<string>(FeedbackAddedForms.InsertSql, Form("Site quality check", null), tx)).Single();
        Assert.True(FeedbackSteps.IsAdded(key));
        var silver = (await conn.QueryAsync<string>(FeedbackAddedForms.InsertSql, Form("Silver site quality check", "Silver"), tx)).Single();
        Assert.NotEqual(key, silver);
        await conn.ExecuteAsync(FeedbackForms.SaveSql, new
        {
            StepKey = key, UpdatedBy = "ADMIN1", Fields = System.Text.Json.JsonSerializer.Serialize(new object[] { new { k = "overall", l = "How was it?", t = "rating", o = (string?)null, r = true, e = true, s = 1 } }),
        }, tx);
        var added = (await conn.QueryAsync<FeedbackStepRow>(FeedbackStore.StepsSql, transaction: tx)).Single(s => s.StepKey == key);
        Assert.Equal(("Site quality check", "Certification", (string?)null, "15", true, false, false),
            (added.FormName, added.Module, added.Level, added.TriggerStatus, added.IsCustom, added.SendMail, added.IsDeleted));
        Assert.True(added.CreatedOn > DateTime.Now.AddMinutes(-5));
        Assert.Equal(before.Max(s => s.SortOrder) + 1, added.SortOrder);
        Assert.Single(await conn.QueryAsync<FeedbackFieldRow>(FeedbackForms.FieldsSql, transaction: tx), x => x.StepKey == key);
        await conn.ExecuteAsync(FeedbackAddedForms.UpdateSql, new { Step = key, Name = "Site QC", Module = "Certification", Level = (string?)null, Status = "14" }, tx);
        await conn.ExecuteAsync(FeedbackAdminController.UpdateStepSql, new { Step = key, Enabled = false, Question = "Q", SendMail = (bool?)true, By = "ADMIN1" }, tx);

        // The sweep's reads of an added form: each case module, each incentive status.
        foreach (var module in new[] { FeedbackModules.Certification, FeedbackModules.Handholding, FeedbackModules.Surveillance })
            await conn.QueryAsync<FeedbackSweep.CaseRow>(Prefixed(FeedbackSweep.AddedCasesSql(module), catalog),
                new { Status = 15, Since = new DateTime(2000, 1, 1), Level = (string?)"Silver", StepKey = key, System = "Main" }, tx);
        foreach (var status in FeedbackTriggers.IncentiveDates.Keys)
            await conn.QueryAsync<FeedbackSweep.IncentiveRow>(FeedbackSweep.AddedIncentivesSql(status), new { Since = new DateTime(2000, 1, 1), StepKey = key }, tx);
        // Its items are recorded as the standard forms' (the step key is free text in dbo.FeedbackDue).
        var zedId = await conn.ExecuteScalarAsync<string>("SELECT TOP (1) RTRIM(ZedId) FROM dbo.Msme WHERE CHARINDEX('_', ZedId) = 0 ORDER BY ZedId DESC;", transaction: tx) ?? "ZEDTEST000001";
        Assert.Single(await conn.QueryAsync<int>(Prefixed(FeedbackRecorder.InsertDueSql, catalog), new
        {
            ZedId = zedId, StepKey = key, SourceSystem = "Main", SourceId = -97, Level = "Silver", Milestone = (int?)null, SchemeCode = (string?)null, Topic = (string?)null, EventOn = DateTime.Now,
            StageStatus = (string?)"16", StageName = (string?)"Certified",
        }, tx));

        // Deleted: off for good, once; another form may then take its status.
        Assert.Equal(1, await conn.ExecuteAsync(FeedbackAddedForms.DeleteSql, new { Step = key, By = "ADMIN1" }, tx));
        Assert.Equal(0, await conn.ExecuteAsync(FeedbackAddedForms.DeleteSql, new { Step = key, By = "ADMIN1" }, tx));
        Assert.Equal(0, await conn.ExecuteAsync(FeedbackAddedForms.DeleteSql, new { Step = FeedbackSteps.Assessment, By = "ADMIN1" }, tx));
        var deleted = (await conn.QueryAsync<FeedbackStepRow>(FeedbackStore.StepsSql, transaction: tx)).Single(s => s.StepKey == key);
        Assert.True(deleted.IsDeleted && !deleted.Enabled);
        var again = (await conn.QueryAsync<string>(FeedbackAddedForms.InsertSql, new
        {
            Enabled = true, Question = "Q", SendMail = true, By = "ADMIN1", Name = "Site QC again", Module = "Certification", Level = (string?)null, Status = "14",
        }, tx)).Single();
        Assert.NotEqual(key, again);

        // The unique index: a second live form at the same module, status and level is refused (last: the error ends the transaction).
        var taken = await Assert.ThrowsAsync<SqlException>(() => conn.QueryAsync<string>(FeedbackAddedForms.InsertSql, Form("Again", "Silver"), tx));
        Assert.True(taken.Number is 2601 or 2627);
    }

    /// <summary>The data statement of a migration (its UPDATE line; the guards and the run-once marker are for the deploy).</summary>
    private static string MigrationText(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "database", "migrations"))) dir = dir.Parent;
        var sql = File.ReadAllLines(Path.Combine(dir?.FullName ?? throw new InvalidOperationException("Repository root not found."), "database", "migrations", file));
        return Assert.Single(sql, l => l.StartsWith("UPDATE ", StringComparison.Ordinal));
    }
}
