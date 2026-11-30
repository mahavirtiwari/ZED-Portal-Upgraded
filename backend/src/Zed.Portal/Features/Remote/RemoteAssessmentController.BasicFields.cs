using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Forms;

namespace Zed.Portal.Features.Remote;

/// <summary>
/// 2026-12-01 (the owner: "keep it sync with admin APP form"): the Basic Info tab lists the questions of the ZED MSME app's
/// Basic Information form as Admin → App Forms sets it for the unit (level, NIC sector): the Admin's wording, order, and only
/// the fields that are asked. The representative selfie comes first, from the Remote Assessment form (main only).
/// </summary>
public sealed partial class RemoteAssessmentController
{
    /// <summary>A column of a repeating field (products, raw materials), with the Admin's wording.</summary>
    public sealed record BasicFieldColumn(string Key, string Label);

    /// <summary>
    /// One row of the Basic Info tab. <paramref name="Key"/> is the App Forms key (the page draws photos and repeating entries
    /// by key). <paramref name="Da"/>: the column of the unit's answer in the page's Msme row; <paramref name="Sa"/>: the remote
    /// answer's column; <paramref name="Editable"/>: the lead assessor can save <paramref name="Sa"/> (<see cref="BasicInfoColumns"/>).
    /// </summary>
    public sealed record BasicField(string Key, string Label, string Type)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Help { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<string>? Options { get; init; }
        /// <summary>Asked only when another answer is this (the page hides the row when neither side has an answer then).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? WhenField { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? WhenEquals { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Da { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Sa { get; init; }
        public bool Editable { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<BasicFieldColumn>? Columns { get; init; }
    }

    /// <summary>Keys of the rows the page draws itself (photos and repeating entries); the rest are one answer each.</summary>
    public const string SelfieKey = "representativeSelfie", SiteExteriorKey = "siteExteriorPhotos", ProductsKey = "productDetailsList",
        RawMaterialsKey = "rawMaterialsList";

    /// <summary>The Bronze surveillance build's own selfie (the desktop assessor fills the form in there).</summary>
    private const string AssessorSelfieKey = "assessorSelfie";

    /// <summary>
    /// The rows of the tab. Photos and products (the assessor's Valid / Not valid on them raises NCs) stay listed while they
    /// have photos or products even when the Admin turned the field off; the other questions follow the form strictly.
    /// </summary>
    /// <param name="basic">The Basic Information form for the unit; <paramref name="remote"/>: the Remote Assessment form (null on surveillance).</param>
    internal static IReadOnlyList<BasicField> BasicFieldsOf(EffectiveAppForm basic, EffectiveAppForm? remote,
        bool hasSelfies, bool hasSitePhotos, bool hasProducts)
    {
        var result = new List<BasicField>();
        var selfie = remote?.Find(SelfieKey) ?? basic.Find(AssessorSelfieKey);
        if (selfie is { Active: true } || hasSelfies)
            result.Add(new BasicField(SelfieKey, selfie?.Label ?? "Representative Selfie", AppFieldTypes.Photo));

        foreach (var f in basic.Fields.Where(f => !f.Custom))
        {
            if (string.Equals(f.Key, AssessorSelfieKey, StringComparison.OrdinalIgnoreCase)) continue;
            var keep = f.Active
                || (string.Equals(f.Key, SiteExteriorKey, StringComparison.OrdinalIgnoreCase) && hasSitePhotos)
                || (string.Equals(f.Key, ProductsKey, StringComparison.OrdinalIgnoreCase) && hasProducts);
            if (!keep) continue;

            var da = AppFormStandardAnswers.Columns.GetValueOrDefault(f.Key);
            var sa = da is null ? null : "Sa" + da;
            result.Add(new BasicField(f.Key, f.Label, f.Type)
            {
                Help = f.Help,
                Options = f.Options,
                WhenField = f.When?.Field,
                WhenEquals = f.When?.EqualsValue,
                Da = da,
                Sa = sa,
                Editable = sa is not null && BasicInfoColumns.ContainsKey(sa),
                Columns = f.Columns?.Where(c => c.Enabled).Select(c => new BasicFieldColumn(c.Key, c.Label)).ToList(),
            });
        }
        return result;
    }

    private async Task<IReadOnlyList<BasicField>> BasicFieldsAsync(string zedId, string level, bool hasSelfies, bool hasSitePhotos, bool hasProducts,
        CancellationToken ct)
    {
        var forms = HttpContext.RequestServices.GetRequiredService<AppForms>();
        var unit = await AppFormUnit.ForAsync(db, zedId, level, ct);
        var basic = await forms.GetAsync(host.System, AppFormCatalogue.MsmeBasicInfo, ct, unit)
                    ?? throw new InvalidOperationException("The MSME Basic Information form is not a form of this system.");
        var remote = await forms.GetAsync(host.System, AppFormCatalogue.MsmeRemoteAssessment, ct, unit);
        return BasicFieldsOf(basic, remote, hasSelfies, hasSitePhotos, hasProducts);
    }
}
