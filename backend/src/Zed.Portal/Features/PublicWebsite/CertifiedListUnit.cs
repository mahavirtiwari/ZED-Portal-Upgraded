using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Assessment;
using S = Zed.Portal.Features.PublicWebsite.CertifiedListSettings;

namespace Zed.Portal.Features.PublicWebsite;

/// <summary>
/// 2027-01-02 (rule 107, the user: "Few basic info items like product, customers, in capacity of manufacturing, whatever captured during
/// the on-site visit. As a pop-up"): the details of one unit of the public list. The products are the assessor's of the visit
/// (<see cref="ProductBlocks"/>), or the unit's own when its level had no visit. Only what the Admin shows is filled in.
/// </summary>
public sealed class CertifiedListUnit(ISqlExecutor db, IWebHostEnvironment env, IOptions<PortalOptions> portal, IServiceProvider services, ILogger<CertifiedListUnit> log)
{
    /// <summary>How the products were recorded.</summary>
    public const string Onsite = "onsite", Remote = "remote", OwnEntry = "own", None = "none";

    /// <summary>The longest side of a picture on the page.</summary>
    public const int PictureSide = 720;

    public sealed record Amount(string Value, string? Unit);

    /// <param name="Picture">There is a picture (GET {id}/pictures/{No}).</param>
    /// <param name="Abroad">"" = none: the product is not exported.</param>
    public sealed record Product(int No, string Name, bool Picture, string? Exported, Amount? Capacity, Amount? Used, string? India, string? Abroad);

    /// <summary>Cases of before the product-wise questions: one answer for all the products.</summary>
    public sealed record Together(Amount? Capacity, Amount? Used, string? India, string? Abroad);

    /// <param name="Products">Null when the Admin hides them; empty when none were recorded.</param>
    public sealed record Detail(int Id, string Name, string? Address, string? Pin, string Level, string? CertifiedOn, string? ValidUpto, string? Size, string? Sector,
        string Source, string? VisitOn, IReadOnlyList<Product>? Products, Together? Together, string? Energy, string? RawImported, string? Outside);

    public sealed class Row
    {
        public int Id { get; init; }
        public string ZedId { get; init; } = "";
        public string Certification { get; init; } = "";
        public int? CertificationStatus { get; init; }
        public DateTime? CertifiedOn { get; init; }
        public int? ValidityMonths { get; init; }
        public DateTime? AssessmentDate { get; init; }
        public string? Mode { get; init; }
        public string? Flow { get; init; }
        public string? Name { get; init; }
        public string? Address { get; init; }
        public string? Pin { get; init; }
        public string? State { get; init; }
        public string? District { get; init; }
        public string? Size { get; init; }
        public string? Sector { get; init; }
        public string? SectorName { get; init; }
        public string? Status { get; init; }
        public string? India { get; init; }
        public string? Abroad { get; init; }
        public string? CapacityValue { get; init; }
        public string? CapacityUnits { get; init; }
        public string? UsedValue { get; init; }
        public string? UsedUnits { get; init; }
        public string? Energy { get; init; }
        public string? RawImported { get; init; }
        public string? Outside { get; init; }

        public bool AtVisit => CertificationStatus == 16;
        public string Source => !AtVisit ? OwnEntry
            : (Mode ?? "").StartsWith("Remote", StringComparison.OrdinalIgnoreCase) || (string.IsNullOrWhiteSpace(Mode) && (Flow ?? "").EndsWith("Remote", StringComparison.OrdinalIgnoreCase)) ? Remote : Onsite;
    }

