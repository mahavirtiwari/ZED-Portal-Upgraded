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
    /// 2026-12-14 (the user: "In milestone 2 and 3, there are two types of confirmers. Keep only each proposed activity completed
    /// section. The above yes partial no is not required."): only the baseline (milestone 1) answers the checkpoints. The progress
    /// reviews (milestones 2 and 3) answer each requirement once, "Is proposed activity completed" (Yes conforms); the checkpoints
    /// are shown for reference. Review answers given per checkpoint before (MsmeOptions.HhReview1 / HhReview2) are still shown.
    /// </summary>
    public static bool AnswersCheckpoints(CheckpointAnswers.Stage stage) => stage == CheckpointAnswers.Stage.Baseline;

    /// <summary>The refusal of a checkpoint answer at a progress review (<see cref="AnswersCheckpoints"/>).</summary>
    public const string ReviewAnswersRequirement =
        "At the progress reviews (milestones 2 and 3) the checkpoints are not answered: each requirement is answered by \"Is proposed activity completed\".";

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
    /// Yes, Partial or No; Yes and Partial need at least one evidence photo of the requirement. Null when it may be saved.
    /// </summary>
    public static string? ProposedActivityProblem(string? requirementCode, string? answer, bool hasPhoto)
    {
        var name = $"Requirement {requirementCode?.Trim()}";
        if (CheckpointAnswers.Normalise(answer) is not { } value) return $"{name}: please answer whether the proposed activity is completed (Yes, Partial or No).";
        return value != CheckpointAnswers.No && !hasPhoto ? $"{name}: Yes or Partial needs at least one evidence photo." : null;
    }

    public const string PhotoCountSql =
        "SELECT COUNT(*) AS Total FROM SaRequirementPhotos p WHERE p.ZedId = @ZedId AND p.Certification = @Certification " +
        "AND p.RequirementId = (SELECT TOP 1 r.RequirementId FROM MsmeRequirements r WHERE r.Id = @Id AND r.ZedId = @ZedId AND r.SectionType = @Certification)";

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
    public static async Task<Result> SaveAsync(ISqlExecutor db, string zedId, string level, int milestone, long requirementId,
        CheckpointAnswers.SaveRequest req, string userId, ILogger log, CancellationToken ct, bool photoInRequest = false, bool fromWeb = false, bool enforceAppFloor = true)
    {
        if (StageOf(milestone) is not { } stage) return new("The checkpoints are answered in milestones 1 to 3.", 0);
        if (!AnswersCheckpoints(stage)) return new(ReviewAnswersRequirement, 0);
        var checkpoints = await CheckpointAnswers.LoadAsync(db, zedId, level, requirementId, Master, log, ct);
        var args = new { Id = requirementId, ZedId = Ansi(zedId), Certification = Ansi(level) };
        // The app sends the requirement's photos with the same submit (they are stored after the answers are checked).
        var hasPhoto = photoInRequest || (await db.QuerySqlAsync<CountRow>(PhotoCountSql, args, ct)).FirstOrDefault()?.Total > 0;
        var (decision, problem) = CheckpointAnswers.Decide(checkpoints, req, stage, hasPhoto);
        if (decision is null) return new(problem, 0);
        if (fromWeb && enforceAppFloor && HandholdingAppAnswers.Problem(await HandholdingAppAnswers.LoadAsync(db, zedId, level, stage, log, ct), decision.Answers) is { } lower)
            return new(lower, 0);
        // 2026-12-04: the milestone page sends the versions it shows (the app does not: no guards); a checkpoint changed in
        // another window since refuses the save (EditConflictException, nothing written).
        var guards = await CheckpointAnswers.GuardsAsync(db, zedId, AnswerVersions.Kind.Handholding, requirementId,
            decision.Answers.Select(a => a.Checkpoint), req.Answers ?? [], req.Version, withRequirement: false, ct);
        await CheckpointAnswers.SaveAsync(db, zedId, level, stage, decision, userId, ct, guards: guards);
        if (!fromWeb) await HandholdingAppAnswers.SaveAsync(db, zedId, level, stage, decision, log, ct);

        var added = 0;
        if (stage == CheckpointAnswers.Stage.Baseline)
        {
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
        }
        return new(null, added);
    }

    public static string Message(int added) =>
        added > 0 ? $"Saved. {added} action{(added == 1 ? "" : "s")} added to the Handholding Action Plan." : "Saved.";

    private static DbString Ansi(string? value, int length = 50) => new() { Value = value, IsAnsi = true, Length = length };
}
