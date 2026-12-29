using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Models;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>Helpers shared by the MSME app's actions (stage checks, uploads, table parameters, PDFs, mail).</summary>
public sealed partial class MsmeController
{
    private const string InvalidDetails = "Invalid Details.";
    private const string InvalidData = "Invalid Data.";
    private const string GenericError = "An error has occurred, please try again later.";
    private const string NoDataFound = "No data found.";
    private const string NoPhotosFound = "No photos found.";
    private const string EvidenceNotSynced = "Evidence Photos not synced.";

    /// <summary>
    /// Certification values that may appear as a folder name (Photos/{ZedId}/{Certification}/...).
    /// The old code joined any request value into the path.
    /// </summary>
    /// 2026-11-08: every level of Administration → Certification Levels (Zed.Core.Data.LevelRegistry; codes are letters and digits).
    internal static IReadOnlySet<string> PathCertifications => new HashSet<string>(
        [
            .. LevelRegistry.Codes,
            "BronzeSurveillance", "SilverSurveillance", "GoldSurveillance",
            "SilverMilestone1", "SilverMilestone2", "SilverMilestone3",
            "GoldMilestone1", "GoldMilestone2", "GoldMilestone3",
        ], StringComparer.OrdinalIgnoreCase);

    private MobileStorage Storage => HttpContext.RequestServices.GetRequiredService<MobileStorage>();

    private PortalOptions Portal => HttpContext.RequestServices.GetRequiredService<IOptions<PortalOptions>>().Value;

    /// <summary>The old RefId: the request time to the second.</summary>
    private static string NewRefId() => DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

    /// <summary>A certification type used in a path: must be one of the known levels.</summary>
    private static string CertificationSegment(string? value) =>
        value is not null && PathCertifications.Contains(value)
            ? value
            : throw new UnsafePathException($"'{value}' is not a known certification type.");

    // ---------- Stage (ownership) checks ----------

    /// <summary>
    /// Where a unit stands for one level, from SP_APP_MSME_STATUS (the procedure that drives the
    /// app's buttons): Status 0 = not paid, 1 = paid and not yet final-submitted, 2+ = submitted;
    /// NcCount and the current NC's status (1 = raised, 2 = response submitted).
    /// </summary>
    /// <param name="Bronze">The case is Desktop only by its own flow (any level), not the level's name.</param>
    internal sealed record LevelStage(int Status, int NcCount, int CurrentNcStatus, bool Bronze = false, DateTime? NcClosesOn = null)
    {
        public bool Paid => Status > 0;
        public bool BeforeFinalSubmit => Status == 1;

        /// <summary>
        /// An NC raised and not yet answered, as the web data entry's rule (MsmeEntry.Stage.NcOpen): NC 1 to 5 (a count
        /// above 5 is the rejection, status 7 / 17), its status 1, and the level under assessment: Status 2 (desktop
        /// assessment, the desktop NC at status 4) or, for Silver, Gold and ZED-X, 3 (site assessment, the site NC at 14).
        /// Bronze's 3 is certified or rejected.
        /// </summary>
        public bool NcOpen => NcCount is >= 1 and <= 5 && CurrentNcStatus == 1 && (Status == 2 || (Status == 3 && !Bronze))
            && !(NcClosesOn is { } closes && DateTime.Now > closes);

        /// <summary>2026-12-17: why the app is refused, when the NC date passed or the case is partially rejected (else "Invalid Details.").</summary>
        public string? LateReason { get; init; }
    }

    /// <summary>2026-11-27 (permissions review): the NC answers' last day (MsmeCertifications.NcFinalClosureDt, the Admin's days from
    /// the first NC); past it the answers are refused, as the expiry job rejects the application.</summary>
    /// <summary>2026-11-27: the case is certified at the desktop by the flow it started with (dbo.FN_V4_CASE_DESKTOP, migration 0117).</summary>
    internal const string CaseDesktopSql = "SELECT CAST(dbo.FN_V4_CASE_DESKTOP(@ZedId, @Level) AS bit);";

