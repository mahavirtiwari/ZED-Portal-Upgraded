using Zed.Core.Assessment;

namespace Zed.Portal.Features.Consultancy.Milestones;

/// <summary>
/// 2026-12-04 (the user: "Please also keep check in web login. All sections are completed fully before the submission and all
/// data should be there."): what a consultant's web final submit of a milestone still needs, checked on the server after
/// SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT (which keeps its own checks: technology intervention, action plan and baseline bullets,
/// estimated time, rationale, the co-consultants' web submit). The sections are the ZED Consultant app's
/// (mobile/apps/consultant/src/milestone.ts milestoneSections, models.ts allowCloseMeetingCapturing):
/// <list type="bullet">
/// <item>lead: attendance, site photos (exterior and interior), opening meeting, site tour (milestones 1 and 3, every section's
/// minimum), Training on ZED (1), Basic Information (1 and 3), the Baseline Diagnostic Study, Handholding Action Plan and Technology
/// Intervention of its own parameters (1), Training on Handholding Implementation Plan (1 and 2), Progress Review of its own
/// parameters (2 and 3), Owner Video Byte (3), the closing meeting and every co-consultant's web final submit (the user,
/// 2026-12-04: named, AllotedCoAssessors.WebFinalSubmitStatus);</item>
/// <item>co-consultant: attendance, its own parameters' baseline / action plan / technology intervention (1) or progress review
/// (2, 3), and its Final Submission in the app (allowCloseMeetingCapturing asks nothing else of userType 2).</item>
/// </list>
/// Every statement is constant; the unit, milestone and user are parameters. Each item names what is missing; all are listed.
/// </summary>
public static class MilestoneCompleteness
{
    /// <summary>One row of counts for the unit's milestone and the user.</summary>
    public const string FactsSql =
        "SELECT " +
        "(SELECT COUNT(*) FROM dbo.ConsultantDailyAttendance WHERE ZedId = @ZedId AND Certification = @Certification AND FinancialAssistanceId IS NULL " +
        "AND MileStoneNo = @Milestone AND ConsultantId = @UserId AND AttendanceType = 'LOGIN') AS PunchIns, " +
        "(SELECT COUNT(*) FROM dbo.ConsultantDailyAttendance WHERE ZedId = @ZedId AND Certification = @Certification AND FinancialAssistanceId IS NULL " +
        "AND MileStoneNo = @Milestone AND ConsultantId = @UserId AND AttendanceType = 'LOGOUT') AS PunchOuts, " +
        "(SELECT COUNT(*) FROM dbo.SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @Milestone " +
        "AND (Name = 'Site Exterior Photo' OR PhotoType = 'SiteExteriorPhotos')) AS SiteExterior, " +
        "(SELECT COUNT(*) FROM dbo.SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @Milestone " +
        "AND Name = 'Site Interior Photo') AS SiteInterior, " +
        "(SELECT COUNT(*) FROM dbo.Meetings WHERE ZedId = @ZedId AND CertificationType = @Certification AND NcCount = @Milestone " +
        "AND MeetingType = 'Open Meeting') AS OpenMeetings, " +
        "(SELECT COUNT(*) FROM dbo.Meetings WHERE ZedId = @ZedId AND CertificationType = @Certification AND NcCount = @Milestone " +
        "AND MeetingType = 'Close Meeting') AS CloseMeetings, " +
        "(SELECT COUNT(*) FROM dbo.Meetings WHERE ZedId = @ZedId AND CertificationType = @Certification AND NcCount = @Milestone " +
        "AND MeetingType = 'Final Submit' AND AssessorId = @UserId) AS AppFinalSubmits, " +
        "(SELECT COUNT(*) FROM dbo.TrainingInfo WHERE ZedId = @ZedId AND CertificationType = @Certification AND NcCount = 1 " +
        "AND TrainingType = 'ZedTraining') AS ZedTrainings, " +
        "(SELECT COUNT(*) FROM dbo.TrainingInfo WHERE ZedId = @ZedId AND CertificationType = @Certification AND NcCount = @Milestone " +
        "AND TrainingType = 'HouseholdingTraining' AND AssessorId = @UserId) AS HandholdingTrainings, " +
        "(SELECT COUNT(*) FROM dbo.ConsultancyBasicInformation WHERE ZedId = @ZedId AND CertificationType = @Certification " +
        "AND NcCount = @Milestone) AS BasicInformation, " +
        "(SELECT COUNT(*) FROM dbo.SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @Milestone " +
        "AND PhotoType = 'OwnerVideo') AS OwnerVideos, " +
        "(SELECT COUNT(*) FROM dbo.SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @Milestone " +
        "AND PhotoType = 'OwnerPhoto') AS OwnerPhotos;";

