using Zed.Core.Assessment;
using Zed.Portal.Features.Staff.Assessment;
using static Zed.Core.Assessment.CheckpointAnswers;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>The rules of Yes / Partial / No for each checkpoint (migration 0039), as every page applies them.</summary>
public sealed class CheckpointAnswersTests
{
    private static Checkpoint Point(long id, string code, string[]? actions = null, params Evidence[] evidences) =>
        new(id, 11, code, "Checkpoint " + code, actions ?? ["Write it", "Display it"], evidences, null, null, null, null, null);

    private static SaveRequest Answers(params AnswerRequest[] answers) => new([.. answers], null);

    // 2026-12-15 (the user: "I have captured all the evidences in Site Assessor app but not able to sync").
    [Fact]
    public void At_the_site_an_evidence_the_assessor_photographed_counts_for_yes()
    {
        var notUploaded = Point(1, "1", null, new Evidence(5, "Cleaning maintenance of machine", true, false, null));
        var refused = Point(2, "2", null, new Evidence(6, "Register", true, true, "No"));
        var yes = Answers(new AnswerRequest(1, "Yes", null, null), new AnswerRequest(2, "Yes", null, null));
        Assert.Contains("\"Cleaning maintenance of machine\" is not uploaded", Decide([notUploaded, refused], yes, Stage.Site).Problem);
        Assert.Contains("\"Register\" was not verified", Decide([notUploaded, refused], yes, Stage.Site, captured: new HashSet<long> { 5 }).Problem);
        Assert.Null(Decide([notUploaded, refused], yes, Stage.Site, captured: new HashSet<long> { 5, 6 }).Problem);
        // The desktop still waits for the unit's upload.
        Assert.Contains("is not uploaded", Decide([notUploaded], Answers(new AnswerRequest(1, "Yes", null, null)), Stage.Desktop, captured: new HashSet<long> { 5 }).Problem);
    }

    /// <summary>2026-12-30 (rule 56): each checkpoint waits for its own documents; one of no checkpoint where the page lists it.</summary>
    [Fact]
    public void A_checkpoint_waits_for_its_own_documents()
    {
        static OpenedDocuments.Row Doc(long id, string name) => new() { Id = id, EvidenceName = name };
        var one = Point(1, "1", null, new Evidence(5, "Policy", true, true, null), new Evidence(6, "Register", true, true, null));
        var two = Point(2, "2", null, new Evidence(7, "Chart", true, true, null));
        var none = Point(3, "3");
        Assert.Null(OpenedDocuments.Problem([], [one, two], [1, 2]));
        Assert.Equal("Please open every document before answering: Policy, Register.", OpenedDocuments.Problem([Doc(5, "Policy"), Doc(6, "Register"), Doc(7, "Chart")], [one, two], [1]));
        Assert.Null(OpenedDocuments.Problem([Doc(5, "Policy")], [one, two], [2]));
        // The same document sent under another row: by its name, as the page shows it.
        Assert.NotNull(OpenedDocuments.Problem([Doc(8, "policy ")], [one, two], [1]));
        // Of no checkpoint: the first one, or the one without documents of its own.
        Assert.NotNull(OpenedDocuments.Problem([Doc(9, "Other")], [one, two], [1]));
        Assert.Null(OpenedDocuments.Problem([Doc(9, "Other")], [one, two], [2]));
        Assert.Null(OpenedDocuments.Problem([Doc(9, "Other")], [one, two, none], [1]));
        Assert.NotNull(OpenedDocuments.Problem([Doc(9, "Other")], [one, two, none], [3]));
    }

    [Fact]
    public void Every_checkpoint_needs_an_answer_of_its_own()
    {
        var list = new[] { Point(1, "1"), Point(2, "2") };
        Assert.Contains("Checkpoint 2: please choose", Decide(list, Answers(new AnswerRequest(1, "Yes", null, null)), Stage.Desktop).Problem);
        Assert.Equal("Invalid request.", Decide(list, Answers(new AnswerRequest(1, "Yes", null, null), new AnswerRequest(3, "Yes", null, null)), Stage.Desktop).Problem);
        Assert.Equal("Invalid request.", Decide(list, Answers(new AnswerRequest(1, "Yes", null, null), new AnswerRequest(1, "No", null, null)), Stage.Desktop).Problem);
        Assert.Contains("please choose", Decide(list, Answers(new AnswerRequest(1, "Maybe", null, null), new AnswerRequest(2, "Yes", null, null)), Stage.Desktop).Problem);
        Assert.Equal("This requirement has no checkpoints.", Decide([], Answers(), Stage.Desktop).Problem);
    }

