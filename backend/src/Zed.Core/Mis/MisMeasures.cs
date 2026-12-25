using System.Data.Common;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Mis;

/// <summary>The database a measure reads (the main portal reads the other two the way the TAT dashboard does).</summary>
public enum MisDatabase { Main, Consultancy, Surveillance }

/// <summary>One query of a measure on one database: rows of (MonthStart date, StateCode varchar(10), Value decimal(18,2)) for @From to @To.</summary>
/// <param name="UnitSql">2026-12-25 (own dashboards): the same count per unit, level and agency (<see cref="MisMeasures.UnitRow"/>), for a login
/// that sees a part of the units only.</param>
public sealed record MisMeasurePart(MisDatabase Database, string Sql, string UnitSql)
{
    public MisMeasurePart(MisDatabase database, MisQuery query) : this(database, query.Sql, query.UnitSql) { }
}

/// <summary>A measure's query: the month and state totals, and the same per unit.</summary>
public sealed record MisQuery(string Sql, string UnitSql);

/// <summary>
/// 2026-12-09 (MIS improvements, migration 0155): how a measure's months add up to a quarter or a year. Sum: a total (certificates,
/// fees). Ratio: Σ value ÷ Σ base × the measure's scale, e.g. the cases closed within TAT ÷ the cases closed × 100, or the days
/// to a certificate ÷ the certificates (an average). Latest: a level at the month's end (cases pending), the last month's value.
/// </summary>
public enum MisAggregation { Sum, Ratio, Latest }

/// <param name="Code">Stored in dbo.MisIndicators.Measure (migration 0129).</param>
/// <param name="Unit">"Count", "INR", "Percent", "Days" or "Rating".</param>
/// <param name="Counts">How it counts, for the Admin's measure list (which record, which status, which date).</param>
/// <param name="Parts">The queries; none for a measure the portal computes (<see cref="Computed"/>, e.g. the TAT dashboard's cases).</param>
/// <param name="Scale">A ratio's factor: 100 for a percentage, 1 for an average.</param>
public sealed record MisMeasure(string Code, string Name, string Unit, string Counts, IReadOnlyList<MisMeasurePart> Parts,
    MisAggregation Aggregate = MisAggregation.Sum, decimal Scale = 1)
{
    /// <summary>Counted by the portal in code (not frozen in snapshots: those months are always counted live).</summary>
    public bool Computed => Parts.Count == 0;
}

/// <summary>A measure's value of one month and one state (StateCode: the normalised LGD code; "" when the unit has no state).</summary>
/// <param name="Base">A ratio's denominator (the cases, certificates or answers the value is taken over); 0 for a total.</param>
public sealed record MisCount(DateTime MonthStart, string StateCode, decimal Value, decimal Base = 0);

/// <summary>
/// 2026-12-03 (approved MIS module): the system-counted indicators. Each measure counts existing records by month (its date
/// column) and by state (dbo.Msme.StateId of the unit, read from the same database as the record, as the TAT dashboard does;
/// a re-certification or rejection archive "ZEDID_R_…" / "ZEDID_D…" is the unit's base ZED ID). The Admin picks one when creating
/// a system indicator. Every query was run on the local migrated databases (RowMappingDbTests / MisDbTests).
/// </summary>
public static class MisMeasures
{
    public const string Count = "Count";
    public const string Inr = "INR";
    public const string Percent = "Percent";
    public const string Days = "Days";
    public const string Rating = "Rating";

    /// <summary>The units an indicator can have (dbo.MisIndicators.Unit, CK_MisIndicators_Unit since 0155).</summary>
    public static readonly IReadOnlyList<string> Units = [Count, Inr, Percent, Days, Rating];

    /// <summary>The unit's base ZED ID of a column (the part before the first "_").</summary>
    private static string Base(string column) =>
        $"CASE WHEN CHARINDEX('_', {column}) > 0 THEN LEFT({column}, CHARINDEX('_', {column}) - 1) ELSE {column} END";

    /// <summary>
    /// The month and state totals of an inner query of (BaseId, EventOn, Value[, Base]), between @From (inclusive) and @To
    /// (exclusive). The state is the unit's dbo.Msme.StateId on the same database. <paramref name="withBase"/>: the inner query
    /// also has a Base column (a ratio's denominator), added up the same way. <paramref name="withAgencies"/>: and an Agencies column
    /// (<see cref="UnitRow.Agencies"/>).
    /// </summary>
    internal static MisQuery Wrap(string inner, bool withBase = false, bool withAgencies = false) => new(Totals(inner, withBase), PerUnit(inner, withBase, withAgencies));

    private static string PerUnit(string inner, bool withBase, bool withAgencies) =>
        "SELECT U.*, CAST(M.StateId AS varchar(10)) AS StateCode FROM (" +
        "SELECT DATEFROMPARTS(YEAR(X.EventOn), MONTH(X.EventOn), 1) AS MonthStart, X.ZedId, X.BaseId, LTRIM(RTRIM(X.Level)) AS Level, " +
        (withAgencies ? "X.Agencies" : "CAST(NULL AS varchar(200))") + " AS Agencies, CAST(SUM(X.Value) AS decimal(18, 2)) AS Value" +
        (withBase ? ", CAST(SUM(X.Base) AS decimal(18, 2)) AS Base" : "") + " FROM (" + inner + ") X WHERE X.EventOn >= @From AND X.EventOn < @To " +
        "GROUP BY DATEFROMPARTS(YEAR(X.EventOn), MONTH(X.EventOn), 1), X.ZedId, X.BaseId, X.Level" + (withAgencies ? ", X.Agencies" : "") + ") U " +
        "LEFT JOIN (SELECT ZedId, MAX(StateId) AS StateId FROM dbo.Msme WITH (NOLOCK) GROUP BY ZedId) M ON M.ZedId = U.BaseId;";

