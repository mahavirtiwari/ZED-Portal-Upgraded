using Dapper;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Models.Assessor;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2027-01-02 (rule 73, the user approved designs/rule-73-unit-details-view-only.png): "Unit Details", the basic information the unit
/// filled in its app, to read only, for the lead assessor of an allotted case: the answers under the form's own labels (Admin → App
/// Forms, as the case was paid), the site exterior photos and the products' photos. A product or photo the unit corrected on an NC is
/// shown as corrected. Nothing is stored.
/// </summary>
public sealed partial class SAController
{
    internal static class UnitDetailsData
    {
        /// <summary>The photos in force: the unit's own, else those of the last NC it answered.</summary>
        public const string SitePhotosSql =
            "SELECT PhotoId, PhotoExtension FROM dbo.MsmePhotos P WHERE ZedId = @ZedId AND Certification = @Level AND PhotoType = 'SiteExteriorPhotos' " +
            "AND ISNULL(NcCount, 0) = (SELECT MAX(ISNULL(NcCount, 0)) FROM dbo.MsmePhotos WHERE ZedId = @ZedId AND Certification = @Level " +
            "AND PhotoType = 'SiteExteriorPhotos') ORDER BY Id;";

        public const string RawMaterialsSql =
            "SELECT RawMaterialName, Percentage, CountryName FROM dbo.MsmeRawMaterials WHERE ZedId = @ZedId AND Certification = @Level " +
            "AND ISNULL(NcCount, 0) = 0 ORDER BY Id;";

        /// <summary>The photos of the products the unit answered an NC on, the latest round last.</summary>
        public const string CorrectedSql =
            "SELECT ProductName, ProductPhoto, ProductDescriptionPhoto FROM dbo.MsmeProducts WHERE ZedId = @ZedId AND Certification = @Level " +
            "AND NcCount > 0 AND MsmeUpdatedDate IS NOT NULL ORDER BY NcCount, Id;";

        public const string FilledOnSql =
            "SELECT TOP (1) CONVERT(varchar(10), EvidenceSubmissionDate, 23) FROM dbo.MsmeCertifications WHERE ZedId = @ZedId " +
            "AND Certification = @Level ORDER BY Id DESC;";

        public sealed record PhotoRow(string? PhotoId, string? PhotoExtension);
        public sealed record RawMaterialRow(string? RawMaterialName, string? Percentage, string? CountryName);
        public sealed record CorrectedRow(string? ProductName, string? ProductPhoto, string? ProductDescriptionPhoto);
    }

    private const string UnitBasicInfoFolder = "BasicInfo", UnitSiteFolder = "SiteExteriorPhotos";