    /// <summary>The columns of <see cref="FactsSql"/> (COUNT(*): int).</summary>
    public sealed class Facts
    {
        public int PunchIns { get; init; }
        public int PunchOuts { get; init; }
        public int SiteExterior { get; init; }
        public int SiteInterior { get; init; }
        public int OpenMeetings { get; init; }
        public int CloseMeetings { get; init; }
        public int AppFinalSubmits { get; init; }
        public int ZedTrainings { get; init; }
        public int HandholdingTrainings { get; init; }
        public int BasicInformation { get; init; }
        public int OwnerVideos { get; init; }
        public int OwnerPhotos { get; init; }
    }

    /// <summary>
    /// The plan rows (MsmeRequirements NcCount 1, where the app and the page keep every milestone's answers) of the parameters
    /// allotted to the user at the milestone (MsmeSections.AssessorId, equality), exempted parameters left out.
    /// </summary>
    public const string RequirementsSql =
        "SELECT CAST(R.Id AS bigint) AS Id, LTRIM(RTRIM(R.SectionCode)) AS SectionCode, LTRIM(RTRIM(R.RequirementCode)) AS RequirementCode, " +
        "R.SaConformance, R.EstimatedTimeInDays, R.Intervention, R.IsProposedActivityCompleted, R.IsProposedActivityCompleted2 " +
        "FROM dbo.MsmeRequirements R WHERE R.ZedId = @ZedId AND R.SectionType = @Certification AND R.NcCount = 1 " +
        "AND EXISTS (SELECT 1 FROM dbo.MsmeSections S WHERE S.ZedId = R.ZedId AND S.SectionType = R.SectionType AND S.NcCount = @Milestone " +
        "AND LTRIM(RTRIM(S.SectionCode)) = LTRIM(RTRIM(R.SectionCode)) AND S.AssessorId = @UserId " +
        "AND ISNULL(LTRIM(RTRIM(S.IsAssessmentExcempted)), '') <> 'Yes') " +
        "ORDER BY TRY_CAST(R.SectionCode AS int), TRY_CAST(R.RequirementCode AS int), R.Id;";

    /// <summary>The columns of <see cref="RequirementsSql"/> (bigint and varchar).</summary>
    public sealed class RequirementRow
    {
        public long Id { get; init; }
        public string? SectionCode { get; init; }
        public string? RequirementCode { get; init; }
        public string? SaConformance { get; init; }
        public string? EstimatedTimeInDays { get; init; }
        public string? Intervention { get; init; }
        public string? IsProposedActivityCompleted { get; init; }
        public string? IsProposedActivityCompleted2 { get; init; }
    }

    /// <summary>The milestone-1 bullets of the unit with text, per requirement (MsmeRequirements.Id as text) and list.</summary>
    public const string BulletsSql =
        "SELECT LTRIM(RTRIM(RequirementId)) AS RequirementId, ReqType, COUNT(*) AS Total FROM dbo.MsmeRequirementBullets " +
        "WHERE ZedId = @ZedId AND CertificationType = @Certification AND NcCount = 1 AND NULLIF(LTRIM(RTRIM(BulletPoints)), '') IS NOT NULL " +
        "GROUP BY LTRIM(RTRIM(RequirementId)), ReqType;";

    public sealed class BulletRow
    {
        public string? RequirementId { get; init; }
        public string? ReqType { get; init; }
        public int Total { get; init; }
    }

    /// <summary>The site tour photos of the milestone (SaPhotos, PhotoType SiteTour, NcCount = the milestone: milestone 1's never count at 3).</summary>
    public const string TourPhotosSql =
        "SELECT PhotoId, Name FROM dbo.SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND PhotoType = 'SiteTour' AND NcCount = @Milestone;";

