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
    /// <param name="AgencyDeclined">2026-12-24 (agency audit, zedv3 ZEDM000025): the agency (or consultant organisation) rejected the
    /// allotment (MsmeCertifications.ReasonForRejection): the case waits for the ZED team to allot it again, not for the agency.</param>
    /// <param name="AssessorDeclined">2026-12-24: the desktop assessor rejected it (DesktopReasonForRejection): the agency re-allots it.</param>
    public readonly record struct CaseFacts(int Status, bool DocumentsIn, string? Agency, string? DesktopAssessor, string? SiteAssessor, int? NcRoundStatus,
        bool AgencyDeclined = false, bool AssessorDeclined = false)
    {
        /// <summary>The allotment the agency declined is still open: no assessor was given since (a re-allotment clears the reason).</summary>
        public bool WaitsForZedTeam => AgencyDeclined && (Status is 1 or 2 or 3 ? Id(DesktopAssessor) is null : Status is 6 or 8 && Id(SiteAssessor) is null);
    }

    private static string? Id(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>The owner of an open case of the main or the Surveillance portal; null for a status the TAT does not time.</summary>
    public static Owner? Assessment(PortalSystem system, CaseFacts f)
    {
        var agency = new Owner(Agency, Id(f.Agency));
        Owner AssessorOr(string? id) => Id(id) is { } a ? new Owner(Assessor, a) : agency;
        if (f.WaitsForZedTeam) return new Owner(OperationAdmin, null);            // declined by the agency: to allot again
        if (f.AssessorDeclined && f.Status is 1 or 2) return agency;              // declined by the assessor: the agency re-allots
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
        if (f.WaitsForZedTeam) return new Owner(OperationAdmin, null);            // declined by the organisation: to allot again
        return f.Status switch
        {
            1 => new Owner(OperationAdmin, null),                                 // the consulting organisation to allot
            8 or 15 => co,                                                        // consultants to allot; its quality check
            9 or 13 => Id(f.SiteAssessor) is { } c ? new Owner(Consultant, c) : co,
            16 => new Owner(Msme, null),                                          // the unit to accept the deliverables
            _ => null,
        };
    }

    /// <summary>
    /// 2026-12-15 (approved TAT dashboard v3): who usually holds a status (the journey's owner chip when no case is at it; a case's own
    /// owner may differ, e.g. a main case at status 1 is the unit's until its documents are in).
    /// </summary>
    public static string StageOwner(string module, string status) => module switch
    {
        TatDashboardData.Handholding => status switch
        {
            "1" => OperationAdmin,
            "8" or "15" => Co,
            "9" or "13" => Consultant,
            _ => Msme,
        },
        TatDashboardData.Incentives => status switch
        {
            WithAgency or OnsiteWithAgency or Qc => IncentiveAgency,
            WithAssessor or Verifying or OnsiteWithAssessor or OnsiteVisit => Officer,
            Correction => Msme,
            Approved => Dfo,
            _ => OperationAdmin,
        },
        TatDashboardData.Surveillance when status is "1" => Assessor,
        _ => status switch
        {
            "1" or "4" or "14" => Msme,
            "2" or "3" or "8" or "9" or "13" => Assessor,
            _ => Agency,
        },
    };

    /// <summary>
    /// 2026-12-15: the person answerable for a status, by slot: "desk" (the case's desktop assessor / verification officer) or "site"
    /// (its site assessor, onsite officer, the handholding consultant); null when an agency, a team or the unit holds it.
    /// </summary>
    public static string? PersonSlot(string module, string status) => StageOwner(module, status) is Assessor or Consultant or Officer
        ? module switch
        {
            TatDashboardData.Handholding => "site",
            TatDashboardData.Incentives => status is OnsiteWithAssessor or OnsiteVisit ? "site" : "desk",
            _ => status is "1" or "2" or "3" ? "desk" : "site",
        }
        : null;

    /// <summary>
    /// 2026-12-25 (approved role dashboards, "Who has the open cases"): the holder of an open case in the page's groups: "agency" (an
    /// agency or organisation), "desktop" and "site" (the assessors or officers by their part), "consultant", "admin" (the ZED team), "dfo"
    /// or "unit". Null when nobody in the view holds it.
    /// </summary>
    public static string? HolderOf(string module, string status, string ownerType) => ownerType switch
    {
        Agency or Co or IncentiveAgency => HeldByAgency,
        Consultant => HeldByConsultant,
        Assessor or Officer => (PersonSlot(module, status) ?? (status == "4" ? "desk" : "site")) == "desk" ? HeldByDesktop : HeldBySite,
        OperationAdmin => HeldByAdmin,
        Dfo => HeldByDfo,
        Msme => HeldByUnit,
        _ => null,
    };

    public const string HeldByAgency = "agency";
    public const string HeldByDesktop = "desktop";
    public const string HeldBySite = "site";
    public const string HeldByConsultant = "consultant";
    public const string HeldByAdmin = "admin";
    public const string HeldByDfo = "dfo";
    public const string HeldByUnit = "unit";

    /// <summary>The holders in the page's order.</summary>
    public static readonly IReadOnlyList<string> Holders = [HeldByAgency, HeldByDesktop, HeldBySite, HeldByConsultant, HeldByAdmin, HeldByDfo, HeldByUnit];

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