    /// <summary>The unit's columns of an inner query: the record's own ZED ID, its base ID and the level.</summary>
    private static string Unit(string column, string level) => column + " AS ZedId, " + Base(column) + " AS BaseId, " + level + " AS Level";

    private static string Totals(string inner, bool withBase) =>
        "SELECT DATEFROMPARTS(YEAR(X.EventOn), MONTH(X.EventOn), 1) AS MonthStart, CAST(M.StateId AS varchar(10)) AS StateCode, " +
        "CAST(SUM(X.Value) AS decimal(18, 2)) AS Value" + (withBase ? ", CAST(SUM(X.Base) AS decimal(18, 2)) AS Base" : "") + " FROM (" + inner + ") X " +
        "LEFT JOIN (SELECT ZedId, MAX(StateId) AS StateId FROM dbo.Msme WITH (NOLOCK) GROUP BY ZedId) M ON M.ZedId = X.BaseId " +
        "WHERE X.EventOn >= @From AND X.EventOn < @To " +
        "GROUP BY DATEFROMPARTS(YEAR(X.EventOn), MONTH(X.EventOn), 1), M.StateId;";

    private const string One = "CAST(1 AS decimal(18, 2))";

    /// <summary>The three test units the staff dashboard leaves out (StaffDashboardController); never counted here.</summary>
    private const string NotTestUnit =
        "NOT EXISTS (SELECT 1 FROM dbo.MsmeBasicInformation B WITH (NOLOCK) WHERE B.ZedId = M0.ZedId " +
        "AND B.UdyogAadharNo IN ('UDYAM-GJ-01-0013310', 'UDYAM-MH-23-0006117', 'UDYAM-UP-29-0003915'))";

    private static MisQuery Registrations(bool pledged) => Wrap(
        "SELECT M0.ZedId AS ZedId, M0.ZedId AS BaseId, CAST(NULL AS varchar(50)) AS Level, " + NoAgencyYet + " AS Agencies, MIN(M0.CreatedDate) AS EventOn, " + One + " AS Value FROM dbo.Msme M0 WITH (NOLOCK) " +
        "WHERE M0.ZedId IS NOT NULL AND CHARINDEX('_', M0.ZedId) = 0 AND " + NotTestUnit +
        (pledged ? " AND NULLIF(LTRIM(RTRIM(M0.PledgeCertificateNo)), '') IS NOT NULL" : "") +
        " GROUP BY M0.ZedId", withAgencies: true);

    /// <summary>A unit without an application yet belongs to no agency ('': <see cref="UnitRow.Agencies"/>).</summary>
    private const string NoAgencyYet =
        "CASE WHEN EXISTS (SELECT 1 FROM dbo.MsmeCertifications A WITH (NOLOCK) WHERE A.ZedId = M0.ZedId) THEN NULL ELSE CAST('' AS varchar(200)) END";

    /// <summary>The agencies an incentive application names itself (desktop, onsite); the certification's agency has no part in it.</summary>
    private const string IncentiveAgencies =
        "CAST(CASE WHEN F.SchemeCode IS NULL THEN '' ELSE ISNULL(F.CertificationBodyUserId, '') + ',' + ISNULL(F.OnsiteAgencyId, '') END AS varchar(200)) AS Agencies, ";

    /// <summary>The record rule of a certificate issued (since 0084, DocumentStorage.IsCertifiedRecord), for the records of some levels.</summary>
    private static string Certified(string levels) =>
        $"LTRIM(RTRIM(C.Certification)) IN ({levels}) AND C.ZedId NOT LIKE '%[_]D%' AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND " +
        "(NULLIF(LTRIM(RTRIM(C.DaCertificateNo)), '') IS NOT NULL OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))))";

    /// <summary>A certificate issued: one per certification record of the level.</summary>
    private static MisQuery Certificates(string level) => Wrap(
        "SELECT " + Unit("C.ZedId", "C.Certification") + ", C.CertificationStatusDate AS EventOn, " + One + " AS Value FROM dbo.MsmeCertifications C WITH (NOLOCK) " +
        "WHERE " + Certified($"'{level}'"));

    /// <summary>
    /// 2026-12-09: the months @From to @To (exclusive) as rows of S.MonthStart, up to 100 months (a level measure counts each month's
    /// end, S.MonthStart + 1 month).
    /// </summary>
    private const string MonthSeries =
        "(SELECT DATEADD(month, D.n, @From) AS MonthStart FROM (SELECT A.n + 10 * B.n AS n FROM (VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8), (9)) A (n) " +
        "CROSS JOIN (VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8), (9)) B (n)) D WHERE DATEADD(month, D.n, @From) < @To) S";

    private const string Zero = "CAST(0 AS decimal(18, 2))";

