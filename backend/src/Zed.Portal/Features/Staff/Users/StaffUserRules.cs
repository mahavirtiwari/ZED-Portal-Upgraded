using System.Text.Json;
using System.Text.RegularExpressions;
using Zed.Core.Data;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// Validation, scoping and projection rules shared by the agency and assessor endpoints
/// (port of the UserController / UserHelper user-management code).
/// </summary>
public static partial class StaffUserRules
{
    /// <summary>"Applicable States" of agencies and assessors (AgencyUserStates.States, by name): the LG Directory masters.</summary>
    public static string[] States => Masters.StateMaster.All.Select(s => s.Name).ToArray();

    public const string AssessorTypeAssessor = "Assessor";
    public const string AssessorTypeBronze = "BronzeAssessor";
    public static readonly string[] AssessorTypes = [AssessorTypeAssessor, AssessorTypeBronze];
    public const string IdProofAadhaar = "Aadhaar Card";
    public const string IdProofPan = "PAN Card";

    /// <summary>Photos of professionals come from the ZED training portal (SP_GET_USERS_BY_ROLE / professional lookup).</summary>
    public const string ProfessionalPhotoPrefix = "https://training.zed.org.in/";

    [GeneratedRegex(@"^[A-Za-z0-9]{1,50}$")] public static partial Regex UserIdPattern();
    /// <summary>An Indian mobile number: 10 digits, the first 6 to 9 (2026-12-24, Admin audit: every staff login, as registration and sub-users).</summary>
    [GeneratedRegex(@"^[6-9]\d{9}$")] public static partial Regex MobilePattern();
    [GeneratedRegex(@"^\d{6}$")] public static partial Regex PinCodePattern();
    [GeneratedRegex(@"^[0-9A-Za-z]{1,20}$")] private static partial Regex GstPattern();
    [GeneratedRegex(@"^\d{12}$")] private static partial Regex AadhaarPattern();
    [GeneratedRegex(@"^[A-Z]{5}\d{4}[A-Z]$")] private static partial Regex PanPattern();
    [GeneratedRegex(@"^[A-Za-z0-9/_\-]{1,50}$")] public static partial Regex CertificateNoPattern();

    public static bool IsUserId(string? id) => id is not null && UserIdPattern().IsMatch(id);

    /// <summary>
    /// 2026-12-17 (the user: show the name, not hide the row): the agency's SPOC name for a mail, else the agency's own name. The
    /// agency forms require a SPOC name; an agency registered before that may have none (Users has no other contact name).
    /// </summary>
    public static string SpocOrAgency(string? spocName, string? agencyName) =>
        !string.IsNullOrWhiteSpace(spocName) ? spocName.Trim() : agencyName?.Trim() ?? "";

    /// <summary>
    /// Trims free text and checks its length. Control characters (other than line breaks and tabs in
    /// multi-line fields) are refused. Values are stored as typed; every page and e-mail encodes them on output.
    /// </summary>
    public static bool TryText(string? value, int max, bool required, bool multiline, out string? result)
    {
        result = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (result is null) return !required;
        if (result.Length > max) return false;
        foreach (var c in result)
            if (char.IsControl(c) && !(multiline && c is '\r' or '\n' or '\t')) return false;
        return true;
    }

    /// <summary>
    /// 2026-12-24 (consultant organisation audit): the name of a person or an organisation. As <see cref="TryText"/>, and no
    /// angle brackets: a name such as "&lt;b&gt;x&lt;/b&gt;" was stored and shown with its tags on every list, mail and report.
    /// </summary>
    public static bool TryName(string? value, int max, bool required, out string? result) =>
        TryText(value, max, required, multiline: false, out result) && (result is null || result.AsSpan().IndexOfAny('<', '>') < 0);

    public static bool IsEmail(string? value) =>
        value is { Length: > 3 and <= 100 } && System.Net.Mail.MailAddress.TryCreate(value, out var a) &&
        a.Address == value && value.Contains('.', StringComparison.Ordinal);

    public static bool IsGst(string? value) => value is null || GstPattern().IsMatch(value);

    public static string? IdProofError(string? type, string? number) => type switch
    {
        IdProofAadhaar when number is not null && AadhaarPattern().IsMatch(number) => null,
        IdProofAadhaar => "Please enter a valid 12 digit Aadhaar number.",
        IdProofPan when number is not null && PanPattern().IsMatch(number) => null,
        IdProofPan => "Please enter a valid PAN (e.g. ABCDE1234F).",
        _ => "Please select the ID proof.",
    };

    /// <summary>Last four characters only; Aadhaar numbers must not be displayed in full.</summary>
    public static string? MaskIdProof(string? number) =>
        string.IsNullOrEmpty(number) ? null : number.Length <= 4 ? new string('X', number.Length) : new string('X', number.Length - 4) + number[^4..];

