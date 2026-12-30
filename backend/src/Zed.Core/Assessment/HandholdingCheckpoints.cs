using System.Globalization;
using Dapper;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// The handholding consultants' checkpoint answers (migration 0039), shared by the milestone page (Zed.Portal) and the
/// consultant app (Zed.Main.MobileApi, 2026-11-16): the baseline in milestone 1, whose Partial / No actions are added to the
/// requirement's Handholding Action Plan (once; they stay editable and deletable there), and the progress reviews in
/// milestones 2 and 3. A Yes on a checkpoint with mandatory evidence needs a photo on the requirement (handholding keeps its
/// photos per requirement). The requirement is the milestone-1 row (the plan row) of ZED_CONSULTANT.dbo.MsmeRequirements.
/// </summary>
public static class HandholdingCheckpoints
{
    /// <summary>
    /// Handholding reads the Consultancy questionnaire (migration 0113, 2026-11-23: ZED_CONSULTANT's own Sections,
    /// Requirements, ...; the milestone payment copies them). By name, so it works from any portal's connection.
    /// </summary>
    public const string Master = "ZED_CONSULTANT.dbo";

    /// <summary>Milestone 1 answers the baseline, milestones 2 and 3 the progress reviews.</summary>
    public static CheckpointAnswers.Stage? StageOf(int milestone) => milestone switch
    {
        1 => CheckpointAnswers.Stage.Baseline,
        2 => CheckpointAnswers.Stage.Review1,
        3 => CheckpointAnswers.Stage.Review2,
        _ => null,
    };

    /// <summary>
    /// Whether the milestone page answers the checkpoints: the baseline (milestone 1) only. 2026-12-15 (the user, approved design):
    /// at the progress reviews (milestones 2 and 3) the ZED Consultant app answers each checkpoint again, "Is proposed activity
    /// completed", with its actionable items Completed / Pending (<see cref="CheckpointAnswers.Check"/>, migration 0181); the
    /// page shows those answers.
    /// </summary>
    public static bool AnswersCheckpoints(CheckpointAnswers.Stage stage) => stage == CheckpointAnswers.Stage.Baseline;

    /// <summary>The page's refusal of a checkpoint answer at a progress review (<see cref="AnswersCheckpoints"/>).</summary>
    public const string ReviewAnswersRequirement =
        "At the progress reviews (milestones 2 and 3) the checkpoints are answered in the ZED Consultant app.";

    /// <summary>2026-12-15 (migration 0181): the actionable items completed at each progress review, by MsmeOptions.Id.</summary>
    public const string ReviewDoneSql =
        "SELECT CAST(Id AS bigint) AS Id, HhReview1Done, HhReview2Done FROM dbo.MsmeOptions WHERE ZedId = @ZedId AND SectionType = @Certification " +
        "AND (HhReview1Done IS NOT NULL OR HhReview2Done IS NOT NULL);";

    public sealed class ReviewDoneRow
    {
        public long Id { get; init; }
        public string? HhReview1Done { get; init; }
        public string? HhReview2Done { get; init; }
    }

