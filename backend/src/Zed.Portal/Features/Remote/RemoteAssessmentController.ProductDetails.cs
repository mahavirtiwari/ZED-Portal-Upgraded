using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Remote;

/// <summary>
/// 2026-12-29 (migration 0303, the user: "Applicant and assessor will capture details for each product"): the customers, the capacity
/// and the utilisation of each product, on a case whose form asks them so (<see cref="EffectiveAppForm.ProductWise"/>). The remote
/// assessor enters them here (kept beside the photos taken of the unit's product, dbo.MsmeProducts.Sa...); at an onsite assessment the
/// ZED SA app captured them (dbo.SaProducts) and the lead assessor can correct them here, as the other Basic Information answers.
/// </summary>
public sealed partial class RemoteAssessmentController
{
    /// <summary>A detail as the assessor's form asks it (a column of Products).</summary>
    public sealed record ProductDetailField(string Key, string Label, string Type, bool Required)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Help { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<string>? Options { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? MaxLength { get; init; }
        /// <summary>Asked only of an exported product.</summary>
        public bool ExportedOnly { get; init; }
    }

    /// <param name="Blocks">The products, the unit's details and the assessor's side by side.</param>
    /// <param name="Fields">What the assessor answers for each of them.</param>
    public sealed record ProductDetailsView(IReadOnlyList<ProductBlock> Blocks, IReadOnlyList<ProductDetailField> Fields);

    /// <param name="Source">"da": the unit's product (a remote assessment); "sa": a product the ZED SA app captured.</param>
    public sealed record ProductDetailsRequest(string? Source, int Id, Dictionary<string, string?>? Values);

    private async Task<(EffectiveAppForm? Msme, EffectiveAppForm? Assessor)> ProductFormsAsync(string zedId, string level, CancellationToken ct)
    {
        var forms = HttpContext.RequestServices.GetRequiredService<AppForms>();
        var unit = await AppFormUnit.ForAsync(db, zedId, level, ct);
        return (await forms.GetAsync(host.System, AppFormCatalogue.MsmeBasicInfo, ct, unit), await forms.GetAsync(host.System, AppFormCatalogue.AssessorBasicInfo, ct, unit));
    }

    /// <summary>The form of the assessor's answers: the ZED SA app's at a visit, else the unit's own (as the other answers of this page).</summary>
    private EffectiveAppForm? AnswerForm(RemoteRecord record, (EffectiveAppForm? Msme, EffectiveAppForm? Assessor) forms) =>
        OnsiteReview(record) ? forms.Assessor : forms.Msme;

    private async Task<ProductDetailsView?> ProductDetailsAsync(string zedId, string level, RemoteRecord record, CancellationToken ct)
    {
        var forms = await ProductFormsAsync(zedId, level, ct);
        var form = AnswerForm(record, forms);
        // A remote assessment has one form for both sides, so its lines are the unit's questions.
        if (await ProductBlocks.ReadAsync(db, forms.Msme, OnsiteReview(record) ? forms.Assessor : forms.Msme, zedId, level, ct) is not { } blocks) return null;
        var columns = form?.Find(AppFormProducts.List)?.Columns ?? [];
        return new ProductDetailsView(blocks, columns.Where(c => c.Active && AppFormProducts.Keys.Contains(c.Key)).Select(c =>
            new ProductDetailField(c.Key, c.Label, c.Type, c.Required) { Help = c.Help, Options = c.Options, MaxLength = c.MaxLength, ExportedOnly = c.When is not null }).ToList());
    }

