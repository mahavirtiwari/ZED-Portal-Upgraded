using Dapper;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-30 (rule 63): which of a handholding checkpoint's evidences are photographed. The photos hang on the requirement
/// (ZED_CONSULTANT.dbo.SaRequirementPhotos); the ZED Consultant app names each after its evidence, and tells which checkpoint it was
/// taken for.
/// </summary>
public static class HandholdingPhotos
{
    /// <summary>SaRequirementPhotos.Name: a longer evidence name is compared by its beginning.</summary>
    private const int NameLength = 200;

    public sealed class Photo
    {
        public string? PhotoId { get; init; }
        public string? Name { get; init; }
    }

    /// <summary>The photos stored for a requirement row of the milestone (<c>Type</c>: BaselineDiagnostic or ProgressReview).</summary>
    public const string StoredSql =
        "SELECT PhotoId, Name FROM dbo.SaRequirementPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND RequirementId = @Id AND PhotoType = @Type;";

    public static Task<IReadOnlyList<Photo>> StoredAsync(ISqlExecutor db, string zedId, string level, long requirementRowId, CheckpointAnswers.Stage stage, CancellationToken ct) =>
        db.QuerySqlAsync<Photo>(StoredSql, new
        {
            Id = requirementRowId, ZedId = Ansi(zedId), Certification = Ansi(level),
            Type = Ansi(stage == CheckpointAnswers.Stage.Baseline ? "BaselineDiagnostic" : "ProgressReview"),
        }, ct);

    /// <summary>The checkpoints with their photographed evidences marked (<see cref="CheckpointAnswers.Evidence.Captured"/>).</summary>
    /// <param name="photos">The requirement's photos: those sent with the answers, else the stored ones.</param>
    /// <param name="photoIdsOf">The photos taken for a checkpoint; null when not told (then any of the requirement's counts).</param>
    public static IReadOnlyList<CheckpointAnswers.Checkpoint> Mark(IReadOnlyList<CheckpointAnswers.Checkpoint> checkpoints, IReadOnlyList<Photo> photos,
        Func<long, IReadOnlyList<string>?> photoIdsOf) => checkpoints.Select(c =>
    {
        var ids = photoIdsOf(c.Id);
        var own = photos.Where(p => ids is null || ids.Contains(p.PhotoId?.Trim(), StringComparer.OrdinalIgnoreCase)).ToList();
        var names = own.Select(p => Key(p.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return c with { Evidences = c.Evidences.Select(e => e with { Captured = Key(e.Name) is { Length: > 0 } name ? names.Contains(name) : own.Count > 0 }).ToList() };
    }).ToList();

    private static string Key(string? name)
    {
        var s = name?.Trim() ?? "";
        return s.Length <= NameLength ? s : s[..NameLength].Trim();
    }

    private static DbString Ansi(string? value) => new() { Value = value?.Trim(), IsAnsi = true, Length = 50 };
}
