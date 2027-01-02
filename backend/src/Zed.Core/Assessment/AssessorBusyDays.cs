using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-11-21 (the product owner: "an assessor cannot do multiple assessments in a day for on-site ... for gold assessment the
/// mandate as defined in the backend will be applicable: in that period he cannot start any other assessment"): an onsite
/// assessment keeps its assessors (lead and co-assessor) busy from its assessment date for the level's man-days (Administration
/// → Certification Levels, <c>SectionTypes.ManDays</c>; <c>SurveillanceManDays</c> for a surveillance visit; one day when not set).
/// Counted: main's onsite site assessments (ModeOfAssessment 'Onsite Assessment', allotted to the assessor: status 8 on, not a
/// rejected/reset copy) and the Surveillance portal's onsite visits (AssessmentVisit 'Onsite'). 2026-12-17 (certification test: SAX1's
/// Silver visit was done and certified the same day, yet Gold and ZED-X were refused for it): a visit whose closing meeting is in
/// (status 13 on: submitted, NC rounds, review, certified, rejected) no longer keeps its assessors busy. Not counted (the owner's choice):
/// remote assessments, meeting-link surveillance, incentive scheme visits, and Bronze onsite assessments ("Bronze onsite assessment
/// can be done multiple in a day": a Bronze case blocks nobody, so several Bronze cases fit in a day; a Silver/Gold case's days
/// still keep its assessor from starting any other case, a Bronze one included). Checked when an agency allots an onsite assessment
/// (the assessors must be free on all its days) and when the ZED SA app starts one (attendance, opening meeting: no other
/// assessment's days may cover today). 2027-01-02 (rule 81: a Silver/Gold assessor may work for several agencies, with a login in each):
/// the assessments of every login of the same person count (<see cref="AssessorPerson"/>), so two agencies cannot give one person the
/// same days; an agency is told the days, never the other agency's unit. Both databases are read from either host (the cross-database names are mapped to the
/// installation's, <see cref="ZedDatabaseNames"/>).
/// </summary>
public static class AssessorBusyDays
{
    public const string MainSource = "Assessment";
    public const string SurveillanceSource = "Surveillance";

    /// <summary>An onsite assessment of the assessor: its unit, level, source and days (From..To, inclusive).</summary>
    /// <param name="OtherLogin">The person's other login (with another agency) it is allotted to; null = the login asked about.</param>
    public sealed record Busy(string Source, string ZedId, string Certification, DateTime From, DateTime To, string? OtherLogin = null)
    {
        public string Days => From.Date == To.Date
            ? From.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)
            : $"{From.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)} to {To.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}";
    }

    private sealed class Row
    {
        /// <summary>The login asked about, and the one of the same person the visit is allotted to.</summary>
        public string? Assessor { get; init; }
        public string? Login { get; init; }
        public string? Source { get; init; }
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public DateTime AssessmentDate { get; init; }
        public int Days { get; init; }
    }

    /// <summary>
    /// The onsite assessments of the assessors @UserIds (a JSON list) and of the same persons' other logins, whose days meet
    /// @From..@To. Each allotment column is searched on its own (UNION of SiteAssessorId and CoAssessorId, both indexed as for the
    /// app's dashboard); an assessor named both ways is listed once.
    /// </summary>
    public static readonly string Sql = $"""
        SET NOCOUNT ON;
        DECLARE @Ids TABLE (UserId varchar(50) NOT NULL PRIMARY KEY);
        INSERT @Ids (UserId) SELECT DISTINCT J.Id FROM OPENJSON(@UserIds) WITH (Id varchar(50) '$') J WHERE J.Id IS NOT NULL;
        DECLARE @Logins TABLE (Assessor varchar(50) NOT NULL, Login varchar(50) NOT NULL, PRIMARY KEY (Assessor, Login));
        INSERT @Logins (Assessor, Login)
        SELECT UserId, UserId FROM @Ids
        UNION
        {AssessorPerson.LoginsSql("A.UserId IN (SELECT UserId FROM @Ids)")};
        SELECT DISTINCT B.Assessor, B.Login, B.Source, B.ZedId, B.Certification, B.AssessmentDate, B.Days FROM (
            SELECT X.Assessor, X.Login, 'Assessment' AS Source, C.ZedId, C.Certification, CAST(C.AssessmentDate AS date) AS AssessmentDate,
                   ISNULL(NULLIF(S.ManDays, 0), 1) AS Days
            FROM (SELECT L.Assessor, L.Login, V.Id FROM @Logins L JOIN ZEDCS_V2_LIVE.dbo.MsmeCertifications V ON V.SiteAssessorId = L.Login
                  UNION SELECT L.Assessor, L.Login, V.Id FROM @Logins L JOIN ZEDCS_V2_LIVE.dbo.MsmeCertifications V ON V.CoAssessorId = L.Login) X
            INNER JOIN ZEDCS_V2_LIVE.dbo.MsmeCertifications C ON C.Id = X.Id
            LEFT JOIN ZEDCS_V2_LIVE.dbo.SectionTypes S ON S.SectionType = C.Certification AND S.IsCertificationLevel = 1
            WHERE C.ModeOfAssessment = 'Onsite Assessment' AND C.AssessmentDate IS NOT NULL AND C.Certification <> 'Bronze'
              AND C.CertificationStatus BETWEEN 8 AND 12 AND CHARINDEX('_', C.ZedId) = 0
            UNION ALL
            SELECT X.Assessor, X.Login, 'Surveillance', C.ZedId, C.Certification, CAST(C.AssessmentDate AS date), ISNULL(NULLIF(S.SurveillanceManDays, 0), 1)
            FROM (SELECT L.Assessor, L.Login, V.Id FROM @Logins L JOIN ZED_SURVEILLANCE.dbo.MsmeCertifications V ON V.SiteAssessorId = L.Login
                  UNION SELECT L.Assessor, L.Login, V.Id FROM @Logins L JOIN ZED_SURVEILLANCE.dbo.MsmeCertifications V ON V.CoAssessorId = L.Login) X
            INNER JOIN ZED_SURVEILLANCE.dbo.MsmeCertifications C ON C.Id = X.Id
            LEFT JOIN ZEDCS_V2_LIVE.dbo.SectionTypes S ON S.SectionType = C.Certification AND S.IsCertificationLevel = 1
            WHERE C.AssessmentVisit = 'Onsite' AND C.AssessmentDate IS NOT NULL AND C.Certification <> 'Bronze' AND CHARINDEX('_', C.ZedId) = 0
              AND ISNULL(C.CertificationStatus, 0) < 13
        ) B
        WHERE B.AssessmentDate <= @To AND DATEADD(day, B.Days - 1, B.AssessmentDate) >= @From;
        """;

    /// <summary>The man-days of a level (the surveillance visit's when <paramref name="surveillance"/>); one when not set.</summary>
    public const string DaysSql =
        "SELECT TOP (1) ISNULL(NULLIF(CASE WHEN @Surveillance = 1 THEN SurveillanceManDays ELSE ManDays END, 0), 1) " +
        "FROM ZEDCS_V2_LIVE.dbo.SectionTypes WHERE SectionType = @Code AND IsCertificationLevel = 1;";

    /// <summary>
    /// The assessor's onsite assessments meeting <paramref name="from"/>..<paramref name="to"/>, without the one named by
    /// <paramref name="exceptSource"/>/<paramref name="exceptZedId"/>/<paramref name="exceptLevel"/> (the case being allotted or
    /// started). Empty when the databases cannot be read (logged: the check never blocks work because of its own failure).
    /// </summary>
    public static async Task<IReadOnlyList<Busy>> ForAsync(ISqlExecutor db, string userId, DateTime from, DateTime to,
        string? exceptSource, string? exceptZedId, string? exceptLevel, ILogger log, CancellationToken ct)
    {
        var id = userId.Trim();
        var all = await ForManyAsync(db, [id], from, to, exceptSource, exceptZedId, exceptLevel, log, ct);
        return all.GetValueOrDefault(id) ?? [];
    }

    /// <summary><see cref="ForAsync"/> of several assessors at once, by user id (those with nothing are left out).</summary>
    public static async Task<IReadOnlyDictionary<string, IReadOnlyList<Busy>>> ForManyAsync(ISqlExecutor db, IReadOnlyCollection<string> userIds, DateTime from, DateTime to,
        string? exceptSource, string? exceptZedId, string? exceptLevel, ILogger log, CancellationToken ct)
    {
        var none = new Dictionary<string, IReadOnlyList<Busy>>(StringComparer.OrdinalIgnoreCase);
        var ids = userIds.Select(u => u.Trim()).Where(u => u.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) return none;
        try
        {
            var rows = await db.QuerySqlAsync<Row>(Sql, new
            {
                // Only for the log and the tests: the statement reads the list.
                UserId = ids[0],
                UserIds = System.Text.Json.JsonSerializer.Serialize(ids),
                From = from.Date,
                To = to.Date,
            }, ct);
            return rows
                .Where(r => !string.IsNullOrWhiteSpace(r.ZedId))
                .Where(r => !(string.Equals(r.Source, exceptSource, StringComparison.OrdinalIgnoreCase) &&
                              string.Equals(r.ZedId?.Trim(), exceptZedId?.Trim(), StringComparison.OrdinalIgnoreCase) &&
                              string.Equals(r.Certification?.Trim(), exceptLevel?.Trim(), StringComparison.OrdinalIgnoreCase)))
                .GroupBy(r => r.Assessor?.Trim() ?? ids[0], StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<Busy>)g.Select(r => new Busy(r.Source ?? MainSource, r.ZedId!.Trim(), r.Certification?.Trim() ?? "",
                        r.AssessmentDate.Date, r.AssessmentDate.Date.AddDays(Math.Max(1, r.Days) - 1),
                        r.Login?.Trim() is { Length: > 0 } login && !string.Equals(login, g.Key, StringComparison.OrdinalIgnoreCase) ? login : null))
                    // The same visit under both logins: the assessor's own.
                    .GroupBy(b => (b.Source, b.ZedId, b.Certification)).Select(v => v.OrderBy(b => b.OtherLogin is null ? 0 : 1).First())
                    .OrderBy(b => b.From).ToList(), StringComparer.OrdinalIgnoreCase);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "The onsite assessments of assessors {UserIds} could not be read; the one-at-a-time check is skipped", string.Join(", ", ids));
            return none;
        }
    }

    /// <summary>The man-days of a level (assessment, or surveillance visit); one when not set or not readable.</summary>
    public static async Task<int> DaysAsync(ISqlExecutor db, string level, bool surveillance, ILogger log, CancellationToken ct)
    {
        try
        {
            var days = (await db.QuerySqlAsync<int>(DaysSql, new { Code = new Dapper.DbString { Value = level, IsAnsi = true, Length = 50 }, Surveillance = surveillance ? 1 : 0 }, ct))
                .FirstOrDefault();
            return days is >= 1 and <= 30 ? days : 1;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Man-days of {Level} not readable; one day assumed", level);
            return 1;
        }
    }

    /// <summary>"Unit ZEDM000123 (Gold onsite assessment, 21 Nov 2026 to 23 Nov 2026)".</summary>
    public static string Describe(Busy b) =>
        $"{b.ZedId} ({LevelRegistry.NameOf(b.Certification)} onsite {(b.Source == SurveillanceSource ? "surveillance visit" : "assessment")}, {b.Days})";

    /// <summary>The refusal of an allotment: the assessor already has an onsite assessment on one of the days (another agency's: without its unit).</summary>
    public static string AllotRefusal(string assessorId, Busy b) => b.OtherLogin is not null
        ? $"{assessorId} already has an onsite {(b.Source == SurveillanceSource ? "surveillance visit" : "assessment")} with another agency on {b.Days}. An assessor can do only one onsite assessment at a time; please choose another assessor or date."
        : $"{assessorId} already has the onsite assessment of {Describe(b)} on those days. An assessor can do only one onsite assessment at a time; please choose another assessor or date.";

    /// <summary>The refusal of a start in the app: another onsite assessment's days cover today.</summary>
    public static string StartRefusal(Busy b) =>
        $"You cannot start this assessment today: you are allotted the onsite assessment of {Describe(b)}{(b.OtherLogin is null ? "" : $" with your login {b.OtherLogin}")}. An assessor can do only one onsite assessment at a time.";
}