    /// <summary>The days from the application (the record's CreatedDate) to the certificate, per certificate of every level
    /// (2026-12-18, Admin review F14: Bronze and the levels the Admin added too; it read Silver / Gold / ZED-X only).</summary>
    private static readonly MisQuery CertificateDays = Wrap(
        "SELECT " + Unit("C.ZedId", "C.Certification") + ", C.CertificationStatusDate AS EventOn, " +
        "CAST(CASE WHEN C.CertificationStatusDate > C.CreatedDate THEN DATEDIFF(day, C.CreatedDate, C.CertificationStatusDate) ELSE 0 END AS decimal(18, 2)) AS Value, " +
        One + " AS Base FROM dbo.MsmeCertifications C WITH (NOLOCK) WHERE C.CreatedDate IS NOT NULL AND " +
        Certified("SELECT S.SectionType FROM dbo.SectionTypes S WHERE S.IsCertificationLevel = 1"), withBase: true);

    /// <summary>Bronze certificates (value) over Bronze pledges (base), by their own dates.</summary>
    private static readonly MisQuery BronzeConversion = Wrap(
        "SELECT " + Unit("C.ZedId", "C.Certification") + ", C.CertificationStatusDate AS EventOn, " + One + " AS Value, " + Zero + " AS Base, CAST(NULL AS varchar(200)) AS Agencies " +
        "FROM dbo.MsmeCertifications C WITH (NOLOCK) WHERE " + Certified("'Bronze'") +
        " UNION ALL SELECT M0.ZedId, M0.ZedId, 'Bronze', MIN(M0.CreatedDate), " + Zero + ", " + One + ", " + NoAgencyYet + " FROM dbo.Msme M0 WITH (NOLOCK) " +
        "WHERE M0.ZedId IS NOT NULL AND CHARINDEX('_', M0.ZedId) = 0 AND " + NotTestUnit +
        " AND NULLIF(LTRIM(RTRIM(M0.PledgeCertificateNo)), '') IS NOT NULL GROUP BY M0.ZedId", withBase: true, withAgencies: true);

    /// <summary>
    /// Surveillance cases pending at each month's end (ZED_SURVEILLANCE): applied before it (CreatedDate, a status above 0) and not
    /// at a final status by then (Bronze done at 6, other levels at 16; rejected at 7, 17 or 99).
    /// </summary>
    private static readonly MisQuery SurveillancePending = Wrap(
        "SELECT " + Unit("C.ZedId", "C.Certification") + ", S.MonthStart AS EventOn, " + One + " AS Value FROM dbo.MsmeCertifications C WITH (NOLOCK) CROSS JOIN " + MonthSeries +
        " WHERE C.ZedId NOT LIKE '%[_]D%' AND C.CertificationStatus > 0 AND C.CreatedDate < DATEADD(month, 1, S.MonthStart) AND NOT (" +
        "C.CertificationStatusDate < DATEADD(month, 1, S.MonthStart) AND (C.CertificationStatus IN (7, 17, 99) " +
        "OR (LTRIM(RTRIM(C.Certification)) = 'Bronze' AND C.CertificationStatus = 6) OR (LTRIM(RTRIM(C.Certification)) <> 'Bronze' AND C.CertificationStatus = 16)))");

    /// <summary>The handholding milestones completed (ZED_CONSULTANT: each milestone counted by the expenditure sweep, ExpM1-3CountedOn).</summary>
    private static readonly MisQuery HandholdingMilestones = Wrap(string.Join(" UNION ALL ", Enumerable.Range(1, 3).Select(n =>
        "SELECT " + Unit("C.ZedId", "C.Certification") + $", C.ExpM{n}CountedOn AS EventOn, " + One + " AS Value " +
        $"FROM dbo.MsmeCertifications C WITH (NOLOCK) WHERE C.ExpM{n}CountedOn IS NOT NULL" +
        $" AND NOT EXISTS (SELECT 1 FROM dbo.Users U WITH (NOLOCK) WHERE U.UserId = C.ExpM{n}OrgId AND U.IsTestRecord = 1)")));

    private static string FeedbackSql =>
        "SELECT " + Unit("D.ZedId", "D.Level") + ", DATEADD(minute, 330, R.AnsweredOn) AS EventOn, CAST(R.Stars AS decimal(18, 2)) AS Value, " + One + " AS Base " +
        "FROM dbo.FeedbackResponses R WITH (NOLOCK) INNER JOIN dbo.FeedbackDue D WITH (NOLOCK) ON D.Id = R.DueId WHERE R.Stars IS NOT NULL";

    /// <summary>The units' feedback stars (dbo.FeedbackResponses with a rating, 0128 / 0152), by the answer date (stored in UTC, shown in IST).</summary>
    private static readonly MisQuery FeedbackRating = Wrap(FeedbackSql, withBase: true) with
    {
        // Per unit (a certification login's own part): the certification's forms only.
        UnitSql = Wrap(FeedbackSql + " AND D.SourceSystem = 'Main' AND D.SchemeCode IS NULL", withBase: true).UnitSql,
    };

    private const string HandholdingLevels = "(CASE WHEN C.Certification LIKE 'Silver[R][0-9]%' THEN 'Silver' WHEN C.Certification LIKE 'Gold[R][0-9]%' THEN 'Gold' WHEN C.Certification LIKE 'ZEDX[R][0-9]%' THEN 'ZEDX' ELSE LTRIM(RTRIM(C.Certification)) END) IN ('Silver', 'Gold', 'ZEDX') AND C.ZedId NOT LIKE '%[_]D%'";

