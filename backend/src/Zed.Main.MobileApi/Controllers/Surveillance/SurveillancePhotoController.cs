using System.Data;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Models;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// Msme/SubmitSurveillancePhoto (new in the old SurveillanceServices MsmeController; finding #108): the unit sends a
/// photo (selfie, site interior, site exterior or site tour) during its Silver/Gold surveillance meeting. Stored as
/// SaPhotos/{ZedId}/{level}/SiteTour/{photoId}.jpg and recorded by SP_APP_SYNC_SUVEILLANCE_PHOTOS (PhotoType SiteTour).
/// <para>
/// Added over the old code: the unit must have a site assessment allotted and open for photos
/// (MsmeCertifications: SiteAssessorId set, no SA certificate yet, status 9-13, the procedure's own window) before
/// anything is written; the level must be Silver or Gold; the file must be a JPEG or PNG image within
/// Mobile:MaxFileBytes; every path segment is a plain name; the SURV token must name the ZED ID (in that app's mode). The rest of
/// the surveillance Msme controller is not served (see docs/MOBILE-API.md).
/// </para>
/// <para>
/// The folder is the site assessor's own SiteTour folder (the procedures and the portal build the address from the
/// PhotoId, so the unit's photos cannot move), and the call has no password behind it: an existing file is never
/// replaced. The same bytes sent again (a retried sync) go on to the procedure; other bytes under a taken photoId are
/// refused, so the assessor's evidence cannot be swapped.
/// </para>
/// </summary>
[PortalSystems(PortalSystem.Surveillance)]
[Route("Msme/SubmitSurveillancePhoto")]
[PictureClock]
public sealed class SurveillancePhotoController(ISqlExecutor db, MobileStorage storage, AppTokens tokens, ILogger<SurveillancePhotoController> log)
    : LegacyMobileController
{
    internal const string ClosedMessage = "Cannot Sync Now. Please check with Assessor as final submission done from their end.";
    private const string InvalidDetails = "Invalid Details.";
    private const string GenericError = "An error has occurred, please try again later.";
    internal const string ExistsMessage = "Photo already submitted.";

    internal const string SiteUnitSql =
        "SELECT Certification, DesktopAssessorId, SiteAssessorId, SaCertificateNo, CertificationStatus, NcCount, " +
        "Nc1Status, Nc2Status, Nc3Status, Nc4Status, Nc5Status FROM MsmeCertifications " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND SiteAssessorId IS NOT NULL AND SaCertificateNo IS NULL";

    /// <summary>2026-11-08: every level of Administration → Certification Levels. 2026-12-18 (Admin review): Bronze too: a
    /// surveillance round with a visit (the Admin's mode, ZED_SURVEILLANCE 0215) has its site assessor; the record decides below.</summary>
    private static IReadOnlySet<string> SiteLevels => new HashSet<string>(LevelRegistry.Codes, StringComparer.OrdinalIgnoreCase);

    /// <remarks>
    /// 2026-12-19 (security audit M-05): the caller is the Bronze surveillance screens of ZED SA, signed in on this host
    /// (SurveillanceLogin): its "SURV" token names the unit. The token is checked here in the SURV app's mode
    /// (<c>Mobile:AppTokens:Apps:SURV</c>): Enforce refuses a photo for a unit the token was not issued for. Before, the call
    /// was checked as the MSME app's, whose tokens are issued by Main and never valid here, so no mode could ever refuse it.
    /// </remarks>
    [HttpPost]
    public async Task<IActionResult> Submit(SubmitSurveillancePhotoRequest request, IFormFile? file_data, CancellationToken ct)
    {
        if (file_data is not { Length: > 0 }) return Fail("Invalid File Data.");

        // As before, the last of the four fields that is present wins, with its default name.
        PhotoInformation? photo = null;
        var siteTour = false;
        foreach (var (json, defaultName) in new[]
                 {
                     (request.selfie, "Selfie"), (request.interior, "Site Interior Photo"),
                     (request.exterior, "Site Exterior Photo"), (request.sitetour, "SiteTour"),
                 })
        {
            if (json is null) continue;
            photo = Parse(json);
            siteTour = defaultName == "SiteTour";
            if (photo is not null && string.IsNullOrEmpty(photo.name)) photo.name = defaultName;
        }
        if (photo is null || string.IsNullOrEmpty(photo.photoId)) return Fail("Invalid Photo Information.");
        // 2026-12-03 (the owner): the name typed for a site tour photo is at most 100 characters (EvidenceNames).
        if (siteTour && EvidenceNames.Problem(string.IsNullOrEmpty(photo.comment) ? photo.name : photo.comment) is { } nameProblem)
        {
            log.LogInformation("Surveillance photo {PhotoId}: site tour photo name over {Max} characters; refused", photo.photoId, EvidenceNames.MaxLength);
            return Fail(nameProblem);
        }

        var zedId = request.userName?.Trim();
        var level = request.certificationType?.Trim();
        if (string.IsNullOrEmpty(zedId) || level is null || !SiteLevels.Contains(level))
            return Refuse(zedId, level, "not a certification level", InvalidDetails);
        if (await tokens.RefusalAsync(HttpContext, MobileApps.Surveillance, user: null, unit: zedId, ct) is { } refused) return refused;

        var unit = (await db.QuerySqlAsync<SurveillanceUnit>(SiteUnitSql, new
        {
            ZedId = new DbString { Value = zedId, IsAnsi = true, Length = 50 },
            Certification = new DbString { Value = level, IsAnsi = true, Length = 50 },
        }, ct)).FirstOrDefault();
        if (unit is null) return Refuse(zedId, level, "no site assessment allotted", InvalidDetails);
        if (unit.CertificationStatus is not (>= 9 and <= 13)) return Refuse(zedId, level, $"status {unit.CertificationStatus}", ClosedMessage);

        if (!await IsImageAsync(file_data, ct)) return Refuse(zedId, level, "file is not a JPEG or PNG image", "Invalid File Data.");

        var folder = storage.Folder("SaPhotos", zedId, level, "SiteTour");
        var fileName = MobileStorage.FileName(photo.photoId, ".jpg");
        var target = storage.Target(folder, fileName);
        if (System.IO.File.Exists(target))
        {
            if (!await SameContentAsync(target, file_data, ct))
                return Refuse(zedId, level, $"photo {photo.photoId} already exists", ExistsMessage);
        }
        else
        {
            try
            {
                await storage.SaveAsync(file_data, folder, fileName, ct, overwrite: false);
            }
            catch (IOException) when (System.IO.File.Exists(target))
            {
                return Refuse(zedId, level, $"photo {photo.photoId} written meanwhile", ExistsMessage);
            }
        }

        var photos = new DataTable();
        foreach (var c in new[] { "PhotoId", "Name", "TimeStamp", "Latitude", "Longitude", "PhotoType" }) photos.Columns.Add(c, typeof(string));
        photos.Rows.Add(photo.photoId, string.IsNullOrEmpty(photo.comment) ? photo.name : photo.comment, photo.timeStamp, photo.latitude, photo.longitude, "");

        var args = new DynamicParameters();
        args.Add("ZedId", zedId);
        args.Add("AssessorId", zedId); // as before: the unit itself
        args.Add("CertificationType", level);
        args.Add("PhotoType", "SiteTour");
        args.Add("PhotoList", photos.AsTableValuedParameter("DynamicPhotoList2"));
        try
        {
            var row = (await db.QueryProcMultipleAsync("SP_APP_SYNC_SUVEILLANCE_PHOTOS", args, ct)).FirstRow(0);
            if (row.Count == 0) return Fail(GenericError);
            log.LogInformation("Surveillance photo {PhotoId} for {ZedId} {Level}: {Status}", photo.photoId, zedId, level, row.Text("StatusCode"));
            return LegacyJson(new ServiceResponse { status = row.Text("StatusCode"), errorMessage = row.Text("Message") });
        }
        catch (DbException ex)
        {
            log.LogError(ex, "SP_APP_SYNC_SUVEILLANCE_PHOTOS failed for {ZedId}", zedId);
            return Fail(GenericError);
        }
    }

    private ContentResult Refuse(string? zedId, string? level, string reason, string message)
    {
        log.LogWarning("Msme/SubmitSurveillancePhoto refused for {ZedId} {Level}: {Reason}", zedId, level, reason);
        return Fail(message);
    }

    private static PhotoInformation? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<PhotoInformation>(json, Zed.Core.Mobile.LegacyJson.Read);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>JPEG (FF D8 FF) or PNG signature; the old code saved any bytes as .jpg in a public folder.</summary>
    internal static async Task<bool> IsImageAsync(IFormFile file, CancellationToken ct)
    {
        var head = await MobileStorage.HeadAsync(file, ct);
        return MobileStorage.IsImage(head);
    }

    /// <summary>Whether the stored file holds exactly the uploaded bytes (both are at most Mobile:MaxFileBytes).</summary>
    private static async Task<bool> SameContentAsync(string path, IFormFile file, CancellationToken ct)
    {
        if (new FileInfo(path).Length != file.Length) return false;
        var stored = await System.IO.File.ReadAllBytesAsync(path, ct);
        using var uploaded = new MemoryStream();
        await file.CopyToAsync(uploaded, ct);
        return stored.AsSpan().SequenceEqual(uploaded.GetBuffer().AsSpan(0, (int)uploaded.Length));
    }
}
