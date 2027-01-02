using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Remote;

/// <summary>
/// 2026-12-30 (rule 59, the user's approved design): the evidence of a remote assessment, certification and surveillance alike.
/// The unit takes its pictures in the ZED MSME app under the Admin's site tour sections (<see cref="RemoteSiteTour"/>); here the
/// assessor of a parameter gives each evidence of a checkpoint its pictures from that tour ("Upload from site tour"), may add
/// additional ones, and may add a picture to the tour. No Yes is saved and no final submit made without them
/// (<see cref="YesEvidenceRule"/>). Only a case paid since migration 0315; the others keep the photos of the requirement.
/// </summary>
public sealed partial class RemoteAssessmentController
{
    /// <summary>A picture given to a checkpoint: <c>Id</c> as in the evidence's photoIds ("T" + the site tour picture's id).</summary>
    public sealed record CheckpointPicture(string Id, string OptionCode, long RequirementId, string? Name, string? Url)
    {
        public string? TakenOn { get; init; }
        public string? Latitude { get; init; }
        public string? Longitude { get; init; }
    }

    /// <summary>What the page's checkpoint cards need under the rule; null on an earlier case.</summary>
    /// <param name="FromTour">The assessor chooses the pictures here (a remote assessment's first round); false: they came with the app or the unit's NC reply.</param>
    public sealed record EvidenceRule(bool FromTour, int MaxPerEvidence, int MaxExtra, IReadOnlyList<CheckpointPicture> Pictures);

    /// <param name="EvidenceId">The evidence (MsmeEvidences.Id) the pictures are for; null = the checkpoint's additional pictures.</param>
    /// <param name="PhotoIds">The site tour pictures (their ids of the page's siteTourPhotos): exactly these are kept.</param>
    public sealed record CheckpointPicturesRequest(long? EvidenceId, IReadOnlyList<long>? PhotoIds);

    /// <summary>The checkpoint as it is now, and the pictures of its requirement's checkpoints.</summary>
    public sealed record CheckpointPicturesResponse(CheckpointAnswers.Checkpoint Checkpoint, IReadOnlyList<CheckpointPicture> Pictures);

    /// <param name="Section">The site tour section's id; empty = "Other pictures".</param>
    public sealed record TourPictureRequest(string? Section, string? Name, string? Image);
    public sealed record TourPicturesResponse(long Id, IReadOnlyList<RemotePhoto> Photos, IReadOnlyList<SiteTourSections.Group> Sections);

    /// <summary>The checkpoints with what their Yes needs and the pictures they have (site stage).</summary>
    private async Task<IReadOnlyList<CheckpointAnswers.Checkpoint>> WithEvidenceAsync(string zedId, string level, IReadOnlyList<CheckpointAnswers.Checkpoint> checkpoints,
        CancellationToken ct) =>
        await SiteEvidenceChecks.MarkCapturedAsync(db, zedId, level, await YesEvidenceRule.MarkSiteAsync(db, zedId, level, checkpoints, log, ct), log, ct);

    /// <summary>The pictures are chosen here: a remote assessment's first round, not a review of the ZED SA app's visit.</summary>
    private bool PicturesFromTour(RemoteRecord record) => !OnsiteReview(record) && !InNcRound(record);

    private async Task<EvidenceRule?> EvidenceRuleAsync(string zedId, string level, RemoteRecord record, IReadOnlyList<CheckpointAnswers.Checkpoint> checkpoints, CancellationToken ct)
    {
        if (!await YesEvidenceRule.AppliesAsync(db, zedId, level, log, ct)) return null;
        var limits = await EvidencePhotoLimits.CaseAsync(db, zedId, level, log, ct);
        return new EvidenceRule(PicturesFromTour(record), limits.Listed, limits.Free, await PicturesAsync(zedId, level, checkpoints, ct));
    }

    private async Task<IReadOnlyList<CheckpointPicture>> PicturesAsync(string zedId, string level, IReadOnlyList<CheckpointAnswers.Checkpoint> checkpoints, CancellationToken ct)
    {
        var requirements = checkpoints.Select(c => c.RequirementId).ToHashSet();
        return (await SitePictures.ReadAsync(db, zedId, level, ct)).Where(r => requirements.Contains(r.RequirementRowId))
            .Select(r => new CheckpointPicture(r.PhotoId?.Trim() ?? "", r.OptionCode?.Trim() ?? "", r.RequirementRowId, NullIfEmpty(r.Name), RemoteFiles.Url(zedId, level, r.Photo, MeetingMode))
            {
                TakenOn = NullIfEmpty(r.TimeStamp),
                Latitude = Staff.SiteReview.SiteReviewController.Coordinate(r.Latitude ?? ""),
                Longitude = Staff.SiteReview.SiteReviewController.Coordinate(r.Longitude ?? ""),
            }).ToList();
    }