    /// <summary>Scheme applications (dbo.FinancialAssistance with a SchemeCode, migration 0105) and the old Financial Assistance rows.</summary>
    private const string Incentive =
        "((F.SchemeCode IS NOT NULL AND ISNULL(F.SchemeStatus, 'Draft') <> 'Draft') OR (F.SchemeCode IS NULL AND F.CertificationType IN ('Bronze', 'Silver', 'Gold')))";

    private const string Sanctioned =
        "((F.SchemeCode IS NOT NULL AND (F.SchemeStatus IN ('Approved', 'Paid') OR F.VerificationStatus = 6)) " +
        "OR (F.SchemeCode IS NULL AND F.CertificationType IN ('Bronze', 'Silver', 'Gold') AND F.VerificationStatus IN (4, 6)))";

    private const string Paid = "(F.VerificationStatus = 6 AND (F.SchemeCode IS NOT NULL OR F.CertificationType IN ('Bronze', 'Silver', 'Gold')))";

    // Admin review (2026-12-18): an old Financial Assistance row has only EligibleAmount; it counted 0 sanctioned.
    private static MisQuery Sanctions(bool amount) => Wrap(
        "SELECT " + Unit("F.ZedId", "COALESCE(NULLIF(F.SchemeLevel, ''), F.CertificationType)") + ", " + IncentiveAgencies + "COALESCE(F.DecidedOn, CAST(F.ApproverDateOfReceiptOfPayment AS datetime), F.CreatedDate) AS EventOn, " +
        (amount ? "CAST(COALESCE(F.ApprovedAmount, TRY_CAST(REPLACE(F.EligibleAmount, ',', '') AS decimal(18, 2)), F.ApproverAmount, 0) AS decimal(18, 2))" : One) + " AS Value " +
        "FROM dbo.FinancialAssistance F WITH (NOLOCK) WHERE F.ZedId IS NOT NULL AND " + Sanctioned, withAgencies: true);

    /// <summary>
    /// The incentive amount sanctioned and not paid yet at each month's end: the applications sanctioned before it (their approved
    /// amount, as <see cref="Sanctions"/>) that were not paid by then (as <see cref="Payments"/>).
    /// </summary>
    private static readonly MisQuery IncentivePending = Wrap(
        "SELECT " + Unit("F.ZedId", "COALESCE(NULLIF(F.SchemeLevel, ''), F.CertificationType)") + ", " + IncentiveAgencies + "S.MonthStart AS EventOn, CAST(COALESCE(F.ApprovedAmount, TRY_CAST(REPLACE(F.EligibleAmount, ',', '') AS decimal(18, 2)), F.ApproverAmount, 0) AS decimal(18, 2)) AS Value " +
        "FROM dbo.FinancialAssistance F WITH (NOLOCK) CROSS JOIN " + MonthSeries + " WHERE F.ZedId IS NOT NULL AND " + Sanctioned +
        " AND COALESCE(F.DecidedOn, CAST(F.ApproverDateOfReceiptOfPayment AS datetime), F.CreatedDate) < DATEADD(month, 1, S.MonthStart)" +
        " AND NOT (" + Paid + " AND COALESCE(CAST(F.ApproverDateOfReceiptOfPayment AS datetime), F.DecidedOn, F.CreatedDate) < DATEADD(month, 1, S.MonthStart))", withAgencies: true);

    private static MisQuery Payments(bool amount) => Wrap(
        "SELECT " + Unit("F.ZedId", "COALESCE(NULLIF(F.SchemeLevel, ''), F.CertificationType)") + ", " + IncentiveAgencies + "COALESCE(CAST(F.ApproverDateOfReceiptOfPayment AS datetime), F.DecidedOn, F.CreatedDate) AS EventOn, " +
        (amount ? "CAST(ISNULL(F.ApproverAmount, ISNULL(F.ApprovedAmount, 0)) AS decimal(18, 2))" : One) + " AS Value " +
        "FROM dbo.FinancialAssistance F WITH (NOLOCK) WHERE F.ZedId IS NOT NULL AND " + Paid, withAgencies: true);

    /// <summary>
    /// The fees the units paid on one portal (every dbo.MsmePaymentInfo row is a payment received, the gateway's or NEFT). 2026-12-09:
    /// the amount received is AmountPaid when it was recorded (only the NEFT procedure records it) and otherwise the net payable of
    /// the payment's TDS rate (1.5 % or 7.5 %, NetPaybleTds15 / 75) or the contribution after subsidy, as the ERP export reads it:
    /// every gateway payment counted 0 before.
    /// </summary>
    private static readonly MisQuery Fees = Wrap(
        "SELECT " + Unit("P.ZedId", "P.Certification") + ", P.CreatedDate AS EventOn, CAST(COALESCE(P.AmountPaid, CASE TRY_CONVERT(decimal(5, 2), P.Tds) " +
        "WHEN 1.5 THEN P.NetPaybleTds15 WHEN 7.5 THEN P.NetPaybleTds75 ELSE P.ApplicantContributionAfterSubsidy END, 0) AS decimal(18, 2)) AS Value " +
        "FROM dbo.MsmePaymentInfo P WITH (NOLOCK) WHERE P.ZedId IS NOT NULL");

