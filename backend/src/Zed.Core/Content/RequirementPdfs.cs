using System.Text.Json;
using System.Text.RegularExpressions;
using Zed.Core.Data;

namespace Zed.Core.Content;

/// <summary>
/// One Certification Requirements PDF the Admin uploaded (Masters → Parameters, main portal): the file the ZED MSME app opens
/// from "Open PDF" on the Certification Requirements screen for units of <see cref="Levels"/> (at least one) and
/// <see cref="NicSectors"/> (NIC 2-digit codes; empty = every sector). Stored as Uploads/RequirementPdfs/{FileName}.
/// </summary>
public sealed record RequirementPdf(string Id, string Title, string FileName, IReadOnlyList<string> Levels, IReadOnlyList<string> NicSectors,
    string? UploadedBy, DateTime UploadedOn);

/// <summary>
/// 2026-12-03 (the product owner: "We are not able to download PDF file. Please keep provision in admin to upload for the same
/// and generate one designed PDF ... The upload is for certification level wise and sector wise with multiple selection"):
/// the uploaded Certification Requirements PDFs, in dbo.V4Settings (no new table): the ids in <see cref="IndexKey"/> and each
/// upload's JSON in its own key (<see cref="EntryKey"/>; a value holds at most 2000 characters). A unit without a matching
/// upload gets the PDF the portal draws from the level's questionnaire.
/// </summary>
public static partial class RequirementPdfs
{
    public const string IndexKey = "Requirements.Pdfs";
    public const string Folder = "Uploads/RequirementPdfs";
    public const int MaxUploads = 30;
    public const int MaxTitle = 150;
    public const long MaxBytes = 20 * 1024 * 1024;

    /// <summary>The address the app opens (Msme/AppDocument?path=…): Requirements/{level}.pdf.</summary>
    public const string PathPrefix = "Requirements/";

    public static string EntryKey(string id) => $"Requirements.Pdf.{id}";

    public static string PathFor(string level) => $"{PathPrefix}{level}.pdf";

    /// <summary>The level of an app address Requirements/{level}.pdf (any case), or null.</summary>
    public static string? LevelOfPath(string? path)
    {
        var m = PathPattern().Match(path?.Trim() ?? "");
        return m.Success ? m.Groups[1].Value : null;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();

    /// <summary>The uploads, newest first (an entry that cannot be read is left out).</summary>
    public static async Task<IReadOnlyList<RequirementPdf>> LoadAsync(IPortalSettings settings, CancellationToken ct)
    {
        var list = new List<RequirementPdf>();
        foreach (var id in Ids(await settings.GetAsync(IndexKey, ct)))
        {
            var text = await settings.GetAsync(EntryKey(id), ct);
            if (string.IsNullOrWhiteSpace(text)) continue;
            try
            {
                if (JsonSerializer.Deserialize<RequirementPdf>(text, Json) is { } pdf && pdf.Id == id)
                    list.Add(pdf with { Levels = pdf.Levels ?? [], NicSectors = pdf.NicSectors ?? [] });
            }
            catch (JsonException)
            {
                // A damaged entry is skipped; the Admin can upload again.
            }
        }
        return list.OrderByDescending(p => p.UploadedOn).ToList();
    }

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): the list of ids (<see cref="IndexKey"/>) is read, changed and written back; two uploads
    /// at once each wrote their own list and one upload was lost. One change at a time in this process (one server).
    /// </summary>
    private static readonly SemaphoreSlim IndexLock = new(1, 1);

    /// <summary>Saves an upload already listed (its title, levels and sectors), or lists it.</summary>
    public static async Task SaveAsync(IPortalSettings settings, RequirementPdf pdf, string userId, CancellationToken ct)
    {
        await IndexLock.WaitAsync(ct);
        try { await SaveLockedAsync(settings, pdf, userId, ct); }
        finally { IndexLock.Release(); }
    }

    /// <summary>Lists a new upload unless <see cref="MaxUploads"/> are listed already (counted again under the lock); false: not added.</summary>
    public static async Task<bool> AddAsync(IPortalSettings settings, RequirementPdf pdf, string userId, CancellationToken ct)
    {
        await IndexLock.WaitAsync(ct);
        try
        {
            if ((await LoadAsync(settings, ct)).Count >= MaxUploads) return false;
            await SaveLockedAsync(settings, pdf, userId, ct);
            return true;
        }
        finally { IndexLock.Release(); }
    }

    private static async Task SaveLockedAsync(IPortalSettings settings, RequirementPdf pdf, string userId, CancellationToken ct)
    {
        await settings.SetAsync(EntryKey(pdf.Id), JsonSerializer.Serialize(pdf, Json), userId, ct);
        var ids = Ids(await settings.GetAsync(IndexKey, ct)).ToList();
        if (!ids.Contains(pdf.Id))
        {
            ids.Add(pdf.Id);
            await settings.SetAsync(IndexKey, string.Join(",", ids), userId, ct);
        }
    }

