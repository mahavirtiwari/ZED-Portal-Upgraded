using Zed.Core.Data;

namespace Zed.Portal.Features.Documents;

/// <summary>
/// 2026-12-24 (full application run): the "Conformance" of the products in a report with a visit. The procedure lists the products
/// the site assessor recorded (SaProducts), whose own IsVerified nothing fills, so the column was always empty. The answers are on
/// the unit's declared products (MsmeProducts): the visit's (IsSaVerified), else the desktop assessor's (IsVerified), matched by
/// the product's name. A product only the site assessor added has no answer and stays without one.
/// </summary>
internal static class ReportProductAnswers
{
    public const string Sql = """
        SELECT ProductName, IsVerified, AssessorRemarks, IsSaVerified, SaAssessorRemarks FROM dbo.MsmeProducts
        WHERE ZedId = @ZedId AND Certification = @Certification AND ISNULL(NcCount, 0) = 0 ORDER BY Id;
        """;

    public sealed record Answer
    {
        public string? ProductName { get; init; }
        public string? IsVerified { get; init; }
        public string? AssessorRemarks { get; init; }
        public string? IsSaVerified { get; init; }
        public string? SaAssessorRemarks { get; init; }
    }

    /// <summary>The first assessment's product rows without any answer.</summary>
    public static IReadOnlyList<IDictionary<string, object?>> Missing(ResultSets sets) =>
        sets[1].Where(p => p.Text("IsVerified").Trim().Length == 0 && p.Text("IsSaVerified").Trim().Length == 0).ToList();

    public static void Fill(ResultSets sets, IReadOnlyList<Answer> answers)
    {
        foreach (var row in Missing(sets))
        {
            if (answers.FirstOrDefault(a => Name(a.ProductName) == Name(row.Text("ProductName"))) is not { } a) continue;
            var visit = !string.IsNullOrWhiteSpace(a.IsSaVerified);
            row["IsVerified"] = (visit ? a.IsSaVerified : a.IsVerified)?.Trim();
            row["AssessorRemarks"] = visit ? a.SaAssessorRemarks : a.AssessorRemarks;
        }
    }

    private static string Name(string? value) => (value ?? "").Trim().ToUpperInvariant();
}
