using Zed.Core.Feedback;
using Zed.Core.Http;

namespace Zed.Portal.Features.Ratings;

/// <summary>
/// 2026-12-03 (the product owner approved the Ratings module, migration 0130): who is rated, from which portal, the measures that
/// apply to each entity type and the three sources of the monthly score. Entities are keyed by (type, system, Users.UserId; an
/// operation admin by its V4SubUsers.UserId).
/// </summary>
public static class RatingCatalog
{
    public const string AssessmentAgency = "AssessmentAgency";
    public const string Assessor = "Assessor";
    public const string ConsultantOrganisation = "ConsultantOrganisation";
    public const string Consultant = "Consultant";
    public const string IncentiveAgency = "IncentiveAgency";
    public const string VerificationOfficer = "VerificationOfficer";
    public const string OperationAdmin = "OperationAdmin";

    /// <summary>The entity types in the pages' order.</summary>
    public static readonly IReadOnlyList<string> Types =
        [AssessmentAgency, ConsultantOrganisation, IncentiveAgency, OperationAdmin, Assessor, Consultant, VerificationOfficer];

    public static bool IsType(string? type) => type is not null && Types.Contains(type);

    public const string Main = "Main", Consultancy = "Consultancy", Surveillance = "Surveillance";

    public static bool IsSystem(string? system) => system is Main or Consultancy or Surveillance;

    public static string SystemOf(PortalSystem system) => system switch
    {
        PortalSystem.Consultancy => Consultancy,
        PortalSystem.Surveillance => Surveillance,
        _ => Main,
    };

    // ------------------------------------------------------------------ measures

    public const string Tat = "tat";
    public const string Nc = "nc";
    public const string Rejection = "rejection";
    public const string SentBack = "sentback";
    public const string Quality = "quality";

    // 2026-12-15 (the user approved the nine rating changes): the measures added to the first five.
    /// <summary>Assessors: NC replies of the unit reviewed within the Admin's days (replaces "NCs raised" for the score).</summary>
    public const string NcReview = "ncreview";
    /// <summary>Assessors: NC rounds the Master Admin withdrew (NC step back) against the NC rounds raised.</summary>
    public const string NcOverturned = "ncoverturned";
    /// <summary>Assessment agencies: units not accepted or rejected within the acceptance window, against the allotments.</summary>
    public const string Acceptance = "acceptance";
    /// <summary>Assessors and consultants: punches flagged by the face check (mismatch, no face, not a live photo) and punch-ins without a punch-out.</summary>
    public const string Punch = "punch";
    /// <summary>Operation admins: the cases that waited for them past the TAT, and how many days on average.</summary>
    public const string Waiting = "waiting";

    /// <remarks>2026-12-09 (the user: feedback is on the processes, "not a ticketing system"): the "complaints" measure is gone with the
    /// complaint tickets; its 0130 rows in dbo.RatingMeasures stay unused and a stored month's complaints sub-score is dropped when re-weighted.</remarks>
    /// <remarks>2026-12-15: "nc" stays readable for the months stored with it, but no type uses it any more.</remarks>
    public static readonly IReadOnlyList<string> Measures = [Tat, Nc, Rejection, SentBack, Quality, NcReview, NcOverturned, Acceptance, Punch, Waiting];

    /// <summary>The measures that apply to a type (the rows migrations 0130 and 0178 seed in dbo.RatingMeasures).</summary>
    public static IReadOnlyList<string> MeasuresOf(string type) => type switch
    {
        AssessmentAgency => [Tat, Acceptance, Rejection, SentBack, Quality],
        Assessor => [Tat, NcReview, NcOverturned, SentBack, Quality, Punch],
        ConsultantOrganisation => [Tat, Acceptance, Rejection, Quality],   // acceptance: 2026-12-15, the CO window (0179)
        Consultant => [Tat, SentBack, Quality, Punch],
        IncentiveAgency => [Tat, Rejection],
        VerificationOfficer => [Tat, SentBack],
        OperationAdmin => [Tat, Waiting],
        _ => [],
    };

    /// <summary>2026-12-15: the cases (or applications) a month must have before its score counts (Admin → Ratings; 0 = always).</summary>
    public const int DefaultMinimumCases = 3;

    public const int MaxMinimumCases = 50;

    /// <summary>2026-12-15: the days an assessor has to review a unit's NC reply (V4Settings; Admin → Ratings).</summary>
    public const string NcReviewDaysKey = "Ratings.NcReviewDays";

    public const int DefaultNcReviewDays = 7;

    // ------------------------------------------------------------------ sources

    public const string Feedback = "feedback";
    public const string Performance = "performance";
    public const string Supervisor = "supervisor";

    /// <summary>The Feedback module's subject kind (dbo.FeedbackSubjects) of a rated entity; null when none is recorded for it.</summary>
    public static string? FeedbackKind(string type, string system) => (type, system) switch
    {
        (AssessmentAgency, Main) => FeedbackSubjectKinds.AssessmentAgency,
        (AssessmentAgency, Surveillance) => FeedbackSubjectKinds.SurveillanceAgency,
        (Assessor, Main) => FeedbackSubjectKinds.Assessor,
        (Assessor, Surveillance) => FeedbackSubjectKinds.SurveillanceAssessor,
        (ConsultantOrganisation, _) => FeedbackSubjectKinds.ConsultantOrganisation,
        (Consultant, _) => FeedbackSubjectKinds.Consultant,
        (IncentiveAgency, _) => FeedbackSubjectKinds.IncentiveAgency,
        (VerificationOfficer, _) => FeedbackSubjectKinds.VerificationOfficer,
        _ => null,
    };

    /// <summary>The rated entity a Feedback subject is about (the reverse of <see cref="FeedbackKind"/>).</summary>
    public static string? TypeOfFeedbackKind(string kind) => kind switch
    {
        FeedbackSubjectKinds.AssessmentAgency or FeedbackSubjectKinds.SurveillanceAgency => AssessmentAgency,
        FeedbackSubjectKinds.Assessor or FeedbackSubjectKinds.SurveillanceAssessor => Assessor,
        FeedbackSubjectKinds.ConsultantOrganisation => ConsultantOrganisation,
        FeedbackSubjectKinds.Consultant => Consultant,
        FeedbackSubjectKinds.IncentiveAgency => IncentiveAgency,
        FeedbackSubjectKinds.VerificationOfficer => VerificationOfficer,
        _ => null,
    };

    /// <summary>The types the Admin rates (the others are rated by their agency or organisation).</summary>
    public static bool AdminRates(string type) => type is AssessmentAgency or ConsultantOrganisation or IncentiveAgency or OperationAdmin;

    // ------------------------------------------------------------------ allotment

    public const string AllotAssessment = "assessment";
    public const string AllotSurveillance = "surveillance";
    public const string AllotHandholding = "handholding";
    public const string AllotIncentive = "incentive";

    public static readonly IReadOnlyList<string> AllotKinds = [AllotAssessment, AllotSurveillance, AllotHandholding, AllotIncentive];

    /// <summary>The V4Settings key of an allotment kind's choice ('off', 'skip:x.xx' or 'weighted').</summary>
    public static string AllotKey(string kind) => "Ratings.Allot." + kind;
}
