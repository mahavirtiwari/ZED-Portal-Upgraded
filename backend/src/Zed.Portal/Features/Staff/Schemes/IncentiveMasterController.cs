using System.Data.Common;
using System.Globalization;
using System.Net.Mail;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Msme;

namespace Zed.Portal.Features.Staff.Schemes;

/// <summary>
/// The incentive catalogue shown on the public incentive pages (Admin, Views/Incentive/Index.cshtml).
/// Port of IncentiveController.Index / GetIncentives / SaveIncentive / UpdateIncentive and the document
/// part of Upload.
/// <para>
/// Legacy holes: SaveIncentive and UpdateIncentive only required a sign-in (any MSME could add or change
/// public incentives, including <c>javascript:</c> links that the public page puts in <c>href</c>), and
/// <c>Incentive/Upload</c> had no sign-in check at all and wrote the upload to
/// <c>~/Uploads/{sectionCode}/{fileName}</c> with both values from the request (anyone could write files
/// anywhere under the site). Here only the Admin role can change incentives, links must be http(s), and
/// the two documents of an incentive are PDFs saved as <c>Uploads/Incentives/{Id}File1.pdf</c> /
/// <c>{Id}File2.pdf</c> (the names the public page links to).
/// </para>
/// </summary>
[Route("api/staff/schemes/incentive-master")]
[StaffRoles(UserRole.Admin)]
public sealed partial class IncentiveMasterController(
    ISqlExecutor db,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    ILogger<IncentiveMasterController> log) : StaffApiController
{
    public const long MaxDocumentBytes = 2 * 1024 * 1024;

    /// <summary>Incentive types of the legacy menu: Ministry of MSME, other, financial institutions, and one per state (LG Directory masters).</summary>
    public static string[] Types => ["Common", "Other", "Financial", .. Masters.StateMaster.All.Select(s => s.Name)];

    public static readonly string[] Columns =
    [
        "Id", "IncentiveType", "Incentive", "Details", "MinistryOrDepartment", "ContactPerson", "WebLink", "Email", "MobileNo",
        "VideoLink", "ApplicableForBronze", "ApplicableForSilver", "ApplicableForGold", "ActiveStatus", "OrderNo",
        "DisplayOn", "CardHighlight", "ApplicableForZEDX", "ApplicableActivity",
    ];

    /// <summary>
    /// Who an incentive applies to by the MSME's Udyam major activity (Incentives.ApplicableActivity, migration 0091):
    /// Manufacturing or Services; NULL (every incentive before 2026-11-16) = both.
    /// </summary>
    public const string Both = "Both";

    public static string? CanonicalActivity(string? value) => value?.Trim() switch
    {
        null or "" => Both,
        var v when v.Equals(Both, StringComparison.OrdinalIgnoreCase) => Both,
        var v when v.Equals(Users.LoginScope.Manufacturing, StringComparison.OrdinalIgnoreCase) => Users.LoginScope.Manufacturing,
        var v when v.Equals(Users.LoginScope.Services, StringComparison.OrdinalIgnoreCase) || v.Equals("Service", StringComparison.OrdinalIgnoreCase) => Users.LoginScope.Services,
        _ => null,
    };

    /// <summary>
    /// An incentive for <paramref name="applicable"/> (Manufacturing / Services / null = both) is shown to an MSME of
    /// <paramref name="msmeActivity"/> (its MajorActivityName, e.g. "Manufacturing" or "Services"). An MSME whose activity
    /// is not known sees every incentive, as the staff scopes treat an unknown category.
    /// </summary>
    public static bool AppliesToActivity(string? applicable, string? msmeActivity)
    {
        var a = CanonicalActivity(applicable);
        if (a is null or Both || string.IsNullOrWhiteSpace(msmeActivity)) return true;
        var m = msmeActivity.Trim();
        var isService = m.StartsWith("Serv", StringComparison.OrdinalIgnoreCase);
        var isManufacturing = m.StartsWith("Manu", StringComparison.OrdinalIgnoreCase);
        if (!isService && !isManufacturing) return true;
        return a == Users.LoginScope.Services ? isService : isManufacturing;
    }

    /// <summary>Where an incentive appears (Incentives.DisplayOn, migration 0026): its own card on the MSME dashboard, or inside its stakeholder card.</summary>
    public const string OnDashboard = "Dashboard";
    public const string InStakeholderCard = "Card";

    public sealed record IncentiveDto(Dictionary<string, object?> Incentive, bool HasDocument1, bool HasDocument2);

    /// <summary>GET api/staff/schemes/incentive-master?type=Common — SP_MASTER_GET_INCENTIVES.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<IncentiveDto>>> List([FromQuery] string? type, CancellationToken ct)
    {
        if (CanonicalType(type ?? "Common") is not { } t) return this.Problem400("Invalid incentive type.");
        return (await Load(t, ct)).Select(r =>
        {
            var id = r.Text("Id");
            return new IncentiveDto(SchemeRows.Pick(r, Columns), System.IO.File.Exists(DocumentPath(id, 1)), System.IO.File.Exists(DocumentPath(id, 2)));
        }).ToList();
    }

    public sealed record IncentiveRequest(
        string? IncentiveType, string? Incentive, string? Details, string? MinistryOrDepartment, string? ContactPerson,
        string? WebLink, string? Email, string? MobileNo, string? VideoLink,
        bool ApplicableForBronze, bool ApplicableForSilver, bool ApplicableForGold, bool ActiveStatus,
        string? DisplayOn = null, string? CardHighlight = null, bool ApplicableForZEDX = false, string? ApplicableActivity = null);

    /// <summary>The new incentive's Id (V4: the page attaches its documents next), when it could be found again.</summary>
    public sealed record IncentiveSaved(string Message, long? Id);

    /// <summary>
    /// POST api/staff/schemes/incentive-master — SP_MASTER_INSERT_INCENTIVE. The procedure returns no Id, so the newest
    /// incentive of the type with this title is taken as the new one.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<IncentiveSaved>> Create(IncentiveRequest req, CancellationToken ct)
    {
        if (Check(req) is { } error) return this.Problem400(error);
        var saved = await Save("SP_MASTER_INSERT_INCENTIVE", Args(req, id: null), "Incentive saved.", ct);
        if (saved.Result is { } refused) return refused;
        var title = req.Incentive!.Trim();
        var id = (await Load(CanonicalType(req.IncentiveType)!, ct))
            .Where(r => r.Text("Incentive") == title)
            .Select(r => long.TryParse(r.Text("Id"), NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : 0)
            .DefaultIfEmpty(0).Max();
        if (id > 0 && await SavePlacement(id, req, ct) is { } placementError) return placementError;
        if (id > 0 && await SaveScope(id, req, ct) is { } scopeError) return scopeError;
        return new IncentiveSaved(saved.Value!.Message, id > 0 ? id : null);
    }

    /// <summary>
    /// POST api/staff/schemes/incentive-master/{id} — SP_MASTER_UPDATE_INCENTIVE (the procedure keeps type and levels); since
    /// 2026-11-16 the levels, ZED-X and the activity are saved by V4's own UPDATE (<see cref="ScopeSql"/>).
    /// </summary>
    [HttpPost("{id:long}")]
    public async Task<ActionResult<MessageResponse>> Update(long id, IncentiveRequest req, CancellationToken ct)
    {
        if (Check(req) is { } error) return this.Problem400(error);
        var type = CanonicalType(req.IncentiveType)!;
        if (!(await Load(type, ct)).Any(r => r.Text("Id") == id.ToString(CultureInfo.InvariantCulture))) return NotFound();
        var saved = await Save("SP_MASTER_UPDATE_INCENTIVE", Args(req, id), "Incentive updated.", ct);
        if (saved.Result is not null) return saved;
        if (await SavePlacement(id, req, ct) is { } placementError) return placementError;
        return await SaveScope(id, req, ct) is { } scopeError ? scopeError : saved;
    }

    internal const string ScopeSql =
        "UPDATE dbo.Incentives SET ApplicableForBronze = @Bronze, ApplicableForSilver = @Silver, ApplicableForGold = @Gold, " +
        "ApplicableForZEDX = @Zedx, ApplicableActivity = @Activity WHERE Id = @Id AND DashboardCard IS NULL;";

    /// <summary>The levels (ZED-X too) and the activity it applies to (columns of migration 0091; the legacy procedures keep the levels of a saved incentive).</summary>
    private async Task<ActionResult?> SaveScope(long id, IncentiveRequest req, CancellationToken ct)
    {
        var activity = CanonicalActivity(req.ApplicableActivity);
        try
        {
            await db.ExecuteSqlAsync(ScopeSql, new
            {
                Id = id, Bronze = req.ApplicableForBronze, Silver = req.ApplicableForSilver, Gold = req.ApplicableForGold,
                Zedx = req.ApplicableForZEDX, Activity = activity == Both ? null : activity,
            }, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Could not save the levels and activity of incentive {Id} (is migration 0091 applied?)", id);
            return this.Problem400("The incentive was saved, but not its ZED-X level and activity. Please ask the administrator to apply database migration 0091.");
        }
        return null;
    }

    internal const string PlacementSql =
        "UPDATE dbo.Incentives SET DisplayOn = @DisplayOn, CardHighlight = @CardHighlight WHERE Id = @Id AND DashboardCard IS NULL;";

    /// <summary>Where it appears and the dashboard card's coloured line (columns of migration 0026; the legacy procedures do not know them).</summary>
    private async Task<ActionResult?> SavePlacement(long id, IncentiveRequest req, CancellationToken ct)
    {
        var onDashboard = string.Equals(req.DisplayOn, OnDashboard, StringComparison.OrdinalIgnoreCase);
        try
        {
            await db.ExecuteSqlAsync(PlacementSql, new
            {
                Id = id,
                DisplayOn = onDashboard ? OnDashboard : InStakeholderCard,
                CardHighlight = string.IsNullOrWhiteSpace(req.CardHighlight) ? null : req.CardHighlight.Trim(),
            }, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Could not save where incentive {Id} appears (is migration 0026 applied?)", id);
            return this.Problem400("The incentive was saved, but not where it appears. Please ask the administrator to apply database migration 0026.");
        }
        return null;
    }

    // ----- The built-in cards of "My Incentives" on the MSME dashboard (Incentives.DashboardCard, migration 0026) -----

    /// <summary>The built-in cards, in the dashboard's order (their buttons are the portal's own).</summary>
    /// <summary>MSME KAWACH was removed (2026-11-06): its row (migration 0026) is left in the table and never listed. The incentive
    /// schemes' rows (DashboardCard 'SCHEME', migration 0105) are managed on Admin → Incentive Schemes and never listed here.</summary>
    public static readonly string[] BuiltInCards = ["JOINING_REWARD", "FINANCIAL_ASSISTANCE", "HANDHOLDING", "TECHNOLOGY_UPGRADATION"];

    public sealed record BuiltInCard(long Id, string Card, string? Title, string? Highlight, string? Details, bool Active);

    /// <summary>An incentive of a stakeholder group that has its own card on the dashboard.</summary>
    public sealed record DashboardIncentive(long Id, string IncentiveType, string? Title, string? Highlight, bool Active,
        bool ApplicableForBronze, bool ApplicableForSilver, bool ApplicableForGold, bool ApplicableForZEDX = false, string? ApplicableActivity = null);

    public sealed record DashboardCards(IReadOnlyList<BuiltInCard> BuiltIn, IReadOnlyList<DashboardIncentive> Incentives);

    internal const string BuiltInSql =
        "SELECT Id, DashboardCard AS Card, Incentive AS Title, CardHighlight AS Highlight, Details, CAST(ISNULL(ActiveStatus, 0) AS bit) AS Active " +
        "FROM dbo.Incentives WHERE DashboardCard IS NOT NULL AND DashboardCard NOT IN ('KAWACH', 'SCHEME') ORDER BY OrderNo, Id;";

    internal const string DashboardIncentivesSql =
        "SELECT Id, IncentiveType, Incentive AS Title, CardHighlight AS Highlight, CAST(ISNULL(ActiveStatus, 0) AS bit) AS Active, " +
        "CAST(ISNULL(ApplicableForBronze, 0) AS bit) AS ApplicableForBronze, CAST(ISNULL(ApplicableForSilver, 0) AS bit) AS ApplicableForSilver, " +
        "CAST(ISNULL(ApplicableForGold, 0) AS bit) AS ApplicableForGold, CAST(ISNULL(ApplicableForZEDX, 0) AS bit) AS ApplicableForZEDX, ApplicableActivity " +
        "FROM dbo.Incentives WHERE DisplayOn = 'Dashboard' AND DashboardCard IS NULL ORDER BY IncentiveType, OrderNo, Id;";

    /// <summary>GET api/staff/schemes/incentive-master/dashboard — what "My Incentives" of the MSME dashboard shows.</summary>
    [HttpGet("dashboard")]
    public async Task<ActionResult<DashboardCards>> Dashboard(CancellationToken ct)
    {
        try
        {
            return new DashboardCards(
                (await db.QuerySqlAsync<BuiltInCard>(BuiltInSql, null, ct)).ToList(),
                (await db.QuerySqlAsync<DashboardIncentive>(DashboardIncentivesSql, null, ct)).ToList());
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Could not read the dashboard cards (is migration 0026 applied?)");
            return this.Problem400("The dashboard cards could not be read. Please ask the administrator to apply database migration 0026.");
        }
    }

    public sealed record BuiltInCardRequest(string? Title, string? Highlight, string? Details, bool Active);

    internal const string BuiltInUpdateSql =
        "UPDATE dbo.Incentives SET Incentive = @Title, CardHighlight = @Highlight, Details = @Details, ActiveStatus = @Active " +
        "WHERE DashboardCard = @Card;";

    /// <summary>PUT api/staff/schemes/incentive-master/dashboard/{card} — a built-in card's title, coloured line, text, and whether it is shown.</summary>
    [HttpPut("dashboard/{card}")]
    public async Task<ActionResult<MessageResponse>> SaveBuiltIn(string card, BuiltInCardRequest req, [FromServices] IPortalSettings settings, CancellationToken ct)
    {
        if (BuiltInCards.FirstOrDefault(c => string.Equals(c, card, StringComparison.OrdinalIgnoreCase)) is not { } key) return NotFound();
        (string? Value, string Label, int Max, bool Required)[] fields =
            [(req.Title, "Card title", 200, true), (req.Highlight, "Highlight", 300, false), (req.Details, "Description", 1000, true)];
        foreach (var (value, label, max, required) in fields)
        {
            var v = value?.Trim() ?? "";
            if (required && v.Length == 0) return this.Problem400($"{label} required.");
            if (v.Length > max) return this.Problem400($"{label} can be up to {max} characters.");
            if (v.Any(char.IsControl)) return this.Problem400($"{label} contains invalid characters.");
        }
        try
        {
            await db.ExecuteSqlAsync(BuiltInUpdateSql, new
            {
                Card = key, Title = req.Title!.Trim(), Highlight = string.IsNullOrWhiteSpace(req.Highlight) ? null : req.Highlight.Trim(),
                Details = req.Details!.Trim(), req.Active,
            }, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Could not save the dashboard card {Card}", key);
            return this.Problem400("The card could not be saved. Please ask the administrator to apply database migration 0026.");
        }
        log.LogInformation("Dashboard card {Card} saved ({State}) by {UserId}", key, req.Active ? "shown" : "hidden", UserId);
        // 2026-12-13 (Admin audit follow-up): the MSME dashboard hides the Joining Reward card while the joining reward is
        // switched off (MsmeDashboardController.WithJoiningRewardSwitch), whatever "Show" says: the message says so.
        if (req.Active && string.Equals(key, MsmeDashboardController.JoiningRewardCard, StringComparison.OrdinalIgnoreCase)
            && !await Zed.Core.Payments.JoiningRewardSwitch.IsOnAsync(settings, ct))
            return new MessageResponse("Card saved, but MSMEs do not see it yet: the card shows only while the joining reward is switched on " +
                "(Admin → Master → Payments), and it is off, or outside its dates, today.");
        return new MessageResponse(req.Active ? "Card saved. MSMEs see it on their dashboard." : "Card saved. It is hidden from the MSME dashboard.");
    }

    /// <summary>POST api/staff/schemes/incentive-master/{id}/documents/{n} (multipart "file", PDF up to 2 MB), n = 1 or 2.</summary>
    [HttpPost("{id:long}/documents/{n:int}")]
    [RequestSizeLimit(MaxDocumentBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxDocumentBytes + 64 * 1024)]
    public async Task<ActionResult<MessageResponse>> UploadDocument(long id, int n, [FromQuery] string? type, IFormFile? file, CancellationToken ct)
    {
        if (n is not (1 or 2)) return NotFound();
        if (CanonicalType(type) is not { } t || !(await Load(t, ct)).Any(r => r.Text("Id") == id.ToString(CultureInfo.InvariantCulture))) return NotFound();
        if (file is null || await FaVerificationController.UploadKind(file, ct) != ".pdf")
            return this.Problem400("Please upload a valid PDF document (less than 2 MB).");

        var path = DocumentPath(id.ToString(CultureInfo.InvariantCulture), n);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await using (var fs = System.IO.File.Create(temp))
            await file.CopyToAsync(fs, ct);
        System.IO.File.Move(temp, path, overwrite: true);
        log.LogInformation("Incentive {Id} document {N} uploaded by {UserId}", id, n, UserId);
        return new MessageResponse("Document Uploaded Successfully.");
    }

    /// <summary>GET api/staff/schemes/incentive-master/{id}/documents/{n} — the uploaded PDF.</summary>
    [HttpGet("{id:long}/documents/{n:int}")]
    public IActionResult Document(long id, int n)
    {
        if (n is not (1 or 2)) return NotFound();
        var path = DocumentPath(id.ToString(CultureInfo.InvariantCulture), n);
        if (!System.IO.File.Exists(path)) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = Path.GetFileName(path) }.ToString();
        return PhysicalFile(path, "application/pdf");
    }

    public static string? CanonicalType(string? value) =>
        Types.FirstOrDefault(t => string.Equals(t, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Required fields and lengths (Incentives columns), e-mail, phone and http(s) links ("---" = no web link, as the public page expects).</summary>
    public static string? Check(IncentiveRequest r)
    {
        if (CanonicalType(r.IncentiveType) is null) return "Invalid incentive type.";
        if (CanonicalActivity(r.ApplicableActivity) is null) return "Applies to must be Manufacturing, Services or Both.";
        if (!r.ApplicableForBronze && !r.ApplicableForSilver && !r.ApplicableForGold && !r.ApplicableForZEDX)
            return "Please select the certification levels the incentive applies to.";
        (string? Value, string Label, int Max, bool Required)[] fields =
        [
            (r.Incentive, "Incentive", 4000, true), (r.Details, "Details", 4000, true),
            (r.MinistryOrDepartment, "Ministry/Department Associated", 4000, true), (r.ContactPerson, "Contact Person", 2000, true),
            (r.Email, "Email", 200, true), (r.MobileNo, "Mobile/Phone Number", 15, true),
            (r.WebLink, "Web Link", 1000, true), (r.VideoLink, "Video Link", 2000, false),
        ];
        foreach (var (value, label, max, required) in fields)
        {
            var v = value?.Trim() ?? "";
            if (required && v.Length == 0) return $"{label} required.";
            if (v.Length > max) return $"{label} can be up to {max} characters.";
            if (v.Any(c => char.IsControl(c) && c is not '\n' and not '\r')) return $"{label} contains invalid characters.";
            // 2026-12-13 (Admin audit follow-up): varchar columns; "₹" or Hindi became "?" and a new incentive was not found again by
            // its title (its levels, placement and documents were not saved).
            if (Zed.Core.Data.LegacyText.Problem(v, label) is { } legacy) return legacy;
        }
        if (!MailAddress.TryCreate(r.Email!.Trim(), out var mail) || mail.Address != r.Email.Trim()) return "Please enter a valid e-mail address.";
        if (!r.MobileNo!.Trim().All(c => char.IsAsciiDigit(c) || c is '+' or '-' or ' ')) return "Please enter a valid mobile/phone number.";
        if (r.WebLink!.Trim() != "---" && !IsHttpUrl(r.WebLink)) return "Web Link must be a full http(s):// address (or --- for none).";
        if (!string.IsNullOrWhiteSpace(r.VideoLink) && !IsHttpUrl(r.VideoLink)) return "Video Link must be a full http(s):// address.";
        if (r.DisplayOn is { Length: > 0 } d && !string.Equals(d, OnDashboard, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(d, InStakeholderCard, StringComparison.OrdinalIgnoreCase)) return "Please choose where the incentive appears.";
        var highlight = r.CardHighlight?.Trim() ?? "";
        if (highlight.Length > 300) return "Card highlight can be up to 300 characters.";
        if (highlight.Any(char.IsControl)) return "Card highlight contains invalid characters.";
        return null;
    }

    public static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) && u.Host.Length > 0;

    private static Dapper.DynamicParameters Args(IncentiveRequest r, long? id)
    {
        var args = new Dictionary<string, object?>
        {
            ["IncentiveType"] = CanonicalType(r.IncentiveType), ["Incentive"] = r.Incentive!.Trim(), ["Details"] = r.Details!.Trim(),
            ["MinistryOrDepartment"] = r.MinistryOrDepartment!.Trim(), ["ContactPerson"] = r.ContactPerson!.Trim(), ["WebLink"] = r.WebLink!.Trim(),
            ["Email"] = r.Email!.Trim(), ["MobileNo"] = r.MobileNo!.Trim(), ["VideoLink"] = string.IsNullOrWhiteSpace(r.VideoLink) ? null : r.VideoLink.Trim(),
            ["ApplicableForBronze"] = r.ApplicableForBronze, ["ApplicableForSilver"] = r.ApplicableForSilver,
            ["ApplicableForGold"] = r.ApplicableForGold, ["ActiveStatus"] = r.ActiveStatus,
        };
        if (id is not null) args["Id"] = id.Value;
        return new Dapper.DynamicParameters(args);
    }

    private async Task<ActionResult<MessageResponse>> Save(string procedure, object args, string message, CancellationToken ct)
    {
        try
        {
            await db.ExecuteProcAsync(procedure, args, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "{Procedure} failed", procedure);
            return this.Problem400("The incentive could not be saved. Please try again.");
        }
        log.LogInformation("{Procedure} by {UserId}", procedure, UserId);
        return new MessageResponse(message);
    }

    private async Task<IReadOnlyList<IDictionary<string, object?>>> Load(string type, CancellationToken ct) =>
        (await db.QueryProcMultipleAsync("SP_MASTER_GET_INCENTIVES", new { IncentiveType = type }, ct))[0];

    private string DocumentPath(string id, int n)
    {
        var root = Path.GetFullPath(Path.Combine(env.ContentRootPath, portal.Value.StorageRoot));
        // id is digits only (route constraint or the procedure's bigint), so the name cannot leave the folder.
        return MsmeFilePaths.Resolve(root, $"Uploads/Incentives/{string.Concat(id.Where(char.IsAsciiDigit))}File{n}.pdf")
               ?? throw new InvalidOperationException("Invalid incentive document path.");
    }
}
