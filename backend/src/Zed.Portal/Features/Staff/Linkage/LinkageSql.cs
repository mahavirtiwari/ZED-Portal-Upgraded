namespace Zed.Portal.Features.Staff.Linkage;

/// <summary>
/// 2026-12-05 (the product owner: Master Admin and Operation Admin "have to search in new tabs for assessor/consultant etc, linkages
/// with their respective organisation"): the read-only statements of the people / organisation linkage panel. Each host reads its
/// own database (main ZEDCS_V2_LIVE, ZED_CONSULTANT, ZED_SURVEILLANCE), which all have these legacy tables and columns: dbo.Users
/// (RoleId 2 agency / consultant organisation, 3 assessor / consultant, 33 technical expert; an assessor's organisation is
/// Users.CreatedBy), dbo.AgencyUserStates and dbo.UserNicSectors (states and NIC sectors of a login), dbo.MsmeCertifications (the
/// case: CertificationBodyUserId = the organisation, DesktopAssessorId / SiteAssessorId / CoAssessorId = its people; the consultancy
/// database also lists co-consultants in dbo.AllotedCoAssessors), dbo.Msme and dbo.MsmeBasicInformation (the unit and its PAN).
/// Nothing is written.
/// </summary>
public static class LinkageSql
{
    /// <summary>The roles the panel shows (the organisations and their people).</summary>
    public const string Roles = "(2, 3, 33)";

    /// <summary>Columns of a login row (<see cref="UserRow"/>), all present in the three databases.</summary>
    private const string UserColumns =
        "U.UserId, U.UserName, U.RoleId, U.IsActive, U.Email, U.MobileNo, U.SpocName, U.Address, U.Pincode, U.CreatedBy, U.CreatedDate, " +
        "U.PanNo, U.SectorActivity, U.ReasonForRejection";

    /// <summary>One login of the panel's roles (an active row first when an ID was reused).</summary>
    public const string UserSql =
        "SELECT TOP (1) " + UserColumns + " FROM dbo.Users U WHERE U.UserId = @UserId AND U.RoleId IN " + Roles + " " +
        "ORDER BY CASE WHEN U.IsActive = 1 THEN 0 ELSE 1 END;";

    /// <summary>The people (assessors, consultants; no technical experts since 2026-12-24) an organisation created.</summary>
    public const string MembersSql =
        "SELECT " + UserColumns + " FROM dbo.Users U WHERE U.CreatedBy = @UserId AND U.RoleId = 3 ORDER BY U.UserName;";

    /// <summary>Every login of the panel's roles (the Organisation tree).</summary>
    public const string TreeSql =
        "SELECT " + UserColumns + " FROM dbo.Users U WHERE U.RoleId IN " + Roles + " ORDER BY U.UserName;";

    /// <summary>
    /// The logins matching a search (ID, name, SPOC, e-mail, mobile or PAN; @Like is the escaped text between % signs), the exact ID
    /// first, organisations before people. The organisation of a person comes with it.
    /// </summary>
    public const string SearchUsersSql =
        "SELECT TOP (40) " + UserColumns + ", O.UserName AS OrganisationName FROM dbo.Users U " +
        "OUTER APPLY (SELECT TOP (1) A.UserName FROM dbo.Users A WHERE A.UserId = U.CreatedBy AND A.RoleId = 2 AND U.RoleId <> 2) O " +
        "WHERE U.RoleId IN " + Roles + " AND (U.UserId LIKE @Like ESCAPE '\\' OR U.UserName LIKE @Like ESCAPE '\\' OR U.SpocName LIKE @Like ESCAPE '\\' " +
        "OR U.Email LIKE @Like ESCAPE '\\' OR U.MobileNo LIKE @Like ESCAPE '\\' OR U.PanNo LIKE @Like ESCAPE '\\') " +
        "ORDER BY CASE WHEN U.UserId = @Text THEN 0 ELSE 1 END, CASE WHEN U.RoleId = 2 THEN 0 ELSE 1 END, U.UserName;";