    internal const string NcClosesSql = "SELECT TOP (1) NcFinalClosureDt FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Level;";

    /// <summary>Null when the level is not Bronze/Silver/Gold/ZED-X or the ZED ID is unknown.</summary>
    private async Task<LevelStage?> StageAsync(string? zedId, string? certificationType, CancellationToken ct)
    {
        // 2026-11-08: every level of Administration → Certification Levels (Zed.Core.Data.LevelRegistry).
        var level = LevelRegistry.Canonical(certificationType?.Trim());
        if (level is null || string.IsNullOrWhiteSpace(zedId)) return null;
        var row = (await db.QueryProcMultipleAsync("SP_APP_MSME_STATUS", new { ZedId = zedId }, ct)).FirstRow(0);
        // ZED-X's columns (every V4 level's) are not in the procedure (V4, migrations 0028-0031).
        if (LevelRegistry.IsV4(level) && row.Count > 0) await ZedXAppStatus.MergeAsync(db, zedId, row, log, ct);
        // The status columns are NULL when there is no Msme row for the ZED ID.
        if (!row.TryGetValue(level + "Status", out var status) || status is null or DBNull) return null;
        var nc = row.Int(level + "StatusOfNc");
        DateTime? closes = null;
        if (nc is >= 1 and <= 5)
        {
            var c = (await db.QuerySqlAsync<DateTime?>(NcClosesSql, new { ZedId = zedId, Level = level }, ct)).FirstOrDefault();
            closes = c;
        }
        // 2026-11-27: the case keeps the flow it started with (migration 0117): desktop by its own flow, else by its level's.
        var desktop = LevelRegistry.IsDesktop(level);
        try
        {
            if ((await db.QuerySqlAsync<bool?>(CaseDesktopSql, new { ZedId = zedId, Level = level }, ct)).FirstOrDefault() is { } d) desktop = d;
        }
        catch (System.Data.Common.DbException ex) { log.LogDebug(ex, "Case flow of {ZedId} {Level} not read (migration 0117?)", zedId, level); }
        var stage = new LevelStage(row.Int(level + "Status"), nc, nc is >= 1 and <= 5 ? row.Int($"{level}StatusOfNc{nc}") : 0, desktop, closes);
        // 2026-12-17 (certification test: "Invalid Details." to a late NC answer): the reason, read only for a stage that refuses.
        if (!stage.BeforeFinalSubmit && !stage.NcOpen)
            stage = stage with { LateReason = await PartialRejectionAppStatus.ReasonAsync(db, zedId, level, log, ct) };
        return stage;
    }

    /// <summary>2026-12-30 (the user's words): what arrives after the Final Submit. The app looks for this start (sync/submitted.ts) and
    /// then removes its copies of the application, as it is on the portal.</summary>
    internal const string AlreadySubmitted = "Your application is already submitted.";
    internal const string DocumentNotSent = AlreadySubmitted + " This document was not sent.";

    internal const string OldEvidence = "This evidence is not part of the current submission.";

    /// <summary>2026-12-30 (rule 45): the document belongs to the case's open NC round, as SP_APP_MSME_INSERT_EVIDENCE's own check on main.
    /// Asked before a file is written: a document of an earlier submission left on a phone replaced the PDF the assessor opens.</summary>
    internal static async Task<bool> IsEvidenceOfNcAsync(ISqlExecutor db, string zedId, string? certification, string? evidenceId, CancellationToken ct) =>
        (await db.QuerySqlAsync<int>(EvidenceOfNcSql, new { ZedId = zedId, Level = certification, EvidenceId = evidenceId }, ct)).FirstOrDefault() > 0;

    internal const string EvidenceOfNcSql = """
        SELECT COUNT(*) FROM dbo.MsmeEvidences e
        JOIN dbo.MsmeCertifications c ON c.ZedId = e.ZedId AND c.Certification = e.SectionType AND c.NcCount = e.NcCount
        WHERE e.ZedId = @ZedId AND e.SectionType = @Level AND e.EvidenceId = TRY_CONVERT(int, @EvidenceId);
        """;