    [Fact]
    public void Yes_needs_every_mandatory_evidence_uploaded_and_not_refused()
    {
        var missing = Point(1, "1", null, new Evidence(5, "Policy", true, false, null), new Evidence(6, "Photo", false, false, null));
        Assert.Contains("\"Policy\" is not uploaded", Decide([missing], Answers(new AnswerRequest(1, "yes", null, null)), Stage.Desktop).Problem);

        var refused = Point(1, "1", null, new Evidence(5, "Policy", true, true, "No"));
        Assert.Contains("\"Policy\" was not verified", Decide([refused], Answers(new AnswerRequest(1, "Yes", null, null)), Stage.Site).Problem);

        // Optional evidence may be missing.
        var ok = Point(1, "1", null, new Evidence(5, "Policy", true, true, "Yes"), new Evidence(6, "Photo", false, false, null));
        var (decision, _) = Decide([ok], Answers(new AnswerRequest(1, "Yes", ["Write it"], null)), Stage.Desktop);
        Assert.Equal(Yes, decision!.Conformance);
        Assert.Null(decision.Remarks);
        Assert.Empty(decision.Answers[0].Answer.Actions);
    }

    // 2026-12-07 (the product owner: "apply this for only desktop"): a mandatory evidence the Admin does not ask in the ZED MSME app.
    [Fact]
    public void A_mandatory_evidence_not_asked_from_the_unit_does_not_stop_the_desktop_yes_only()
    {
        var notAsked = new Evidence(5, "Policy", true, false, null) { NotAsked = true };
        var point = Point(1, "1", null, notAsked, new Evidence(6, "Register", true, true, null));
        var (decision, problem) = Decide([point], Answers(new AnswerRequest(1, "Yes", null, null)), Stage.Desktop);
        Assert.Null(problem);
        Assert.Equal(Yes, decision!.Conformance);
        // The onsite assessor still needs it.
        Assert.Contains("\"Policy\" is not uploaded", Decide([point], Answers(new AnswerRequest(1, "Yes", null, null)), Stage.Site).Problem);
        // An asked mandatory evidence still stops the desktop Yes.
        var asked = Point(1, "1", null, notAsked, new Evidence(6, "Register", true, false, null));
        Assert.Contains("\"Register\" is not uploaded", Decide([asked], Answers(new AnswerRequest(1, "Yes", null, null)), Stage.Desktop).Problem);
    }

    [Fact]
    public void The_loader_marks_the_evidences_not_asked_in_the_app()
    {
        Assert.Contains("X.Sc AS SectionCode, X.Rc AS RequirementCode", EvidenceSql("dbo"));
    }

    /// <summary>
    /// 2026-12-19 (migration 0253, the user: "Whatever I am adding in between will not be applicable for the application paid"): the
    /// actions needed and the evidences' checkpoints are the unit's copies of its payment; the questionnaire's only without one.
    /// </summary>
    [Fact]
    public void The_loader_reads_the_copies_made_at_payment()
    {
        Assert.Contains("COALESCE(p.PaidActionsNeeded, m.ActionsNeeded) AS ActionsNeeded", CheckpointSql("dbo"));
        Assert.Contains("FROM dbo.MsmeOptions c", CheckpointSql("ZED_CONSULTANT.dbo"));
        foreach (var sql in new[] { EvidenceSql("dbo"), UntiedEvidenceSql("dbo"), SiteEvidenceChecks.Sql("dbo") })
        {
            Assert.Contains("COALESCE(X.PaidOptionCode, m.OptionCode)", sql);
            Assert.Contains("X.PaidOptionCode IS NULL AND e.SectionType", sql);
            Assert.DoesNotContain("CROSS APPLY", sql);
        }
        Assert.Contains("COALESCE(p.PaidActionsNeeded, m.ActionsNeeded) AS ActionsNeeded",
            Zed.Portal.Features.Msme.MsmeNcHelp.CheckpointsSql("ZED_SURVEILLANCE.dbo"));
        Assert.Contains("FROM ZED_SURVEILLANCE.dbo.MsmeOptions c", Zed.Portal.Features.Msme.MsmeNcHelp.CheckpointsSql("ZED_SURVEILLANCE.dbo"));
    }