    /// <summary>The units matching a search (ZED ID, unit / enterprise / owner name, e-mail, mobile or PAN).</summary>
    public const string SearchMsmesSql =
        "SELECT TOP (25) M.ZedId, M.PUnitName, M.EnterpriseName, M.OwnerName, M.EmailId, M.MobileNo, M.PStateName, M.PDistrictName, B.PanNo " +
        "FROM dbo.Msme M OUTER APPLY (SELECT TOP (1) I.PanNo FROM dbo.MsmeBasicInformation I WHERE I.ZedId = M.ZedId AND NULLIF(I.PanNo, '') IS NOT NULL) B " +
        "WHERE M.ZedId LIKE @Like ESCAPE '\\' OR M.PUnitName LIKE @Like ESCAPE '\\' OR M.EnterpriseName LIKE @Like ESCAPE '\\' OR M.OwnerName LIKE @Like ESCAPE '\\' " +
        "OR M.EmailId LIKE @Like ESCAPE '\\' OR M.MobileNo LIKE @Like ESCAPE '\\' OR B.PanNo LIKE @Like ESCAPE '\\' " +
        "ORDER BY CASE WHEN M.ZedId = @Text THEN 0 ELSE 1 END, M.ZedId;";

    /// <summary>One unit.</summary>
    public const string MsmeSql =
        "SELECT TOP (1) M.ZedId, M.PUnitName, M.EnterpriseName, M.OwnerName, M.EmailId, M.MobileNo, M.PStateName, M.PDistrictName, B.PanNo " +
        "FROM dbo.Msme M OUTER APPLY (SELECT TOP (1) I.PanNo FROM dbo.MsmeBasicInformation I WHERE I.ZedId = M.ZedId AND NULLIF(I.PanNo, '') IS NOT NULL) B " +
        "WHERE M.ZedId = @ZedId;";

    /// <summary>Columns of a case row (<see cref="CaseRow"/>) with its unit's name and plant state.</summary>
    private const string CaseColumns =
        "C.Id, C.ZedId, C.Certification, C.CertificationStatus, C.CertificationBodyUserId, C.DesktopAssessorId, C.SiteAssessorId, C.CoAssessorId, " +
        "C.AssessmentDate, C.CertificationStatusDate, C.DaCertificateNo, M.PUnitName, M.PStateName";

    private const string UnitOf = "OUTER APPLY (SELECT TOP (1) U.PUnitName, U.PStateName FROM dbo.Msme U WHERE U.ZedId = C.ZedId) M ";

    /// <summary>Not an archived copy (ZedId_D…, _R_…) and not in a final status (@Final, the portal's TAT catalogue).</summary>
    private const string Open = "CHARINDEX('_', C.ZedId) = 0 AND ISNULL(C.CertificationStatus, 0) NOT IN @Final";

    /// <summary>
    /// The open cases of a person: desktop assessor (unless it rejected the case), lead / site assessor, co-assessor and, on the
    /// consultancy database, a co-consultant of dbo.AllotedCoAssessors. Each allotment column searched on its own (indexed).
    /// </summary>
    public static string PersonCasesSql(bool consultancy) =>
        "SELECT TOP (300) " + CaseColumns + " FROM (" +
        "SELECT Id FROM dbo.MsmeCertifications WHERE DesktopAssessorId = @UserId AND ISNULL(DesktopReasonForRejection, '') = '' " +
        "UNION SELECT Id FROM dbo.MsmeCertifications WHERE SiteAssessorId = @UserId " +
        "UNION SELECT Id FROM dbo.MsmeCertifications WHERE CoAssessorId = @UserId" +
        (consultancy
            ? " UNION SELECT X2.Id FROM dbo.AllotedCoAssessors A INNER JOIN dbo.MsmeCertifications X2 ON X2.ZedId = A.ZedId AND X2.Certification = A.Certification " +
              "WHERE A.CoAssessorId = @UserId AND ISNULL(A.IsActive, 1) = 1"
            : "") +
        ") X INNER JOIN dbo.MsmeCertifications C ON C.Id = X.Id " + UnitOf +
        "WHERE " + Open + " ORDER BY C.CertificationStatusDate DESC, C.Id DESC;";

