using System.Text.RegularExpressions;
using Dapper;
using Zed.Core.Data;

namespace Zed.Core.Forms;

/// <summary>One side's product: its row (<paramref name="Source"/> "da" dbo.MsmeProducts, "sa" dbo.SaProducts) and its raw details by column key.</summary>
public sealed record ProductSide(int Id, string Source, IReadOnlyDictionary<string, string> Values);

/// <summary>
/// A detail of a product, the unit's answer and the assessor's. A side is null when that side has no such product; "" when it left the
/// detail empty; <paramref name="DaAsked"/> / <paramref name="SaAsked"/> false when that side was not asked (a product not exported).
/// </summary>
public sealed record ProductLine(string Key, string Label, string? Da, string? Sa, bool DaAsked, bool SaAsked);

/// <summary>A product with all its details; a side is null when only the other one has the product.</summary>
public sealed record ProductBlock(int No, string Name, ProductSide? Da, ProductSide? Sa, IReadOnlyList<ProductLine> Lines);

/// <summary>
/// 2026-12-29 (the user approved design-mockups/product-details-design.html): the products of a case one block each, the applicant's
/// (desktop) and the assessor's (site) details side by side, for the Basic information tab and the assessment report. The two sides are
/// kept apart: they are only shown together when both entered a product of the same name.
/// </summary>
public static partial class ProductBlocks
{
    /// <summary>The line of the photos (which of them are there; the pages draw the photos themselves), of the capacity and of the utilisation.</summary>
    public const string Photos = "photos", Capacity = "capacity", Utilization = "utilization";

    public const string Sql = """
        SELECT 'da' AS Source, Id, ProductName, Exported, ProductPhoto, ProductDescriptionPhoto, DomesticCustomers, InternationalCustomers,
            ManufacturingCapacityUnits, ManufacturingCapacityValue, MonthlyUtilizationUnits, MonthlyUtilizationValue, SaProductPhoto, SaProductDescriptionPhoto,
            SaDomesticCustomers, SaInternationalCustomers, SaManufacturingCapacityUnits, SaManufacturingCapacityValue, SaMonthlyUtilizationUnits, SaMonthlyUtilizationValue
        FROM dbo.MsmeProducts WHERE ZedId = @ZedId AND Certification = @Certification AND ISNULL(NcCount, 0) = 0
        UNION ALL
        SELECT 'sa', Id, ProductName, Exported, ProductPhoto, ProductDescriptionPhoto, DomesticCustomers, InternationalCustomers,
            ManufacturingCapacityUnits, ManufacturingCapacityValue, MonthlyUtilizationUnits, MonthlyUtilizationValue, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL
        FROM dbo.SaProducts WHERE ZedId = @ZedId AND Certification = @Certification AND ISNULL(NcCount, 0) = 0
        ORDER BY Source, Id;
        """;

    public sealed record Row
    {
        public string Source { get; init; } = "da";
        public int Id { get; init; }
        public string? ProductName { get; init; }
        public string? Exported { get; init; }
        public string? ProductPhoto { get; init; }
        public string? ProductDescriptionPhoto { get; init; }
        public string? DomesticCustomers { get; init; }
        public string? InternationalCustomers { get; init; }
        public string? ManufacturingCapacityUnits { get; init; }
        public string? ManufacturingCapacityValue { get; init; }
        public string? MonthlyUtilizationUnits { get; init; }
        public string? MonthlyUtilizationValue { get; init; }
        public string? SaProductPhoto { get; init; }
        public string? SaProductDescriptionPhoto { get; init; }
        public string? SaDomesticCustomers { get; init; }
        public string? SaInternationalCustomers { get; init; }
        public string? SaManufacturingCapacityUnits { get; init; }
        public string? SaManufacturingCapacityValue { get; init; }
        public string? SaMonthlyUtilizationUnits { get; init; }
        public string? SaMonthlyUtilizationValue { get; init; }