    [Fact]
    public void Handholding_needs_a_photo_for_a_yes_with_mandatory_evidence()
    {
        var point = Point(1, "1", null, new Evidence(5, "Policy", true, false, null));
        Assert.Contains("add a photo", Decide([point], Answers(new AnswerRequest(1, "Yes", null, null)), Stage.Baseline).Problem);
        Assert.Null(Decide([point], Answers(new AnswerRequest(1, "Yes", null, null)), Stage.Baseline, hasPhoto: true).Problem);
    }

    [Fact]
    public void No_or_partial_needs_the_actions_and_makes_the_requirement_not_conforming()
    {
        var list = new[] { Point(1, "1"), Point(2, "2", []) };
        Assert.Contains("Checkpoint 1: please tick the actions needed.", Decide(list, Answers(new AnswerRequest(1, "Partial", null, null), new AnswerRequest(2, "Yes", null, null)), Stage.Desktop).Problem);
        Assert.Contains("choose the actions from the list", Decide(list, Answers(new AnswerRequest(1, "No", ["Something else"], null), new AnswerRequest(2, "Yes", null, null)), Stage.Desktop).Problem);
        Assert.Contains("Checkpoint 2: please write what is needed.", Decide(list, Answers(new AnswerRequest(1, "Yes", null, null), new AnswerRequest(2, "No", null, null)), Stage.Desktop).Problem);

        var (decision, problem) = Decide(list, Answers(new AnswerRequest(1, "partial", ["display it"], null), new AnswerRequest(2, "No", null, "Set yearly targets")), Stage.Desktop);
        Assert.Null(problem);
        Assert.Equal(No, decision!.Conformance);
        Assert.Equal([Partial, No], decision.Answers.Select(a => a.Answer.Value));
        // The Admin's wording is kept.
        Assert.Equal(["Display it"], decision.Answers[0].Answer.Actions);
        // No remarks given: the answers are written for the unit.
        Assert.Equal("1. Partial: Display it. 2. No: Set yearly targets.", decision.Remarks);
        Assert.Equal("Own words", Decide(list, new([new AnswerRequest(1, "No", ["Write it"], null), new AnswerRequest(2, "No", null, "x")], " Own words "), Stage.Desktop).Decision!.Remarks);
    }

    [Fact]
    public void Progress_reviews_record_the_answer_and_the_actionable_items_completed()
    {
        // 2026-12-15 (approved design): the actionable items are the baseline's actions; those sent are the ones completed.
        var point = Point(1, "1") with { Baseline = new Answer(No, ["Write it", "Display it"], null) };
        var (decision, problem) = Decide([point], Answers(new AnswerRequest(1, "Partial", ["write it"], null)), Stage.Review1);
        Assert.Null(problem);
        Assert.Equal(["Write it"], decision!.Answers[0].Answer.Actions);
        Assert.Contains("please mark the actionable items", Decide([point], Answers(new AnswerRequest(1, "No", ["Something else"], null)), Stage.Review1).Problem);
        Assert.Contains("Yes needs every actionable item completed", Decide([point], Answers(new AnswerRequest(1, "Yes", ["Write it"], null)), Stage.Review1).Problem);
        Assert.Null(Decide([point], Answers(new AnswerRequest(1, "Yes", ["Write it", "Display it"], null)), Stage.Review1).Problem);
        // No item planned: an answer alone.
        Assert.Null(Decide([Point(2, "2")], Answers(new AnswerRequest(2, "No", null, null)), Stage.Review1).Problem);
        Assert.Contains("HhReview1 = @Answer0, HhReview1Done = @Actions0", UpdateSql(Stage.Review1, 0));
        Assert.Contains("HhReview2 = @Answer1, HhReview2Done = @Actions1", UpdateSql(Stage.Review2, 1));
        Assert.Contains("HhAnswer = @Answer2, HhActions = @Actions2", UpdateSql(Stage.Baseline, 2));
        Assert.Contains("SaAnswer", UpdateSql(Stage.Site, 0));
    }

    [Fact]
    public void Long_or_odd_remarks_are_refused()
    {
        Assert.Contains("up to 1000", Decide([Point(1, "1", [])], Answers(new AnswerRequest(1, "No", null, new string('x', 1001))), Stage.Desktop).Problem);
        Assert.Contains("invalid characters", Decide([Point(1, "1", [])], Answers(new AnswerRequest(1, "No", null, "a\u0001b")), Stage.Desktop).Problem);
    }