    /// <summary>The unit by the id of its certificate (@Id), only while it is in the list.</summary>
    internal const string Sql =
        "SELECT TOP (1) C.Id, C.ZedId, C.Certification, C.CertificationStatus, C.CertificationStatusDate AS CertifiedOn, " +
        "(SELECT TOP (1) T.ValidityMonths FROM dbo.SectionTypes T WHERE T.SectionType = C.Certification AND T.IsCertificationLevel = 1) AS ValidityMonths, " +
        "C.AssessmentDate, C.ModeOfAssessment AS Mode, C.AssessmentFlow AS Flow, LTRIM(RTRIM(M.EnterpriseName)) AS Name, M.PAddress AS Address, M.PPin AS Pin, " +
        "M.PublicState AS State, M.PublicDistrict AS District, M.PublicSize AS Size, M.PublicSector AS Sector, " +
        "(SELECT TOP (1) LTRIM(RTRIM(S.SectorName)) FROM dbo.Sectors S WHERE LTRIM(RTRIM(S.SectorCode)) = M.PublicSector ORDER BY S.Id) AS SectorName, M.PublicStatus AS Status, " +
        "C.SaDomesticCustomers AS India, C.SaInternationalCustomers AS Abroad, C.SaManufacturingCapacityValue AS CapacityValue, C.SaManufacturingCapacityUnits AS CapacityUnits, " +
        "C.SaMonthlyUtilizationValue AS UsedValue, C.SaMonthlyUtilizationUnits AS UsedUnits, C.SaEnergySources AS Energy, C.SaRawMaterialImported AS RawImported, C.SaOutsourcedProcesses AS Outside " +
        "FROM dbo.MsmeCertifications C INNER JOIN dbo.Msme M ON M.ZedId = LEFT(C.ZedId, CHARINDEX('_', C.ZedId + '_') - 1) AND M.PublicCertificationId = C.Id " +
        "WHERE C.Id = @Id AND M.PublicName IS NOT NULL;";

    private async Task<Row?> RowAsync(S s, int id, CancellationToken ct) =>
        (await db.QuerySqlAsync<Row>(Sql, new { Id = id }, ct)).FirstOrDefault() is { } r && s.Statuses.Contains(r.Status ?? "") ? r : null;

    /// <summary>The products shown, each with the answers of the side that counts; null when the Admin hides them.</summary>
    private async Task<IReadOnlyList<(string Name, ProductSide Side)>?> ProductsAsync(S s, Row r, CancellationToken ct)
    {
        if (!s.Shows(S.Products) || (!r.AtVisit && !s.Shows(S.Own))) return null;
        var blocks = ProductBlocks.Build(await ProductBlocks.RowsAsync(db, r.ZedId, r.Certification, ct), null, null);
        return [.. blocks.Select(b => (b.Name, Side: r.AtVisit ? b.Sa : b.Da)).Where(b => b.Side is not null && b.Name.Length > 0).Select(b => (b.Name, b.Side!))];
    }

