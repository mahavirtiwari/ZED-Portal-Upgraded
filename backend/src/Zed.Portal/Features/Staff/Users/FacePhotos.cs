using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SkiaSharp;
using Zed.Core.Data;
using Zed.Core.Faces;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2026-12-04 (the user): the registered photo of an assessor (main portal) or consultant / expert (Consultancy portal), the
/// reference of the punch selfie face check (Zed.Core.Faces, migration 0134: dbo.Users.FacePhotoPath, FaceFeature,
/// FacePhotoSource, FacePhotoDate). Uploaded on the add / edit form (the agency or consultant organisation) and on the view
/// page (the Master Admin). Stored as FacePhotos/{Main|Consultancy}/{UserId}.jpg under Portal:StorageRoot (shared by the three
/// portals), scaled to 800 px; its face feature is computed here and the app API compares the selfies with it. A photo
/// without exactly one face is refused. An assessor's photo is copied to ZED_SURVEILLANCE's Users (surveillance punches).
/// </summary>
public static class FacePhotos
{
    public const string Folder = "FacePhotos";
    public const long MaxBytes = MasterUploads.DocumentMaxBytes;
    private const int MaxSide = 800;

    public static readonly MasterUploads.FileType[] Types =
    [
        new(".jpg", ["image/jpeg"], h => h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF),
        new(".png", ["image/png"], h => h.Length >= 8 && h.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })),
    ];

    public static string RelativePath(PortalSystem system, string userId) =>
        $"{Folder}/{(system == PortalSystem.Consultancy ? "Consultancy" : "Main")}/{MobileSafe(userId)}.jpg";

    private static string MobileSafe(string userId) =>
        StaffUserRules.IsUserId(userId) ? userId : throw new ArgumentException("Not a user id.", nameof(userId));

    public sealed class PhotoRow
    {
        public string? UserId { get; init; }
        public string? FacePhotoPath { get; init; }
        public string? FacePhotoSource { get; init; }
        public DateTime? FacePhotoDate { get; init; }
        public bool HasFeature { get; init; }
    }

    internal const string ReadSql =
        "SELECT UserId, FacePhotoPath, FacePhotoSource, FacePhotoDate, CAST(CASE WHEN FaceFeature IS NULL THEN 0 ELSE 1 END AS bit) AS HasFeature " +
        "FROM dbo.Users WHERE UserId IN @Ids;";

    internal const string SaveSql =
        "UPDATE dbo.Users SET FacePhotoPath = @FacePhotoPath, FaceFeature = @FaceFeature, FacePhotoSource = 'Upload', FacePhotoDate = GETDATE() WHERE UserId = @UserId;";

    /// <summary>Main: the same photo on the assessor's ZED_SURVEILLANCE copy (its punches of surveillance visits), when 0134 is there.</summary>
    internal const string CopyToSurveillanceSql =
        "IF EXISTS (SELECT 1 FROM ZED_SURVEILLANCE.sys.columns WHERE object_id = OBJECT_ID('ZED_SURVEILLANCE.dbo.Users') AND name = 'FaceFeature') " +
        "EXEC ZED_SURVEILLANCE.sys.sp_executesql N'UPDATE dbo.Users SET FacePhotoPath = @FacePhotoPath, FaceFeature = @FaceFeature, FacePhotoSource = ''Upload'', FacePhotoDate = GETDATE() WHERE UserId = @UserId;', " +
        "N'@UserId varchar(50), @FacePhotoPath varchar(500), @FaceFeature varbinary(1024)', @UserId = @UserId, @FacePhotoPath = @FacePhotoPath, @FaceFeature = @FaceFeature;";

    /// <summary>The registered photos of these users (UserId, case-insensitive); empty when unreadable (0134 not applied).</summary>
    public static async Task<Dictionary<string, PhotoRow>> ReadAsync(ISqlExecutor db, IEnumerable<string?> userIds, ILogger log, CancellationToken ct)
    {
        var ids = userIds.Select(i => i?.Trim()).Where(i => !string.IsNullOrEmpty(i)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) return new(StringComparer.OrdinalIgnoreCase);
        try
        {
            return (await db.QuerySqlAsync<PhotoRow>(ReadSql, new { Ids = ids }, ct)).Where(r => !string.IsNullOrWhiteSpace(r.UserId))
                .GroupBy(r => r.UserId!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Registered photos not readable (is migration 0134 applied?)");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>The page's address of a registered photo: the portal's own file, or the training portal's photo; null without one.</summary>
    public static string? Url(PhotoRow? row)
    {
        if (row is null || string.IsNullOrWhiteSpace(row.FacePhotoPath) || string.IsNullOrWhiteSpace(row.UserId)) return null;
        var path = row.FacePhotoPath.Trim();
        if (FaceReferences.IsTrainingUrl(path)) return row.HasFeature ? path : null;
        return path.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase)
            ? $"/api/staff/face-photos/{Uri.EscapeDataString(row.UserId.Trim())}?v={(row.FacePhotoDate ?? DateTime.MinValue).Ticks.ToString(CultureInfo.InvariantCulture)}"
            : null;
    }

    /// <summary>2026-12-04: the face check of the punches is reviewed by the Admin and the Master Admin only.</summary>
    public static bool Reviews(int roleId) => roleId is (int)UserRole.Admin or (int)UserRole.MasterAdmin;

    /// <summary>The attendance headings' people (ConsultantId) with the address of their registered photo (ReferencePhotoUrl, null without one).</summary>
    public static async Task AttachAsync(ISqlExecutor db, IReadOnlyList<Dictionary<string, object?>> people, ILogger log, CancellationToken ct)
    {
        var photos = await ReadAsync(db, people.Select(p => p.GetValueOrDefault("ConsultantId")?.ToString()), log, ct);
        foreach (var p in people)
            p["ReferencePhotoUrl"] = p.GetValueOrDefault("ConsultantId")?.ToString()?.Trim() is { Length: > 0 } id ? Url(photos.GetValueOrDefault(id)) : null;
    }

    /// <summary>The upload as a JPEG of at most 800 px (turned upright by its EXIF orientation), or null when it is not an image.</summary>
    public static byte[]? Normalise(byte[] upload)
    {
        using var codec = SKCodec.Create(new MemoryStream(upload));
        if (codec is null) return null;
        // 2026-12-19 (security review M-12): the size from the header first; a JPEG decoded scaled down, nothing past the limit.
        if (Zed.Core.Mobile.ImageLimits.DecodeInfo(codec, MaxSide) is not { } info) return null;
        if (info.AlphaType == SKAlphaType.Unpremul) info = info.WithAlphaType(SKAlphaType.Premul);
        using var decoded = SKBitmap.Decode(codec, info);
        if (decoded is null) return null;
        using var upright = Upright(decoded, codec.EncodedOrigin);
        var scale = Math.Min(1.0, (double)MaxSide / Math.Max(upright.Width, upright.Height));
        var w = Math.Max(1, (int)Math.Round(upright.Width * scale));
        var h = Math.Max(1, (int)Math.Round(upright.Height * scale));
        using var resized = scale < 1 ? upright.Resize(new SKImageInfo(w, h), new SKSamplingOptions(SKCubicResampler.Mitchell)) : upright.Copy();
        if (resized is null) return null;
        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 88);
        return data?.ToArray();
    }

    private static SKBitmap Upright(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default) return bitmap.Copy();
        var turned = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(turned ? bitmap.Height : bitmap.Width, turned ? bitmap.Width : bitmap.Height);
        using var canvas = new SKCanvas(result);
        switch (origin)
        {
            case SKEncodedOrigin.BottomRight: canvas.RotateDegrees(180, bitmap.Width / 2f, bitmap.Height / 2f); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(result.Width, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, result.Height); canvas.RotateDegrees(270); break;
            case SKEncodedOrigin.TopRight: canvas.Scale(-1, 1, bitmap.Width / 2f, 0); break;
            case SKEncodedOrigin.BottomLeft: canvas.Scale(1, -1, 0, bitmap.Height / 2f); break;
            case SKEncodedOrigin.LeftTop: canvas.Translate(result.Width, 0); canvas.RotateDegrees(90); canvas.Scale(1, -1, 0, bitmap.Height / 2f); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(0, result.Height); canvas.RotateDegrees(270); canvas.Scale(1, -1, 0, bitmap.Height / 2f); break;
        }
        using (var source = SKImage.FromBitmap(bitmap)) canvas.DrawImage(source, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), null);
        return result;
    }
}