    [Fact]
    public void The_questionnaire_is_read_from_main_for_handholding()
    {
        Assert.Contains("FROM ZEDCS_V2_LIVE.dbo.Options o", CheckpointSql("ZEDCS_V2_LIVE.dbo"));
        Assert.Contains("FROM dbo.Options o", CheckpointSql("dbo"));
        // 2026-11-08: the questionnaire's checkpoint only within the unit's requirement (surveillance copies main's ids).
        Assert.Contains("o.SectionType = X.SectionType AND LTRIM(RTRIM(o.SectionCode)) = X.Sc AND LTRIM(RTRIM(o.RequirementCode)) = X.Rc", CheckpointSql("dbo"));
        Assert.Contains("e.SectionType = X.SectionType AND LTRIM(RTRIM(e.SectionCode)) = X.Sc", EvidenceSql("dbo"));
        Assert.Contains("ZEDCS_V2_LIVE.dbo.Evidences", EvidenceSql("ZEDCS_V2_LIVE.dbo"));
    }

    // 2026-12-02: checkpoint by checkpoint (the web), the same rules and the same conformance as the whole-requirement save.
    [Fact]
    public void One_checkpoint_is_checked_alone_and_the_last_one_decides_the_requirement()
    {
        var stored = Point(2, "2") with { Desktop = new Answer(Yes, [], null) };
        var list = new[] { Point(1, "1"), stored, Point(3, "3") };
        var (decision, one, problem) = DecideOne(list, new AnswerRequest(1, "Yes", null, null), Stage.Desktop, null);
        Assert.Null(problem);
        Assert.Null(decision);
        Assert.Equal((1L, Yes), (one!.Value.Checkpoint.Id, one.Value.Answer.Value));
        Assert.Contains("please tick the actions needed", DecideOne(list, new AnswerRequest(1, "No", null, null), Stage.Desktop, null).Problem);
        Assert.Equal("Invalid request.", DecideOne(list, new AnswerRequest(9, "Yes", null, null), Stage.Desktop, null).Problem);

        var two = new[] { Point(1, "1") with { Desktop = new Answer(Yes, [], null) }, stored };
        var all = DecideOne(two, new AnswerRequest(2, "Yes", null, null), Stage.Desktop, "Seen on file");
        Assert.Equal((Yes, "Seen on file"), (all.Decision!.Conformance, all.Decision.Remarks));
        var partial = DecideOne(two, new AnswerRequest(2, "Partial", ["Write it"], null), Stage.Desktop, null);
        // Not conforming, and no summary in place of the assessor's own remarks.
        Assert.Equal((No, (string?)null), (partial.Decision!.Conformance, partial.Decision.Remarks));
        // The whole-requirement save (apps, dialog) still writes the summary.
        Assert.NotNull(Decide(two, Answers(new AnswerRequest(1, "Yes", null, null), new AnswerRequest(2, "Partial", ["Write it"], null)), Stage.Desktop).Decision!.Remarks);
    }

    // 2026-12-07 (ZEDM000037 Bronze): checkpoint 1 was answered Partial with an action the Admin has since removed from its list.
    [Fact]
    public void A_stored_answer_with_actions_no_longer_listed_does_not_refuse_the_next_checkpoint()
    {
        var old = Point(1, "1", ["UDYAM", "GST"]) with { Desktop = new Answer(Partial, ["Roles are defined"], null) };
        var (decision, one, problem) = DecideOne([old, Point(2, "2", ["UDYAM", "GST"])], new AnswerRequest(2, "Partial", ["GST"], null), Stage.Desktop, null);
        Assert.Null(problem);
        // Checkpoint 2 is saved; the requirement waits until checkpoint 1 is ticked again from the current list.
        Assert.Null(decision);
        Assert.Equal(2L, one!.Value.Checkpoint.Id);

        // A stored answer that keeps one current action still counts (the retired one dropped).
        var mixed = old with { Desktop = new Answer(Partial, ["Roles are defined", "udyam"], null) };
        var full = DecideOne([mixed, Point(2, "2", ["UDYAM", "GST"])], new AnswerRequest(2, "Yes", null, null), Stage.Desktop, null);
        Assert.Null(full.Problem);
        Assert.Equal(No, full.Decision!.Conformance);
        Assert.Equal(["UDYAM"], full.Decision.Answers[0].Answer.Actions);
    }