    private ContentResult StageRefused(string action, string? zedId, string? certificationType, LevelStage? stage)
    {
        log.LogWarning("Msme/{Action} refused for {ZedId} {Certification}: stage {Stage}", action, zedId, certificationType, stage?.ToString() ?? "unknown");
        return Fail(stage?.LateReason ?? (stage is { Status: >= 2 } ? action switch
        {
            nameof(SubmitEvidenceV2) or nameof(SubmitEvidenceNotUsed) => DocumentNotSent,
            nameof(SubmitBasicInformation) or nameof(SubmitEsgChecklist) or nameof(SubmitPhotos) => AlreadySubmitted + " These details were not sent.",
            _ => InvalidDetails,
        } : InvalidDetails));
    }

    // ---------- Uploads ----------

    /// <summary>
    /// Files collected from one request. Every name is checked when it is added, so a bad name
    /// refuses the request before anything is written.
    /// </summary>
    private sealed class Uploads(MobileStorage storage)
    {
        private readonly List<(string[] Folder, string Name, string? Base64, IFormFile? File)> items = [];

        public int Count => items.Count;

        public string AddBase64(string base64, string fileName, params string[] folder) => Add(folder, fileName, base64, null);

        public string AddFile(IFormFile file, string fileName, params string[] folder) => Add(folder, fileName, null, file);

        private string Add(string[] folder, string fileName, string? base64, IFormFile? file)
        {
            foreach (var s in folder) MobileStorage.FolderSegment(s);
            MobileStorage.Segment(fileName);
            items.Add((folder, fileName, base64, file));
            return fileName;
        }

        public async Task SaveAsync(CancellationToken ct)
        {
            foreach (var (folder, name, base64, file) in items)
            {
                var dir = storage.Folder(folder);
                if (base64 is not null) await storage.SaveBase64Async(base64, dir, name, ct);
                else await storage.SaveAsync(file!, dir, name, ct);
            }
        }
    }

    /// <summary>
    /// Port of the old SavePhotos: base64 photos become {photoId}.jpg / .pdf, a photo without
    /// base64 takes the uploaded file_data as {photoId}{allowed extension}; every photo becomes a
    /// row of the DynamicPhotoList2 parameter. Returns the stored file name of each photo.
    /// </summary>
    private static List<string> CollectPhotos(Uploads uploads, IEnumerable<PhotoInformation?>? photos, string zedId, string certification,
        string name, DataTable table, IFormFile? fileData = null)
    {
        var names = new List<string>();
        if (photos is null) return names;
        foreach (var photo in photos)
        {
            if (photo is null) continue;
            string stored;
            if (!string.IsNullOrEmpty(photo.photo))
                stored = uploads.AddBase64(photo.photo, MobileStorage.FileName(photo.photoId, photo.isPdf ? ".pdf" : ".jpg"), "Photos", zedId, certification, name);
            else if (fileData is { Length: > 0 })
                stored = uploads.AddFile(fileData, MobileStorage.FileName(photo.photoId, MobileStorage.Extension(fileData.FileName, MobileStorage.DocumentExtensions)),
                    "Photos", zedId, certification, name);
            else
                // Nothing to store in this call (sent earlier or later); only the row is recorded, as before.
                stored = (photo.photoId ?? "") + (photo.isPdf ? ".pdf" : ".jpg");
            names.Add(stored);
            AddPhotoRow(table, photo.photoId, name, photo.timeStamp, photo.latitude, photo.longitude, photo.isPdf ? "pdf" : "jpg");
        }
        return names;
    }

