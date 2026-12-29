using Dapper;
using Zed.Core.Data;

namespace Zed.Core.Forms;

#pragma warning disable IDE1006 // lower-case names are the apps' contract
/// <summary>2026-12-29: the details of one product as the apps send them (<see cref="AppFormProducts"/>).</summary>
public interface IProductAnswers
{
    string? productName { get; }
    string? exported { get; }
    string? domesticCustomers { get; }
    string? internationalCustomers { get; }
    string? monthlyManufacturingCapacityUnits { get; }
    string? monthlyManufacturingCapacityValue { get; }
    string? monthlyUtilizationUnits { get; }
    string? monthlyUtilizationValue { get; }
}
#pragma warning restore IDE1006

/// <summary>A product's row as the Basic Information procedure stored it, with the details to add to it.</summary>
public sealed record ProductDetailsRow(string? ProductName, string? Exported, string? ProductPhoto, string? ProductDescriptionPhoto,
    string? DomesticCustomers, string? InternationalCustomers, string? ManufacturingCapacityUnits, string? ManufacturingCapacityValue,
    string? MonthlyUtilizationUnits, string? MonthlyUtilizationValue);

/// <summary>
/// 2026-12-29 (migration 0303): the details of each product. The apps' procedures (SP_APP_MSME_INSERT_BASIC_INFO,
/// SP_APP_SA_INSERT_BASIC_INFO, SP_APP_SURVEILLANCE_INSERT_BASIC_INFO) write the product rows; the details are added to those rows here.
/// </summary>
public static class ProductAnswers
{
    /// <summary>The unit's own products, and those the site assessor entered at the visit.</summary>
    public const string MsmeTable = "MsmeProducts", SiteTable = "SaProducts";

    private const string Same = "ISNULL(ProductName, '') = ISNULL(@ProductName, '') AND ISNULL(Exported, '') = ISNULL(@Exported, '') " +
        "AND ISNULL(ProductPhoto, '') = ISNULL(@ProductPhoto, '') AND ISNULL(ProductDescriptionPhoto, '') = ISNULL(@ProductDescriptionPhoto, '')";

    /// <summary>One product: the n-th of the rows with the same name, answer and photos (the procedures return no row ids).</summary>
    public static string SaveSql(string table) =>
        "WITH Rows AS (SELECT DomesticCustomers, InternationalCustomers, ManufacturingCapacityUnits, ManufacturingCapacityValue, MonthlyUtilizationUnits, " +
        $"MonthlyUtilizationValue, ROW_NUMBER() OVER (ORDER BY Id) AS Nth FROM dbo.{Table(table)} " +
        $"WHERE ZedId = @ZedId AND Certification = @Certification AND ISNULL(NcCount, 0) = 0 AND {Same}) " +
        "UPDATE Rows SET DomesticCustomers = @DomesticCustomers, InternationalCustomers = @InternationalCustomers, " +
        "ManufacturingCapacityUnits = @ManufacturingCapacityUnits, ManufacturingCapacityValue = @ManufacturingCapacityValue, " +
        "MonthlyUtilizationUnits = @MonthlyUtilizationUnits, MonthlyUtilizationValue = @MonthlyUtilizationValue WHERE Nth = @Nth;";

    private static string Table(string table) => table is MsmeTable or SiteTable ? table : throw new ArgumentException("Not a product table.", nameof(table));

    private static DbString Ansi(string? value, int length) => new() { Value = value, IsAnsi = true, Length = length };

    /// <summary>Adds the details to the rows just written, all or none; false when a row was not found.</summary>
    public static async Task<bool> SaveAsync(ISqlExecutor db, string table, string zedId, string certification, IReadOnlyList<ProductDetailsRow> products,
        CancellationToken ct)
    {
        if (products.Count == 0) return true;
        var nth = new Dictionary<(string, string, string, string), int>();
        var rows = products.Select(p =>
        {
            var key = (p.ProductName?.Trim().ToUpperInvariant() ?? "", p.Exported ?? "", p.ProductPhoto ?? "", p.ProductDescriptionPhoto ?? "");
            nth[key] = nth.GetValueOrDefault(key) + 1;
            return new
            {
                ZedId = Ansi(zedId, 50), Certification = Ansi(certification, 50), ProductName = Ansi(p.ProductName, 200), Exported = Ansi(p.Exported, 50),
                ProductPhoto = Ansi(p.ProductPhoto, 50), ProductDescriptionPhoto = Ansi(p.ProductDescriptionPhoto, 50),
                DomesticCustomers = Ansi(p.DomesticCustomers, 5000), InternationalCustomers = Ansi(p.InternationalCustomers, 5000),
                ManufacturingCapacityUnits = Ansi(p.ManufacturingCapacityUnits, 50), ManufacturingCapacityValue = Ansi(p.ManufacturingCapacityValue, 50),
                MonthlyUtilizationUnits = Ansi(p.MonthlyUtilizationUnits, 50), MonthlyUtilizationValue = Ansi(p.MonthlyUtilizationValue, 50),
                Nth = nth[key],
            };
        }).ToList();
        return await db.InTransactionAsync(async tx => await tx.ExecuteSqlAsync(SaveSql(table), rows, ct), ct) >= products.Count;
    }
}
