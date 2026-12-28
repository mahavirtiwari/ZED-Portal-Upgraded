using System.Globalization;
using System.Text.Json;
using Zed.Core.Data;
using Zed.Portal.Features.Incentives.Applicant;

namespace Zed.Portal.Features.Incentives.Staff;

/// <summary>Another claim of the unit with the same bill number: its application, certificate, bill date (yyyy-MM-dd, or as the old
/// form stored it) and amount.</summary>
public sealed record BillUse(int ApplicationId, string? CertificateNo, string? BillDate, decimal? Amount);

/// <summary>
/// 2026-12-29 (the user, old-versus-new rule 12): the same bill for another certificate is accepted, so whoever checks the claim is
/// told, at the bill number, which other claims of the unit used that bill (not rejected, submitted; those made before the framework
/// too), so the same amount is not paid twice. Read live for the staff pages only; it blocks nothing and the applicant never sees it.
/// </summary>
public sealed class BillUses
{
    /// <summary>The claims of the units: the scheme applications submitted and the Financial Assistance ones made before the framework.</summary>
    internal const string ClaimsSql = """
        SELECT F.Id, F.ZedId, F.SchemeCode, F.FormAnswers,
            F.CertficateNumber AS CertificateNo, F.InvoiceNo, F.InvoiceBillDate, F.AmountPaid
        FROM OPENJSON(@ZedIds) WITH (ZedId varchar(50) '$') J
        JOIN dbo.FinancialAssistance F ON F.ZedId = J.ZedId
        WHERE (F.SchemeCode IS NULL AND ISNULL(F.VerificationStatus, 1) <> 5 AND NULLIF(LTRIM(RTRIM(F.InvoiceNo)), '') IS NOT NULL)
            OR (F.SchemeCode IS NOT NULL AND ISNULL(F.SchemeStatus, 'Draft') NOT IN ('Draft', 'Rejected'))
        ORDER BY F.Id;
        """;

    public sealed class ClaimRow
    {
        public int Id { get; init; }
        public string? ZedId { get; init; }
        public string? SchemeCode { get; init; }
        public string? FormAnswers { get; init; }
        public string? CertificateNo { get; init; }
        public string? InvoiceNo { get; init; }
        public string? InvoiceBillDate { get; init; }
        public string? AmountPaid { get; init; }
    }

    public static readonly BillUses None = new([]);

    private readonly ILookup<string, ClaimRow> _claims;

    private BillUses(IReadOnlyList<ClaimRow> rows) =>
        _claims = rows.ToLookup(r => r.ZedId?.Trim() ?? "", StringComparer.OrdinalIgnoreCase);

    /// <summary>The claims of the units, in one read. It is information only: when it cannot be read the page opens without it.</summary>
    public static async Task<BillUses> ReadAsync(ISqlExecutor db, IEnumerable<string> zedIds, ILogger log, CancellationToken ct)
    {
        var ids = zedIds.Select(z => z.Trim()).Where(z => z.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) return None;
        try
        {
            return new BillUses(await db.QuerySqlAsync<ClaimRow>(ClaimsSql,
                new { ZedIds = new Dapper.DbString { Value = JsonSerializer.Serialize(ids), IsAnsi = false, Length = -1 } }, ct));
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "The bills used in other claims of {Units} unit(s) were not read", ids.Count);
            return None;
        }
    }

    /// <summary>True when the form has a bill number that may be used again with another certificate (<see cref="FormField.UniqueWith"/>).</summary>
    public static bool Asked(SchemeDefinition? def) => def?.Form.Sections.Any(s => s.Fields.Any(f => f.Unique && f.UniqueWith is not null)) == true;

    /// <summary>
    /// The unit's other claims of the scheme with this bill number (case and outer spaces ignored, as the duplicate rule). The claims
    /// made before the framework belong to Financial Assistance; <paramref name="def"/> null: only those.
    /// </summary>
    public IReadOnlyList<BillUse> Of(SchemeDefinition? def, string? zedId, int applicationId, string fieldKey, string? bill)
    {
        if (string.IsNullOrWhiteSpace(bill)) return [];
        var withLegacy = fieldKey == SchemeApplicantService.LegacyInvoiceField && (def is null || SchemeStore.Same(def.Code, SchemeTemplates.FaCode));
        var uses = new List<BillUse>();
        foreach (var row in _claims[zedId?.Trim() ?? ""].Where(r => r.Id != applicationId))
        {
            if (string.IsNullOrWhiteSpace(row.SchemeCode))
            {
                if (withLegacy && Same(row.InvoiceNo, bill))
                    uses.Add(new(row.Id, Text(row.CertificateNo), Text(row.InvoiceBillDate), SchemeCases.ParseMoney(row.AmountPaid)));
            }
            else if (def is not null && SchemeStore.Same(row.SchemeCode.Trim(), def.Code))
            {
                uses.AddRange(InAnswers(def.Form, row, fieldKey, bill));
            }
        }
        return uses;
    }

    private static IEnumerable<BillUse> InAnswers(SchemeForm form, ClaimRow row, string fieldKey, string bill)
    {
        var answers = Incentives.FormAnswers.Parse(row.FormAnswers);
        foreach (var s in form.Sections.Where(s => s.Fields.Any(f => f.Key == fieldKey && f.Unique)))
        {
            var items = answers.Sections.GetValueOrDefault(s.Key) ?? [];
            for (var i = 0; i < items.Count; i++)
            {
                if (s.Repeating && !items[i].Saved) continue;
                var values = items[i].Values;
                foreach (var u in ApplicantForm.UniqueValues(form, answers, s.Key, i).Where(u => u.Field.Key == fieldKey && Same(u.Value, bill)))
                {
                    var date = (s.Fields.FirstOrDefault(f => f.Key == "invoice_date") ?? s.Fields.FirstOrDefault(f => f.Type == "date"))?.Key;
                    var amount = s.Fields.FirstOrDefault(f => f.IsClaim)?.Key;
                    yield return new(row.Id, Text(u.WithValue), date is null ? null : Text(values.GetValueOrDefault(date)),
                        amount is not null && decimal.TryParse(values.GetValueOrDefault(amount), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null);
                }
            }
        }
    }

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
    private static string? Text(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}
