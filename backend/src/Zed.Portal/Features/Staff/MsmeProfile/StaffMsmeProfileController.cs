using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Masters;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.MsmeProfile;

/// <summary>
/// Staff "View Profile" of a unit: port of MsmeController.Profile / GetProfileDetails (SP_ASSESSMENT_VIEW_PROFILE), which
/// all three legacy portals had and which V4's staff lists still opened on the old site. Served by every host (the
/// procedure is identical in the three databases).
/// <para>
/// Who may see a unit, as on the DA details page (<see cref="CertificationRecord.CanView"/>): MasterAdmin, SuperAdmin,
/// Ministry, CitizenFeedback and QC any unit; an agency only units allotted to it; an assessor only units it is desktop,
/// site or co-assessor of, from the allotment on (before accepting it too), including a rejected record of the unit (on
/// Consultancy also a co-consultant or technical expert of the allotment). The legacy action
/// only required a sign-in: Admin and StateCoordinator accounts could read any unit, and its procedure was the only check.
/// Only the fields of the old page are returned; the PAN is masked. The SuperAdmin can also edit the names, e-mail, unit
/// name and NIC codes (Main only, <see cref="Update"/>).
/// </para>
/// </summary>
[Route("api/staff/msme-profile")]
[StaffRoles(UserRole.MasterAdmin, UserRole.SuperAdmin, UserRole.Ministry, UserRole.CitizenFeedback, UserRole.QC, UserRole.Agency, UserRole.DesktopAssessor)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class StaffMsmeProfileController(ISqlExecutor db, PortalHost host, Zed.Core.Content.IContentBlockStore store, ILogger<StaffMsmeProfileController> log) : StaffApiController
{
    /// <summary>Unit fields of Views/Msme/Profile.cshtml (Msme).</summary>
    public static readonly string[] UnitFields =
    [
        "ZedId", "PUnitName", "PAddress", "PDistrictName", "PStateName", "PPin", "Activity", "TwoDigitActivity", "FourDigitActivity",
        "FiveDigitActivity", "IncorporationDate", "WhetherProdCommenced",
    ];

    /// <summary>Enterprise fields of the page (MsmeBasicInformation).</summary>
    public static readonly string[] BasicFields =
    [
        "UdyogAadharNo", "EnterpriseName", "OwnerName", "OrganisationTypeName", "SocialCategoryName", "Gender", "PH", "Address",
        "StateName", "DistrictName", "Pincode", "MobileNo", "EmailId", "MajorActivityName", "EnterpriseTypee", "CommmenceDate",
        "TotalEmp", "DicName", "AppliedDate",
    ];

    public sealed record ProfileResponse(Dictionary<string, object?> Unit, Dictionary<string, object?> Enterprise, IReadOnlyList<string> Certifications);

    private sealed class Allotment
    {
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public string? CertificationBodyUserId { get; init; }
        public string? DesktopAssessorId { get; init; }
        public string? SiteAssessorId { get; init; }
        public string? CoAssessorId { get; init; }
    }

    [HttpGet("{zedId}")]
    public async Task<ActionResult<ProfileResponse>> Get(string zedId, CancellationToken ct)
    {
        if (!AssessmentInput.IsId(zedId)) return this.Problem400("Invalid ZED ID.");
        var id = AssessmentInput.BaseZedId(zedId);

        var allotments = await AllotmentsAsync(id, ct);
        var access = await AccessAsync(id, allotments, ct);
        if (access == Access.None)
        {
            log.LogWarning("{UserId} (role {RoleId}) was refused the profile of {ZedId}", UserId, RoleId, id);
            return NotFound();
        }

        IDictionary<string, object?>? unit, basic;
        if (access == Access.Procedure)
        {
            var sets = await db.QueryProcMultipleAsync("SP_ASSESSMENT_VIEW_PROFILE", new { ZedId = id, UserId, RoleId = RoleId.ToString() }, ct);
            (unit, basic) = (sets[0].FirstOrDefault(), sets[1].FirstOrDefault());
        }
        else
        {
            // The procedure only knows the lead / single co-assessor columns of the unit's current MsmeCertifications row and
            // would blank the unit for the other co-consultants and technical experts and for the assessor or agency of a
            // rejected record; read the same columns directly.
            var p = new { ZedId = AssessmentInput.Ansi(id) };
            unit = ToRow((await db.QuerySqlAsync<object>(
                "SELECT " + string.Join(", ", UnitFields) + " FROM Msme WHERE ZedId = @ZedId", p, ct)).FirstOrDefault());
            basic = ToRow((await db.QuerySqlAsync<object>(
                "SELECT " + string.Join(", ", BasicFields.Append("PanNo")) + " FROM MsmeBasicInformation WHERE ZedId = @ZedId", p, ct)).FirstOrDefault());
        }
        if (unit is null || !string.Equals(unit.Text("ZedId"), id, StringComparison.OrdinalIgnoreCase)) return NotFound();

        var enterprise = StaffUserRules.Pick(basic ?? new Dictionary<string, object?>(), BasicFields);
        // 2026-11-18 (the user): the PAN in full, as the e-mail and the mobile (signed-in staff; never masked).
        enterprise["PanNo"] = basic?.Text("PanNo") is { Length: > 0 } pan ? pan.Trim().ToUpperInvariant() : null;
        var unitFields = StaffUserRules.Pick(unit, UnitFields);
        // 2026-12-03: the contact person given at registration, in full (dbo.Msme, migration 0131). Read on its own: the legacy
        // procedure names its columns. The owner ("please add"): on all three portals; Handholding and Surveillance read it from
        // the main database's table by the same ZED ID (ZEDCS_V2_LIVE.dbo.Msme, same server; their own Msme tables do not have
        // the columns). Dashes when none was given.
        var contact = await RegistrationContactPerson.ReadAsync(db, id, log, ct,
            host.System == PortalSystem.Main ? "dbo" : RegistrationContactPerson.MainMaster);
        foreach (var (k, v) in RegistrationContactPerson.ToFields(contact))
            unitFields[k] = v;
        return new ProfileResponse(unitFields, enterprise,
            allotments.Where(a => Current(a, id)).Select(a => a.Certification ?? "").Where(c => c.Length > 0).Distinct().ToList());
    }

    // ---- 2026-11-17 (the user, approved): the other units of the same PAN, for tracing repeat registrations ---------

    /// <summary>
    /// One unit of the same PAN: its name and complete address. 2026-11-18 (the user: "ZED ID is not required to show"):
    /// no ZED ID at all.
    /// </summary>
    /// <param name="ZedId">2026-11-22: the Master Admin and its operation admins only (null for agencies, assessors and others).</param>
    /// <param name="Status">As <paramref name="ZedId"/>: the unit's current level and status ("Silver · Site assessment quality check").</param>
    /// <param name="Duplicate">As <paramref name="ZedId"/>: the same Udyam registration and plant address as the unit (<see cref="SamePanUnits"/>).</param>
    /// <param name="Certification">2026-12-10, Handholding (as <paramref name="ZedId"/>): the unit's latest certification level and status on
    /// the main portal ("Silver · Certified"); null when it has none.</param>
    /// <param name="Handholding">2026-12-10, Handholding (as <paramref name="ZedId"/>): whether the unit has a Handholding case;
    /// <paramref name="Status"/> is then its Handholding level and status (null without a case).</param>
    public sealed record SamePanUnit(string? UnitName, string Address, string? ZedId = null, string? Status = null, bool? Duplicate = null,
        string? Certification = null, bool? Handholding = null);

    /// <param name="Pan">In full (2026-11-18, the user: PAN, e-mail and mobile are never masked on signed-in pages).</param>
    public sealed record SamePanResponse(string? Pan, SamePanUnit? This, IReadOnlyList<SamePanUnit> Others);

    internal const string SamePanSql =
        "SELECT TOP (50) m.ZedId, m.PUnitName, m.PFlat, m.PBuilding, m.PRoad, m.PArea, m.PCity, m.PDistrictName, m.PStateName, m.PPin, m.PAddress, b.UdyogAadharNo " +
        "FROM dbo.MsmeBasicInformation b INNER JOIN dbo.Msme m ON m.ZedId = b.ZedId " +
        "WHERE NULLIF(LTRIM(RTRIM(b.PanNo)), '') IS NOT NULL AND LTRIM(RTRIM(b.PanNo)) = " +
        "(SELECT TOP (1) LTRIM(RTRIM(x.PanNo)) FROM dbo.MsmeBasicInformation x WHERE x.ZedId = @ZedId) " +
        "ORDER BY m.ZedId;";

    internal const string PanSql = "SELECT TOP (1) PanNo FROM dbo.MsmeBasicInformation WHERE ZedId = @ZedId;";

    public sealed record SamePanRow(string? ZedId, string? PUnitName, string? PFlat, string? PBuilding, string? PRoad, string? PArea,
        string? PCity, string? PDistrictName, string? PStateName, string? PPin, string? PAddress, string? UdyogAadharNo = null);

    private sealed record PanRow(string? PanNo);

    /// <summary>
    /// GET api/staff/msme-profile/{zedId}/same-pan: the other ZED units registered with the unit's PAN (the unit name and
    /// its complete address; no ZED ID, 2026-11-18 the user), shown to the staff who may see the unit before its site exterior photos. Same access as
    /// the profile (the Master Admin and its operation admins, Super Admin, Ministry, QC, citizen feedback; an agency or
    /// assessor allotted to the unit).
    /// </summary>
    [HttpGet("{zedId}/same-pan")]
    public async Task<ActionResult<SamePanResponse>> SamePan(string zedId, CancellationToken ct)
    {
        if (!AssessmentInput.IsId(zedId)) return this.Problem400("Invalid ZED ID.");
        var id = AssessmentInput.BaseZedId(zedId);
        var allotments = await AllotmentsAsync(id, ct);
        if (await AccessAsync(id, allotments, ct) == Access.None) return NotFound();
        var p = new { ZedId = AssessmentInput.Ansi(id) };
        // 2026-12-10: Handholding reads the PAN's units in the main database's registrations, as its lists count them (SamePanUnits.MainMaster).
        var master = SamePanUnits.MasterFor(host.System);
        var consultancy = host.System == PortalSystem.Consultancy;
        var pan = (await db.QuerySqlAsync<PanRow>(SamePanUnits.In(PanSql, master), p, ct)).FirstOrDefault()?.PanNo;
        if (string.IsNullOrWhiteSpace(pan)) return new SamePanResponse(null, null, []);
        // 2026-11-26 (zedv3: the Monitoring "Same PAN" count opened nothing, the call answered 500): a unit with two
        // MsmeBasicInformation rows came twice, and its status lookup refused the repeated ZED ID. One row per unit.
        var rows = (await db.QuerySqlAsync<SamePanRow>(SamePanUnits.In(SamePanSql, master), p, ct))
            .Where(r => !string.IsNullOrWhiteSpace(r.ZedId))
            .GroupBy(r => r.ZedId!.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        var self = rows.FirstOrDefault(r => string.Equals(r.ZedId?.Trim(), id, StringComparison.OrdinalIgnoreCase));
        // 2026-11-22 (the product owner): the Master Admin and its operation admins also see each unit's ZED ID, its current status
        // and which one is a duplicate; an agency, an assessor and the other logins see the unit name and address only.
        var full = IsRole(UserRole.MasterAdmin);
        var ids = rows.Select(r => r.ZedId?.Trim() ?? "").Where(z => z.Length > 0).ToList();
        // Handholding: the Handholding level and status of the units that have a case here (none for the others), and each one's
        // certification on the main portal.
        var statuses = full
            ? await SamePanUnits.StatusesAsync(db, host.System, ids, log, ct,
                host.System == PortalSystem.Main ? await Tat.CaseStatusNames.LoadAsync(store, ct) : null, unlisted: consultancy ? null : "Registered")
            : null;
        var certifications = full && consultancy
            ? await SamePanUnits.StatusesAsync(db, PortalSystem.Main, ids, log, ct, master: master, unlisted: null)
            : null;
        SamePanUnit Unit(SamePanRow r)
        {
            if (!full) return new(r.PUnitName?.Trim(), AddressOf(r));
            var z = r.ZedId?.Trim() ?? "";
            var isSelf = string.Equals(z, id, StringComparison.OrdinalIgnoreCase);
            var status = statuses!.GetValueOrDefault(z);
            return new(r.PUnitName?.Trim(), AddressOf(r), z, status,
                !isSelf && self is not null && SamePanUnits.IsDuplicate(r.UdyogAadharNo, r.PAddress, self.UdyogAadharNo, self.PAddress),
                certifications?.GetValueOrDefault(z), consultancy ? status is not null : null);
        }
        return new SamePanResponse(pan.Trim().ToUpperInvariant(), self is null ? null : Unit(self),
            rows.Where(r => !string.Equals(r.ZedId?.Trim(), id, StringComparison.OrdinalIgnoreCase)).Select(Unit).ToList());
    }

    /// <summary>
    /// The plant's complete address (2026-11-18, the user: "Please show the complete address"): flat / door, building,
    /// road, village / town (area), city, district, state and PIN as Udyam gives them; without those parts the stored one
    /// line, completed with the district, state and PIN it does not already name. Repeats are left out.
    /// </summary>
    internal static string AddressOf(SamePanRow r)
    {
        static string? T(string? x) => string.IsNullOrWhiteSpace(x) ? null : x.Trim().TrimEnd(',').Trim();
        var parts = new List<string>();
        string? oneLine = null;
        void Add(string? x)
        {
            if (T(x) is not { Length: > 0 } v) return;
            if (parts.Any(p => p.Equals(v, StringComparison.OrdinalIgnoreCase))) return;
            // A district / state the stored one line already names ("12 MG Road, Lucknow" and Lucknow) is not repeated.
            if (oneLine is not null && oneLine.Contains(v, StringComparison.OrdinalIgnoreCase)) return;
            parts.Add(v);
        }
        var local = new[] { r.PFlat, r.PBuilding, r.PRoad, r.PArea, r.PCity };
        if (local.Any(x => T(x) is not null)) foreach (var x in local) Add(x);
        else { Add(r.PAddress); oneLine = T(r.PAddress); }
        Add(r.PDistrictName);
        Add(r.PStateName);
        var line = string.Join(", ", parts);
        var pin = T(r.PPin);
        return pin is null || line.Contains(pin, StringComparison.Ordinal) ? line : $"{line} {pin}".Trim();
    }

    // ---- SuperAdmin "EDIT PROFILE" (Main only) ----------------------------------------------------------------

    /// <summary>NIC 2-digit options of the edit form, as the legacy drop-down ("{SectorCode}-{SectorName}" of SP_MASTER_GET_SECTORS).</summary>
    [HttpGet("sectors")]
    [StaffRoles(UserRole.SuperAdmin)]
    [SystemOnly(PortalSystem.Main)]
    public async Task<IReadOnlyList<string>> Sectors(CancellationToken ct) => await LoadSectorsAsync(ct);

    public sealed record UpdateRequest(
        string? OwnerName, string? EnterpriseName, string? EmailId, string? PUnitName,
        string? TwoDigitActivity, string? FourDigitActivity, string? FiveDigitActivity);

    /// <summary>Current values of the editable fields (the page shows the names and e-mail of MsmeBasicInformation).</summary>
    private sealed class EditableValues
    {
        public string? OwnerName { get; init; }
        public string? EnterpriseName { get; init; }
        public string? EmailId { get; init; }
        public string? PUnitName { get; init; }
        public string? TwoDigitActivity { get; init; }
        public string? FourDigitActivity { get; init; }
        public string? FiveDigitActivity { get; init; }
    }

    /// <summary>
    /// Port of MsmeController.UpdateProfile (SP_MSME_UPDATE_PROFILE), the SuperAdmin's EDIT PROFILE on Msme/Profile. The
    /// procedure copies the unit to MsmeUpdatedRecords / MsmeBasicInformationUpdatedRecords, updates Msme,
    /// MsmeBasicInformation and the MSME login, and the same unit in ZED_CONSULTANT and ZED_SURVEILLANCE; it does nothing
    /// for any other RoleId. Only the main database has this version, hence Main only. The legacy action had no role
    /// check of its own and no validation; here the fields are checked as the old inputs (maxlength) and the procedure's
    /// parameter sizes, and an empty NIC field keeps the stored code, as the procedure does.
    /// </summary>
    [HttpPut("{zedId}")]
    [StaffRoles(UserRole.SuperAdmin)]
    [Users.DashboardEdit]
    [SystemOnly(PortalSystem.Main)]
    public async Task<ActionResult<MessageResponse>> Update(string zedId, UpdateRequest req, CancellationToken ct)
    {
        if (!AssessmentInput.IsId(zedId) || AssessmentInput.BaseZedId(zedId) != zedId) return this.Problem400("Invalid ZED ID.");
        if (!StaffUserRules.TryText(req.OwnerName, 200, true, false, out var owner)) return this.Problem400("Please enter the Owner Name (up to 200 characters).");
        if (!StaffUserRules.TryText(req.EnterpriseName, 250, true, false, out var enterprise)) return this.Problem400("Please enter the Enterprise Name (up to 250 characters).");
        var email = req.EmailId?.Trim();
        if (!StaffUserRules.IsEmail(email)) return this.Problem400("Please enter a valid Email Id.");
        if (!StaffUserRules.TryText(req.PUnitName, 250, true, false, out var unitName)) return this.Problem400("Please enter the Unit Name (up to 250 characters).");
        if (!StaffUserRules.TryText(req.FourDigitActivity, 250, false, false, out var four)) return this.Problem400("NIC 4 Digit must be at most 250 characters.");
        if (!StaffUserRules.TryText(req.FiveDigitActivity, 250, false, false, out var five)) return this.Problem400("NIC 5 Digit must be at most 250 characters.");

        var current = (await db.QuerySqlAsync<EditableValues>(
            "SELECT b.OwnerName, b.EnterpriseName, b.EmailId, m.PUnitName, m.TwoDigitActivity, m.FourDigitActivity, m.FiveDigitActivity " +
            "FROM Msme m LEFT JOIN MsmeBasicInformation b ON b.ZedId = m.ZedId WHERE m.ZedId = @ZedId",
            new { ZedId = AssessmentInput.Ansi(zedId) }, ct)).FirstOrDefault();
        if (current is null) return NotFound();

        // NIC 2 digit: one of the sectors of the drop-down (or the unit's present value, which may predate the master).
        var two = string.IsNullOrWhiteSpace(req.TwoDigitActivity) ? null : req.TwoDigitActivity.Trim();
        if (two is not null && two != current.TwoDigitActivity?.Trim() && !(await LoadSectorsAsync(ct)).Contains(two))
            return this.Problem400("Please select a valid NIC 2 Digit sector.");

        await db.ExecuteProcAsync("SP_MSME_UPDATE_PROFILE", new
        {
            UserId, RoleId = RoleId.ToString(), ZedId = zedId, OwnerName = owner, EnterpriseName = enterprise, EmailId = email,
            PUnitName = unitName, TwoDigitActivity = two, FourDigitActivity = four, FiveDigitActivity = five,
        }, ct);

        // Who changed what (the procedure keeps the previous rows in the *UpdatedRecords tables).
        var changed = new (string Field, string? Before, string? After)[]
            {
                ("OwnerName", current.OwnerName, owner), ("EnterpriseName", current.EnterpriseName, enterprise), ("EmailId", current.EmailId, email),
                ("PUnitName", current.PUnitName, unitName), ("TwoDigitActivity", current.TwoDigitActivity, two ?? current.TwoDigitActivity),
                ("FourDigitActivity", current.FourDigitActivity, four ?? current.FourDigitActivity),
                ("FiveDigitActivity", current.FiveDigitActivity, five ?? current.FiveDigitActivity),
            }
            .Where(c => !string.Equals(c.Before?.Trim() ?? "", c.After ?? "", StringComparison.Ordinal)).Select(c => c.Field).ToList();
        log.LogWarning("{UserId} (role {RoleId}) updated the profile of {ZedId}; changed: {Fields}",
            UserId, RoleId, zedId, changed.Count == 0 ? "nothing" : string.Join(", ", changed));
        return new MessageResponse("Profile updated.");
    }

    private async Task<List<string>> LoadSectorsAsync(CancellationToken ct) =>
        // 2026-11-16: a disabled sector (Master → Sectors) is not offered; a unit that has it keeps it (only a change is checked).
        (await db.QueryProcMultipleAsync("SP_MASTER_GET_SECTORS", null, ct))[0]
            .Where(r => !Masters.StaffMastersController.SectorDisabled(r))
            .Select(r => r.Text("SectorCode") + "-" + r.Text("SectorName")).Where(s => s.Length > 1).ToList();

    /// <summary>
    /// Procedure: SP_ASSESSMENT_VIEW_PROFILE (it checks the unit's current allotment itself). Direct: the same columns read
    /// without it, for a login the procedure does not know (a co-consultant or technical expert on Consultancy, or the
    /// assessor or agency of a rejected record only).
    /// </summary>
    private enum Access { None, Procedure, Direct }

    /// <summary>
    /// The unit's allotments: its current MsmeCertifications rows and the rejected copies of them. 2026-12-01 (zedv3, assessor:
    /// "View MSME profile option in assessor login is not working"): a rejected record is kept as a copy whose ZED ID carries a
    /// suffix (ZEDM000020_D_123, _R_123, _D; the Rejected list joins Msme the same way), while the unit's own row is reset for
    /// the next allotment, so its assessor and agency were refused the profile from Rejected Certification.
    /// </summary>
    private async Task<IReadOnlyList<Allotment>> AllotmentsAsync(string id, CancellationToken ct) =>
        await db.QuerySqlAsync<Allotment>(AllotmentsSql, new { ZedId = AssessmentInput.Ansi(id), Copies = AssessmentInput.Ansi(id + "[_]%", 60) }, ct);

    internal const string AllotmentsSql =
        "SELECT ZedId, Certification, CertificationBodyUserId, " +
        // 2026-12-30 (the user, rule 55): a case the desktop assessor declined is no longer theirs, so its profile does not open either.
        "CASE WHEN ISNULL(DesktopReasonForRejection, '') = '' OR DesktopAccepted = 1 THEN DesktopAssessorId END AS DesktopAssessorId, " +
        "SiteAssessorId, CoAssessorId FROM MsmeCertifications " +
        "WHERE ZedId = @ZedId OR ZedId LIKE @Copies";

    /// <summary>The unit's own row (not a rejected copy).</summary>
    private static bool Current(Allotment a, string id) => string.Equals(a.ZedId?.Trim(), id, StringComparison.OrdinalIgnoreCase);

    /// <summary>A row of an untyped inline query (Dapper's row is a dictionary).</summary>
    private static IDictionary<string, object?>? ToRow(object? row) => row switch
    {
        IDictionary<string, object?> d => d,
        System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Object } e =>
            e.EnumerateObject().ToDictionary(p => p.Name, p => (object?)(p.Value.ValueKind == System.Text.Json.JsonValueKind.Null ? null : p.Value.ToString())),
        _ => null,
    };

    private async Task<Access> AccessAsync(string zedId, IReadOnlyList<Allotment> allotments, CancellationToken ct)
    {
        var user = CurrentUser;
        if ((UserRole)user.RoleId is UserRole.MasterAdmin or UserRole.SuperAdmin or UserRole.Ministry or UserRole.CitizenFeedback or UserRole.QC)
            return Access.Procedure;
        static bool Is(string? column, string userId) =>
            !string.IsNullOrEmpty(column) && string.Equals(column.Trim(), userId, StringComparison.OrdinalIgnoreCase);
        bool Mine(Allotment a) => user.RoleId == (int)UserRole.Agency
            ? Is(a.CertificationBodyUserId, user.UserId)
            : Is(a.DesktopAssessorId, user.UserId) || Is(a.SiteAssessorId, user.UserId) || Is(a.CoAssessorId, user.UserId);
        if (allotments.Any(a => Current(a, zedId) && Mine(a))) return Access.Procedure;
        // A rejected record of the unit that was this login's: the procedure checks only the current row and would blank it.
        if (allotments.Any(Mine)) return Access.Direct;
        if (host.System != PortalSystem.Consultancy || user.RoleId != (int)UserRole.DesktopAssessor) return Access.None;

        // Consultancy: further co-consultants and technical experts of the allotment (exact ids, not LIKE).
        var extra = await db.QuerySqlAsync<int>(
            "SELECT (SELECT COUNT(*) FROM AllotedCoAssessors WHERE ZedId = @ZedId AND CoAssessorId = @UserId) + " +
            "(SELECT COUNT(*) FROM AllotedTechExperts WHERE ZedId = @ZedId AND TechExpertId = @UserId)",
            new { ZedId = AssessmentInput.Ansi(zedId), UserId = AssessmentInput.Ansi(user.UserId) }, ct);
        return extra.FirstOrDefault() > 0 ? Access.Direct : Access.None;
    }
}
