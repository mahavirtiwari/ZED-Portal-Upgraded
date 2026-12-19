using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Zed.Core.Forms;
using Zed.Core.Http;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// 2026-12-14 (the user: "Selfie is missing. I have captured the same", a photo field the Admin added to the ZED MSME app's
/// Basic Information): the signed-in unit's answers to the Admin's own fields of that form (Admin → App Forms,
/// dbo.V4AppFormValues), shown on the applicant's "Basic Information" tab after the standard answers. Read only, always for
/// the ZED ID of the sign-in cookie; a photo is served only when it is one of the unit's own answers.
/// </summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Surveillance)]
[Route("api/msme/assessment/{certification}/app-form-values")]
public sealed class MsmeAppFormValuesController(AppForms forms, PortalHost host, IWebHostEnvironment env, IOptions<PortalOptions> portal,
    ILogger<MsmeAppFormValuesController> log, Zed.Core.Data.ISqlExecutor db) : MsmeApiController
{
    /// <summary>An answer to an Admin's own field: its label, type, the answer as text and, for a photo field, its photos.</summary>
    public sealed record Value(string Key, string Label, string Type, string Text, IReadOnlyList<string> PhotoUrls);

    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Value>>> Get(string certification, CancellationToken ct)
    {
        if (!MsmeAssessment.TryCertification(certification, out var type)) return this.Problem400("Invalid certification.");
        var answers = await AnswersAsync(type, ct);
        return answers.Select(a => new Value(a.Field.Key, a.Field.Label, a.Field.Type, AppFormRules.Display(a.Field.Type, a.Raw),
            a.Field.Type == AppFieldTypes.Photo ? PhotoIds(a.Raw).Select(id => PhotoUrl(type, id)).ToList() : [])).ToList();
    }

    [HttpGet("photos/{photoId}")]
    public async Task<IActionResult> Photo(string certification, string photoId, CancellationToken ct)
    {
        if (!MsmeAssessment.TryCertification(certification, out var type) || !AppFormRules.PhotoId().IsMatch(photoId)) return NotFound();
        // Only a photo the unit itself gave as an answer to a photo field.
        if (!(await AnswersAsync(type, ct)).Any(a => a.Field.Type == AppFieldTypes.Photo && PhotoIds(a.Raw).Contains(photoId, StringComparer.Ordinal)))
            return NotFound();
        var zedId = ZedId;
        var app = host.System == PortalSystem.Surveillance ? "surveillancemobileapi" : "mobileapi";
        var candidates = DaFiles.StorageCandidates($"{app}/Photos/{zedId}/{type}/BasicInfo/{photoId}.jpg", zedId, host.System);
        var fullPath = MsmeFilePaths.AppFileRoots(HttpContext.RequestServices, env, portal.Value)
            .SelectMany(root => candidates.SelectMany(MsmeFilePaths.AppLayoutCandidates).Select(c => MsmeFilePaths.Resolve(root, c)))
            .FirstOrDefault(p => p is not null && System.IO.File.Exists(p));
        if (fullPath is null)
        {
            log.LogInformation("App form photo {PhotoId} of {ZedId} {Level} is missing from storage", photoId, zedId, type);
            return NotFound();
        }
        var fileName = Path.GetFileName(fullPath);
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = fileName }.ToString();
        return PhysicalFile(fullPath, ContentTypes.TryGetContentType(fileName, out var t) ? t : "image/jpeg");
    }

    /// <summary>The unit's answers to the Admin's own fields of the ZED MSME app's form, in the form's order (a field disabled since included).</summary>
    private async Task<List<(AppField Field, string Raw)>> AnswersAsync(string type, CancellationToken ct)
    {
        // 2026-12-19 (migration 0253): the fields as the Admin had them when the case was paid.
        if (await forms.GetEveryLevelAsync(host.System, AppFormCatalogue.MsmeBasicInfo, await AppFormUnit.ForAsync(db, ZedId, type, ct), ct) is not { } form) return [];
        var order = form.Fields.ToList();
        var rows = await forms.Store.ValuesAsync(ZedId, type, ct);
        return rows
            .Where(r => string.Equals(r.FormKey, AppFormCatalogue.MsmeBasicInfo, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(r.Value)
                        && !AppFormStandardAnswers.CanValidate(r.FormKey, r.FieldKey))
            .Select(r => (Field: form.Find(r.FieldKey), Raw: r.Value!))
            .Where(x => x.Field is { Custom: true, Type: not AppFieldTypes.Rows })
            .Select(x => (x.Field!, x.Raw))
            .OrderBy(x => order.IndexOf(x.Item1))
            .ToList();
    }

    private static IEnumerable<string> PhotoIds(string raw) => AppFormRules.ParseOptions(raw).Where(id => AppFormRules.PhotoId().IsMatch(id));

    private static string PhotoUrl(string type, string photoId) =>
        $"/api/msme/assessment/{Uri.EscapeDataString(type)}/app-form-values/photos/{Uri.EscapeDataString(photoId)}";
}
