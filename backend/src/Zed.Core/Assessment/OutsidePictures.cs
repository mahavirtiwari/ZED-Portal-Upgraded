using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-30 (the user: "Yes." to letting the picture of the unit from outside through after three tries without any sign of a
/// screen): the apps check every picture for a screen or a printed photo; an outside picture the check could not confirm is kept
/// and marked "Not confirmed as real" for the agency (migration 0318, dbo.SaPhotos.NotConfirmedReal). Only the site exterior
/// pictures can carry the mark.
/// </summary>
public static class OutsidePictures
{
    /// <summary>"Site Exterior Photo 1 / 2" of ZED SA, "Site Exterior Photo" of the consultant app.</summary>
    public const string NamePrefix = "Site Exterior Photo";

    public static bool IsOutside(string? name) => name?.Trim().StartsWith(NamePrefix, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Marks one picture just stored with the opening meeting (its app id is unique).</summary>
    public const string MarkSql =
        "UPDATE dbo.SaPhotos SET NotConfirmedReal = 1 WHERE ZedId = @ZedId AND PhotoId = @PhotoId AND Name LIKE 'Site Exterior Photo%';";

    public const string MarkedSql =
        "SELECT Id FROM dbo.SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND NotConfirmedReal = 1;";

    /// <summary>The marked pictures of a unit's level, by row id; throws like any query (the pages show the pictures without marks then).</summary>
    public static async Task<IReadOnlySet<long>> MarkedAsync(ISqlExecutor db, string zedId, string certification, CancellationToken ct = default) =>
        (await db.QuerySqlAsync<long>(MarkedSql, new { ZedId = zedId, Certification = certification }, ct)).ToHashSet();
}