    /// <summary>The expenditure monitoring module's counted cases (migration 0098): the rate frozen on the case when it was counted (before GST).</summary>
    private static readonly MisQuery CaseExpenditure = Wrap(
        "SELECT " + Unit("C.ZedId", "C.Certification") + ", C.ExpCountedOn AS EventOn, CAST(ISNULL(C.ExpRate, 0) AS decimal(18, 2)) AS Value " +
        "FROM dbo.MsmeCertifications C WITH (NOLOCK) WHERE C.ExpCountedOn IS NOT NULL" +
        // 2026-12-05 (migration 0140): not the cases counted to an agency ticked as a test record.
        " AND NOT EXISTS (SELECT 1 FROM dbo.Users U WITH (NOLOCK) WHERE U.UserId = C.ExpAgencyId AND U.IsTestRecord = 1)");

    private static readonly MisQuery MilestoneExpenditure = Wrap(string.Join(" UNION ALL ", Enumerable.Range(1, 3).Select(n =>
        "SELECT " + Unit("C.ZedId", "C.Certification") + $", C.ExpM{n}CountedOn AS EventOn, CAST(ISNULL(C.ExpM{n}Rate, 0) AS decimal(18, 2)) AS Value " +
        $"FROM dbo.MsmeCertifications C WITH (NOLOCK) WHERE C.ExpM{n}CountedOn IS NOT NULL" +
        $" AND NOT EXISTS (SELECT 1 FROM dbo.Users U WITH (NOLOCK) WHERE U.UserId = C.ExpM{n}OrgId AND U.IsTestRecord = 1)")));

    /// <summary>
    /// 2026-12-05 (programme cards): a level's applications, by the record's application date (MsmeCertifications.CreatedDate), as
    /// the staff dashboard's "Total" status card (SP_V4_DASHBOARD_ANALYTICS): every record of the level, a re-certification or a
    /// rejection archive too.
    /// </summary>
    private static MisQuery Applications(string level) => Wrap(
        "SELECT " + Unit("C.ZedId", "C.Certification") + ", C.CreatedDate AS EventOn, " + One + " AS Value FROM dbo.MsmeCertifications C WITH (NOLOCK) " +
        $"WHERE LTRIM(RTRIM(C.Certification)) = '{level}'");

    /// <summary>
    /// A level's records that reached a step of the TAT dashboard's history (dbo.MsmeHistory.StatusType: ScheduledOn = the onsite
    /// assessment scheduled, Completed = the onsite assessment completed, Nc1Raised = the first NCs raised), once per record, by
    /// the first time it was reached.
    /// </summary>
    private static MisQuery Reached(string level, string statusType) => Wrap(
        "SELECT " + Unit("H.ZedId", "H.CertificationType") + ", MIN(H.CreatedDate) AS EventOn, " + One + " AS Value FROM dbo.MsmeHistory H WITH (NOLOCK) " +
        $"WHERE H.StatusType = '{statusType}' AND LTRIM(RTRIM(H.CertificationType)) = '{level}' AND H.ZedId IS NOT NULL GROUP BY H.ZedId, H.CertificationType");

    /// <summary>A level's records rejected (status 99, the staff dashboard's "Rejected" status card), by the status date.</summary>
    private static MisQuery Rejections(string level) => Wrap(
        "SELECT " + Unit("C.ZedId", "C.Certification") + ", C.CertificationStatusDate AS EventOn, " + One + " AS Value FROM dbo.MsmeCertifications C WITH (NOLOCK) " +
        $"WHERE LTRIM(RTRIM(C.Certification)) = '{level}' AND C.CertificationStatus = 99");

    /// <summary>The pipeline measures of the levels with an onsite assessment (Silver, Gold, ZED-X).</summary>
    private static IEnumerable<MisMeasure> Pipeline()
    {
        foreach (var (level, code, name) in new[] { ("Silver", "silver", "Silver"), ("Gold", "gold", "Gold"), ("ZEDX", "zedx", "ZED-X") })
        {
            yield return new($"applications-{code}", $"{name}: new applications", Count,
                $"{name} certification records applied for (dbo.MsmeCertifications, by the application date CreatedDate; re-certifications and rejection archives too, as the staff dashboard).",
                [new(MisDatabase.Main, Applications(level))]);
            yield return new($"onsite-scheduled-{code}", $"{name}: onsite scheduled", Count,
                $"{name} records whose onsite assessment was scheduled (dbo.MsmeHistory 'ScheduledOn'), once per record, by the first date.",
                [new(MisDatabase.Main, Reached(level, "ScheduledOn"))]);
            yield return new($"onsite-completed-{code}", $"{name}: onsite completed", Count,
                $"{name} records whose onsite assessment was completed (dbo.MsmeHistory 'Completed'), once per record, by the first date.",
                [new(MisDatabase.Main, Reached(level, "Completed"))]);
            yield return new($"nc-raised-{code}", $"{name}: NC raised", Count,
                $"{name} records with non-conformances raised (dbo.MsmeHistory 'Nc1Raised'), once per record, by the first date.",
                [new(MisDatabase.Main, Reached(level, "Nc1Raised"))]);
            yield return new($"rejected-{code}", $"{name}: rejected", Count,
                $"{name} records rejected (status 99, as the staff dashboard's Rejected card), by the status date.",
                [new(MisDatabase.Main, Rejections(level))]);
        }
    }