    /// <summary>A missing item: <c>Kind</c> matches the procedure's message it repeats (so that one is not shown twice).</summary>
    public sealed record Item(string Kind, string Text);

    public sealed record Input(
        int Milestone,
        bool Lead,
        Facts Facts,
        IReadOnlyList<RequirementRow> Requirements,
        IReadOnlyList<BulletRow> Bullets,
        IReadOnlyList<CheckpointAnswers.Checkpoint> Checkpoints,
        IReadOnlyList<SiteTourSection> TourSections,
        IReadOnlyDictionary<string, int> TourCounts,
        IReadOnlyList<string> PendingCoConsultants,
        Func<RequirementRow, string> Number);

    public static class Kinds
    {
        public const string Intervention = "Intervention";
        public const string ActionPlan = "ActionPlan";
        public const string BaselineGaps = "BaselineGaps";
        public const string EstimatedTime = "EstimatedTime";
        public const string Rationale = "Rationale";
        public const string CoConsultants = "CoConsultants";
    }

    /// <summary>The item kind a refusal of SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT repeats, else null.</summary>
    public static string? KindOf(string? procedureMessage)
    {
        var m = procedureMessage ?? "";
        bool Has(string s) => m.Contains(s, StringComparison.OrdinalIgnoreCase);
        return Has("Technology Intervention items") ? Kinds.Intervention
            : Has("Handholding Action Plan items") ? Kinds.ActionPlan
            : Has("Baseline Diagnostic items") ? Kinds.BaselineGaps
            : Has("estimated time") ? Kinds.EstimatedTime
            : Has("rationale for technology intervention") ? Kinds.Rationale
            : Has("Co-Assessors") ? Kinds.CoConsultants
            : null;
    }

    public static bool IsSiteTourMilestone(int milestone) => milestone is 1 or 3;

    /// <summary>A requirement answered Partial or No at the baseline (its conformance): the action plan is needed for it.</summary>
    public static bool IsGap(RequirementRow r) => CheckpointAnswers.Normalise(r.SaConformance) is CheckpointAnswers.Partial or CheckpointAnswers.No;

    /// <summary>Everything still missing, in the app's order of the sections.</summary>
    public static IReadOnlyList<Item> Missing(Input x)
    {
        var m = x.Milestone;
        var f = x.Facts;
        var items = new List<Item>();
        void Add(string kind, string text) => items.Add(new Item(kind, text));

        if (f.PunchIns == 0 || f.PunchOuts == 0)
            Add("Attendance", f.PunchIns == 0
                ? $"Attendance: no punch-in of milestone {m} in the ZED Consultant app."
                : $"Attendance: no punch-out of milestone {m} in the ZED Consultant app.");
        if (x.Lead)
        {
            var photos = new List<string>();
            if (f.SiteExterior == 0) photos.Add("site exterior photo");
            if (f.SiteInterior == 0) photos.Add("site interior photo");
            if (photos.Count > 0) Add("SitePhotos", $"Site Photos: {string.Join(" and ", photos)} of milestone {m}.");
            if (f.OpenMeetings == 0) Add("OpenMeeting", $"Opening Meeting of milestone {m}.");
            if (IsSiteTourMilestone(m))
            {
                var shortOf = SiteTourSections.Missing(x.TourSections, x.TourCounts);
                if (shortOf.Count > 0)
                    Add("SiteTour", "Site Tour: " + string.Join(", ", shortOf.Select(s =>
                        $"\"{s.Title}\" ({x.TourCounts.GetValueOrDefault(s.Id)} of {s.Min} photo{(s.Min == 1 ? "" : "s")})")) + ".");
            }
            if (m == 1 && f.ZedTrainings == 0) Add("ZedTraining", "Training on ZED.");
            if (m is 1 or 3 && f.BasicInformation == 0) Add("BasicInfo", $"Basic Information of milestone {m}.");
        }

        var byRow = x.Checkpoints.GroupBy(c => c.RequirementId).ToDictionary(g => g.Key, g => g.ToList());
        List<CheckpointAnswers.Checkpoint> CheckpointsOf(RequirementRow r) => byRow.GetValueOrDefault(r.Id) ?? [];
        string List(IEnumerable<RequirementRow> rows) => string.Join(", ", rows.Select(x.Number));
        bool Blank(string? s) => string.IsNullOrWhiteSpace(s);
        bool HasBullet(RequirementRow r, string type) => x.Bullets.Any(b =>
            b.Total > 0 && string.Equals(b.ReqType?.Trim(), type, StringComparison.OrdinalIgnoreCase) && b.RequirementId?.Trim() == r.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));