    /// <summary>The completed items per checkpoint id and review (empty before migration 0181).</summary>
    public static async Task<IReadOnlyDictionary<long, (IReadOnlyList<string> Review1, IReadOnlyList<string> Review2)>> LoadReviewDoneAsync(
        ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        try
        {
            var rows = await db.QuerySqlAsync<ReviewDoneRow>(ReviewDoneSql, new { ZedId = Ansi(zedId), Certification = Ansi(level) }, ct);
            return rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => ((IReadOnlyList<string>)Lines(g.First().HhReview1Done), (IReadOnlyList<string>)Lines(g.First().HhReview2Done)));
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Progress review items of {ZedId} {Level} not read (is migration 0181 applied?)", zedId, level);
            return new Dictionary<long, (IReadOnlyList<string>, IReadOnlyList<string>)>();
        }
    }

    private static List<string> Lines(string? stored) =>
        (stored ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>
    /// 2026-12-14: a requirement not asked at a progress review (it stays done): at review 1, one whose every checkpoint was answered
    /// Yes at the baseline; at review 2, also one whose proposed activity was completed (Yes) at review 1, and one whose every
    /// checkpoint was confirmed Yes at the baseline or, per checkpoint before 2026-12-14, at review 1 (<see cref="CheckpointAnswers.Carried"/>).
    /// </summary>
    /// <param name="checkpoints">The requirement's checkpoints (none: only the review 1 answer counts).</param>
    /// <param name="review1Proposed">The plan row's IsProposedActivityCompleted (review 1's answer).</param>
    public static bool RequirementCarried(IReadOnlyCollection<CheckpointAnswers.Checkpoint> checkpoints, CheckpointAnswers.Stage stage, string? review1Proposed)
    {
        if (stage is not (CheckpointAnswers.Stage.Review1 or CheckpointAnswers.Stage.Review2)) return false;
        if (checkpoints.Count > 0 && checkpoints.All(c => CheckpointAnswers.Carried(c, stage))) return true;
        return stage == CheckpointAnswers.Stage.Review2 && CheckpointAnswers.Normalise(review1Proposed) == CheckpointAnswers.Yes;
    }

    /// <summary>
    /// 2026-12-14: a progress review's answer of a requirement, as the ZED Consultant app checks it (models.ts isProgressReviewValid):
    /// Yes, Partial or No. 2026-12-15 (the user: "In case of yes, consultant have to capture the same. In case of no or partial, it
    /// will be optional."): only a Yes needs an evidence photo of the requirement. Null when it may be saved.
    /// </summary>
    public static string? ProposedActivityProblem(string? requirementCode, string? answer, bool hasPhoto)
    {
        var name = $"Requirement {requirementCode?.Trim()}";
        if (CheckpointAnswers.Normalise(answer) is not { } value) return $"{name}: please answer whether the proposed activity is completed (Yes, Partial or No).";
        return value == CheckpointAnswers.Yes && !hasPhoto ? $"{name}: Yes needs at least one evidence photo." : null;
    }

    /// <summary>The requirement's photos: the app stores them under the row's own Id (2026-12-26: the master's id never matched, so none counted).</summary>
    public const string PhotoCountSql =
        "SELECT COUNT(*) AS Total FROM SaRequirementPhotos p WHERE p.ZedId = @ZedId AND p.Certification = @Certification AND p.RequirementId = @Id";

    /// <summary>
    /// 2026-12-26: the baseline's conformance of a requirement answered on the milestone page follows its checkpoints (all Yes = Yes,
    /// all No = No, else Partial), as the app sends it: a Yes lowered on the page left it Yes, so neither the action plan nor the
    /// technology intervention was asked for (mandatory for Partial and No since 2026-12-17) and the reports disagreed.
    /// </summary>
    public const string ConformanceSql =
        "UPDATE dbo.MsmeRequirements SET SaConformance = @Conformance WHERE Id = @Id AND ZedId = @ZedId AND SectionType = @Certification " +
        "AND ISNULL(SaConformance, '') <> @Conformance;";

    /// <summary>Yes when every checkpoint is Yes, No when every one is No, else Partial.</summary>
    public static string ConformanceOf(IEnumerable<string?> answers)
    {
        var given = answers.Select(CheckpointAnswers.Normalise).Distinct().ToList();
        return given is [{ } one] ? one : CheckpointAnswers.Partial;
    }

    public const string ActionPlanSql =
        "SELECT BulletPoints FROM MsmeRequirementBullets WHERE ZedId = @ZedId AND CertificationType = @Certification " +
        "AND RequirementId = @RequirementId AND ReqType = 'HandholdingActionPlan'";

    public const string HandholdingActionPlan = "HandholdingActionPlan";

    public sealed class CountRow { public int Total { get; init; } }

    public sealed class BulletRow { public string? BulletPoints { get; init; } }

    /// <param name="Problem">Why nothing was saved (the user's message), or null.</param>
    /// <param name="Added">Actions added to the action plan.</param>
    public sealed record Result(string? Problem, int Added);

    /// <summary>Checks and saves one requirement's answers; null result problem = saved.</summary>
    /// <param name="requirementId">The plan row (milestone 1's MsmeRequirements.Id).</param>
    /// <param name="photoInRequest">The consultant app sends a photo of the requirement with the same submit.</param>
    /// <param name="fromWeb">2026-12-04: the milestone page's save: an answer may not raise to Yes what the consultant app answered
    /// Partial / No (<see cref="HandholdingAppAnswers"/>). Without it the save is the app's, whose answers are kept as that reference.</param>
    /// <param name="enforceAppFloor">With <paramref name="fromWeb"/>: false for the CO's review, which is not limited by the app's answers.</param>
    /// <param name="sent">2026-12-30 (rule 63): the photos the app sends with the answers, by name; none = those stored count.</param>
    /// <param name="photoRowId">The milestone's own row the photos are stored under, when it is not the plan row.</param>
    public static async Task<Result> SaveAsync(ISqlExecutor db, string zedId, string level, int milestone, long requirementId,
        CheckpointAnswers.SaveRequest req, string userId, ILogger log, CancellationToken ct, bool photoInRequest = false, bool fromWeb = false, bool enforceAppFloor = true,
        IReadOnlyList<HandholdingPhotos.Photo>? sent = null, long? photoRowId = null)
    {
        if (StageOf(milestone) is not { } stage) return new("The checkpoints are answered in milestones 1 to 3.", 0);
        if (fromWeb && !AnswersCheckpoints(stage)) return new(ReviewAnswersRequirement, 0);
        // 2026-12-30 (rules 59 and 63): a Yes needs a photo of each mandatory evidence, or one when none is listed, for a handholding begun since.
        var checkpoints = await YesEvidenceRule.MarkHandholdingAsync(db, zedId, level, await CheckpointAnswers.LoadAsync(db, zedId, level, requirementId, Master, log, ct), log, ct);
        var args = new { Id = requirementId, ZedId = Ansi(zedId), Certification = Ansi(level) };
        // The app sends the requirement's photos with the same submit (they are stored after the answers are checked).
        bool hasPhoto;
        if (checkpoints.Any(c => c.YesNeeds is not null))
        {
            var fromApp = sent is { Count: > 0 };
            var photos = fromApp ? sent! : await HandholdingPhotos.StoredAsync(db, zedId, level, photoRowId ?? requirementId, stage, ct);
            // Stored photos do not say their checkpoint.
            if (!fromApp) req = req with { Answers = req.Answers?.Select(a => a with { PhotoIds = null }).ToList() };
            checkpoints = HandholdingPhotos.Mark(checkpoints, photos, id => req.Answers?.FirstOrDefault(a => a.Id == id)?.PhotoIds);
            hasPhoto = photos.Count > 0;
        }
        else hasPhoto = photoInRequest || (await db.QuerySqlAsync<CountRow>(PhotoCountSql, args, ct)).FirstOrDefault()?.Total > 0;
        var (decision, problem) = CheckpointAnswers.Decide(checkpoints, req, stage, hasPhoto);
        if (decision is null) return new(problem, 0);
        if (fromWeb && enforceAppFloor && HandholdingAppAnswers.Problem(await HandholdingAppAnswers.LoadAsync(db, zedId, level, stage, log, ct), decision.Answers) is { } lower)
            return new(lower, 0);
        // 2026-12-04: the milestone page sends the versions it shows (the app does not: no guards); a checkpoint changed in
        // another window since refuses the save (EditConflictException, nothing written).
        var guards = await CheckpointAnswers.GuardsAsync(db, zedId, AnswerVersions.Kind.Handholding, requirementId,
            decision.Answers.Select(a => a.Checkpoint), req.Answers ?? [], req.Version, withRequirement: false, ct);
        // 2026-12-26: the answers, the conformance and the ticked actions together, or none of them.
        var added = await db.InTransactionAsync(tx => SaveDecisionAsync(tx, decision, guards), ct);
        if (!fromWeb) await HandholdingAppAnswers.SaveAsync(db, zedId, level, stage, decision, log, ct);
        return new(null, added);

        async Task<int> SaveDecisionAsync(ISqlExecutor db, CheckpointAnswers.Decision decision, IReadOnlyList<AnswerVersions.Guard> guards)
        {
            await CheckpointAnswers.SaveAsync(db, zedId, level, stage, decision, userId, ct, guards: guards);
            if (stage != CheckpointAnswers.Stage.Baseline) return 0;
            if (fromWeb)
                await db.ExecuteSqlAsync(ConformanceSql, new { args.Id, args.ZedId, args.Certification, Conformance = Ansi(ConformanceOf(decision.Answers.Select(a => a.Answer.Value)), 10) }, ct);

            var added = 0;
            var id = requirementId.ToString(CultureInfo.InvariantCulture);
            var existing = (await db.QuerySqlAsync<BulletRow>(ActionPlanSql, new { args.ZedId, args.Certification, RequirementId = Ansi(id, 500) }, ct))
                .Select(b => b.BulletPoints?.Trim() ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var action in decision.Answers.SelectMany(a => a.Answer.Actions).Where(a => existing.Add(a.Trim())))
            {
                await db.ExecuteProcAsync("SP_CONSULTANCY_INSERT_BULLETS", new
                {
                    ZedId = Ansi(zedId),
                    Certification = Ansi(level),
                    RequirementId = Ansi(id),
                    ReqType = Ansi(HandholdingActionPlan, 200),
                    BulletPoints = Ansi(action.Trim(), 2000),
                    UserId = Ansi(userId),
                }, ct);
                added++;
            }
            return added;
        }
    }

    public static string Message(int added) =>
        added > 0 ? $"Saved. {added} action{(added == 1 ? "" : "s")} added to the Handholding Action Plan." : "Saved.";

    private static DbString Ansi(string? value, int length = 50) => new() { Value = value, IsAnsi = true, Length = length };
}
