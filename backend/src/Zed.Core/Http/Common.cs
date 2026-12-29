using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Security;

namespace Zed.Core.Http;

public sealed class PortalOptions
{
    public const string Section = "Portal";

    /// <summary>Public address of the portal, used in e-mail links (legacy BaseUrl setting).</summary>
    public string PublicBaseUrl { get; set; } = "https://loginzed.msme.gov.in";

    /// <summary>
    /// V4: where "Contact ZED" goes (the ZED website's contact page), unless the Admin set another address on
    /// Administration → Links (<see cref="PortalLinks"/>).
    /// </summary>
    public string ContactUrl { get; set; } = "https://zed.msme.gov.in/contact-us";

    /// <summary>
    /// Folder that holds generated files in the legacy layout (Certificates/{ZedId}/Pledge.pdf, ...).
    /// Point it at the old site's root to keep using existing files.
    /// </summary>
    public string StorageRoot { get; set; } = "App_Data/storage";

    /// <summary>The folder of the mobile apps' files when it is not <see cref="StorageRoot"/> (Portal:AssessmentStorageRoot); empty = the same.</summary>
    public string? AssessmentStorageRoot { get; set; }

    /// <summary>
    /// V4: whether the staff dashboard figures count the four test Udyam numbers the ministry's Power BI leaves out. Not set:
    /// counted everywhere but in Production, so units registered on the test server with them show up.
    /// </summary>
    public bool? DashboardCountsTestUnits { get; set; }

    /// <summary>
    /// Address of the old MVC portal. Links to modules that are not migrated yet (payments,
    /// incentives, financial assistance, ...) open there until those modules move.
    /// </summary>
    public string LegacyBaseUrl { get; set; } = "https://loginzed.msme.gov.in";

    /// <summary>
    /// Test environments only (must be empty in Production): the hosts ask search engines not to index them
    /// (<c>X-Robots-Tag</c>, <c>robots.txt</c>), as they do in the Staging environment anyway. Nothing is shown to users:
    /// no ribbon, title or mail subject prefix (decided 2026-10-24).
    /// </summary>
    public string? EnvironmentLabel { get; set; }
}

public sealed record MessageResponse(string Message);

public sealed record CurrentUserResponse(
    string UserId, string UserName, int RoleId, string Role, string? Email, string? MobileNo, string? UnitName,
    IReadOnlyList<string> SubRoles, string? ActingUserId = null, string? ActingUserName = null, IReadOnlyList<string>? PermissionRoutes = null)
{
    /// <summary>For a sub-user, <c>UserId</c>/<c>UserName</c> are the owner's and the <c>Acting…</c> fields its own.</summary>
    public static CurrentUserResponse From(ZedUser u) =>
        new(u.UserId, u.UserName, u.RoleId, u.RoleName, u.Email, u.MobileNo, u.UnitName, u.SubRoles ?? [],
            u.ActingUserId, u.ActingUserName, u.PermissionRoutes ?? DashboardScreens.Routes(u))
        {
            Screens = DashboardScreens.IsLimited(u) || (u.RoleId == (int)UserRole.StateCoordinator && u.Screens is not null)
                ? DashboardScreens.Parse(u.Screens)!.Order(StringComparer.Ordinal).ToList() : null,
            IsNeftAdmin = u.RoleId == (int)UserRole.StateCoordinator && string.Equals(u.StateCode?.Trim(), "ALL", StringComparison.OrdinalIgnoreCase),
        };

    /// <summary>The NEFT Admin (2026-11-07): an MSME DFO of every state, the national NEFT desk (financial assistance and TU).</summary>
    public bool IsNeftAdmin { get; init; }

    /// <summary>A Dashboard Admin's ticked screens, "{portal}:{key}" (2026-11-07); null = every screen.</summary>
    public IReadOnlyList<string>? Screens { get; init; }
}

public static class PasswordPolicy
{
    /// <summary>Users.Password is varchar(50).</summary>
    public static string? Validate(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 8 || password.Length > 50)
            return "Password must be 8 to 50 characters long.";
        if (!password.Any(char.IsUpper) || !password.Any(char.IsLower) || !password.Any(char.IsDigit) ||
            password.All(char.IsLetterOrDigit))
            return "Password must contain an uppercase letter, a lowercase letter, a number and a special character.";
        // 2026-12-30 (rule 46): the apps' boxes drop emoji, so a password with one could not be typed there.
        if (Mobile.NoEmoji.HasEmoji(password)) return Mobile.NoEmoji.Message;
        return null;
    }
}

public static class ControllerProblemExtensions
{
    /// <summary>400 with the message in ProblemDetails.title, which the Angular app shows to the user.</summary>
    public static ObjectResult Problem400(this ControllerBase c, string message) =>
        c.Problem(title: message, statusCode: StatusCodes.Status400BadRequest);
}