    [Fact]
    public void Requirement_remarks_are_points_one_per_line()
    {
        Assert.Equal(("A\nB", (string?)null), RequirementRemarks.Normalise("• A\r\n\n - B "));
        Assert.Equal("Please enter at least one remark.", RequirementRemarks.Normalise("  \n•").Problem);
        Assert.Contains("up to 500 characters", RequirementRemarks.Normalise(new string('x', 501)).Problem);
        Assert.NotNull(RequirementRemarks.Normalise("Cost \u20b9 500").Problem);   // 2026-12-25: a varchar column, saved as "?"
        Assert.Equal(["One paragraph, old style."], RequirementRemarks.Points("One paragraph, old style."));
        Assert.Null(RequirementRemarks.MissingMessage([]));
        Assert.Equal("Assessor remarks are needed for requirement 2.1. Please add them before the final submit.", RequirementRemarks.MissingMessage(["2.1"]));
    }

    // 2026-12-04 (approved BDS redesign of the consultant app): the baseline's gap identified (remark) stands in for ticked actions.
    [Fact]
    public void Baseline_takes_the_gap_identified_instead_of_ticked_actions()
    {
        var list = new[] { Point(1, "1") };
        Assert.Contains("please tick the actions needed", Decide(list, Answers(new AnswerRequest(1, "No", null, null)), Stage.Baseline).Problem);
        var (decision, problem) = Decide(list, Answers(new AnswerRequest(1, "Partial", null, "No written policy")), Stage.Baseline);
        Assert.Null(problem);
        Assert.Equal((No, "No written policy"), (decision!.Conformance, decision.Answers[0].Answer.Remarks));
        Assert.Empty(decision.Answers[0].Answer.Actions);
        // The assessors still tick the actions.
        Assert.Contains("please tick the actions needed", Decide(list, Answers(new AnswerRequest(1, "No", null, "x")), Stage.Desktop).Problem);
        Assert.Contains("please tick the actions needed", Decide(list, Answers(new AnswerRequest(1, "No", null, "x")), Stage.Site).Problem);
    }

    // 2026-12-21 (the user: "When actionable item is click as completed ... The conformance automatically will be yes. In case of any
    // pending, it should not be yes."): every actionable item completed makes the checkpoint Yes; Partial / No are refused then.
    [Fact]
    public void Progress_reviews_refuse_partial_or_no_when_every_actionable_item_is_completed()
    {
        var point = Point(1, "1") with { Baseline = new Answer(No, ["Write it", "Display it"], null) };
        foreach (var stage in new[] { Stage.Review1, Stage.Review2 })
            foreach (var answer in new[] { "Partial", "No" })
                Assert.Equal("Checkpoint 1: every actionable item is completed, so the answer is Yes.",
                    Decide([point], Answers(new AnswerRequest(1, answer, ["display it", "Write it"], null)), stage).Problem);
        // All completed and Yes: saved (conforms); one pending: Partial / No saved, Yes refused as before.
        var yes = Decide([point], Answers(new AnswerRequest(1, "Yes", ["Write it", "Display it"], null)), Stage.Review1);
        Assert.Equal(Yes, yes.Decision!.Conformance);
        Assert.Null(Decide([point], Answers(new AnswerRequest(1, "Partial", ["Write it"], null)), Stage.Review1).Problem);
        Assert.Null(Decide([point], Answers(new AnswerRequest(1, "No", null, null)), Stage.Review2).Problem);
        Assert.Contains("Yes needs every actionable item completed", Decide([point], Answers(new AnswerRequest(1, "Yes", ["Write it"], null)), Stage.Review1).Problem);
        // No item planned: any answer, as before.
        Assert.Null(Decide([Point(2, "2")], Answers(new AnswerRequest(2, "Partial", null, null)), Stage.Review1).Problem);
        // The baseline is not touched: Partial with every action ticked is still a gap there.
        Assert.Null(Decide([Point(3, "3", ["Write it"])], Answers(new AnswerRequest(3, "Partial", ["Write it"], null)), Stage.Baseline).Problem);
        // Stored review answers read again carry no items, so the rule never refuses them (the other checkpoint decides).
        var stored = new[] { point with { Review1 = Partial }, Point(4, "4") with { Baseline = new Answer(No, ["Train"], null) } };
        var one = DecideOne(stored, new AnswerRequest(4, "Yes", ["Train"], null), Stage.Review1, null);
        Assert.Null(one.Problem);
        Assert.Equal(No, one.Decision!.Conformance);
    }