    /// <summary>The unit's basic information of a case, for its lead assessor.</summary>
    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public Task<IActionResult> UnitDetails(SaAssessmentRequest request, CancellationToken ct) => Guarded(nameof(UnitDetails), async () =>
    {
        if (await AssessorRefusalAsync(nameof(UnitDetails), request.saId, ct) is { } refused) return refused;
        if (!await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.Lead, ct))
            return await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.Co, ct)
                ? Fail(LeadStepOnly) : NotAllotted(nameof(UnitDetails), request.saId, request.zedId);
        return LegacyJson((await UnitDetailsAsync(request.zedId!.Trim(), request.certificationType!.Trim(), ct)).Answer);
    });

    /// <summary>One of the photos <see cref="UnitDetails"/> named, for the phone's downloader (GET with the app token header).</summary>
    [HttpGet]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public async Task<IActionResult> UnitPhoto(SaUnitPhotoRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.name) || await AssessorRefusalAsync(nameof(UnitPhoto), request.saId, ct) is not null
            || !await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.Lead, ct)) return NotFound();
        var (zedId, level) = (request.zedId!.Trim(), request.certificationType!.Trim());
        // Only a file of this case's own answers is sent, from the folder it was found in.
        var files = (await UnitDetailsAsync(zedId, level, ct)).Files;
        if (!files.TryGetValue(request.name.Trim(), out var folder)) return NotFound();
        var path = Path.Combine(storage.Folder("Photos", zedId, level, folder), MobileStorage.Segment(request.name));
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return PhysicalFile(path, path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "application/pdf"
            : path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg");
    }

    private async Task<(SaUnitDetails Answer, IReadOnlyDictionary<string, string> Files)> UnitDetailsAsync(string zedId, string level, CancellationToken ct)
    {
        const char c = AppFormCatalogue.ColumnSeparator;
        var forms = HttpContext.RequestServices.GetRequiredService<AppForms>();
        var form = await forms.GetAsync(portal.System, AppFormCatalogue.MsmeBasicInfo, ct, await AppFormUnit.ForAsync(db, zedId, level, ct))
            ?? throw new InvalidOperationException("The unit's basic information form is missing.");
        var key = new { ZedId = Ansi(zedId), Level = Ansi(level) };
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // A photo is named only while its file is there (a product without one is stored as ".jpg").
        string? Photo(string? name, string folder)
        {
            var n = name?.Trim();
            if (string.IsNullOrEmpty(n) || n.StartsWith('.')) return null;
            try
            {
                if (!storage.Exists(n, "Photos", zedId, level, folder)) return null;
            }
            catch (UnsafePathException)
            {
                return null;
            }
            files.TryAdd(n, folder);
            return n;
        }

        string Label(string field, string fallback) => form.Find(field)?.Label is { Length: > 0 } l ? l : fallback;
        static string? Text(string? v) => string.IsNullOrWhiteSpace(v) || v.Trim() == "-" ? null : v.Trim();

        // ----- products -----
        var corrected = (await db.QuerySqlAsync<UnitDetailsData.CorrectedRow>(UnitDetailsData.CorrectedSql, key, ct))
            .GroupBy(r => r.ProductName?.Trim() ?? "", StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        List<SaUnitAnswer> Customers(string prefix, string? domestic, string? international, string? capacity, string? capacityUnits, string? used,
            string? usedUnits, bool exported)
        {
            static string? Join(string? value, string? units) => Text(value) is { } v ? $"{v} {Text(units)}".Trim() : null;
            var list = new List<SaUnitAnswer>();
            void Add(string field, string fallback, string? value)
            {
                // Not asked any more, and nothing stored: no empty line.
                if (value is null && form.Find(prefix + field) is not { Active: true }) return;
                list.Add(new SaUnitAnswer { label = ProductBlocks.PairTitle(Label(prefix + field, fallback)), value = value });
            }
            Add(AppFormProducts.Domestic, "Key domestic customers", Text(domestic));
            if (exported || Text(international) is not null) Add(AppFormProducts.International, "Key international customers", Text(international));
            Add(AppFormProducts.CapacityValue, "Monthly manufacturing capacity", Join(capacity, capacityUnits));
            Add(AppFormProducts.UtilizationValue, "Monthly utilization", Join(used, usedUnits));
            return list;
        }
        var products = (await ProductBlocks.RowsAsync(db, zedId, level, ct)).Where(r => r.Source == "da").Select(r =>
        {
            var fixes = corrected.GetValueOrDefault(r.ProductName?.Trim() ?? "");
            string? Latest(string? own, Func<UnitDetailsData.CorrectedRow, string?> of) =>
                fixes?.Select(f => Photo(of(f), UnitBasicInfoFolder)).LastOrDefault(n => n is not null) ?? Photo(own, UnitBasicInfoFolder);
            return new SaUnitProduct
            {
                name = r.ProductName?.Trim(),
                exported = Text(r.Exported),
                photo = Latest(r.ProductPhoto, f => f.ProductPhoto),
                descriptionPhoto = Latest(r.ProductDescriptionPhoto, f => f.ProductDescriptionPhoto),
                answers = form.ProductWise
                    ? Customers(AppFormProducts.List + c, r.DomesticCustomers, r.InternationalCustomers, r.ManufacturingCapacityValue,
                        r.ManufacturingCapacityUnits, r.MonthlyUtilizationValue, r.MonthlyUtilizationUnits, Same(r.Exported, "Yes"))
                    : [],
            };
        }).ToList();

        // ----- raw material -----
        var unit = (await db.QuerySqlAsync<UnitAnswersRow>(AppFormStandardAnswers.ReadSql, new { ZedId = Ansi(zedId), CertificationType = Ansi(level) }, ct))
            .FirstOrDefault() ?? new UnitAnswersRow();
        var raw = (await db.QuerySqlAsync<UnitDetailsData.RawMaterialRow>(UnitDetailsData.RawMaterialsSql, key, ct))
            .Where(m => Text(m.RawMaterialName) is not null)
            .Select(m => new SaUnitRawMaterial { name = Text(m.RawMaterialName), percentage = Text(m.Percentage)?.TrimEnd('%', ' '), country = Text(m.CountryName) }).ToList();

        // ----- the rest, in the order of the unit's own screen -----
        var others = new List<SaUnitAnswer>();
        void Other(string field, string fallback, string? value)
        {
            if (value is not null || form.Find(field) is { Active: true }) others.Add(new SaUnitAnswer { label = Label(field, fallback), value = value });
        }
        // A case paid before the details of each product: once for the unit.
        if (!form.ProductWise)
            others.AddRange(Customers("", unit.DomesticCustomers, unit.InternationalCustomers, unit.ManufacturingCapacityValue, unit.ManufacturingCapacityUnits,
                unit.MonthlyUtilizationValue, unit.MonthlyUtilizationUnits, true));
        Other("auditsConducted", "3rd party financial audits conducted?", Text(unit.AuditsConducted));
        Other("outsourcedProcesses", "Processes outsourced, if any", Text(unit.OutsourcedProcesses));
        var energy = AppFormUnit.Split(unit.EnergySources);
        if (energy.Count > 0 || form.Find("energySources") is { Active: true })
            others.Add(new SaUnitAnswer { label = Label("energySources", "Energy source(s) used"), items = [.. energy] });
        others.AddRange(await OwnFieldsAsync(forms, form, zedId, level, Photo, ct));

        var site = (await db.QuerySqlAsync<UnitDetailsData.PhotoRow>(UnitDetailsData.SitePhotosSql, key, ct))
            .Select(p => Photo($"{p.PhotoId?.Trim()}.{(Same(p.PhotoExtension, "pdf") ? "pdf" : "jpg")}", UnitSiteFolder)).OfType<string>().ToList();

        var imported = Text(unit.RawMaterialImported);
        return (new SaUnitDetails
        {
            status = "1",
            filledOn = (await db.QuerySqlAsync<string?>(UnitDetailsData.FilledOnSql, key, ct)).FirstOrDefault(),
            sitePhotos = site,
            products = products,
            rawMaterial = imported is null && raw.Count == 0 ? null
                : new SaUnitAnswer { label = Label("rawMaterialImported", "Whether raw material is imported?"), value = imported },
            rawMaterials = raw,
            answers = others,
        }, files);
    }

    /// <summary>The answers to the fields the Admin added to the unit's form.</summary>
    private static async Task<IReadOnlyList<SaUnitAnswer>> OwnFieldsAsync(AppForms forms, EffectiveAppForm form, string zedId, string level,
        Func<string?, string, string?> photo, CancellationToken ct)
    {
        var fields = form.CustomFields.Where(f => f.Active).ToList();
        if (fields.Count == 0) return [];
        var values = (await forms.Store.ValuesAsync(zedId, level, ct))
            .Where(v => Same(v.FormKey, AppFormCatalogue.MsmeBasicInfo))
            .GroupBy(v => v.FieldKey, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);
        List<string> Names(IEnumerable<string> ids) => ids.Where(id => AppFormRules.PhotoId().IsMatch(id))
            .Select(id => photo(id + ".jpg", UnitBasicInfoFolder)).OfType<string>().ToList();
        var list = new List<SaUnitAnswer>();
        foreach (var f in fields)
        {
            if (values.GetValueOrDefault(f.Key) is not { Length: > 0 } stored) continue;
            if (f.Type == AppFieldTypes.Photo) list.Add(new SaUnitAnswer { label = f.Label, photos = Names(AppFormRules.ParseOptions(stored)) });
            else if (f.Type != AppFieldTypes.Rows) list.Add(new SaUnitAnswer { label = f.Label, value = AppFormRules.Display(f.Type, stored) });
            else
                foreach (var (entry, i) in AppFormRules.Entries(f, stored).Select((e, i) => (e, i)))
                    list.Add(new SaUnitAnswer
                    {
                        label = $"{f.Label} {i + 1}",
                        value = string.Join("\n", entry.Where(x => x.Text.Length > 0).Select(x => $"{x.Label}: {x.Text}")) is { Length: > 0 } text ? text : null,
                        photos = Names(entry.SelectMany(x => x.Photos)) is { Count: > 0 } p ? p : null,
                    });
        }
        return list;
    }

    private sealed record UnitAnswersRow
    {
        public string? AuditsConducted { get; init; }
        public string? DomesticCustomers { get; init; }
        public string? InternationalCustomers { get; init; }
        public string? RawMaterialImported { get; init; }
        public string? OutsourcedProcesses { get; init; }
        public string? EnergySources { get; init; }
        public string? ManufacturingCapacityUnits { get; init; }
        public string? ManufacturingCapacityValue { get; init; }
        public string? MonthlyUtilizationUnits { get; init; }
        public string? MonthlyUtilizationValue { get; init; }
    }
}