    /// <summary>
    /// The ID proof number as signed-in staff see it: a PAN in full (2026-11-18, the user: e-mail, mobile and PAN are never
    /// masked); an Aadhaar number (or any other) with its last four characters only (Aadhaar must not be displayed in full).
    /// </summary>
    public static string? ShowIdProof(string? type, string? number) =>
        string.IsNullOrEmpty(number) ? null
        : string.Equals(type?.Trim(), IdProofPan, StringComparison.OrdinalIgnoreCase) ? number.Trim().ToUpperInvariant()
        : MaskIdProof(number);

    /// <summary>Distinct values that are all in the allowed set (case-insensitive), or null when one is not.</summary>
    public static List<string>? OnlyAllowed(IEnumerable<string>? values, IEnumerable<string> allowed)
    {
        var set = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in allowed) set.TryAdd(a, a);
        var result = new List<string>();
        foreach (var v in values ?? [])
        {
            if (string.IsNullOrWhiteSpace(v)) continue;
            if (!set.TryGetValue(v.Trim(), out var canonical)) return null;
            if (!result.Contains(canonical)) result.Add(canonical);
        }
        return result;
    }

    /// <summary>Comma list for the procedures' string_split parameters, or null when empty (legacy only sent them when filled).</summary>
    public static string? Csv(IReadOnlyCollection<string> values) => values.Count == 0 ? null : string.Join(",", values);

    public static bool Bool(IDictionary<string, object?> row, string column) =>
        row.TryGetValue(column, out var v) && v switch
        {
            bool b => b,
            null or DBNull => false,
            var o => o.ToString() is "1" or "True" or "true",
        };

    public static string? PhotoUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && url.StartsWith(ProfessionalPhotoPrefix, StringComparison.OrdinalIgnoreCase) &&
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && !url.EndsWith('/')
            ? url : null;

    /// <summary>Whitelisted columns of a procedure row (the procedures SELECT * on Users, including Password).</summary>
    public static Dictionary<string, object?> Pick(IDictionary<string, object?> row, params string[] columns)
    {
        var result = new Dictionary<string, object?>();
        foreach (var c in columns)
            result[c] = row.TryGetValue(c, out var v) && v is not DBNull ? v : null;
        return result;
    }

    /// <summary>A user with the given role, read with SP_GET_USER_DETAILS_BY_USER_ID (users, states, NIC sectors, areas).</summary>
    public static Task<ManagedUser?> LoadAsync(ISqlExecutor db, string userId, UserRole role, CancellationToken ct) =>
        LoadAnyAsync(db, userId, [(int)role], ct);

    /// <summary>
    /// As <see cref="LoadAsync"/>, for a user with any of the given Users.RoleId values (Consultancy keeps consultants as
    /// RoleId 3 and technical experts as RoleId 33).
    /// </summary>
    public static async Task<ManagedUser?> LoadAnyAsync(ISqlExecutor db, string userId, IReadOnlyCollection<int> roleIds, CancellationToken ct)
    {
        if (!IsUserId(userId)) return null;
        var sets = await db.QueryProcMultipleAsync("SP_GET_USER_DETAILS_BY_USER_ID", new { UserId = userId }, ct);
        var row = sets[0].FirstOrDefault();
        if (row is null || !roleIds.Any(r => row.Text("RoleId") == r.ToString())) return null;
        static List<string> Values(IReadOnlyList<IDictionary<string, object?>> set) =>
            set.Select(r => r.Text("States")).Where(s => s.Length > 0).ToList();
        return new ManagedUser(row, Values(sets[1]), Values(sets[2]), Values(sets[3]));
    }

    /// <summary>
    /// Who may manage whom: a MasterAdmin any agency or assessor; an agency only the assessors it created
    /// (Users.CreatedBy). The legacy Block / UnBlock / ResetMobileNo / Assessor actions did not check this.
    /// </summary>
    public static bool CanManage(ZedUser caller, ManagedUser target, UserRole targetRole) => (UserRole)caller.RoleId switch
    {
        UserRole.MasterAdmin => true,
        UserRole.Agency => targetRole == UserRole.DesktopAssessor &&
                           string.Equals(target.Row.Text("CreatedBy"), caller.UserId, StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    /// <summary>
    /// 2026-12-19 (security review M-06): an operation admin (a Master Admin sub-user limited to some agencies) manages only
    /// those agencies and their assessors (Users.CreatedBy), on the detail and change endpoints too, not only in the lists
    /// (as <see cref="SurveillanceUsersController"/> already did). Every other login: no limit.
    /// 2026-12-21 (the user: a Services-only Master Admin could block a Manufacturing-only agency, and the block applies everywhere):
    /// also the login's sector and states (<see cref="LoginUserScope"/>): an agency outside them, or an assessor of such an agency
    /// or of the other sector, is refused for every action (view, edit, block, unblock, password, mobile, levels, history).
    /// </summary>
    public static async Task<bool> InLoginScopeAsync(HttpContext http, ManagedUser target, UserRole targetRole, CancellationToken ct)
    {
        var scope = await LoginUserScope.ForAsync(http, ct);
        return targetRole == UserRole.Agency
            ? scope.AllowsAgency(target.UserId)
            : scope.AllowsPerson(target.UserId, target.Row.Text("CreatedBy"), target.Row.Text("SectorActivity"));
    }

    /// <summary>Name, e-mail, mobile and address of a certified professional (SP_GET_PROFESSIONAL_DETAILS_BY_CERT_NO_duplicatetest).</summary>
    public sealed record Professional(string Name, string Email, string MobileNo, string? Address, string? PinCode, string? SelfieUrl);

    public const string ProfessionalProcedure = "SP_GET_PROFESSIONAL_DETAILS_BY_CERT_NO_duplicatetest";

    /// <summary>
    /// Looks up a professional for the signed-in agency. The procedure itself checks that the caller is an
    /// active agency and that the certificate is not attached to an active Bronze Assessor of another agency.
    /// Returns the professional or the procedure's message.
    /// </summary>
    public static async Task<(Professional? Found, string? Error)> LookupProfessionalAsync(
        ISqlExecutor db, ZedUser agency, string assessorType, string certificateNo, string email, CancellationToken ct)
    {
        ResultSets sets;
        try
        {
            sets = await db.QueryProcMultipleAsync(ProfessionalProcedure, new
            {
                UserId = agency.UserId,
                RoleId = agency.RoleId.ToString(),
                CertificationNo = certificateNo,
                EmailId = email,
                AssessorType = assessorType,
            }, ct);
        }
        catch (System.Data.Common.DbException)
        {
            return (null, ProfessionalVerification.TrainingUnreachable);
        }
        var status = sets[1].FirstOrDefault();
        var row = sets[0].FirstOrDefault();
        if (status is null || status.Text("Status") != "1" || row is null)
        {
            var message = status?.Text("ErrorMessage");
            // 2027-01-02 (rule 80): the procedure's "Invalid details." did not say what was wrong.
            return (null, message == "Invalid details." ? NotInTrainingPortal(assessorType, certificateNo)
                : string.IsNullOrEmpty(message) ? "Failed to retrieve assessor details." : message);
        }

        string? address = null, pin = null;
        try
        {
            // Registrations.data is the registration form as JSON; the old page read Address.{Street,City,District,State,PinCode}.
            using var doc = JsonDocument.Parse(row.Text("CertificateNo"));
            if (doc.RootElement.TryGetProperty("Address", out var a) && a.ValueKind == JsonValueKind.Object)
            {
                string Part(string name) => a.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()!.Trim() : "";
                address = string.Join(", ", new[] { Part("Street"), Part("City"), Part("District"), Part("State") }.Where(s => s.Length > 0));
                pin = Part("PinCode");
            }
        }
        catch (JsonException)
        {
            // Address stays empty; the agency types it.
        }

        var professional = new Professional(row.Text("Name").Trim(), row.Text("Email").Trim(), row.Text("ContactNumber").Trim(),
            string.IsNullOrEmpty(address) ? null : address, PinCodePattern().IsMatch(pin ?? "") ? pin : null, PhotoUrl(row.Text("SelfiePath")));
        if (professional.Name.Length == 0 || !IsEmail(professional.Email))
            return (null, "Failed to retrieve assessor details.");
        // 2027-01-02 (rule 80): the number cannot be typed in this mode, so one that is missing or not a number is refused here.
        return ProfessionalApiClient.Mobile(professional.MobileNo) is { } mobile
            ? (professional with { MobileNo = mobile }, null)
            : (null, ProfessionalVerification.TrainingNoMobile);
    }

    /// <summary>The training portal does not know the certificate number with that e-mail; on main, also which certificate the ticked levels need.</summary>
    public static string NotInTrainingPortal(string assessorType, string certificateNo)
    {
        const string message = "No certified professional was found in the training portal for this certificate number and e-mail.";
        bool Is(string kind) => certificateNo.StartsWith(kind, StringComparison.OrdinalIgnoreCase);
        return assessorType switch
        {
            AssessorTypeBronze when !Is(ProfessionalVerification.BronzeCertificate) =>
                message + " When only Bronze is ticked, the certificate number must be a Bronze assessor's (it starts with BA).",
            AssessorTypeAssessor when !Is(ProfessionalVerification.AssessorCertificate) =>
                message + " For the levels ticked, the certificate number must be an assessor's (it starts with AS).",
            _ => message,
        };
    }
}

/// <summary>A row of SP_GET_USER_DETAILS_BY_USER_ID with its states, NIC sectors and areas of knowledge.</summary>
public sealed record ManagedUser(IDictionary<string, object?> Row, List<string> States, List<string> NicSectors, List<string> AreasOfKnowledge)
{
    public string UserId => Row.Text("UserId");
    public bool IsActive => StaffUserRules.Bool(Row, "IsActive");
}
