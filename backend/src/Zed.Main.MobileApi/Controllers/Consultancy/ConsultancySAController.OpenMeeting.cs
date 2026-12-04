using Dapper;
using Zed.Core.Data;
using Zed.Main.MobileApi.Models.Consultancy;

namespace Zed.Main.MobileApi.Controllers.Consultancy;

/// <summary>
/// 2026-12-04 (the product owner: "Follow the same design and rule as per ZED SA mobile app for both opening meeting and
/// closing meeting"): the consultant's opening meeting needs its photo, its remarks and at least one participant from the
/// unit; the allotted consultants (lead and co-consultants) are always participants, added in front when the app left them
/// out. The same rule as SAController.OpenMeeting.cs for the assessor app.
/// </summary>
public sealed partial class ConsultancySAController
{
    public const string OpenMeetingNoPhoto = "Please capture the opening meeting photo.";
    public const string OpenMeetingNoRemarks = "Please enter the opening meeting remarks.";
    public const string OpenMeetingNoUnitParticipant = "Please add at least one participant from the unit (besides the consultants).";

    /// <summary>The allotted lead consultant and co-consultants of the current milestone with their names (dbo.Users.UserName).</summary>
    public const string MeetingTeamSql = """
        SELECT 1 AS Lead, U.UserName FROM dbo.MsmeCertifications M
        CROSS APPLY (SELECT TOP (1) UserName FROM dbo.Users WHERE UserId = M.SiteAssessorId) U
        WHERE M.ZedId = @ZedId AND M.Certification = @Certification AND M.SiteAssessorId IS NOT NULL AND M.SaCertificateNo IS NULL
        UNION ALL
        SELECT 0, U.UserName FROM dbo.AllotedCoAssessors A
        INNER JOIN dbo.MsmeCertifications M ON M.ZedId = A.ZedId AND M.Certification = A.Certification AND M.NcCount = A.NcCount
        CROSS APPLY (SELECT TOP (1) UserName FROM dbo.Users WHERE UserId = A.CoAssessorId) U
        WHERE M.ZedId = @ZedId AND M.Certification = @Certification AND M.SiteAssessorId IS NOT NULL AND M.SaCertificateNo IS NULL;
        """;

    public sealed class MeetingTeamRow
    {
        public int Lead { get; init; }
        public string? UserName { get; init; }
    }

    /// <summary>The team as participants (name, designation), lead first.</summary>
    private async Task<IReadOnlyList<Participant>> MeetingTeamAsync(string zedId, string certification, CancellationToken ct)
    {
        var rows = await db.QuerySqlAsync<MeetingTeamRow>(MeetingTeamSql, new
        {
            ZedId = new DbString { Value = zedId.Trim(), IsAnsi = true, Length = 50 },
            Certification = new DbString { Value = certification.Trim(), IsAnsi = true, Length = 50 },
        }, ct);
        return rows
            .Where(r => !string.IsNullOrWhiteSpace(r.UserName))
            .OrderByDescending(r => r.Lead)
            .Select(r => new Participant { name = r.UserName!.Trim(), designation = r.Lead == 1 ? "Lead Consultant" : "Consultant" })
            .GroupBy(p => NameKey(p.name))
            .Select(g => g.First())
            .ToList();
    }

    internal static string NameKey(string? name) => string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    /// <summary>
    /// The refusal for an incomplete opening meeting, or null; <paramref name="participants"/> comes back with any missing
    /// team member added in front.
    /// </summary>
    internal static string? CheckOpenMeeting(SubmitAssessmentRequest request, IReadOnlyList<Participant> team, out List<Participant> participants)
    {
        var sent = (request.startParticipants ?? []).Where(p => !string.IsNullOrWhiteSpace(p.name)).ToList();
        var teamKeys = team.Select(a => NameKey(a.name)).ToHashSet();
        participants = [.. team.Where(a => !sent.Any(p => NameKey(p.name) == NameKey(a.name))), .. sent];
        if (!(request.assessmentPhotos ?? []).Any(p => !string.IsNullOrEmpty(p.photo))) return OpenMeetingNoPhoto;
        if (string.IsNullOrWhiteSpace(request.inputComment)) return OpenMeetingNoRemarks;
        if (!sent.Any(p => !teamKeys.Contains(NameKey(p.name)))) return OpenMeetingNoUnitParticipant;
        return null;
    }
}