    // 2026-12-04 (the user): a checkpoint confirmed Yes at the baseline (or at review 1) is not asked at the later progress reviews.
    [Fact]
    public void A_checkpoint_confirmed_yes_is_not_asked_at_the_later_reviews()
    {
        var baselineYes = Point(1, "1") with { Baseline = new Answer(Yes, [], null) };
        var baselineNo = Point(2, "2") with { Baseline = new Answer(No, ["Write it"], null) };
        var review1Yes = Point(3, "3") with { Baseline = new Answer(Partial, [], "gap"), Review1 = Yes };
        Assert.True(Carried(baselineYes, Stage.Review1));
        Assert.False(Carried(baselineNo, Stage.Review1));
        Assert.False(Carried(review1Yes, Stage.Review1));
        Assert.True(Carried(baselineYes, Stage.Review2));
        Assert.True(Carried(review1Yes, Stage.Review2));
        Assert.False(Carried(baselineYes, Stage.Baseline));
        Assert.False(Carried(baselineYes, Stage.Desktop));

        // Review 1: only checkpoints 2 and 3 are asked; an answer sent for checkpoint 1 is ignored; the carried one counts as Yes.
        var list = new[] { baselineYes, baselineNo, review1Yes };
        Assert.Contains("Checkpoint 3: please choose", Decide(list, Answers(new AnswerRequest(2, "Yes", ["Write it"], null)), Stage.Review1).Problem);
        var (decision, problem) = Decide(list, Answers(new AnswerRequest(1, "No", null, null), new AnswerRequest(2, "Yes", ["Write it"], null), new AnswerRequest(3, "Yes", null, null)), Stage.Review1);
        Assert.Null(problem);
        Assert.Equal([2L, 3L], decision!.Answers.Select(a => a.Checkpoint.Id));
        Assert.Equal(Yes, decision.Conformance);
        Assert.Equal(No, Decide(list, Answers(new AnswerRequest(2, "Partial", null, null), new AnswerRequest(3, "Yes", null, null)), Stage.Review1).Decision!.Conformance);

        // Review 2: checkpoint 3 (Yes at review 1) is done too; only checkpoint 2 is asked.
        var two = Decide(list, Answers(new AnswerRequest(2, "Yes", ["Write it"], null)), Stage.Review2);
        Assert.Equal([2L], two.Decision!.Answers.Select(a => a.Checkpoint.Id));
        Assert.Equal(Yes, two.Decision.Conformance);
        // Every checkpoint carried: nothing to write, the requirement conforms.
        var none = Decide([baselineYes], Answers(), Stage.Review1);
        Assert.Equal((0, Yes), (none.Decision!.Answers.Count, none.Decision.Conformance));

        // The web's checkpoint-by-checkpoint save refuses a carried checkpoint and decides without it.
        Assert.Contains("confirmed Yes at an earlier stage", DecideOne(list, new AnswerRequest(1, "No", null, null), Stage.Review1, null).Problem);
        var stored = new[] { baselineYes, baselineNo with { Review1 = No } };
        var one = DecideOne(stored, new AnswerRequest(2, "Yes", ["Write it"], null), Stage.Review1, null);
        Assert.Equal(Yes, one.Decision!.Conformance);
    }
    // 2026-12-16 (ZEDM000041 Bronze: requirement 2.2 Pending with its only NC checkpoint answered Yes): in a site NC round, the
    // checkpoints the round did not raise are not asked and count as Yes; answering the raised ones decides the requirement.
    [Fact]
    public void In_a_site_nc_round_the_checkpoints_not_raised_are_settled()
    {
        var settled1 = Point(1, "1") with { Settled = true };
        var raised = Point(2, "2");
        var settled3 = Point(3, "3") with { Settled = true };
        var list = new[] { settled1, raised, settled3 };
        Assert.True(Carried(settled1, Stage.Site));
        Assert.Contains("confirmed Yes at an earlier stage", DecideOne(list, new AnswerRequest(1, "No", null, null), Stage.Site, null).Problem);
        var one = DecideOne(list, new AnswerRequest(2, "Yes", null, null), Stage.Site, null);
        Assert.Equal(Yes, one.Decision!.Conformance);
        Assert.Equal([2L], one.Decision.Answers.Select(a => a.Checkpoint.Id));
        Assert.Equal(No, DecideOne(list, new AnswerRequest(2, "Partial", ["Write it"], null), Stage.Site, null).Decision!.Conformance);

        // Answered before the fix (the requirement left Pending): the stored answers decide it at the final submit.
        Assert.Null(DecideStored(list, Stage.Site, null));
        var answered = new[] { settled1, raised with { Site = new Answer(Yes, [], "Seen") }, settled3 };
        var stored = DecideStored(answered, Stage.Site, "Fixed");
        Assert.Equal((Yes, "Fixed"), (stored!.Conformance, stored.Remarks));
        // Without the settled mark every checkpoint is still needed.
        Assert.Null(DecideStored([Point(1, "1"), raised with { Site = new Answer(Yes, [], null) }], Stage.Site, null));
    }

