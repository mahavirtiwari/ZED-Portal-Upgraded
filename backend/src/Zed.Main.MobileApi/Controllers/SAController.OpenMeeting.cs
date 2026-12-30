using Dapper;
using Zed.Core.Assessment;
using Zed.Main.MobileApi.Models.Assessor;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-11-30 (the product owner, after ZEDM000016 Bronze went onsite without an opening meeting photo and with only an assessor
/// as participant): the opening meeting needs its photo, its remarks and at least one participant from the unit; the allotted
/// assessors are always participants (added when the app left them out). Same rule for the surveillance build (same controller).
/// </summary>
public sealed partial class SAController
{
    public const string OpenMeetingNoPhoto = "Please capture the opening meeting photo.";
    public const string OpenMeetingNoRemarks = "Please enter the opening meeting remarks.";
    public const string OpenMeetingNoUnitParticipant = "Please add at least one participant from the unit (besides the assessors).";

    /// <summary>
    /// 2026-12-30 (rule 62): a unit without site tour sections has no site tour, so the checklist of the closing meeting does not ask
    /// for its photos (the standard item "Photos are taken for every site tour section.").
    /// </summary>
    internal static IReadOnlyList<ChecklistItem> WithoutTour(IReadOnlyList<SiteTourSection> sections, IReadOnlyList<ChecklistItem> asked) =>
        sections.Count > 0 ? asked : asked.Where(i => !(i.Id == "photos" && i.Text.Contains("site tour", StringComparison.OrdinalIgnoreCase))).ToList();

    public const string CloseMeetingNoComment = "Please enter the closing meeting comments.";
    public const string FinalSubmitNoComment = "Please enter your final comments.";

    /// <summary>
    /// 2026-12-30 (rule 54, the user: "Opening meeting and closing meeting [comments] should always be mandatory"): the refusal of a
    /// closing meeting (lead) or final submission (co) without its comments, or null. Shared with the consultancy build.
    /// </summary>
    internal static string? CheckEndComment(string? comment, bool co) =>
        !string.IsNullOrWhiteSpace(comment) ? null : co ? FinalSubmitNoComment : CloseMeetingNoComment;

    /// <summary>The allotted assessors of the case with their names (dbo.Users.UserName, as the app's login shows them).</summary>
    public const string MeetingAssessorsSql = """
        SELECT TOP (1) C.SiteAssessorId, L.UserName AS LeadName, C.CoAssessorId, O.UserName AS CoName
        FROM dbo.MsmeCertifications C
        OUTER APPLY (SELECT TOP (1) UserName FROM dbo.Users WHERE UserId = C.SiteAssessorId) L
        OUTER APPLY (SELECT TOP (1) UserName FROM dbo.Users WHERE UserId = C.CoAssessorId) O
        WHERE C.ZedId = @ZedId AND C.Certification = @Certification;
        """;

    internal sealed class MeetingAssessorsRow
    {
        public string? SiteAssessorId { get; init; }
        public string? LeadName { get; init; }
        public string? CoAssessorId { get; init; }
        public string? CoName { get; init; }
    }

    /// <summary>The assessors as participants (name, designation), lead first.</summary>
    private async Task<IReadOnlyList<Participant>> MeetingAssessorsAsync(string zedId, string certification, CancellationToken ct)
    {
        var row = (await db.QuerySqlAsync<MeetingAssessorsRow>(MeetingAssessorsSql, new
        {
            ZedId = new DbString { Value = zedId.Trim(), IsAnsi = true, Length = 50 },
            Certification = new DbString { Value = certification.Trim(), IsAnsi = true, Length = 50 },
        }, ct)).FirstOrDefault();
        var list = new List<Participant>();
        if (row is null) return list;
        if (!string.IsNullOrWhiteSpace(row.SiteAssessorId) && !string.IsNullOrWhiteSpace(row.LeadName))
            list.Add(new Participant { name = row.LeadName.Trim(), designation = "Lead Assessor" });
        if (!string.IsNullOrWhiteSpace(row.CoAssessorId) && !string.IsNullOrWhiteSpace(row.CoName))
            list.Add(new Participant { name = row.CoName.Trim(), designation = "Assessor" });
        return list;
    }

    internal static string NameKey(string? name) => string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    /// <summary>
    /// The refusal for an incomplete opening meeting, or null; <paramref name="participants"/> comes back with any missing assessor
    /// added in front.
    /// </summary>
    internal static string? CheckOpenMeeting(SubmitAssessmentRequest request, IReadOnlyList<Participant> assessors, out List<Participant> participants)
    {
        var sent = (request.startParticipants ?? []).Where(p => !string.IsNullOrWhiteSpace(p.name)).ToList();
        var assessorKeys = assessors.Select(a => NameKey(a.name)).ToHashSet();
        participants = [.. assessors.Where(a => !sent.Any(p => NameKey(p.name) == NameKey(a.name))), .. sent];
        if (!(request.assessmentPhotos ?? []).Any(p => !string.IsNullOrEmpty(p.photo))) return OpenMeetingNoPhoto;
        if (string.IsNullOrWhiteSpace(request.inputComment)) return OpenMeetingNoRemarks;
        if (!sent.Any(p => !assessorKeys.Contains(NameKey(p.name)))) return OpenMeetingNoUnitParticipant;
        return null;
    }
}