        /// <summary>The product as the applicant (or, for a "sa" row, the site assessor) entered it.</summary>
        public ProductSide Own() => Side(Source, ProductPhoto, ProductDescriptionPhoto, DomesticCustomers, InternationalCustomers,
            ManufacturingCapacityUnits, ManufacturingCapacityValue, MonthlyUtilizationUnits, MonthlyUtilizationValue);

        /// <summary>The remote assessor's answers, kept on the applicant's row; null when there are none yet.</summary>
        internal ProductSide? Remote() =>
            new[] { SaProductPhoto, SaProductDescriptionPhoto, SaDomesticCustomers, SaInternationalCustomers, SaManufacturingCapacityUnits,
                SaManufacturingCapacityValue, SaMonthlyUtilizationUnits, SaMonthlyUtilizationValue }.All(string.IsNullOrWhiteSpace)
                ? null
                : Side(Source, SaProductPhoto, SaProductDescriptionPhoto, SaDomesticCustomers, SaInternationalCustomers,
                    SaManufacturingCapacityUnits, SaManufacturingCapacityValue, SaMonthlyUtilizationUnits, SaMonthlyUtilizationValue);

        /// <summary>Added by the remote assessor (SP_ASSESSMENT_RA_ADD_PRODUCTS): the applicant did not enter it.</summary>
        public bool AssessorOnly => Source == "da" && string.IsNullOrWhiteSpace(ProductPhoto) && string.IsNullOrWhiteSpace(ProductDescriptionPhoto)
            && !(string.IsNullOrWhiteSpace(SaProductPhoto) && string.IsNullOrWhiteSpace(SaProductDescriptionPhoto));

        private ProductSide Side(string source, string? photo, string? description, string? domestic, string? international, string? capacityUnits,
            string? capacityValue, string? utilizationUnits, string? utilizationValue) => new(Id, source, new Dictionary<string, string>
            {
                [AppFormProducts.Exported] = Clean(Exported),
                ["productPhoto"] = Clean(photo),
                ["productDescriptionPhoto"] = Clean(description),
                [AppFormProducts.Domestic] = Clean(domestic),
                [AppFormProducts.International] = Clean(international),
                [AppFormProducts.CapacityUnits] = Clean(capacityUnits),
                [AppFormProducts.CapacityValue] = Clean(capacityValue),
                [AppFormProducts.UtilizationUnits] = Clean(utilizationUnits),
                [AppFormProducts.UtilizationValue] = Clean(utilizationValue),
            });
    }

    /// <summary>The case's products, or null when its form asks the six questions once for the unit (paid before migration 0303).</summary>
    public static async Task<IReadOnlyList<ProductBlock>?> ReadAsync(ISqlExecutor db, EffectiveAppForm? msme, EffectiveAppForm? assessor,
        string zedId, string certification, CancellationToken ct)
    {
        if (msme?.ProductWise != true && assessor?.ProductWise != true) return null;
        return Build(await RowsAsync(db, zedId, certification, ct), msme, assessor);
    }

    public static Task<IReadOnlyList<Row>> RowsAsync(ISqlExecutor db, string zedId, string certification, CancellationToken ct) =>
        db.QuerySqlAsync<Row>(Sql, new
        {
            ZedId = new DbString { Value = zedId.Trim(), IsAnsi = true, Length = 50 },
            Certification = new DbString { Value = certification.Trim(), IsAnsi = true, Length = 50 },
        }, ct);

