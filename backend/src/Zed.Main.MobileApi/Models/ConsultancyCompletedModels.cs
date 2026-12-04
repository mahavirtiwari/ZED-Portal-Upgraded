using Zed.Core.Mobile;
using SaTeamMember = Zed.Main.MobileApi.Models.Assessor.SaTeamMember;

// 2026-12-04: SA/CompletedCases of the redesigned consultant app (the "Completed" list of My cases, paged on the server).
// New in V4: only the new app sends and reads these. Dates are ISO text ("2026-05-04T10:00:00", server time).
#pragma warning disable IDE1006 // lower-case names are the app's contract
namespace Zed.Main.MobileApi.Models.Consultancy;

/// <summary>
/// SA/CompletedCases: one page of the signed-in consultant's completed milestones. <see cref="offset"/> wins over
/// <see cref="page"/> (1 is the first); <see cref="search"/> is a ZED ID or unit name, <see cref="year"/> the year of the
/// completed date, <see cref="level"/> Bronze, Silver, Gold or ZEDX.
/// </summary>
public sealed class ConsultantCompletedRequest
{
    public string? saId { get; set; }
    public int? page { get; set; }
    public int? offset { get; set; }
    public string? search { get; set; }
    public int? year { get; set; }
    public string? level { get; set; }
    public DeviceInfo? deviceInfo { get; set; }
}

public sealed class ConsultantCompletedResponse : ServiceResponse
{
    /// <summary>The milestones matching the search and filters (all pages).</summary>
    public int total { get; set; }
    public int offset { get; set; }
    public int pageSize { get; set; }
    /// <summary>More pages after this one (offset + rows on this page below <see cref="total"/>).</summary>
    public bool hasMore { get; set; }
    /// <summary>The years that have a completed milestone of the consultant, newest first (first page only, else null).</summary>
    public List<int>? years { get; set; }
    public List<ConsultantCompletedCase>? cases { get; set; }
}

/// <summary>One completed milestone of the consultant (closing meeting done or later: status 13 and above).</summary>
public sealed class ConsultantCompletedCase
{
    public string? zedId { get; set; }
    public string? certificationType { get; set; }
    public string? levelName { get; set; }
    public string? enterpriseName { get; set; }
    public string? unitName { get; set; }
    public string? address { get; set; }
    public string? district { get; set; }
    public string? state { get; set; }
    public int milestone { get; set; }
    public string? milestoneLabel { get; set; }
    /// <summary>The visit's dates chosen at the allotment (BdsFromDate / BdsToDate), else the visit date.</summary>
    public string? visitFromDate { get; set; }
    public string? visitToDate { get; set; }
    public string? assessmentDate { get; set; }
    /// <summary>The milestone's status date (the last step: closing meeting, completed, accepted), else the visit date.</summary>
    public string? completedDate { get; set; }
    public int certificationStatus { get; set; }
    public string? stage { get; set; }
    public string? statusLabel { get; set; }
    /// <summary>"Lead" or "Co"; userType 1 / 2.</summary>
    public string? role { get; set; }
    public int userType { get; set; }
    /// <summary>The lead and the co-consultants of the milestone, with their names.</summary>
    public List<SaTeamMember>? team { get; set; }
    public List<MilestoneStep>? milestones { get; set; }
}