        if (m == 1)
        {
            var unanswered = x.Requirements.Where(r => CheckpointsOf(r) is { Count: > 0 } cps ? cps.Any(c => c.Baseline is null) : Blank(r.SaConformance)).ToList();
            if (unanswered.Count > 0) Add("Baseline", $"Baseline Diagnostic Study: answer requirement {List(unanswered)}.");
            // 2026-12-17 (the user): the plan, its estimated days and the technology intervention with its rationale address the
            // gaps, so they are needed for the requirements answered Partial or No only; a Yes requirement needs none of them.
            var open = x.Requirements.Where(IsGap).ToList();
            var gaps = open.Where(r => !HasBullet(r, "BaselineDiagnostic")).ToList();
            if (gaps.Count > 0) Add(Kinds.BaselineGaps, $"Baseline Diagnostic Study: gaps identified for requirement {List(gaps)}.");
            var plan = open.Where(r => !HasBullet(r, HandholdingCheckpoints.HandholdingActionPlan)).ToList();
            if (plan.Count > 0) Add(Kinds.ActionPlan, $"Handholding Action Plan: planned activities for requirement {List(plan)}.");
            var days = open.Where(r => Blank(r.EstimatedTimeInDays)).ToList();
            if (days.Count > 0) Add(Kinds.EstimatedTime, $"Handholding Action Plan: estimated time (in days) for requirement {List(days)}.");
            var tech = open.Where(r => !HasBullet(r, "TechnologyIntervention")).ToList();
            if (tech.Count > 0) Add(Kinds.Intervention, $"Technology Intervention: suggested technology intervention for requirement {List(tech)}.");
            var why = open.Where(r => Blank(r.Intervention)).ToList();
            if (why.Count > 0) Add(Kinds.Rationale, $"Technology Intervention: rationale for requirement {List(why)}.");
        }
        if (x.Lead && m is 1 or 2 && f.HandholdingTrainings == 0) Add("HandholdingTraining", $"Training on Handholding Implementation Plan of milestone {m}.");
        if (HandholdingCheckpoints.StageOf(m) is { } stage && stage != CheckpointAnswers.Stage.Baseline)
        {
            var review = stage == CheckpointAnswers.Stage.Review1 ? 1 : 2;
            // 2026-12-14 (the user): a progress review answers each requirement's "Is proposed activity completed" only, not its
            // checkpoints; a requirement confirmed before (HandholdingCheckpoints.RequirementCarried) is not asked, so it is done.
            var unanswered = x.Requirements.Where(r =>
                !HandholdingCheckpoints.RequirementCarried(CheckpointsOf(r), stage, r.IsProposedActivityCompleted)
                && Blank(review == 1 ? r.IsProposedActivityCompleted : r.IsProposedActivityCompleted2)).ToList();
            if (unanswered.Count > 0) Add("ProgressReview", $"Progress Review {review}: answer requirement {List(unanswered)}.");
        }
        if (x.Lead)
        {
            if (m == MilestoneOwnerVideo.Milestone && (f.OwnerVideos == 0 || f.OwnerPhotos == 0))
                Add("OwnerVideo", "Owner Video Byte: the owner's video and photograph.");
            if (f.CloseMeetings == 0) Add("CloseMeeting", $"Closing Meeting of milestone {m}.");
            if (x.PendingCoConsultants.Count > 0)
                Add(Kinds.CoConsultants, $"Web final submit of the co-consultant{(x.PendingCoConsultants.Count == 1 ? "" : "s")}: {string.Join(", ", x.PendingCoConsultants)}.");
        }
        else if (f.AppFinalSubmits == 0) Add("AppFinalSubmit", $"Final Submission of milestone {m} in the ZED Consultant app.");
        return items;
    }

    /// <summary>The refusal shown on the page: one line per missing item.</summary>
    public static string Message(IReadOnlyList<string> lines) =>
        "Final submit is not possible yet. Please complete:\n" + string.Join("\n", lines.Select(l => "• " + l));
}