    public static IReadOnlyList<ProductBlock> Build(IReadOnlyList<Row> rows, EffectiveAppForm? msme, EffectiveAppForm? assessor)
    {
        var site = rows.Where(r => r.Source == "sa").ToList();
        var blocks = new List<ProductBlock>();
        void Add(string? name, ProductSide? da, ProductSide? sa) => blocks.Add(new ProductBlock(blocks.Count + 1, Clean(name), da, sa, Lines(msme, assessor, da, sa)));
        foreach (var r in rows.Where(r => r.Source == "da"))
        {
            var same = site.FirstOrDefault(s => Name(s.ProductName) == Name(r.ProductName));
            if (same is not null) site.Remove(same);
            Add(r.ProductName, r.AssessorOnly ? null : r.Own(), same?.Own() ?? r.Remote());
        }
        foreach (var s in site) Add(s.ProductName, null, s.Own());
        return blocks;
    }

    private static List<ProductLine> Lines(EffectiveAppForm? msme, EffectiveAppForm? assessor, ProductSide? da, ProductSide? sa)
    {
        AppField? Column(EffectiveAppForm? form, string key) =>
            form?.Find(AppFormProducts.List + AppFormCatalogue.ColumnSeparator + key) is { Active: true } c ? c : null;
        var lines = new List<ProductLine>();
        // Text: how a side's answer reads; asked: the side's form has it, and its condition (the product is exported) is met.
        void Line(string key, string column, Func<ProductSide, string> text, Func<string, string>? label = null)
        {
            var (d, s) = (Column(msme, column), Column(assessor, column));
            if ((d ?? s) is not { } field) return;
            static bool Met(AppField? c, ProductSide? side) => c is not null && (side is null || c.When is null
                || string.Equals(side.Values[AppFormProducts.Exported], c.When.EqualsValue, StringComparison.OrdinalIgnoreCase));
            var (daAsked, saAsked) = (Met(d, da), Met(s, sa));
            if (!(da is not null && daAsked) && !(sa is not null && saAsked)) return;
            lines.Add(new ProductLine(key, label is null ? field.Label : label(field.Label), da is null ? null : daAsked ? text(da) : "",
                sa is null ? null : saAsked ? text(sa) : "", daAsked, saAsked));
        }
        string PhotoNames(ProductSide side, EffectiveAppForm? form) => string.Join(", ", new[] { "productPhoto", "productDescriptionPhoto" }
            .Where(k => side.Values[k].Length > 0).Select(k => (Column(form, k) ?? Column(msme, k) ?? Column(assessor, k))?.Label).OfType<string>());

        Line(AppFormProducts.Exported, AppFormProducts.Exported, x => x.Values[AppFormProducts.Exported]);
        if ((Column(msme, "productPhoto") ?? Column(msme, "productDescriptionPhoto") ?? Column(assessor, "productPhoto") ?? Column(assessor, "productDescriptionPhoto")) is not null)
            lines.Add(new ProductLine(Photos, "Photos", da is null ? null : PhotoNames(da, msme), sa is null ? null : PhotoNames(sa, assessor), true, true));
        Line(AppFormProducts.Domestic, AppFormProducts.Domestic, x => x.Values[AppFormProducts.Domestic]);
        Line(AppFormProducts.International, AppFormProducts.International, x => x.Values[AppFormProducts.International]);
        Line(Capacity, AppFormProducts.CapacityValue, x => $"{x.Values[AppFormProducts.CapacityValue]} {x.Values[AppFormProducts.CapacityUnits]}".Trim(), PairTitle);
        Line(Utilization, AppFormProducts.UtilizationValue, x => $"{x.Values[AppFormProducts.UtilizationValue]} {x.Values[AppFormProducts.UtilizationUnits]}".Trim(), PairTitle);
        return lines;
    }

    /// <summary>"Monthly manufacturing capacity (value)" → "Monthly manufacturing capacity": the value and its unit are one line.</summary>
    private static string PairTitle(string label) => ValueSuffix().Replace(label, "");

    [GeneratedRegex(@"\s*\((value|unit)\)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ValueSuffix();

    private static string Clean(string? v) => v?.Trim() is { } s && s != "-" ? s : "";

    private static string Name(string? v) => Clean(v).ToUpperInvariant();
}