/// <summary>Serves and saves the registered photos (<see cref="FacePhotos"/>).</summary>
[Route("api/staff/face-photos")]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class StaffFacePhotosController(
    ISqlExecutor db,
    PortalHost host,
    IFaceMatcher matcher,
    IOptions<PortalOptions> portal,
    IWebHostEnvironment env,
    ILogger<StaffFacePhotosController> log) : StaffApiController
{
    public const string NoFaceMessage = "No face was found in the photo. Please upload a clear front photo of the person.";
    public const string ManyFacesMessage = "The photo has more than one face. Please upload a photo of the person alone.";
    public const string NotCheckedMessage = "The photo could not be checked. Please try again.";
    public const string AlreadyRegisteredMessage = "The registered photo is already there. It cannot be replaced.";

    /// <param name="Url">The page's address of the photo (the portal's file or the training portal's), null without one.</param>
    /// <param name="Source">"Upload" or "Training".</param>
    public sealed record PhotoInfo(string? Url, string? Source, DateTime? Date);

    private string StorageRoot => Path.GetFullPath(Path.Combine(env.ContentRootPath, portal.Value.StorageRoot));

    /// <summary>
    /// The user as the caller may see it: the Admin any assessor / consultant, the Master Admin those of its scope's agencies, an
    /// agency its own. 2026-12-19 (security review L-07/M-06): only an assessor / consultant / expert (the Admin and Master Admin
    /// could set the punch photo of any account id) and, for an operation admin, only those of its agencies.
    /// </summary>
    private async Task<bool> MayAsync(string userId, CancellationToken ct)
    {
        if (!StaffUserRules.IsUserId(userId)) return false;
        var user = host.IsConsultancy()
            ? await StaffUserRules.LoadAnyAsync(db, userId, ConsultancyUsers.AssessorRoles, ct)
            : await StaffUserRules.LoadAsync(db, userId, UserRole.DesktopAssessor, ct);
        if (user is null) return false;
        if (IsRole(UserRole.Admin)) return true;
        return StaffUserRules.CanManage(CurrentUser, user, UserRole.DesktopAssessor)
            && await StaffUserRules.InLoginScopeAsync(HttpContext, user, UserRole.DesktopAssessor, ct);
    }

    [HttpGet("{userId}/info")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin, UserRole.Agency)]
    public async Task<ActionResult<PhotoInfo>> Info(string userId, CancellationToken ct)
    {
        if (!await MayAsync(userId, ct)) return NotFound();
        var row = (await FacePhotos.ReadAsync(db, [userId], log, ct)).GetValueOrDefault(userId.Trim());
        var url = FacePhotos.Url(row);
        return new PhotoInfo(url, url is null ? null : row!.FacePhotoSource, url is null ? null : row!.FacePhotoDate);
    }

    /// <summary>The uploaded photo's file (a training portal photo is linked directly by <see cref="FacePhotos.Url"/>).</summary>
    [HttpGet("{userId}")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin, UserRole.Agency)]
    public async Task<IActionResult> File(string userId, CancellationToken ct)
    {
        if (!await MayAsync(userId, ct)) return NotFound();
        var row = (await FacePhotos.ReadAsync(db, [userId], log, ct)).GetValueOrDefault(userId.Trim());
        var path = row?.FacePhotoPath?.Trim();
        if (path is null || !path.StartsWith(FacePhotos.Folder + "/", StringComparison.OrdinalIgnoreCase)) return NotFound();
        var full = Path.GetFullPath(Path.Combine(StorageRoot, path.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(StorageRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(full)) return NotFound();
        Response.Headers.CacheControl = "private, max-age=300";
        return PhysicalFile(full, "image/jpeg");
    }

    /// <summary>
    /// Saves the registered photo: JPEG or PNG up to 5 MB with exactly one face. 2026-12-15 (the user): once only. A photo
    /// already there (uploaded, or the training portal's through its API) cannot be replaced, 2026-12-19 (security review L-07)
    /// except by the Admin (a wrong photo set by someone else).
    /// </summary>
    [HttpPut("{userId}")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin, UserRole.Agency)]
    [RequestSizeLimit(FacePhotos.MaxBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = FacePhotos.MaxBytes + 64 * 1024)]
    public async Task<IActionResult> Save(string userId, IFormFile? file, CancellationToken ct)
    {
        // Main (assessors) and Consultancy (consultants / experts) only; the surveillance portal shows main's photos.
        if (host.System == PortalSystem.Surveillance) return NotFound();
        if (!await MayAsync(userId, ct)) return NotFound();
        var replacing = FacePhotos.Url((await FacePhotos.ReadAsync(db, [userId], log, ct)).GetValueOrDefault(userId.Trim())) is not null;
        if (replacing && !IsRole(UserRole.Admin)) return this.Problem400(AlreadyRegisteredMessage);
        var (_, error) = await MasterUploads.CheckAsync(file, FacePhotos.Types, FacePhotos.MaxBytes, ct);
        if (error is not null) return this.Problem400(error);
        byte[] upload;
        await using (var stream = file!.OpenReadStream())
        using (var buffer = new MemoryStream())
        {
            await stream.CopyToAsync(buffer, ct);
            upload = buffer.ToArray();
        }
        if (FacePhotos.Normalise(upload) is not { } jpeg) return this.Problem400("The photo could not be read. Please upload a JPEG or PNG photo.");
        var found = matcher.Feature(jpeg);
        if (!found.Found)
            return this.Problem400(found.Problem switch
            {
                FaceStatus.NoFace => NoFaceMessage,
                FaceStatus.MultipleFaces => ManyFacesMessage,
                _ => NotCheckedMessage,
            });

        var id = userId.Trim();
        var relative = FacePhotos.RelativePath(host.System, id);
        var full = Path.Combine(StorageRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await System.IO.File.WriteAllBytesAsync(full, jpeg, ct);
        try
        {
            await db.ExecuteSqlAsync(FacePhotos.SaveSql, new { UserId = id, FacePhotoPath = relative, FaceFeature = found.Feature }, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Registered photo of {UserId} not saved (is migration 0134 applied?)", id);
            return this.Problem400("The photo could not be saved. Please try again.");
        }
        if (host.System == PortalSystem.Main)
        {
            try
            {
                await db.ExecuteSqlAsync(FacePhotos.CopyToSurveillanceSql, new { UserId = id, FacePhotoPath = relative, FaceFeature = found.Feature }, ct);
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "Registered photo of {UserId} not copied to ZED_SURVEILLANCE", id);
            }
        }
        if (replacing) log.LogWarning("Registered photo of {UserId} replaced by the Admin {Actor}", id, UserId);
        else log.LogInformation("Registered photo of {UserId} saved by {Actor}", id, UserId);
        return Ok(new MessageResponse("Photo saved. The punch selfies are matched with it from now on."));
    }
}
