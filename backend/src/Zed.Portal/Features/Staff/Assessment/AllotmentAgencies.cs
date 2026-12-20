using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Person = Zed.Portal.Features.Staff.Assessment.AssessmentAllotmentController.Person;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// The agencies a unit's level may be allotted to: the Master Admin's Allot pop-up (<see cref="AssessmentAllotmentController"/>)
/// and the automatic re-allotment after an agency's rejection (<see cref="AgencyRejections"/>, 2026-11-19) offer the same ones:
/// SP_ASSESSMENT_AGENCIES_TO_ALLOT (active, the unit's states and NIC sectors), the level's verification, the unit's kind
/// (Manufacturing / Services), not disabled for the level (main), on Surveillance never the certifying agency, with each
/// agency's purchase order state (a used-up PO stops its allotment).
/// </summary>
internal static class AllotmentAgencies
{
    /// <summary>The agencies of main's records of this level of the unit: the agency that certified it (2026-11-19).</summary>
    internal const string CertifyingAgenciesSql =
        "SELECT DISTINCT LTRIM(RTRIM(CertificationBodyUserId)) AS UserId FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND LTRIM(RTRIM(ISNULL(CertificationBodyUserId, ''))) <> '';";

    private sealed record AgencyIdRow(string? UserId);

    private static async Task<HashSet<string>> CertifyingAgenciesAsync(ISqlExecutor db, string zedId, string level, CancellationToken ct) =>
        (await db.QuerySqlAsync<AgencyIdRow>(CertifyingAgenciesSql, new { ZedId = zedId, Certification = level }, ct))
            .Select(r => r.UserId?.Trim() ?? "").Where(u => u.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static async Task<IReadOnlyList<Person>> ForAsync(ISqlExecutor db, PortalHost host, string zedId, string level, ILogger log, CancellationToken ct)
    {
        var rows = (await db.QueryProcMultipleAsync("SP_ASSESSMENT_AGENCIES_TO_ALLOT", new { ZedId = zedId }, ct))[0];
        // Bronze surveillance goes only to agencies allowed for it (the old Allot page filtered on AllowBronzeSurveillance).
        // 2026-11-08: a V4 level assessed at the desktop only goes to desktop-verification agencies, as Bronze.
        string[] columns = [level == "Bronze" ? (host.System == PortalSystem.Surveillance ? "AllowBronzeSurveillance" : "DesktopVerification")
            : LevelRegistry.IsDesktop(level) ? "DesktopVerification" : "SiteVerification"];
        // 2026-11-25 (the user: Bronze set to Onsite only, no agency has onsite permission, yet every agency was offered): on main
        // the level's flow (Admin → Certification Levels) decides: a flow with a visit (Remote or Onsite, alone or after the desktop
        // step) needs Remote/Onsite (SiteVerification), as Silver and Gold always did; Desktop only needs Desktop verification.
        // 2026-11-27: the unit's case keeps the flow it started with (migration 0117): a re-allotment follows the case's flow.
        if (host.System == PortalSystem.Main) columns = FlowColumns(await CertLevels.CaseFlows.FlowAsync(db, zedId, level, log, ct));
        // 2026-12-18 (Admin review; the user: "follow the admin as set"): a surveillance round by its own steps (ZED_SURVEILLANCE 0215:
        // the Admin's surveillance mode when it was paid): a visit (Remote / Onsite, Bronze too) needs Remote/Onsite agencies; only a
        // round begun on the old desktop steps keeps the Bronze surveillance (or desktop verification) agencies.
        if (host.System == PortalSystem.Surveillance)
            columns = [await CertLevels.CaseFlows.StoredAsync(db, zedId, level, log, ct) == CertLevels.LevelFlows.Desktop
                ? (level == "Bronze" ? "AllowBronzeSurveillance" : "DesktopVerification") : "SiteVerification"];
        // V4: only agencies that assess the unit's kind (Manufacturing / Services; not set = no limit). 2026-12-20 (the user, migration
        // 0258): on main and surveillance that sector is narrowed by the sector of the Master Admin who created the agency.
        var category = await Users.UserSectorActivity.UnitCategoryAsync(db, zedId, log, ct);
        var activities = host.System is PortalSystem.Main or PortalSystem.Surveillance
            ? await Users.UserSectorActivity.AgenciesAsync(db, log, ct)
            : await Users.UserSectorActivity.ByRoleAsync(db, (int)UserRole.Agency, log, ct);
        // V4 (2026-11-08): not the agencies the Master Admin disabled this level for (Silver, Gold, ZED-X; Bronze is in the procedure).
        var disabled = host.System == PortalSystem.Main ? await Users.AgencyLevels.DisabledAsync(db, level, log, ct)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 2026-11-19 (the user): a surveillance round never goes to the agency that did the unit's certification assessment
        // (the automatic allotment leaves it out too: ZED_SURVEILLANCE SP_V4_SURVEILLANCE_NEXT_AGENCY, migration 0102).
        if (host.System == PortalSystem.Surveillance)
            disabled.UnionWith(await CertifyingAgenciesAsync(db, zedId, level, ct));
        // 2026-11-27 (the owner: the manual list as the automatic allotment): on main, not an agency whose states or NIC sectors leave the
        // unit out (AgencyUserStates / UserNicSectors; none listed = every one), at every level. The procedure's Bronze list skipped
        // this check (its other levels already had it).
        if (host.System == PortalSystem.Main)
            disabled.UnionWith(await OutsideAreaAsync(db, zedId, log, ct));
        // 2026-12-20 (the user: "If owner is not there, then how can employee work?", migration 0259): never an agency whose creator
        // (the Master Admin above it) is disabled or blocked, or whose sector, plant states or levels leave the case out.
        // Handholding (migration 0260): a Consultant Organisation by its creator, the Consultancy Master Admin (ZED_CONSULTANT's
        // functions): the unit's own pick at milestone 1 aside, the round robin, the rejection and lapse re-allotments and the
        // Master Admin's Allot list all come here.
        if (host.System is PortalSystem.Main or PortalSystem.Surveillance or PortalSystem.Consultancy)
            disabled.UnionWith(await Users.OwnerChain.OutsideAsync(db, (int)UserRole.Agency, zedId, level, log, ct));
        // 2026-12-04 (agency acceptance window, migration 0136): never an agency that let the unit's level lapse (did not accept or
        // reject it in time), in the Master Admin's list as in the automatic re-allotment.
        if (AgencyAcceptance.Supported(host.System))
            disabled.UnionWith(await AgencyAcceptance.LapsedAgenciesAsync(db, zedId, level, log, ct));
        // 2026-12-14 (the user: the agency that rejected the case was still in the Master Admin's Re-allot list): never an agency that
        // rejected the unit's level, as the automatic re-allotment after a rejection (RejectedAgencies, migrations 0103 / 0122).
        disabled.UnionWith(await AgencyRejections.RejectedAgenciesAsync(db, zedId, level, log, ct));
        // 2026-11-18 (expenditure monitoring): each agency's PO for the level; a used-up PO stops its allotment (main, Consultancy).
        var (poRows, poFailed) = await Expenditure.PoLimits.ReadStatusAsync(db, host, null, level, log, ct);
        var po = poRows.ToDictionary(s => s.PartyId, StringComparer.OrdinalIgnoreCase);
        // 2026-12-11 (the user): and, while the Admin's rule is on, an agency without a PO for the level is not allotted it either.
        var poRequired = await Expenditure.PoLimits.RequiredAsync(db, host, log, ct);
        var levelName = LevelRegistry.NameOf(level);
        return rows.Where(r => columns.All(c => AllotmentLists.Flag(r, c)) && !disabled.Contains(r.Text("UserId").Trim()))
            .Select(r =>
            {
                var id = r.Text("UserId");
                var s = po.GetValueOrDefault(id.Trim());
                var noPo = poRequired && s?.HasPo != true;
                // 2026-12-13 (code review): the POs could not be read: held back with "try again", not "has no purchase order".
                return new Person(id, r.Text("UserName"), activities.GetValueOrDefault(id), PoStopped: s?.Stopped == true || noPo,
                    PoMessage: s?.Stopped == true ? Expenditure.PoLimits.StoppedMessage(s, r.Text("UserName"), levelName)
                        : noPo && poFailed ? Expenditure.PoLimits.NotCheckedMessage
                        : noPo ? Expenditure.PoLimits.NoPoMessage(r.Text("UserName"), levelName) : null,
                    PoLeft: s?.HasPo == true ? s.Left : null);
            })
            .Where(p => Users.UserSectorActivity.Serves(p.SectorActivity, category))
            .ToList();
    }

    /// <summary>The agencies with states or NIC sectors set that do not cover the unit's plant state or sector (as FN_V4_AGENCY_ELIGIBLE).</summary>
    internal const string OutsideAreaSql = """
        SELECT LTRIM(RTRIM(U.UserId)) AS UserId FROM dbo.Users U
        CROSS APPLY (SELECT TOP (1) PStateName, SUBSTRING(LTRIM(TwoDigitActivity), 1, 2) AS Sector FROM dbo.Msme WHERE ZedId = @ZedId) M
        WHERE U.RoleId = 2
          AND ((EXISTS (SELECT 1 FROM dbo.AgencyUserStates A WHERE A.UserId = U.UserId AND A.RoleId = 2)
                AND NOT EXISTS (SELECT 1 FROM dbo.AgencyUserStates A WHERE A.UserId = U.UserId AND A.RoleId = 2 AND LTRIM(RTRIM(A.States)) = LTRIM(RTRIM(M.PStateName))))
            OR (EXISTS (SELECT 1 FROM dbo.UserNicSectors S WHERE S.UserId = U.UserId AND S.RoleId = 2)
                AND NOT EXISTS (SELECT 1 FROM dbo.UserNicSectors S WHERE S.UserId = U.UserId AND S.RoleId = 2 AND LTRIM(RTRIM(S.NicSectorCode)) = M.Sector)));
        """;

    private static async Task<HashSet<string>> OutsideAreaAsync(ISqlExecutor db, string zedId, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<AgencyIdRow>(OutsideAreaSql, new { ZedId = zedId }, ct))
                .Select(r => r.UserId?.Trim() ?? "").Where(u => u.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Agency states / sectors of {ZedId} not read: no agency left out for them", zedId);
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>The agency permission a level of this flow needs: SiteVerification when it has a visit, else DesktopVerification.</summary>
    internal static string[] FlowColumns(string flow) =>
        CertLevels.LevelFlows.ModesOf(flow).Any(m => m is 'R' or 'O') ? ["SiteVerification"] : ["DesktopVerification"];

    /// <summary>
    /// The allotment itself, once the agency is known to be allowed: SP_ASSESSMENT_ALLOT_TO_AGENCY (its MsmeHistory line), on main
    /// the desktop skip of Remote only / Onsite only levels (migration 0074), and the allotment mail. Shared by the Master Admin's
    /// Allot (<see cref="AssessmentAllotmentController"/>) and the handholding milestone 1 allotment after the payment
    /// (Payments.Consultancy.HandholdingAutoAllotment, 2026-11-21), so both leave the same statuses, history and mail. A failure of
    /// the procedure throws (nothing was allotted); a later step that fails is logged, the unit stays allotted.
    /// </summary>
    internal static async Task AllotAsync(ISqlExecutor db, PortalHost host, DesktopAssessmentEmails emails, string zedId, string level, string agencyUserId,
        ILogger log, CancellationToken ct)
    {
        await db.ExecuteProcAsync("SP_ASSESSMENT_ALLOT_TO_AGENCY",
            new { ZedId = zedId, Certification = level, CertificationBodyUserId = agencyUserId }, ct);
        try
        {
            // 2026-11-14: Remote only / Onsite only levels go straight to the agency's SA allotment (migration 0074).
            if (host.System == PortalSystem.Main) await DesktopSkip.TryAsync(db, zedId, level, log, ct);
            await emails.SendAsync(DesktopAssessmentEmails.Kind.AllottedToAgency, zedId, level, null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The unit is allotted: a later step that fails is logged, not reported as a refusal.
            log.LogError(ex, "After allotting {ZedId} {Certification}: the desktop skip or the mail failed", zedId, level);
        }
    }
}