    /// <summary>
    /// Every measure: the fixed ones, with "{level} certificates issued" of each level the Admin added after ZED-X's
    /// (2026-12-18, Admin review F14: the list named Bronze / Silver / Gold / ZED-X only).
    /// </summary>
    public static IReadOnlyList<MisMeasure> All
    {
        get
        {
            var added = Data.LevelRegistry.All
                .Where(l => !Data.LevelRegistry.IsLegacy(l.Code) && !string.Equals(l.Code, Data.LevelRegistry.ZedX, StringComparison.OrdinalIgnoreCase))
                .OrderBy(l => l.OrderNo)
                .Select(l => new MisMeasure($"certificates-{l.Code.ToLowerInvariant()}", $"{l.Name} certificates issued", Count,
                    CertificatesText(l.Name), [new(MisDatabase.Main, Certificates(l.Code))]))
                .ToList();
            if (added.Count == 0) return Fixed;
            var list = Fixed.ToList();
            list.InsertRange(list.FindIndex(m => m.Code == "certificates-zedx") + 1, added);
            return list;
        }
    }

    private static readonly IReadOnlyList<MisMeasure> Fixed =
    [
        new("registrations", "MSME registrations", Count,
            "Units registered (dbo.Msme, one per ZED ID, by its registration date CreatedDate; the three test units left out).",
            [new(MisDatabase.Main, Registrations(false))]),
        new("pledges", "Bronze pledges", Count,
            "Units that took the ZED pledge (dbo.Msme with a pledge certificate number, by the pledge date, which is the registration date).",
            [new(MisDatabase.Main, Registrations(true))]),
        new("certificates-bronze", "Bronze certificates issued", Count, CertificatesText("Bronze"), [new(MisDatabase.Main, Certificates("Bronze"))]),
        new("certificates-silver", "Silver certificates issued", Count, CertificatesText("Silver"), [new(MisDatabase.Main, Certificates("Silver"))]),
        new("certificates-gold", "Gold certificates issued", Count, CertificatesText("Gold"), [new(MisDatabase.Main, Certificates("Gold"))]),
        new("certificates-zedx", "ZED-X certificates issued", Count, CertificatesText("ZEDX"), [new(MisDatabase.Main, Certificates("ZEDX"))]),
        new("handholding-enrolments", "Handholding enrolments", Count,
            "Handholding records whose milestone 1 was paid (ZED_CONSULTANT dbo.MsmeCertifications, Silver / Gold / ZED-X, by the first payment's date).",
            [new(MisDatabase.Consultancy, Wrap(
                "SELECT " + Unit("C.ZedId", "C.Certification") + ", ISNULL((SELECT MIN(P.CreatedDate) FROM dbo.MsmePaymentInfo P WITH (NOLOCK) WHERE P.MsmePmtCertId = C.Id), C.CreatedDate) AS EventOn, " +
                One + " AS Value FROM dbo.MsmeCertifications C WITH (NOLOCK) WHERE " + HandholdingLevels))]),
        new("handholding-completions", "Handholding completions", Count,
            "Handholding records whose last milestone (3) was completed or accepted by the unit (status 16 or 100), by that status date.",
            [new(MisDatabase.Consultancy, Wrap(
                "SELECT " + Unit("C.ZedId", "C.Certification") + ", C.CertificationStatusDate AS EventOn, " + One + " AS Value FROM dbo.MsmeCertifications C WITH (NOLOCK) " +
                "WHERE " + HandholdingLevels + " AND C.NcCount = 3 AND C.CertificationStatus IN (16, 100)"))]),
        new("surveillance-done", "Surveillance assessments done", Count,
            "Surveillance visits completed (ZED_SURVEILLANCE dbo.MsmeCertifications: Bronze at status 6, other levels at 16), by the status date.",
            [new(MisDatabase.Surveillance, Wrap(
                "SELECT " + Unit("C.ZedId", "C.Certification") + ", C.CertificationStatusDate AS EventOn, " + One + " AS Value FROM dbo.MsmeCertifications C WITH (NOLOCK) " +
                "WHERE C.ZedId NOT LIKE '%[_]D%' AND ((LTRIM(RTRIM(C.Certification)) = 'Bronze' AND C.CertificationStatus = 6) " +
                "OR (LTRIM(RTRIM(C.Certification)) <> 'Bronze' AND C.CertificationStatus = 16))"))]),
        new("incentive-applications", "Incentive applications", Count,
            "Incentive scheme applications submitted (dbo.FinancialAssistance, by SubmittedOn) and Financial Assistance applications (by CreatedDate).",
            [new(MisDatabase.Main, Wrap(
                "SELECT " + Unit("F.ZedId", "COALESCE(NULLIF(F.SchemeLevel, ''), F.CertificationType)") + ", " + IncentiveAgencies + "CASE WHEN F.SchemeCode IS NOT NULL THEN F.SubmittedOn ELSE F.CreatedDate END AS EventOn, " + One +
                " AS Value FROM dbo.FinancialAssistance F WITH (NOLOCK) WHERE F.ZedId IS NOT NULL AND " + Incentive, withAgencies: true))]),
        new("incentives-sanctioned", "Incentives sanctioned", Count, SanctionedText, [new(MisDatabase.Main, Sanctions(false))]),
        new("incentives-sanctioned-amount", "Incentives sanctioned (amount)", Inr, SanctionedText + " Amount: the approved amount.",
            [new(MisDatabase.Main, Sanctions(true))]),
        new("incentives-paid", "Incentives paid", Count, PaidText, [new(MisDatabase.Main, Payments(false))]),
        new("incentives-paid-amount", "Incentives paid (amount)", Inr, PaidText + " Amount: the amount the MSME DFO recorded, else the approved amount.",
            [new(MisDatabase.Main, Payments(true))]),
        new("fees-collected", "Fees collected", Inr,
            "Payments received from units on the three portals (dbo.MsmePaymentInfo: certification, handholding and surveillance fees), by payment date.",
            [new(MisDatabase.Main, Fees), new(MisDatabase.Consultancy, Fees), new(MisDatabase.Surveillance, Fees)]),
        new("expenditure", "Expenditure", Inr,
            "The expenditure monitoring module's counted cases: agency rates (assessments, rejections, surveillance) and consultant organisation " +
            "milestone rates, before GST, by the date each case was counted.",
            [new(MisDatabase.Main, CaseExpenditure), new(MisDatabase.Surveillance, CaseExpenditure), new(MisDatabase.Consultancy, MilestoneExpenditure)]),
        .. Pipeline(),
        // 2026-12-09 (MIS improvements, migration 0155).
        new(TatWithin, "Cases closed within TAT", Percent,
            "Cases closed in the month (assessment, handholding, surveillance and incentives, as the TAT dashboard: the last 13 months) " +
            "that closed within the end-to-end TAT of the Admin's TAT settings, as a percentage of those with such a TAT. Counted by the portal, never frozen.",
            [], MisAggregation.Ratio, 100),
        new("certificate-days", "Average days from application to certificate", Days,
            "Certificates issued of every level (as the certificates issued): the days from the application date to the certification status date, averaged.",
            [new(MisDatabase.Main, CertificateDays)], MisAggregation.Ratio, 1),
        new("bronze-conversion", "Bronze conversion", Percent,
            "Bronze certificates issued as a percentage of Bronze pledges taken in the same months.",
            [new(MisDatabase.Main, BronzeConversion)], MisAggregation.Ratio, 100),
        new("surveillance-pending", "Surveillance cases pending", Count,
            "Surveillance records (ZED_SURVEILLANCE) applied for and not completed or rejected at the month's end. A level: a quarter or a year shows its last month.",
            [new(MisDatabase.Surveillance, SurveillancePending)], MisAggregation.Latest),
        new("handholding-milestones", "Handholding milestones completed", Count,
            "Handholding milestones (1, 2 and 3) completed, as the expenditure monitoring counts them, by the date each was counted.",
            [new(MisDatabase.Consultancy, HandholdingMilestones)]),
        new("feedback-rating", "Average feedback rating", Rating,
            "The units' star ratings (1 to 5) in the feedback forms, averaged, by the answer date.",
            [new(MisDatabase.Main, FeedbackRating)], MisAggregation.Ratio, 1),
        new("incentive-pending-amount", "Incentive amount pending", Inr,
            "The approved amount of incentive applications sanctioned and not paid yet at the month's end. A level: a quarter or a year shows its last month.",
            [new(MisDatabase.Main, IncentivePending)], MisAggregation.Latest),
    ];

