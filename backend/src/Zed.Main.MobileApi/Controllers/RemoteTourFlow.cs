using System.Data.Common;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Models;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>Msme/GetRemoteSiteTour.</summary>
public sealed class RemoteSiteTourResponse : ServiceResponse
{
    /// <summary>The unit can send pictures now (<see cref="RemoteSiteTour.IsOpen"/>) and the case is under rule 59.</summary>
    public bool open { get; set; }
    public List<RemoteTourSection> sections { get; set; } = [];
    /// <summary>The pictures sent under "Other pictures", and the most there can be.</summary>
    public int otherCount { get; set; }
    public int otherMax { get; set; }
}

public sealed class RemoteTourSection
{
    public string id { get; set; } = "";
    public string title { get; set; } = "";
    public string? hint { get; set; }
    public int min { get; set; }
    public int max { get; set; }
    /// <summary>The pictures of the section the server has.</summary>
    public int count { get; set; }
}

/// <summary>Msme/SubmitRemoteSiteTourPhoto: one picture; without a section it is one of the "Other pictures".</summary>
public sealed class RemoteTourPhotoRequest : BaseServiceRequest
{
    public string? section { get; set; }
    public PhotoInformation? photo { get; set; }
}

/// <summary>
/// 2026-12-30 (the user on rule 59): the unit's site tour of a remote assessment in the ZED MSME app, for certification (the main
/// service) and surveillance (the surveillance service), with the same rules (<see cref="RemoteSiteTour"/>). The callers check
/// who is signed in.
/// </summary>
internal static class RemoteTourFlow
{
    internal const string Closed = "Pictures cannot be sent now: the assessor has not started the assessment, or it is already submitted.";
    internal const string NoPhoto = "The picture was not received. Please send it again.";
    internal const string Failed = "An error has occurred, please try again later.";

    private static async Task<bool> OpenAsync(ISqlExecutor db, string zedId, string level, bool surveillance, ILogger log, CancellationToken ct)
    {
        var row = (await db.QuerySqlAsync<RemoteSiteTour.CaseRow>(RemoteSiteTour.CaseSql(surveillance), Args(zedId, level), ct)).FirstOrDefault();
        return RemoteSiteTour.IsOpen(row, surveillance, PunchClock.IndiaNow) && await YesEvidenceRule.AppliesAsync(db, zedId, level, log, ct);
    }

    public static async Task<RemoteSiteTourResponse> GetAsync(ISqlExecutor db, IPortalSettings settings, string zedId, string level, bool surveillance, ILogger log, CancellationToken ct)
    {
        try
        {
            if (!await OpenAsync(db, zedId, level, surveillance, log, ct)) return new RemoteSiteTourResponse { status = "1" };
            var sections = await SiteTourSections.UnitAsync(settings, db, zedId, level, ct);
            var stored = await SiteTourSections.PhotosAsync(db, zedId, level, ct);
            var counts = SiteTourSections.Count(sections, stored.Select(p => (p.PhotoId, p.Name)));
            return new RemoteSiteTourResponse
            {
                status = "1",
                open = true,
                sections = sections.Select(s => new RemoteTourSection
                {
                    id = s.Id, title = s.Title, hint = s.Hint, min = s.Min, max = s.Max, count = counts.GetValueOrDefault(s.Id),
                }).ToList(),
                otherCount = stored.Count(p => SiteTourSections.SectionOfName(sections, p.Name) is null),
                otherMax = RemoteSiteTour.MaxOther,
            };
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Remote site tour of {ZedId} {Level} not read", zedId, level);
            return new RemoteSiteTourResponse { status = "0", errorMessage = Failed };
        }
    }

    /// <summary>
    /// Saves one picture. The same picture sent again (a retry after a lost answer) is answered as saved, without a second row and
    /// without replacing the file; other bytes under a taken id are refused.
    /// </summary>
    public static async Task<ServiceResponse> SaveAsync(ISqlExecutor db, IPortalSettings settings, MobileStorage storage, string zedId, string level, RemoteTourPhotoRequest request,
        bool surveillance, ILogger log, CancellationToken ct)
    {
        if (request.photo is not { photo: { Length: > 0 } data, photoId: { Length: > 0 and <= 46 } photoId } photo) return ServiceResponse.Fail(NoPhoto);
        if (EvidenceNames.Problem(photo.comment) is { } nameProblem) return ServiceResponse.Fail(nameProblem);
        try
        {
            if (!await OpenAsync(db, zedId, level, surveillance, log, ct))
            {
                log.LogInformation("Remote site tour picture of {ZedId} {Level} refused: not open", zedId, level);
                return ServiceResponse.Fail(Closed);
            }
            var sections = await SiteTourSections.UnitAsync(settings, db, zedId, level, ct);
            await using (await db.LockAsync($"remote-tour:{zedId}:{level}", ct))
            {
                var stored = await SiteTourSections.PhotosAsync(db, zedId, level, ct);
                if (stored.Any(p => string.Equals(p.PhotoId?.Trim(), photoId.Trim(), StringComparison.OrdinalIgnoreCase))) return new ServiceResponse { status = "1" };
                var (name, problem) = RemoteSiteTour.NameFor(sections, stored, request.section, photo.comment);
                if (name is null) return ServiceResponse.Fail(problem);
                await storage.SaveBase64Async(data, storage.Folder("SaPhotos", zedId, level, "SiteTour"), MobileStorage.FileName(photoId.Trim(), ".jpg"), ct);
                await RemoteSiteTour.InsertAsync(db, zedId, level, photoId.Trim(), name, photo.timeStamp, photo.latitude, photo.longitude, null,
                    surveillance ? "surveillancemobileapi" : "mobileapi", ct);
            }
            log.LogInformation("Remote site tour picture {PhotoId} of {ZedId} {Level} saved", photoId, zedId, level);
            return new ServiceResponse { status = "1" };
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Remote site tour picture of {ZedId} {Level} not saved", zedId, level);
            return ServiceResponse.Fail(Failed);
        }
    }

    private static object Args(string zedId, string level) => new
    {
        ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 50 },
        Certification = new Dapper.DbString { Value = level, IsAnsi = true, Length = 50 },
    };
}