    public async Task<Detail?> ReadAsync(S s, int id, CancellationToken ct)
    {
        if (await RowAsync(s, id, ct) is not { } r) return null;
        string? If(string detail, string? value) => s.Shows(detail) ? CertifiedListNames.Blank(value) : null;
        Amount? Number(string detail, string? value, string? unit) => If(detail, value) is { } v ? new Amount(v, CertifiedListNames.Blank(unit)) : null;
        static string? Day(DateTime? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var found = await ProductsAsync(s, r, ct);
        string[] asked = [AppFormProducts.CapacityValue, AppFormProducts.UtilizationValue, AppFormProducts.Domestic, AppFormProducts.International];
        var productWise = r.AtVisit && found?.Any(p => asked.Any(k => p.Side.Values[k].Length > 0)) == true;
        var products = found?.Select((p, i) =>
        {
            var v = p.Side.Values;
            var abroad = productWise ? If(S.Abroad, v[AppFormProducts.International]) : null;
            if (abroad is null && productWise && s.Shows(S.Abroad) && v[AppFormProducts.Exported].Equals("No", StringComparison.OrdinalIgnoreCase)) abroad = "";
            return new Product(i, p.Name, s.Shows(S.Pictures) && PictureFile(r, p.Side) is not null, If(S.Exported, v[AppFormProducts.Exported]),
                productWise ? Number(S.Capacity, v[AppFormProducts.CapacityValue], v[AppFormProducts.CapacityUnits]) : null,
                productWise ? Number(S.Used, v[AppFormProducts.UtilizationValue], v[AppFormProducts.UtilizationUnits]) : null,
                productWise ? If(S.India, v[AppFormProducts.Domestic]) : null, abroad);
        }).ToList();
        var together = r.AtVisit && !productWise
            ? new Together(Number(S.Capacity, r.CapacityValue, r.CapacityUnits), Number(S.Used, r.UsedValue, r.UsedUnits), If(S.India, r.India), If(S.Abroad, r.Abroad)) : null;
        if (together is { Capacity: null, Used: null, India: null, Abroad: null }) together = null;

        var months = r.ValidityMonths ?? DocumentLevels.DefaultValidityMonths;
        return new Detail(r.Id, r.Name ?? "", CertifiedListNames.Address(s, r.Address, r.District, r.State), If(S.Address, r.Pin), LevelRegistry.NameOf(r.Certification),
            s.Shows(S.From) ? Day(r.CertifiedOn) : null,
            s.Shows(S.To) && r.Status != "Withdrawn" && r.CertifiedOn is { } on ? Day(CertificateValidity.ValidTill(on, months)) : null,
            If(S.Size, r.Size) is { } size ? CertifiedListNames.Proper(size) : null,
            If(S.Sector, r.Sector) is { } code ? CertifiedListNames.Sector(code, r.SectorName) : null,
            r.AtVisit ? r.Source : found is null ? None : OwnEntry, r.AtVisit && s.Shows(S.Visit) ? Day(r.AssessmentDate) : null, products, together,
            r.AtVisit && If(S.Energy, r.Energy) is { } energy ? string.Join(", ", energy.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) : null,
            r.AtVisit ? If(S.Raw, r.RawImported) : null, r.AtVisit ? If(S.Outside, r.Outside) : null);
    }

    // ------------------------------------------------------------------ pictures

    /// <summary>The picture of a product as a small copy, made the first time it is asked for; null when there is none (or it is hidden).</summary>
    public async Task<string?> PictureAsync(S s, int id, int no, CancellationToken ct)
    {
        if (!s.Shows(S.Pictures) || await RowAsync(s, id, ct) is not { } r || await ProductsAsync(s, r, ct) is not { } products) return null;
        return no >= 0 && no < products.Count && PictureFile(r, products[no].Side) is { } file ? SmallCopy(file) : null;
    }

    /// <summary>The stored file: the site and remote assessors' pictures and the unit's own, in the record's folder only.</summary>
    private string? PictureFile(Row r, ProductSide side)
    {
        if (!side.Values.TryGetValue("productPhoto", out var value) || value.Length == 0) return null;
        var photos = new ReportPhotos(_roots ??= MsmeFilePaths.AppFileRoots(services, env, portal.Value), r.ZedId);
        var store = r.AtVisit ? "SaPhotos" : "Photos";
        var ids = new[] { r.ZedId, AssessmentInput.BaseZedId(r.ZedId) }.Distinct(StringComparer.OrdinalIgnoreCase);
        var candidates = value.Contains('/') || value.Contains('\\') ? [value]
            : Path.GetFileNameWithoutExtension(value).Length == 0 ? [] : ids.Select(z => $"mobileapi/{store}/{z}/{r.Certification}/BasicInfo/{value}");
        return photos.Locate(candidates) is { } relative ? ReportPhotos.Open(_roots, r.ZedId, relative) : null;
    }

    private IReadOnlyList<string>? _roots;

    /// <summary>
    /// {storage}/PublicPictures/…: at most <see cref="PictureSide"/> px and drawn again, so without the place, time and phone hidden in the
    /// original. A picture replaced since gets a new copy.
    /// </summary>
    private string? SmallCopy(string file)
    {
        var info = new FileInfo(file);
        var name = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{PictureSide}")))[..40];
        var folder = Path.Combine(MsmeFilePaths.Root(env, portal.Value), "PublicPictures", name[..2]);
        var copy = Path.Combine(folder, name + ".jpg");
        if (File.Exists(copy)) return copy;
        using var image = ReportPhotos.Downscale(file, PictureSide);
        using var jpeg = image?.EncodedData;
        if (jpeg is null)
        {
            log.LogWarning("Certified list: the picture {File} could not be read", info.Name);
            return null;
        }
        Directory.CreateDirectory(folder);
        var part = Path.Combine(folder, $"{name}.{Guid.NewGuid():N}.part");
        File.WriteAllBytes(part, jpeg.ToArray());
        try
        {
            File.Move(part, copy);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && File.Exists(copy))
        {
            // Another visitor asked for it at the same time and was first: the same picture.
            File.Delete(part);
        }
        return copy;
    }
}