    /// <summary>The share of cases closed within TAT, computed by the portal from the TAT dashboard's cases (main portal).</summary>
    public const string TatWithin = "tat-within";

    private static string CertificatesText(string level) =>
        $"{(level == "ZEDX" ? "ZED-X" : level)} certification records certified (status 16, or 6 with a certificate number), by the certification status date.";

    private const string SanctionedText =
        "Incentive applications approved or paid (schemes: approved / paid; Financial Assistance: approved or reimbursed), by the decision date.";

    private const string PaidText = "Incentive applications paid (reimbursed), by the date of the payment.";

    public static MisMeasure? Find(string? code) =>
        code is null ? null : All.FirstOrDefault(m => string.Equals(m.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>"09" → "9"; a code that is not a positive number is "" (no state).</summary>
    public static string NormaliseState(string? code) =>
        int.TryParse(code?.Trim(), out var n) && n > 0 ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>A row of a measure's query (Base: only a ratio's query has it).</summary>
    public sealed class Row
    {
        public DateTime MonthStart { get; init; }
        public string? StateCode { get; init; }
        public decimal Value { get; init; }
        public decimal? Base { get; init; }
    }

    /// <summary>A row of a part's <see cref="MisMeasurePart.UnitSql"/>: one record (its ZED ID as stored), level and agency in a month.</summary>
    public sealed class UnitRow
    {
        public DateTime MonthStart { get; init; }
        public string? ZedId { get; init; }
        public string? BaseId { get; init; }
        public string? Level { get; init; }

        /// <summary>The agencies the record itself names, comma-separated ("" = none yet); null = the application's of the unit and level.</summary>
        public string? Agencies { get; init; }
        public string? StateCode { get; init; }
        public decimal Value { get; init; }
        public decimal? Base { get; init; }
    }

    /// <summary>
    /// 2026-12-25 (own dashboards): the counts of the records a login sees. <paramref name="reads"/>: the parts to read (its module's
    /// databases); <paramref name="allows"/>: whether a record is one of the login's. As <see cref="ReadAsync"/> otherwise.
    /// </summary>
    public static async Task<Result> ReadUnitsAsync(Func<MisDatabase, ISqlExecutor?> open, IEnumerable<MisMeasure> measures, DateTime from, DateTime to,
        Func<MisMeasure, MisMeasurePart, bool> reads, Func<MisMeasure, UnitRow, bool> allows, ILogger log, CancellationToken ct, ComputedCounts? computed = null)
    {
        var list = measures.DistinctBy(m => m.Code).ToList();
        var counts = list.ToDictionary(m => m.Code, _ => new List<MisCount>(), StringComparer.OrdinalIgnoreCase);
        var unavailable = new List<string>();
        foreach (var m in list)
        {
            try
            {
                if (m.Computed)
                {
                    if (computed is null || await computed(m, from, to, ct) is not { } got) unavailable.Add(m.Code);
                    else counts[m.Code].AddRange(got.Select(c => c with { StateCode = NormaliseState(c.StateCode) }));
                    continue;
                }
                foreach (var part in m.Parts.Where(p => reads(m, p)))
                {
                    if (open(part.Database) is not { } db) { unavailable.Add(m.Code); continue; }
                    counts[m.Code].AddRange((await db.QuerySqlAsync<UnitRow>(part.UnitSql, new { From = from, To = to }, ct)).Where(r => allows(m, r))
                        .GroupBy(r => (Month: r.MonthStart.Date, State: NormaliseState(r.StateCode)))
                        .Select(g => new MisCount(g.Key.Month, g.Key.State, g.Sum(r => r.Value), g.Sum(r => r.Base ?? 0))));
                }
            }
            catch (Exception ex) when (ex is DbException or InvalidOperationException)
            {
                log.LogWarning(ex, "MIS measure {Measure} not read per unit", m.Code);
                unavailable.Add(m.Code);
            }
        }
        return new Result(counts.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<MisCount>)kv.Value, StringComparer.OrdinalIgnoreCase), unavailable.Distinct().ToList());
    }

    /// <summary>A computed measure's counts from a month to a month (exclusive); null when they cannot be counted here.</summary>
    public delegate Task<IReadOnlyList<MisCount>?> ComputedCounts(MisMeasure measure, DateTime from, DateTime to, CancellationToken ct);

    /// <param name="Counts">Per measure code: its rows (several databases added together).</param>
    /// <param name="Unavailable">Measures (codes) one of whose databases could not be read now.</param>
    public sealed record Result(IReadOnlyDictionary<string, IReadOnlyList<MisCount>> Counts, IReadOnlyList<string> Unavailable);

    /// <summary>
    /// The counts of <paramref name="measures"/> from <paramref name="from"/> (inclusive) to <paramref name="to"/> (exclusive): one
    /// query per measure part, the databases in parallel. A database not configured (<paramref name="open"/> null) or failing marks
    /// its measures unavailable; the others are complete. Never throws for a database error. A computed measure comes from
    /// <paramref name="computed"/> (none, or it returns null: unavailable).
    /// </summary>
    public static async Task<Result> ReadAsync(Func<MisDatabase, ISqlExecutor?> open, IEnumerable<MisMeasure> measures, DateTime from, DateTime to,
        ILogger log, CancellationToken ct, ComputedCounts? computed = null)
    {
        var list = measures.DistinctBy(m => m.Code).ToList();
        var parts = list.SelectMany(m => m.Parts.Select(p => (Measure: m, Part: p))).ToList();
        var byDb = parts.GroupBy(p => p.Part.Database).ToList();
        var results = await Task.WhenAll(byDb.Select(async g =>
        {
            var db = open(g.Key);
            var rows = new List<(string Code, IReadOnlyList<Row>? Rows)>();
            foreach (var (measure, part) in g)
            {
                if (db is null) { rows.Add((measure.Code, null)); continue; }
                try
                {
                    rows.Add((measure.Code, await db.QuerySqlAsync<Row>(part.Sql, new { From = from, To = to }, ct)));
                }
                catch (DbException ex)
                {
                    log.LogWarning(ex, "MIS measure {Measure} not read from {Database}", measure.Code, g.Key);
                    rows.Add((measure.Code, null));
                }
            }
            return rows;
        }));
        var counts = new Dictionary<string, List<MisCount>>(StringComparer.OrdinalIgnoreCase);
        var unavailable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in list) counts[m.Code] = [];
        foreach (var (code, rows) in results.SelectMany(r => r))
        {
            if (rows is null) { unavailable.Add(code); continue; }
            counts[code].AddRange(rows.Select(r => new MisCount(r.MonthStart.Date, NormaliseState(r.StateCode), r.Value, r.Base ?? 0)));
        }
        foreach (var m in list.Where(m => m.Computed))
        {
            IReadOnlyList<MisCount>? got = null;
            if (computed is not null)
            {
                try { got = await computed(m, from, to, ct); }
                catch (Exception ex) when (ex is DbException or InvalidOperationException)
                {
                    log.LogWarning(ex, "MIS measure {Measure} not computed", m.Code);
                }
            }
            if (got is null) unavailable.Add(m.Code);
            else counts[m.Code].AddRange(got.Select(c => c with { StateCode = NormaliseState(c.StateCode) }));
        }
        return new Result(counts.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<MisCount>)kv.Value, StringComparer.OrdinalIgnoreCase),
            list.Where(m => unavailable.Contains(m.Code)).Select(m => m.Code).ToList());
    }
}