    [HttpPost("product-details")]
    public async Task<ActionResult<MessageResponse>> SaveProductDetails(string zedId, string certification, ProductDetailsRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        var form = AnswerForm(record!, await ProductFormsAsync(zedId, level!, ct));
        if (form?.ProductWise != true || req.Values is null) return this.Problem400("Invalid request.");
        // The remote assessor answers beside the unit's product; a visit's answers are on the products the ZED SA app captured.
        if (req.Source != (OnsiteReview(record!) ? "sa" : "da")) return this.Problem400("Invalid request.");
        var row = (await ProductBlocks.RowsAsync(db, zedId, level!, ct)).FirstOrDefault(r => r.Source == req.Source && r.Id == req.Id);
        if (row is null) return NotFound();

        var asked = (form.Find(AppFormProducts.List)?.Columns ?? []).Where(c => c.Active && AppFormProducts.Keys.Contains(c.Key)
            && (c.When is null || string.Equals(row.Exported?.Trim(), c.When.EqualsValue, StringComparison.OrdinalIgnoreCase))).ToList();
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in asked)
        {
            var value = req.Values.FirstOrDefault(v => string.Equals(v.Key, c.Key, StringComparison.OrdinalIgnoreCase)).Value?.Trim();
            if (value is not { Length: > 0 }) continue;
            var max = c.Key is AppFormProducts.Domestic or AppFormProducts.International ? 5000 : 50;
            if (value.Length > max) return this.Problem400($"{c.Label}: at most {max} characters.");
            if (LegacyText.Problem(value, c.Label) is { } unsaved) return this.Problem400(unsaved);
            values[c.Key] = value;
        }
        // The utilisation is always in the unit of this product's capacity.
        if (values.ContainsKey(AppFormProducts.UtilizationValue) && values.GetValueOrDefault(AppFormProducts.CapacityUnits) is { } unit)
            values[AppFormProducts.UtilizationUnits] = unit;
        var problem = AppFormRules.ProductDetailsError(form, new Dictionary<string, string?>(values, StringComparer.OrdinalIgnoreCase)
            { [AppFormProducts.ProductName] = row.ProductName, [AppFormProducts.Exported] = row.Exported });
        if (problem is not null) return this.Problem400(problem);

        await db.ExecuteSqlAsync(SaveProductDetailsSql(req.Source == "sa"), new
        {
            req.Id, ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level!),
            Domestic = Long(AppFormProducts.Domestic), International = Long(AppFormProducts.International),
            CapacityUnits = Short(AppFormProducts.CapacityUnits), CapacityValue = Short(AppFormProducts.CapacityValue),
            UtilizationUnits = Short(AppFormProducts.UtilizationUnits), UtilizationValue = Short(AppFormProducts.UtilizationValue),
        }, ct);
        log.LogInformation("Assessor {UserId} saved the details of product {Id} ({Source}) of {ZedId} {Level}", UserId, req.Id, req.Source, zedId, level);
        return new MessageResponse("Data Updated");

        Dapper.DbString Long(string key) => new() { Value = values.GetValueOrDefault(key), IsAnsi = true, Length = 5000 };
        Dapper.DbString Short(string key) => new() { Value = values.GetValueOrDefault(key), IsAnsi = true, Length = 50 };
    }

    internal static string SaveProductDetailsSql(bool visit)
    {
        var (table, sa) = visit ? ("SaProducts", "") : ("MsmeProducts", "Sa");
        return $"UPDATE dbo.{table} SET {sa}DomesticCustomers = @Domestic, {sa}InternationalCustomers = @International, " +
            $"{sa}ManufacturingCapacityUnits = @CapacityUnits, {sa}ManufacturingCapacityValue = @CapacityValue, " +
            $"{sa}MonthlyUtilizationUnits = @UtilizationUnits, {sa}MonthlyUtilizationValue = @UtilizationValue " +
            "WHERE Id = @Id AND ZedId = @ZedId AND Certification = @Certification AND ISNULL(NcCount, 0) = 0;";
    }

    /// <summary>Before the final submit of a remote assessment: the required details of every product, or what is missing.</summary>
    private async Task<string?> ProductDetailsMissingAsync(string zedId, string level, RemoteRecord record, CancellationToken ct)
    {
        if (OnsiteReview(record) || InNcRound(record)) return null;   // a visit: the ZED SA app's form was checked when it was sent
        if (await ProductDetailsAsync(zedId, level, record, ct) is not { } view) return null;
        var form = (await ProductFormsAsync(zedId, level, ct)).Msme!;
        foreach (var b in view.Blocks)
        {
            var side = b.Sa ?? b.Da!;
            var values = side.Values.ToDictionary(v => v.Key, v => (string?)(b.Sa is null && AppFormProducts.Keys.Contains(v.Key) ? null : v.Value), StringComparer.OrdinalIgnoreCase);
            values[AppFormProducts.ProductName] = b.Name;
            if (AppFormRules.ProductDetailsError(form, values) is { } problem) return problem;
        }
        return null;
    }
}
