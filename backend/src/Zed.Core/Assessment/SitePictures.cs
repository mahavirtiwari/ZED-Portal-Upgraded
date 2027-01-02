using System.Text.Json;
using Zed.Core.Data;
using Checkpoint = Zed.Core.Assessment.CheckpointAnswers.Checkpoint;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-30 (the user on rule 59: "the assessor in remote case will map these mandatory evidences from the site tour pictures ...
/// He can add additional pictures also in addition to the mandatory evidences"): the pictures of a remote assessment's checkpoint,
/// chosen on the website from the unit's site tour. A chosen picture is a row of dbo.SaRequirementPhotos (PhotoType 'Evidence
/// Photo', the requirement row's Id, the checkpoint's OptionCode), where the ZED SA app links its own, so every page and report
/// that shows the site pictures of a requirement shows it. An evidence keeps the ids of its pictures in MsmeEvidences.SaPhotoIds,
/// as after an onsite assessment; the other pictures of the checkpoint are its additional ones. The site tour itself never changes.
/// </summary>
public static class SitePictures
{
    /// <summary>The id of a site tour picture linked to a checkpoint: "T" and its dbo.SaPhotos.Id (a picture captured on the website has no id of its own).</summary>
    public static string IdOf(long tourId) => "T" + tourId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The site tour pictures of the unit among @Ids (dbo.SaPhotos.Id): a picture of another unit or part is not returned.</summary>
    public const string TourSql =
        "SELECT CAST(p.Id AS bigint) FROM dbo.SaPhotos p WHERE p.ZedId = @ZedId AND p.Certification = @Certification AND p.PhotoType = 'SiteTour' " +
        "AND p.Id IN (SELECT TRY_CAST(j.value AS int) FROM OPENJSON(@Ids) j);";

    /// <summary>
    /// The linked pictures of the checkpoint become exactly @Keep ("T123"); a new one is copied from the site tour with its address,
    /// time and place. The surveillance service files its pictures without an address: it is made as its own procedures make it.
    /// @ZedId, @Certification, @RowId, @OptionCode, @Keep (JSON), @Folder.
    /// </summary>
    public const string LinkSql = """
        DELETE p FROM dbo.SaRequirementPhotos p
        WHERE p.ZedId = @ZedId AND p.Certification = @Certification AND p.RequirementId = @RowId AND p.PhotoType = 'Evidence Photo' AND ISNULL(p.NcCount, 0) = 0
          AND p.OptionCode = @OptionCode AND NOT EXISTS (SELECT 1 FROM OPENJSON(@Keep) j WHERE CAST(j.value AS varchar(50)) = p.PhotoId);
        INSERT INTO dbo.SaRequirementPhotos (ZedId, RequirementId, Certification, PhotoType, PhotoId, Name, TimeStamp, Latitude, Longitude, NcCount, OptionCode, Photo)
        SELECT t.ZedId, @RowId, t.Certification, 'Evidence Photo', CONCAT('T', t.Id), t.Name, t.TimeStamp, t.Latitude, t.Longitude, 0, @OptionCode,
            ISNULL(NULLIF(t.Photo, ''), CONCAT((SELECT TOP (1) UrlName FROM dbo.UrlsMasterData), '/', @Folder, '/SaPhotos/', t.ZedId, '/', t.Certification, '/SiteTour/', t.PhotoId, '.jpg'))
        FROM OPENJSON(@Keep) j JOIN dbo.SaPhotos t ON CONCAT('T', t.Id) = CAST(j.value AS varchar(50))
        WHERE t.ZedId = @ZedId AND t.Certification = @Certification AND t.PhotoType = 'SiteTour'
          AND NOT EXISTS (SELECT 1 FROM dbo.SaRequirementPhotos p WHERE p.ZedId = @ZedId AND p.Certification = @Certification AND p.RequirementId = @RowId
              AND p.PhotoType = 'Evidence Photo' AND ISNULL(p.NcCount, 0) = 0 AND p.OptionCode = @OptionCode AND p.PhotoId = CONCAT('T', t.Id));
        """;

    /// <summary>The linked pictures of the unit's checkpoints, first round.</summary>
    public const string ReadSql =
        "SELECT CAST(p.RequirementId AS bigint) AS RequirementRowId, LTRIM(RTRIM(p.OptionCode)) AS OptionCode, p.PhotoId, p.Name, p.Photo, p.TimeStamp, p.Latitude, p.Longitude " +
        "FROM dbo.SaRequirementPhotos p WHERE p.ZedId = @ZedId AND p.Certification = @Certification AND p.PhotoType = 'Evidence Photo' " +
        "AND ISNULL(p.NcCount, 0) = 0 AND NULLIF(LTRIM(RTRIM(p.OptionCode)), '') IS NOT NULL ORDER BY p.Id;";

    public sealed class Row
    {
        public long RequirementRowId { get; init; }
        public string? OptionCode { get; init; }
        public string? PhotoId { get; init; }
        public string? Name { get; init; }
        public string? Photo { get; init; }
        public string? TimeStamp { get; init; }
        public string? Latitude { get; init; }
        public string? Longitude { get; init; }
    }

    public static Task<IReadOnlyList<Row>> ReadAsync(ISqlExecutor db, string zedId, string level, CancellationToken ct) =>
        db.QuerySqlAsync<Row>(ReadSql, YesEvidenceRule.Args(zedId, level), ct);

    /// <summary>The pictures the checkpoint has after a choice, and those of the evidence chosen for; or why it cannot be kept.</summary>
    /// <param name="linked">The ids of the checkpoint's linked pictures now.</param>
    /// <param name="evidenceId">The evidence the pictures are for; null = the additional pictures.</param>
    /// <param name="chosen">The ids chosen, all of this unit's site tour.</param>
    public static (IReadOnlyList<string>? Keep, string? Problem) Choose(Checkpoint c, IReadOnlyCollection<string> linked, long? evidenceId, IReadOnlyList<string> chosen,
        EvidencePhotoLimits limits)
    {
        if (evidenceId is { } id && c.Evidences.All(e => e.Id != id)) return (null, "Invalid request.");
        // Rule 63: an optional evidence's picture may be taken off again.
        if (chosen.Count == 0 && c.Evidences.Any(e => e.Id == evidenceId && e.Mandatory)) return (null, "Please choose a picture.");
        var max = evidenceId is null ? limits.Free : limits.Listed;
        if (chosen.Count > max) return (null, $"At most {max} {(max == 1 ? "picture" : "pictures")} can be chosen here.");
        var ofEvidences = c.Evidences.SelectMany(e => e.PhotoIds ?? []).ToHashSet(StringComparer.Ordinal);
        var others = c.Evidences.Where(e => e.Id != evidenceId).SelectMany(e => e.PhotoIds ?? []);
        var extra = evidenceId is null ? [] : linked.Where(l => !ofEvidences.Contains(l));
        var keep = others.Concat(chosen).Concat(extra).Distinct(StringComparer.Ordinal).ToList();
        if (keep.Count == 0 && c.Site?.Value == CheckpointAnswers.Yes && !YesEvidenceRule.OptionalOnly(c.Evidences)) return (null, "This checkpoint is Yes, so it needs at least one picture.");
        return (keep, null);
    }

    /// <summary>Writes a choice: the linked pictures of the checkpoint and the evidence's own, all or nothing.</summary>
    /// <param name="folder">The app folder of the system's pictures: "mobileapi" or "surveillancemobileapi".</param>
    public static Task SaveAsync(ISqlExecutor db, string zedId, string level, Checkpoint c, long? evidenceId, IReadOnlyList<string> chosen,
        IReadOnlyList<string> keep, string folder, string userId, CancellationToken ct) => db.InTransactionAsync(async tx =>
    {
        await tx.ExecuteSqlAsync(LinkSql, new
        {
            ZedId = YesEvidenceRule.Ansi(zedId), Certification = YesEvidenceRule.Ansi(level), RowId = c.RequirementId, OptionCode = YesEvidenceRule.Ansi(c.OptionCode),
            Keep = JsonSerializer.Serialize(keep), Folder = YesEvidenceRule.Ansi(folder),
        }, ct);
        if (evidenceId is { } id)
            await tx.ExecuteSqlAsync(SiteEvidenceChecks.UpdateSql, new
            {
                Available = YesEvidenceRule.Ansi(chosen.Count > 0 ? CheckpointAnswers.Yes : CheckpointAnswers.No, 10),
                PhotoIds = YesEvidenceRule.Ansi(chosen.Count > 0 ? string.Join(',', chosen) : null, 1000),
                AnsweredBy = YesEvidenceRule.Ansi(userId.Length <= 50 ? userId : userId[..50]), Id = id, ZedId = YesEvidenceRule.Ansi(zedId),
            }, ct);
    }, ct);

    /// <summary>The ZED SA app's photo of a checkpoint (its answer's photoIds) keeps the checkpoint's code, after SP_APP_SA_SAVE_PARAMETER linked it to the requirement.</summary>
    public const string TieSql =
        "UPDATE p SET OptionCode = @OptionCode FROM dbo.SaRequirementPhotos p WHERE p.ZedId = @ZedId AND p.Certification = @Certification AND p.RequirementId = @RowId " +
        "AND p.PhotoType = 'Evidence Photo' AND ISNULL(p.NcCount, 0) = 0 AND p.PhotoId IN (SELECT CAST(j.value AS varchar(50)) FROM OPENJSON(@Ids) j);";

    public static Task<int> TieAsync(ISqlExecutor db, string zedId, string level, long requirementRowId, string optionCode, IEnumerable<string> photoIds, CancellationToken ct) =>
        db.ExecuteSqlAsync(TieSql, new
        {
            ZedId = YesEvidenceRule.Ansi(zedId), Certification = YesEvidenceRule.Ansi(level), RowId = requirementRowId, OptionCode = YesEvidenceRule.Ansi(optionCode),
            Ids = JsonSerializer.Serialize(photoIds),
        }, ct);
}