    /// <summary>The pictures of an evidence of a checkpoint, or its additional ones, chosen from the unit's site tour.</summary>
    [HttpPost("requirements/{id:long}/checkpoints/{optionId:long}/pictures")]
    public async Task<ActionResult<CheckpointPicturesResponse>> SetCheckpointPictures(string zedId, string certification, long id, long optionId, CheckpointPicturesRequest req,
        CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct, parameters: true);
        if (error is not null) return error;
        if (EvidenceLocked(record!) is { } locked) return locked;
        if (!await InCurrentRound(AssessmentRecords.RequirementSql, id, zedId, level!, record!, ct)) return NotFound();
        if (await NotOwnAsync(id, zedId, level!, record!, ct) is { } others) return others;
        await using (await db.LockAsync($"checkpoint-pictures:{zedId}:{level}", ct))
        {
            var checkpoints = await RoundCheckpointsAsync(zedId, level!, id, ct);
            if (checkpoints.FirstOrDefault(c => c.Id == optionId) is not { } checkpoint) return NotFound();
            if (checkpoint.YesNeeds is null) return this.Problem400("Invalid request.");
            var wanted = (req.PhotoIds ?? []).Distinct().ToList();
            var tour = await db.QuerySqlAsync<long>(SitePictures.TourSql, new
            {
                ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level!), Ids = JsonSerializer.Serialize(wanted),
            }, ct);
            if (wanted.Any(w => !tour.Contains(w))) return NotFound();
            var linked = (await SitePictures.ReadAsync(db, zedId, level!, ct))
                .Where(p => p.RequirementRowId == id && p.OptionCode?.Trim() == checkpoint.OptionCode).Select(p => p.PhotoId?.Trim() ?? "").ToList();
            var chosen = wanted.Select(SitePictures.IdOf).ToList();
            var (keep, problem) = SitePictures.Choose(checkpoint, linked, req.EvidenceId, chosen,
                await EvidencePhotoLimits.CaseAsync(db, zedId, level, log, ct));
            if (keep is null) return this.Problem400(problem!);
            await SitePictures.SaveAsync(db, zedId, level!, checkpoint, req.EvidenceId, chosen, keep, MeetingMode ? RemoteFiles.SurveillanceApp : "mobileapi", UserId, ct);
        }
        log.LogInformation("Assessor {UserId} set the pictures of checkpoint {OptionId} (evidence {EvidenceId}) of {ZedId} {Certification}: {Photos}",
            UserId, optionId, req.EvidenceId, zedId, level, string.Join(",", req.PhotoIds ?? []));
        var now = await RoundCheckpointsAsync(zedId, level!, id, ct);
        return new CheckpointPicturesResponse(now.First(c => c.Id == optionId), await PicturesAsync(zedId, level!, now, ct));
    }

    /// <summary>A picture the assessor adds to the unit's site tour, under a section or "Other pictures" (a file, or a frame of the meeting).</summary>
    [HttpPost("tour-pictures")]
    public async Task<ActionResult<TourPicturesResponse>> AddTourPicture(string zedId, string certification, TourPictureRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct, parameters: true);
        if (error is not null) return error;
        if (EvidenceLocked(record!) is { } locked) return locked;
        if (!await YesEvidenceRule.AppliesAsync(db, zedId, level, log, ct)) return this.Problem400("Invalid request.");
        var name = AssessmentInput.Text(req.Name);
        if (EvidenceNames.Problem(name) is { } nameProblem) return this.Problem400(nameProblem);
        if (name?.Any(char.IsControl) == true) return this.Problem400("The photo name contains invalid characters.");
        if (LegacyText.Problem(name, "photo name") is { } unsaved) return this.Problem400(unsaved);
        var (bytes, extension, imageError) = RemoteFiles.DecodeImage(req.Image);
        if (imageError is not null) return this.Problem400(imageError);
        if (extension != ".jpg") return this.Problem400("Only JPEG photos can be uploaded.");   // the address is always {PhotoId}.jpg

        var sections = await UnitTourAsync(zedId, level!, ct);
        var folder = MeetingMode ? RemoteFiles.SurveillanceApp : "mobileapi";
        var now = DateTime.Now;
        var photoId = "W" + now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture) + Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();
        await using (await db.LockAsync($"remote-tour:{zedId}:{level}", ct))
        {
            var (stored, problem) = RemoteSiteTour.NameFor(sections, await SiteTourSections.PhotosAsync(db, zedId, level!, ct), req.Section, name);
            if (stored is null) return this.Problem400(problem!);
            var file = await RemoteFiles.SaveTourAsync(StorageRoot, folder, zedId, level!, photoId, bytes!, ct);
            try
            {
                await RemoteSiteTour.InsertAsync(db, zedId, level!, photoId, stored, now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), null, null, UserId, folder, ct);
            }
            catch
            {
                TryDelete(file);
                throw;
            }
        }
        log.LogInformation("Assessor {UserId} added a site tour picture ({Section}) for {ZedId} {Certification}", UserId, req.Section, zedId, level);
        var sa = await db.QueryProcMultipleAsync("SP_ASSESSMENT_SA_DETAILS",
            new { UserId, RoleId = ((int)UserRole.DesktopAssessor).ToString(CultureInfo.InvariantCulture), ZedId = zedId, Certification = level }, ct);
        var photos = TourPhotos(sa[6], zedId, level!);
        var added = (await db.QuerySqlAsync<long>(TourPictureIdSql, new
        {
            ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level!), PhotoId = AssessmentInput.Ansi(photoId),
        }, ct)).FirstOrDefault();
        return new TourPicturesResponse(added, photos, SiteTourSections.Groups(sections, photos.Select(p => (p.Id, p.Name))));
    }

    public const string TourPictureIdSql =
        "SELECT CAST(Id AS bigint) FROM dbo.SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND PhotoType = 'SiteTour' AND PhotoId = @PhotoId;";

    private IReadOnlyList<RemotePhoto> TourPhotos(IEnumerable<IDictionary<string, object?>> rows, string zedId, string level) =>
        rows.Select(p => ToPhoto(p, zedId, level, p.Text("Photo") is { Length: > 0 } photo ? photo : p.Text("src") is { Length: > 0 } src ? src : p.Text("PhotoPath"))
            with { TakenAt = NullIfEmpty(p.Text("TimeStamp")) }).ToList();

    private async Task<IReadOnlyList<SiteTourSection>> UnitTourAsync(string zedId, string level, CancellationToken ct) =>
        await SiteTourSections.UnitAsync(HttpContext.RequestServices.GetRequiredService<IPortalSettings>(), db, zedId, level, ct);

    // ------------------------------------------------------------------ final submit

    /// <summary>
    /// The site final submit of a case under the rule: no Yes without its evidence and remark and, for a remote assessment's first
    /// round, the minimum pictures of every site tour section.
    /// </summary>
    private async Task<FinalSubmitCheck> WithYesEvidence(FinalSubmitCheck check, string zedId, string level, RemoteRecord record, CancellationToken ct, IReadOnlySet<long>? only = null)
    {
        // An NC round's answers are checked as they are saved; the unit's reply cannot change after it.
        if (!check.Allowed || InNcRound(record) || !await YesEvidenceRule.AppliesAsync(db, zedId, level, log, ct)) return check;
        var rows = (await db.QuerySqlAsync<RoundRow>(RoundRowsSql, new
        {
            ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), NcCount = record.NcCount ?? 0,
        }, ct)).Where(r => only is null || only.Contains(r.Id)).ToDictionary(r => r.Id, r => r.Code ?? "");
        var checkpoints = await WithEvidenceAsync(zedId, level,
            (await CheckpointAnswers.LoadAsync(db, zedId, level, null, "dbo", log, ct)).Where(c => rows.ContainsKey(c.RequirementId)).ToList(), ct);
        var problem = YesEvidenceRule.SubmitProblem(checkpoints, CheckpointAnswers.Stage.Site, id => rows[id]);
        if (problem is null && only is null && PicturesFromTour(record))
            problem = RemoteSiteTour.SubmitProblem(await UnitTourAsync(zedId, level, ct), await SiteTourSections.PhotosAsync(db, zedId, level, ct));
        return problem is null ? check : check with { Allowed = false, Message = problem };
    }

    public sealed class RoundRow
    {
        public long Id { get; init; }
        public string? Code { get; init; }
    }

    /// <summary>The requirements of the round, without those of a parameter exempted from the site assessment.</summary>
    public const string RoundRowsSql = """
        SELECT CAST(r.Id AS bigint) AS Id, LTRIM(RTRIM(r.SectionCode)) + '.' + LTRIM(RTRIM(r.RequirementCode)) AS Code
        FROM dbo.MsmeRequirements r
        WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND ISNULL(r.NcCount, 0) = @NcCount
          AND NOT EXISTS (SELECT 1 FROM dbo.MsmeSections s WHERE s.ZedId = r.ZedId AND s.SectionType = r.SectionType AND s.SectionCode = r.SectionCode
              AND ISNULL(s.NcCount, 0) = ISNULL(r.NcCount, 0) AND s.IsAssessmentExcempted = 'Yes');
        """;
}