    /// <summary>The open cases allotted to an organisation (not the ones it rejected, which wait for the Master Admin).</summary>
    public const string OrganisationCasesSql =
        "SELECT TOP (3000) " + CaseColumns + " FROM dbo.MsmeCertifications C " + UnitOf +
        "WHERE C.CertificationBodyUserId = @UserId AND ISNULL(C.ReasonForRejection, '') = '' AND " + Open +
        " ORDER BY C.CertificationStatusDate DESC, C.Id DESC;";

    /// <summary>
    /// 2026-12-22 (approved "Open cases by status" redesign, Find a case): the organisation's cases whose ZED ID or unit name matches
    /// (@Like, as <see cref="Like"/>), the exact ZED ID first, then the newest; open and scope are checked by the controller as for
    /// <see cref="OrganisationCasesSql"/>.
    /// </summary>
    public const string OrganisationCaseSearchSql =
        "SELECT TOP (200) " + CaseColumns + " FROM dbo.MsmeCertifications C " + UnitOf +
        "WHERE C.CertificationBodyUserId = @UserId AND ISNULL(C.ReasonForRejection, '') = '' AND " + Open +
        " AND (C.ZedId LIKE @Like ESCAPE '\\' OR M.PUnitName LIKE @Like ESCAPE '\\')" +
        " ORDER BY CASE WHEN C.ZedId = @Text THEN 0 ELSE 1 END, C.CertificationStatusDate DESC, C.Id DESC;";

    /// <summary>Every case of a unit (open and closed), latest first.</summary>
    public const string MsmeCasesSql =
        "SELECT TOP (50) " + CaseColumns + " FROM dbo.MsmeCertifications C " + UnitOf +
        "WHERE C.ZedId = @ZedId ORDER BY C.CertificationStatusDate DESC, C.Id DESC;";

    /// <summary>The consultancy database's co-consultants of a unit's cases.</summary>
    public const string MsmeCoConsultantsSql =
        "SELECT A.ZedId, A.Certification, A.CoAssessorId FROM dbo.AllotedCoAssessors A WHERE A.ZedId = @ZedId AND ISNULL(A.IsActive, 1) = 1;";

    /// <summary>
    /// The open cases of each person (the Organisation tree): one grouped query, a case counted once per person whatever its part.
    /// </summary>
    /// <param name="scoped">2026-12-24 (Master Admin audit): a limited login counts the cases inside its scope only, per level (its levels
    /// are applied to the rows), with <see cref="Users.UserLevelCounts.ScopeFilter"/> and its parameters.</param>
    public static string OpenCountsSql(bool consultancy, bool scoped = false) =>
        "SELECT P.UserId, " + (scoped ? "C.Certification AS Level, " : "") + "COUNT(DISTINCT C.Id) AS Cases FROM dbo.MsmeCertifications C " +
        "CROSS APPLY (SELECT LTRIM(RTRIM(C.DesktopAssessorId)) AS UserId WHERE ISNULL(C.DesktopAssessorId, '') <> '' AND ISNULL(C.DesktopReasonForRejection, '') = '' " +
        "UNION SELECT LTRIM(RTRIM(C.SiteAssessorId)) WHERE ISNULL(C.SiteAssessorId, '') <> '' " +
        "UNION SELECT LTRIM(RTRIM(C.CoAssessorId)) WHERE ISNULL(C.CoAssessorId, '') <> '' " +
        "UNION SELECT LTRIM(RTRIM(C.CertificationBodyUserId)) WHERE ISNULL(C.CertificationBodyUserId, '') <> '' AND ISNULL(C.ReasonForRejection, '') = '') P " +
        "WHERE " + Open + (consultancy ? "" : " AND NOT (C.CertificationStatus = 6 AND ISNULL(C.DaCertificateNo, '') <> '')") +
        (scoped ? " " + Users.UserLevelCounts.ScopeFilter + "GROUP BY P.UserId, C.Certification;" : " GROUP BY P.UserId;");