    [Fact]
    public void The_reviews_take_what_the_consultant_app_sends_the_answer_its_points_and_a_photo_for_a_listed_evidence()
    {
        // 2026-12-04: the app's progress review flow sends each open checkpoint's answer with its points (remarks) and no actions;
        // a review stores the answer only and needs no actions or remarks, but a Yes still needs the photo of a mandatory evidence.
        var gap = Point(2, "2") with { Baseline = new Answer(No, ["Write it"], null) };
        var listed = Point(3, "3", null, new Evidence(7, "Register", true, false, null)) with { Baseline = new Answer(Partial, [], "gap") };
        var points = "• Two staff not trained\n• Register incomplete";
        var sent = Answers(new AnswerRequest(2, "Partial", [], points), new AnswerRequest(3, "Yes", [], "• Register seen"));
        Assert.Contains("mandatory evidence", Decide([gap, listed], sent, Stage.Review1).Problem);
        var (decision, problem) = Decide([gap, listed], sent, Stage.Review1, hasPhoto: true);
        Assert.Null(problem);
        Assert.Equal([2L, 3L], decision!.Answers.Select(a => a.Checkpoint.Id));
        Assert.Empty(decision.Answers[0].Answer.Actions);
        Assert.Equal(No, decision.Conformance);
        // No remarks at all is fine at a review too (the app asks them; the server keeps the answer).
        Assert.Null(Decide([gap], Answers(new AnswerRequest(2, "No", null, null)), Stage.Review2).Problem);
    }

    // 2026-12-30 (rules 51 and 52): a Yes whose document lost its proof (an exemption withdrawn) or was marked not valid holds the final submit.
    [Fact]
    public void The_final_submit_names_the_documents_still_to_check()
    {
        SourceValidation.Row Row(long id, string name, bool exempted = false, string? verdict = null, bool mandatory = true) =>
            new() { Id = id, RequirementRowId = 11, EvidenceName = name, Mandatory = mandatory, Exempted = exempted, IsVerified = verdict };
        var tied = Point(1, "1", null, new Evidence(5, "Fire NOC", true, false, null)) with { Desktop = new Answer(Yes, [], null) };
        Assert.Null(SourceValidation.SubmitProblem([tied], []));
        Assert.Null(SourceValidation.SubmitProblem([tied], [Row(5, "Fire NOC", exempted: true)]));
        Assert.Null(SourceValidation.SubmitProblem([tied], [Row(5, "Fire NOC", mandatory: false)]));   // optional and not sent
        Assert.Contains("Fire NOC", SourceValidation.SubmitProblem([tied], [Row(5, "Fire NOC")]));
        Assert.Contains("Fire NOC", SourceValidation.SubmitProblem([tied], [Row(5, "Fire NOC", exempted: true, verdict: "No")]));
        Assert.Null(SourceValidation.SubmitProblem([tied with { Desktop = new Answer(No, [], "x") }], [Row(5, "Fire NOC")]));
        // A document of no checkpoint belongs to the requirement's first one, as the page lists it.
        Assert.Contains("Licence", SourceValidation.SubmitProblem([tied], [Row(5, "Fire NOC", exempted: true), Row(6, "Licence")]));
    }

    // Rule 51: found valid at its source by the desktop, the document is not missing at the site either.
    [Fact]
    public void A_document_not_sent_but_checked_at_its_source_does_not_stop_the_site_yes()
    {
        var point = Point(1, "1", null, new Evidence(5, "Fire NOC", true, false, "Yes"));
        Assert.Null(Decide([point], Answers(new AnswerRequest(1, "Yes", null, null)), Stage.Site).Problem);
    }
}
