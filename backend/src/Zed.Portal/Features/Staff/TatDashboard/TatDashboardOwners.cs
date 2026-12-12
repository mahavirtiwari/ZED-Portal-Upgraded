using Zed.Core.Http;
using static Zed.Portal.Features.Incentives.SchemeApplications;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-03 (approved TAT dashboard): who holds an open case now, from its status and the people on it. The owner types of
/// "Who is holding the case"; <see cref="Msme"/> is "Waiting on MSME" (NC reply pending, basic information or documents pending,
/// sent back to the unit for correction, deliverables to accept), counted apart from the ZED side's delays.
/// </summary>
public static class TatDashboardOwners
{
    public const string Agency = "agency";
    public const string Assessor = "assessor";
    public const string Co = "co";
    public const string Consultant = "consultant";
    public const string IncentiveAgency = "incentive-agency";
    public const string Officer = "verification-officer";
    public const string OperationAdmin = "operation-admin";
    /// <summary>The MSME DFO's payment of an approved incentive (NEFT).</summary>
    public const string Dfo = "dfo";
    public const string Msme = "msme";

    /// <summary>The owner types in the page's order.</summary>
    public static readonly IReadOnlyList<string> Types = [Agency, Assessor, Co, Consultant, IncentiveAgency, Officer, OperationAdmin, Dfo, Msme];

    /// <summary>2026-12-12: the owner types a module's cases can have (the Owner filter offers only these for the module chosen).</summary>
    public static IReadOnlyList<string> TypesOf(string module) => module switch
    {
        TatDashboardData.Handholding => [Co, Consultant, OperationAdmin, Msme],
        TatDashboardData.Incentives => [IncentiveAgency, Officer, OperationAdmin, Dfo, Msme],
        _ => [Agency, Assessor, OperationAdmin, Msme],
    };

    /// <summary>Owner types that have a named person or organisation (the others are a team or the unit).</summary>
    public static bool IsNamed(string type) => type is Agency or Assessor or Co or Consultant or IncentiveAgency or Officer;

    /// <summary>The owner (type and Users.UserId; the id null when nobody is named) of a case.</summary>
    public readonly record struct Owner(string Type, string? Id);

    /// <summary>The people on an assessment, surveillance or handholding case (MsmeCertifications).</summary>
    /// <param name="DocumentsIn">The unit submitted its basic information and documents (MsmeHistory BasicInfoStatus).</param>
    /// <param name="NcRoundStatus">Nc{NcCount}Status: 1 raised, 2 answered by the MSME.</param>
    public readonly record struct CaseFacts(int Status, bool DocumentsIn, string? Agency, string? DesktopAssessor, string? SiteAssessor, int? NcRoundStatus);

    private static string? Id(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>The owner of an open case of the main or the Surveillance portal; null for a status the TAT does not time.</summary>
    public static Owner? Assessment(PortalSystem system, CaseFacts f)
    {
        var agency = new Owner(Agency, Id(f.Agency));
        Owner AssessorOr(string? id) => Id(id) is { } a ? new Owner(Assessor, a) : agency;
        if (system == PortalSystem.Surveillance && f.Status is 1 or 2 or 3)
            return AssessorOr(f.DesktopAssessor);   // allotted to the agency (1) and with its desktop assessor (2, 3)
        return f.Status switch
        {
            1 when !f.DocumentsIn => new Owner(Msme, null),                       // basic information and documents pending
            1 when Id(f.Agency) is null => new Owner(OperationAdmin, null),       // to allot to an agency
            1 => agency,                                                          // the agency to accept
            2 or 3 => AssessorOr(f.DesktopAssessor),
            4 => f.NcRoundStatus == 2 ? AssessorOr(f.DesktopAssessor) : new Owner(Msme, null),
            5 or 6 or 15 => agency,                                               // quality check; the site assessment to allot
            8 or 9 or 13 => AssessorOr(f.SiteAssessor),
            14 => f.NcRoundStatus == 2 ? AssessorOr(f.SiteAssessor) : new Owner(Msme, null),
            _ => null,
        };
    }

    /// <summary>The owner of an open handholding milestone (Consultancy); null for a status the TAT does not time.</summary>
    public static Owner? Handholding(CaseFacts f)
    {
        var co = new Owner(Co, Id(f.Agency));
        return f.Status switch
        {
            1 => new Owner(OperationAdmin, null),                                 // the consulting organisation to allot
            8 or 15 => co,                                                        // consultants to allot; its quality check
            9 or 13 => Id(f.SiteAssessor) is { } c ? new Owner(Consultant, c) : co,
            16 => new Owner(Msme, null),                                          // the unit to accept the deliverables
            _ => null,
        };
    }

    /// <summary>The owner of an open incentive application; null for a final or unknown status.</summary>
    public static Owner? Incentive(string status, string? agency, string? officer, string? onsiteAgency, string? onsiteOfficer)
    {
        var desk = new Owner(IncentiveAgency, Id(agency));
        var onsite = new Owner(IncentiveAgency, Id(onsiteAgency));
        return status switch
        {
            Submitted or OnsiteAllot or OnHold => new Owner(OperationAdmin, null),
            WithAgency => desk,
            WithAssessor or Verifying => Id(officer) is { } o ? new Owner(Officer, o) : desk,
            Correction => new Owner(Msme, null),
            OnsiteWithAgency => onsite,
            OnsiteWithAssessor or OnsiteVisit => Id(onsiteOfficer) is { } o2 ? new Owner(Officer, o2) : onsite,
            Qc => Id(onsiteAgency) is not null ? onsite : desk,
            Approved => new Owner(Dfo, null),
            _ => null,
        };
    }
}