    /// <summary>The names of logins (the people and organisations of a case).</summary>
    public const string NamesSql = "SELECT UserId, UserName, RoleId FROM dbo.Users WHERE UserId IN @Ids AND RoleId IN " + Roles + ";";

    /// <summary>States (S: dbo.AgencyUserStates.States) and NIC sectors (N: code and name) of some logins.</summary>
    public const string AreasSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId, 'S' AS Kind, LTRIM(RTRIM(States)) AS Value, CAST(NULL AS varchar(500)) AS Name FROM dbo.AgencyUserStates WHERE UserId IN @Ids " +
        "UNION ALL SELECT LTRIM(RTRIM(UserId)), 'N', LTRIM(RTRIM(NicSectorCode)), LTRIM(RTRIM(NicSector)) FROM dbo.UserNicSectors WHERE UserId IN @Ids;";

    /// <summary>States and NIC sectors of every login of the panel's roles (the Organisation tree).</summary>
    public const string TreeAreasSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId, 'S' AS Kind, LTRIM(RTRIM(States)) AS Value, CAST(NULL AS varchar(500)) AS Name FROM dbo.AgencyUserStates WHERE RoleId IN " + Roles + " " +
        "UNION ALL SELECT LTRIM(RTRIM(UserId)), 'N', LTRIM(RTRIM(NicSectorCode)), LTRIM(RTRIM(NicSector)) FROM dbo.UserNicSectors WHERE RoleId IN " + Roles + ";";

    /// <summary>Main: whether each agency may be allotted Bronze (the other fixed levels: <see cref="Users.AgencyLevels"/>).</summary>
    public const string BronzeSql = "SELECT UserId, CAST(AllowBronzeAssessments AS bit) AS Allow FROM dbo.Users WHERE RoleId = 2;";

    /// <summary>The latest rating with an overall score of a login on this portal (Ratings module, main's dbo.RatingScores).</summary>
    public const string RatingSql =
        "SELECT TOP (1) Overall, RatingMonth FROM ZEDCS_V2_LIVE.dbo.RatingScores " +
        "WHERE EntitySystem = @System AND EntityId = @UserId AND Overall IS NOT NULL ORDER BY RatingMonth DESC;";

    /// <summary>2026-12-10 (agency panel redesign): the names of the state master, to tell "All states" (dbo.States).</summary>
    public const string StateNamesSql = "SELECT UPPER(LTRIM(RTRIM(StateName))) AS Value FROM dbo.States WHERE NULLIF(LTRIM(StateName), '') IS NOT NULL;";

    /// <summary>
    /// 2026-12-10 (agency panel redesign, the Workload strip): the cases allotted to the organisation from @From (main and
    /// ZED_SURVEILLANCE: dbo.AgencyAllotmentHistory, every manual, automatic and re-allotment, not handholding nor incentive, as the
    /// ratings count them, RatingEngine.AllotmentsFromTable).
    /// </summary>
    public const string AllottedFromTableSql =
        "SELECT COUNT(DISTINCT ZedId + '|' + ISNULL(CertificationType, '')) AS Cases FROM dbo.AgencyAllotmentHistory WITH (NOLOCK) " +
        "WHERE LTRIM(RTRIM(AgencyId)) = @UserId AND CreatedDate >= @From AND ISNULL(AllotType, '') <> 'SchemeOnsite' AND ISNULL(AllotType, '') NOT LIKE 'Handholding%';";

    /// <summary>ZED_CONSULTANT (no AgencyAllotmentHistory there): its "… Alotted to Agency {id}" history lines (RatingEngine.AllotmentsFromLines).</summary>
    public const string AllottedFromLinesSql =
        "SELECT COUNT(DISTINCT h.ZedId + '|' + ISNULL(h.CertificationType, '')) AS Cases FROM dbo.MsmeHistory h WITH (NOLOCK) " +
        "CROSS APPLY (SELECT LTRIM(RTRIM(LEFT(SUBSTRING(h.Descrip, CHARINDEX(' Alotted to Agency ', h.Descrip) + 19, 50), 50))) AS AgencyId) x " +
        "WHERE h.Descrip LIKE '% Alotted to Agency %' AND h.CreatedDate >= @From AND x.AgencyId = @UserId;";