    public static async Task RemoveAsync(IPortalSettings settings, string id, string userId, CancellationToken ct)
    {
        await IndexLock.WaitAsync(ct);
        try
        {
            var ids = Ids(await settings.GetAsync(IndexKey, ct)).Where(i => i != id).ToList();
            await settings.SetAsync(IndexKey, ids.Count == 0 ? null : string.Join(",", ids), userId, ct);
            await settings.SetAsync(EntryKey(id), null, userId, ct);
        }
        finally { IndexLock.Release(); }
    }

    /// <summary>
    /// The upload for a unit of <paramref name="level"/> and NIC sector: the newest one for that level listing the sector, else
    /// the newest for the level and every sector; a unit whose sector is not known gets the newest for the level.
    /// </summary>
    public static RequirementPdf? Pick(IReadOnlyList<RequirementPdf> uploads, string level, string? nicSector)
    {
        var forLevel = uploads.Where(p => p.Levels.Contains(level, StringComparer.OrdinalIgnoreCase)).OrderByDescending(p => p.UploadedOn).ToList();
        if (nicSector is null) return forLevel.FirstOrDefault();
        return forLevel.FirstOrDefault(p => p.NicSectors.Contains(nicSector, StringComparer.Ordinal))
            ?? forLevel.FirstOrDefault(p => p.NicSectors.Count == 0);
    }

    /// <summary>The unit's levels and whether each is certified (status 16 with its site number, or 6 with its desktop number).</summary>
    public const string CertifiedSql =
        "SELECT LTRIM(RTRIM(Certification)) AS Certification, CAST(CASE WHEN (CertificationStatus = 16 AND SaCertificateNo IS NOT NULL) " +
        "OR (CertificationStatus = 6 AND DaCertificateNo IS NOT NULL) THEN 1 ELSE 0 END AS bit) AS Certified FROM dbo.MsmeCertifications WHERE ZedId = @ZedId;";

    public sealed record CertifiedRow(string? Certification, bool Certified);

    /// <summary>The guideline's name: the ZED MSME app's Open PDF (before the 2026-12-03 build) picks the first guideline named "standard" or "model".</summary>
    public static string DocumentName(string levelName) => $"ZED Standard - {LevelRegistry.ZedTitle(levelName)} Certification Requirements";

    /// <summary>
    /// The Certification Requirements PDFs as guidelines of the app's My Documents (GetMyDocuments), one per open level: the
    /// level the unit is working towards first (its first level, in order, not certified yet), as the app built before
    /// 2026-12-03 opens the first one; later builds pick theirs by <c>Level</c>. The address is answered by Msme/AppDocument.
    /// </summary>
    public static async Task<List<IDictionary<string, object?>>> GuidelinesAsync(ISqlExecutor db, string? zedId, Microsoft.Extensions.Logging.ILogger? log,
        CancellationToken ct)
    {
        var levels = LevelRegistry.All.Where(l => l.IsEnabled).OrderBy(l => l.OrderNo).ToList();
        if (levels.Count == 0 || string.IsNullOrWhiteSpace(zedId)) return [];
        var certified = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var r in await db.QuerySqlAsync<CertifiedRow>(CertifiedSql, new { ZedId = zedId.Trim() }, ct))
                if (r.Certified && r.Certification is { } c) certified.Add(c);
        }
        catch (System.Data.Common.DbException ex)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(log ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, ex,
                "Certifications of {ZedId} not readable for the requirements PDFs", zedId);
        }
        var next = levels.FirstOrDefault(l => !certified.Contains(l.Code)) ?? levels[^1];
        return levels.OrderBy(l => l == next ? 0 : 1).ThenBy(l => l.OrderNo)
            .Select(l => (IDictionary<string, object?>)new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["DocumentName"] = DocumentName(l.Name),
                ["DocumentPath"] = PathFor(l.Code),
                ["Level"] = l.Code,
                ["Description"] = $"The {LevelRegistry.ZedTitle(l.Name)} parameters and requirements: purpose, benefits, checkpoints, evidence and action items.",
                ["VideoUrl"] = null,
            }).ToList();
    }

    private static IEnumerable<string> Ids(string? index) =>
        (index ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(i => IdPattern().IsMatch(i)).Distinct();

    [GeneratedRegex("^[a-z0-9]{6,20}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^Requirements/([A-Za-z0-9_-]{1,40})\.pdf$", RegexOptions.IgnoreCase)]
    private static partial Regex PathPattern();
}
