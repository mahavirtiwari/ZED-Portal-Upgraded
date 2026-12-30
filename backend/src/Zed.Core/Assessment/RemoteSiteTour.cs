using System.Globalization;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-30 (the user on rule 59: "In applicant remote assessment, you have to show the site tour section also. Applicant has to
/// capture pictures for that site tour section as per the assessor instruction. And there will be some other also where maximum
/// pictures will be dumped"): the site tour of a remote assessment, certification and surveillance alike. The unit takes its
/// pictures in the ZED MSME app under the Admin's sections (<see cref="SiteTourSections"/>, those of the day the case was paid) or
/// under "Other pictures"; the assessor may add one on the website. They are dbo.SaPhotos rows of type SiteTour, as an onsite
/// tour's, with the section in the name; the file is SaPhotos/{ZedId}/{level}/SiteTour/{PhotoId}.jpg of the system's app folder.
/// </summary>
public static class RemoteSiteTour
{
    /// <summary>Pictures without a section ("Other pictures") of one tour.</summary>
    public const int MaxOther = 50;

    public const string OtherTitle = "Other pictures";

    /// <summary>The unit's case as the app's calls need it.</summary>
    public sealed class CaseRow
    {
        public int CertificationStatus { get; init; }
        public string? ModeOfAssessment { get; init; }
        public string? SiteAssessorId { get; init; }
        public int JoinRoomStatus { get; init; }
        /// <summary>Surveillance (migration 0075): the round is an onsite visit.</summary>
        public string? AssessmentVisit { get; init; }
        public DateTime? AssessmentDate { get; init; }
    }

    /// <summary>The unit's latest case of the level. AssessmentVisit is the surveillance database's.</summary>
    public static string CaseSql(bool surveillance) =>
        "SELECT TOP (1) ISNULL(c.CertificationStatus, 0) AS CertificationStatus, c.ModeOfAssessment, NULLIF(LTRIM(RTRIM(c.SiteAssessorId)), '') AS SiteAssessorId, " +
        "CAST(ISNULL(TRY_CAST(c.JoinRoomStatus AS int), 0) AS int) AS JoinRoomStatus, " + (surveillance ? "c.AssessmentVisit" : "CAST(NULL AS varchar(20))") + " AS AssessmentVisit, " +
        "CAST(c.AssessmentDate AS datetime) AS AssessmentDate FROM dbo.MsmeCertifications c WHERE c.ZedId = @ZedId AND c.Certification = @Certification ORDER BY c.Id DESC;";

    /// <summary>
    /// Whether the unit may send pictures now: a remote assessment allotted and not final-submitted, which the lead assessor has
    /// started (certification: Start Assessment on the website; surveillance has no such step: from the day of the assessment).
    /// </summary>
    public static bool IsOpen(CaseRow? c, bool surveillance, DateTime today)
    {
        if (c is null || c.SiteAssessorId is null || c.CertificationStatus is < 9 or > 13) return false;
        if (surveillance)
            return !string.Equals(c.AssessmentVisit?.Trim(), "Onsite", StringComparison.OrdinalIgnoreCase) && (c.AssessmentDate is null || c.AssessmentDate.Value.Date <= today.Date);
        return string.Equals(c.ModeOfAssessment?.Trim(), "Remote Assessment", StringComparison.OrdinalIgnoreCase) && c.JoinRoomStatus == 1;
    }

    /// <summary>A new picture of the tour. @AssessorId is null for one the unit took. A picture sent twice is written once.</summary>
    public const string InsertSql = """
        INSERT INTO dbo.SaPhotos (ZedId, Certification, PhotoId, Name, TimeStamp, Latitude, Longitude, PhotoType, AssessorId, NcCount, Photo)
        SELECT @ZedId, @Certification, @PhotoId, @Name, @TimeStamp, @Latitude, @Longitude, 'SiteTour', @AssessorId, 0,
            CONCAT((SELECT TOP (1) UrlName FROM dbo.UrlsMasterData), '/', @Folder, '/SaPhotos/', @ZedId, '/', @Certification, '/SiteTour/', @PhotoId, '.jpg')
        WHERE NOT EXISTS (SELECT 1 FROM dbo.SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND PhotoType = 'SiteTour' AND PhotoId = @PhotoId);
        """;

    public static Task<int> InsertAsync(ISqlExecutor db, string zedId, string level, string photoId, string name, string? timeStamp, string? latitude, string? longitude,
        string? assessorId, string folder, CancellationToken ct) =>
        db.ExecuteSqlAsync(InsertSql, new
        {
            ZedId = YesEvidenceRule.Ansi(zedId), Certification = YesEvidenceRule.Ansi(level), PhotoId = YesEvidenceRule.Ansi(photoId), Name = YesEvidenceRule.Ansi(name, 200),
            TimeStamp = YesEvidenceRule.Ansi(timeStamp), Latitude = YesEvidenceRule.Ansi(latitude), Longitude = YesEvidenceRule.Ansi(longitude),
            AssessorId = YesEvidenceRule.Ansi(assessorId), Folder = YesEvidenceRule.Ansi(folder),
        }, ct);

    /// <summary>
    /// The name a picture is stored under ("3. Utilities - DG set"; one without a section: its own name, else "Other pictures"),
    /// or why it is refused: an unknown section, or one that already has its maximum.
    /// </summary>
    public static (string? Name, string? Problem) NameFor(IReadOnlyList<SiteTourSection> sections, IReadOnlyList<SiteTourSections.PhotoRow> stored, string? section, string? comment)
    {
        if (string.IsNullOrWhiteSpace(section))
        {
            var other = stored.Count(p => SiteTourSections.SectionOfName(sections, p.Name) is null);
            return other >= MaxOther ? (null, $"\"{OtherTitle}\" can have at most {MaxOther} pictures.")
                : (string.IsNullOrWhiteSpace(comment) ? OtherTitle : comment.Trim(), null);
        }
        if (SiteTourSections.Find(sections, section) is not { } found) return (null, "This section is not in the site tour any more. Please open the site tour again.");
        var count = SiteTourSections.Count(sections, stored.Select(p => (p.PhotoId, p.Name))).GetValueOrDefault(found.Id);
        return count >= found.Max ? (null, $"\"{found.Title}\" can have at most {found.Max} picture{(found.Max == 1 ? "" : "s")}.")
            : (SiteTourSections.Name(SiteTourSections.Label(sections, found), comment), null);
    }

    /// <summary>
    /// The final submit of a remote assessment waits for the minimum pictures of every section (the user: "Every minimum picture
    /// should be captured, then only the final submit will be done"); null when they are there or the level has no section.
    /// </summary>
    public static string? SubmitProblem(IReadOnlyList<SiteTourSection> sections, IEnumerable<SiteTourSections.PhotoRow> stored)
    {
        var counts = SiteTourSections.Count(sections, stored.Select(p => (p.PhotoId, p.Name)));
        var missing = SiteTourSections.Missing(sections, counts);
        return missing.Count == 0 ? null
            : "The site tour needs more pictures before the final submit: " + string.Join(", ", missing.Select(s =>
                $"\"{s.Title}\" ({counts.GetValueOrDefault(s.Id).ToString(CultureInfo.InvariantCulture)} of {s.Min})")) +
              ". Please ask the unit to take them in the ZED MSME app, or add them on the Site Tour tab.";
    }
}