    /// <summary>2026-12-24: the same allotments as rows (unit in UserId, level), for a login limited to a sector, states or levels.</summary>
    public static string AllottedRowsSql(bool consultancy) => (consultancy ? AllottedFromLinesSql : AllottedFromTableSql)
        .Replace("COUNT(DISTINCT h.ZedId + '|' + ISNULL(h.CertificationType, '')) AS Cases", "DISTINCT h.ZedId AS UserId, h.CertificationType AS Level, 1 AS Cases")
        .Replace("COUNT(DISTINCT ZedId + '|' + ISNULL(CertificationType, '')) AS Cases", "DISTINCT ZedId AS UserId, CertificationType AS Level, 1 AS Cases");

    /// <summary>The units the agency let lapse (Users.AcceptanceLapses, migration 0136; main and ZED_SURVEILLANCE).</summary>
    public const string LapsesSql = "SELECT ISNULL(AcceptanceLapses, 0) AS Cases FROM dbo.Users WHERE RoleId = 2 AND UserId = @UserId;";

    public sealed class ValueRow
    {
        public string? Value { get; init; }
    }

    public sealed class UserRow
    {
        public string? UserId { get; init; }
        public string? UserName { get; init; }
        public int? RoleId { get; init; }
        public bool? IsActive { get; init; }
        public string? Email { get; init; }
        public string? MobileNo { get; init; }
        public string? SpocName { get; init; }
        public string? Address { get; init; }
        public string? Pincode { get; init; }
        public string? CreatedBy { get; init; }
        public DateTime? CreatedDate { get; init; }
        public string? PanNo { get; init; }
        public string? SectorActivity { get; init; }
        public string? ReasonForRejection { get; init; }
        /// <summary>Search only: the person's organisation's name.</summary>
        public string? OrganisationName { get; init; }
    }

    public sealed class MsmeRow
    {
        public string? ZedId { get; init; }
        public string? PUnitName { get; init; }
        public string? EnterpriseName { get; init; }
        public string? OwnerName { get; init; }
        public string? EmailId { get; init; }
        public string? MobileNo { get; init; }
        public string? PStateName { get; init; }
        public string? PDistrictName { get; init; }
        public string? PanNo { get; init; }
    }

    public sealed class CaseRow
    {
        public int Id { get; init; }
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public int? CertificationStatus { get; init; }
        public string? CertificationBodyUserId { get; init; }
        public string? DesktopAssessorId { get; init; }
        public string? SiteAssessorId { get; init; }
        public string? CoAssessorId { get; init; }
        public DateTime? AssessmentDate { get; init; }
        public DateTime? CertificationStatusDate { get; init; }
        public string? DaCertificateNo { get; init; }
        public string? PUnitName { get; init; }
        public string? PStateName { get; init; }
    }

    public sealed class CoConsultantRow
    {
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public string? CoAssessorId { get; init; }
    }

    public sealed class CountRow
    {
        public string? UserId { get; init; }
        /// <summary>The level (the counts of a limited login only).</summary>
        public string? Level { get; init; }
        public int Cases { get; init; }
    }

    public sealed class NameRow
    {
        public string? UserId { get; init; }
        public string? UserName { get; init; }
        public int? RoleId { get; init; }
    }

    public sealed class AreaRow
    {
        public string? UserId { get; init; }
        public string? Kind { get; init; }
        public string? Value { get; init; }
        public string? Name { get; init; }
    }

    public sealed class AllowRow
    {
        public string? UserId { get; init; }
        public bool? Allow { get; init; }
    }

    public sealed class RatingRow
    {
        public decimal? Overall { get; init; }
        public DateTime RatingMonth { get; init; }
    }

    /// <summary>The text of a search as a LIKE pattern between % signs, its wildcards escaped with \.</summary>
    public static string Like(string text) =>
        "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[") + "%";
}