    /// <summary>A PhotoInformation (or ProductDetails) sent as a JSON string inside the request.</summary>
    private static T? ParseEmbedded<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, Zed.Core.Mobile.LegacyJson.Read);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---------- Table-valued parameters ----------

    /// <summary>DynamicPhotoList2 (PhotoId, Name, TimeStamp, Latitude, Longitude, PhotoType).</summary>
    private static DataTable PhotoTable()
    {
        var t = new DataTable();
        foreach (var c in new[] { "PhotoId", "Name", "TimeStamp", "Latitude", "Longitude", "PhotoType" }) t.Columns.Add(c, typeof(string));
        return t;
    }

    private static void AddPhotoRow(DataTable t, string? photoId, string? name, string? timeStamp, string? latitude, string? longitude, string? photoType) =>
        t.Rows.Add(photoId, name ?? "", timeStamp, latitude, longitude, photoType ?? "");

    private static DataTable Table(params string[] columns)
    {
        var t = new DataTable();
        foreach (var c in columns) t.Columns.Add(c, typeof(string));
        return t;
    }

    /// <summary>Adds a table parameter only when it has rows, as the old code did.</summary>
    private static void AddTable(DynamicParameters p, string name, DataTable table, string typeName)
    {
        if (table.Rows.Count > 0) p.Add(name, table.AsTableValuedParameter(typeName));
    }

    // ---------- Procedure errors ----------

    /// <summary>
    /// The old ExecuteNonStoredProcedure returned the SQL error text, which the app showed. Several
    /// procedures raise their refusals on purpose by writing a marker string into a bit column of
    /// DummyUsersForError; the marker is mapped to a readable message here and nothing else of the
    /// SQL error leaves the server.
    /// </summary>
    private async Task<string?> TryExecuteAsync(string procedure, object parameters, CancellationToken ct)
    {
        try
        {
            await db.ExecuteProcAsync(procedure, parameters, ct);
            return null;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "{Procedure} failed", procedure);
            return ProcedureMessage(ex.Message);
        }
    }

    internal static string ProcedureMessage(string sqlMessage)
    {
        if (sqlMessage.Contains("'OLD EVIDENCE'", StringComparison.Ordinal)) return OldEvidence;
        if (sqlMessage.Contains("'ABC_EVIDENCES'", StringComparison.Ordinal)) return "This requirement has no open non-conformance.";
        if (sqlMessage.Contains("'ABC_PRODUCTPHOTOS'", StringComparison.Ordinal)) return "This product has no open non-conformance.";
        if (sqlMessage.Contains("'ABC_SITE_EXTERIOR'", StringComparison.Ordinal)) return "Site exterior photos have no open non-conformance.";
        if (sqlMessage.Contains("'ABC'", StringComparison.Ordinal)) return "Financial assistance has already been applied for, or the unit is not eligible.";
        return GenericError;
    }

    // ---------- Evidence PDFs ----------

    /// <summary>
    /// The evidence PDF the portal opens (Photos/{ZedId}/{Cert}/Evidences/{EvidenceId}.pdf), built
    /// from photos in that folder, one A4 page each (old PdfHelper.GenerateReport). False when a
    /// photo is missing or is not an image.
    /// </summary>
    private async Task<bool> WriteEvidencePdfAsync(string folder, IReadOnlyList<string> photoNames, string pdfName, CancellationToken ct)
    {
        var images = new List<byte[]>();
        foreach (var name in photoNames)
        {
            var path = Storage.Target(folder, name);
            if (!System.IO.File.Exists(path))
            {
                log.LogWarning("Evidence photo {Name} is missing in {Folder}", name, folder);
                return false;
            }
            images.Add(await System.IO.File.ReadAllBytesAsync(path, ct));
        }
        return await WritePdfAsync(folder, images, pdfName, ct);
    }

    private async Task<bool> WritePdfAsync(string folder, IReadOnlyList<byte[]> images, string pdfName, CancellationToken ct)
    {
        var pdf = ImagesToPdf(images);
        if (pdf is null)
        {
            log.LogWarning("Could not build {Pdf}: a photo is not an image", pdfName);
            return false;
        }
        await System.IO.File.WriteAllBytesAsync(Storage.Target(folder, pdfName), pdf, ct);
        return true;
    }

    /// <summary>One A4 page per image (shared with the portal's web data entry).</summary>
    internal static byte[]? ImagesToPdf(IReadOnlyList<byte[]> images) => EvidenceImages.ImagesToPdf(images);

    // ---------- Mail ----------

    /// <summary>
    /// Renders and sends a mail; failures are logged and never change the app's answer (as before).
    /// <paramref name="copyOffice"/>: blind copy to Email:RegistrationCc, as the old mails did with ccAddress.
    /// </summary>
    private async Task SendMailAsync<TComponent>(string? to, string subject, IDictionary<string, object?> parameters,
        IReadOnlyList<string>? cc, CancellationToken ct, bool copyOffice = false, string profile = EmailProfiles.DocumentUpload) where TComponent : IComponent
    {
        if (string.IsNullOrWhiteSpace(to))
        {
            log.LogWarning("No e-mail address for '{Subject}'", subject);
            return;
        }
        try
        {
            var templates = HttpContext.RequestServices.GetRequiredService<IHtmlTemplateRenderer>();
            var email = HttpContext.RequestServices.GetRequiredService<IEmailSender>();
            parameters["PublicBaseUrl"] = Portal.PublicBaseUrl;
            var html = await templates.RenderAsync<TComponent>(parameters);
            var copies = cc?.Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
            var office = copyOffice ? await HttpContext.RequestServices.GetRequiredService<EmailAddresses>().GetAsync(EmailAddresses.RegistrationCc, ct) : null;
            await email.SendAsync(new EmailMessage(to.Trim(), subject, html, profile,
                Cc: copies is { Count: > 0 } ? copies : null,
                Bcc: string.IsNullOrWhiteSpace(office) ? null : [office]), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Mail '{Subject}' failed", subject);
        }
    }

    // ---------- Questionnaire tree (GetParametersByType, GetNcDetailsByType) ----------

    private static bool SameCode(IDictionary<string, object?> row, string column, string? code) =>
        string.Equals(row.Text(column).TrimEnd(), (code ?? "").TrimEnd(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The requirement row's RequirementName (the unit's copy, as the procedures return it), trimmed; null when blank or absent.</summary>
    internal static string? RequirementName(IDictionary<string, object?> row) =>
        row.Text("RequirementName").Trim() is { Length: > 0 } name ? name : null;

    /// <summary>
    /// 2026-12-20 (the user: "the NC section only show the relevant NC section on which NC raised. All checkpoints are not need to
    /// show"): marks <c>ncRaised</c> on the checkpoints NC round <paramref name="ncCount"/> raised (<see cref="NcRaisedCheckpoints"/>:
    /// the visit's answers for a requirement the visit answered, else the desktop's). A requirement with none marked (an old round)
    /// is shown whole by the app. <paramref name="level"/> is the level as the unit's rows store it (SectionType).
    /// </summary>
    internal static async Task MarkNcRaisedAsync(ISqlExecutor db, string? zedId, string? level, string? ncCount, List<ParameterDetails>? parameters,
        ILogger? log, CancellationToken ct)
    {
        if (parameters is not { Count: > 0 } || zedId is null || level is null) return;
        if (!int.TryParse(ncCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var round) || round <= 0) return;
        var raised = await NcRaisedCheckpoints.LoadAsync(db, "dbo", zedId, level, round, log, ct);
        // 2026-12-21 (migration 0263): the unit's complete replies of this round per checkpoint (another phone, a reinstall).
        var replies = (await NcCheckpointReplies.LoadAsync(db, zedId, level, log, ct)).Where(x => x.NcCount == round).ToList();
        if (raised.Count == 0 && replies.Count == 0) return;
        foreach (var p in parameters)
            foreach (var r in p.requirements ?? [])
                foreach (var o in r.options ?? [])
                {
                    if (raised.IsRaised(p.code, r.code, o.code))
                    {
                        o.ncRaised = true;
                        o.ncAnswer = raised.Answer(p.code, r.code, o.code);
                        o.ncRemarks = raised.Remarks(p.code, r.code, o.code);
                    }
                    if (replies.FirstOrDefault(x => Same(x.SectionCode, p.code) && Same(x.RequirementCode, r.code) && Same(x.OptionCode, o.code)) is { } reply)
                    {
                        o.ncReply = reply.Comment ?? "";
                        o.ncReplyPhotos = reply.Photos.Count;
                    }
                }

        static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>2026-12-21: the NC replies' last day (MsmeCertifications.NcFinalClosureDt) as yyyy-MM-dd; null when not set or not read.</summary>
    internal static async Task<string?> NcDueDateAsync(ISqlExecutor db, string? zedId, string? level, ILogger? log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(level)) return null;
        try
        {
            var due = (await db.QuerySqlAsync<DateTime?>(NcClosesSql, new { ZedId = zedId.Trim(), Level = level.Trim() }, ct)).FirstOrDefault();
            return due?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidCastException or FormatException)
        {
            log?.LogDebug(ex, "NC due date of {ZedId} {Level} not read", zedId, level);
            return null;
        }
    }

    /// <summary>
    /// Sections, requirements, options, sub-options and (optionally) evidences from consecutive
    /// result sets starting at <paramref name="first"/>, nested by their codes as the old
    /// DataTable.Select filters did.
    /// </summary>
    private static List<ParameterDetails> BuildParameters(ResultSets sets, int first, bool withEvidences, bool withAssessorRemarks)
    {
        var result = new List<ParameterDetails>();
        foreach (var row in sets[first])
        {
            var element = new ParameterDetails
            {
                id = row.Int("Id"),
                code = row.Text("SectionCode"),
                label = row.Text("SectionName"),
                requirements = [],
            };
            foreach (var rowReq in sets[first + 1].Where(r => SameCode(r, "SectionCode", element.code)))
            {
                var requirement = new RequirementDetails
                {
                    id = rowReq.Int("Id"),
                    code = rowReq.Text("RequirementCode"),
                    // 2026-12-20: the requirement's name, shown once above its checkpoints (the app showed each checkpoint as a requirement).
                    label = RequirementName(rowReq),
                    assessorRemarks = withAssessorRemarks ? rowReq.Text("AssessorRemarks") : null,
                    options = [],
                    evidences = [],
                };
                foreach (var rowOpt in sets[first + 2].Where(r => SameCode(r, "SectionCode", element.code) && SameCode(r, "RequirementCode", requirement.code)))
                {
                    var option = new OptionInfo
                    {
                        id = rowOpt.Int("Id"),
                        code = rowOpt.Text("OptionCode"),
                        label = rowOpt.Text("OptionName"),
                        subOptions = [],
                    };
                    foreach (var rowSub in sets[first + 3].Where(r => SameCode(r, "SectionCode", element.code) &&
                                                                      SameCode(r, "RequirementCode", requirement.code) && SameCode(r, "OptionCode", option.code)))
                    {
                        option.subOptions.Add(new SubOption
                        {
                            id = rowSub.Int("Id"),
                            code = rowSub.Text("SubOptionCode"),
                            label = rowSub.Text("SubOptionName"),
                        });
                    }
                    requirement.options.Add(option);
                }
                if (withEvidences)
                {
                    foreach (var rowEv in sets[first + 4].Where(r => SameCode(r, "SectionCode", element.code) && SameCode(r, "RequirementCode", requirement.code)))
                    {
                        requirement.evidences.Add(new EvidenceInfo
                        {
                            id = rowEv.Int("Id"),
                            code = rowEv.Text("EvidenceCode"),
                            label = rowEv.Text("EvidenceName"),
                            iButton = rowEv.Text("EvidenceHelpText"),
                            validationRequired = rowEv.Bool("ValidationRequired"),
                        });
                    }
                }
                element.requirements.Add(requirement);
            }
            result.Add(element);
        }
        return result;
    }
}
