using System.Data.Common;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2027-01-02 (rule 77, the user: "3 picture restriction ... To be flexible in the system. Admin can control the same"): how many
/// photos one listed evidence takes (<paramref name="Listed"/>), and a checkpoint no evidence is listed for (<paramref name="Free"/>).
/// The Admin sets both per system (Admin → Site Tour Sections). Every change is kept with its date, and a case goes by the numbers in
/// force when it was paid, so a change reaches new applications only.
/// </summary>
public sealed record EvidencePhotoLimits(int Listed, int Free)
{
    public const string Key = "Evidence.PhotoLimits";

    /// <summary>The most the Admin can set (MsmeEvidences.SaPhotoIds holds the ids of 10 photos, migration 0319).</summary>
    public const int Highest = 10;

    /// <summary>The changes kept: the setting's value stays under 2000 characters.</summary>
    private const int Kept = 25;

    /// <summary>The numbers of the apps before the setting.</summary>
    public static readonly EvidencePhotoLimits Standard = new(SiteEvidenceChecks.MaxPhotos, YesEvidenceRule.MaxExtra);

    public sealed record Change(DateTime From, int Listed, int Free);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The setting with the case's payment; a handholding goes by its first milestone, as <see cref="YesEvidenceRule"/>.</summary>
    public const string CaseSql =
        "SELECT (SELECT TOP (1) s.SettingValue FROM dbo.V4Settings s WHERE s.SettingKey = 'Evidence.PhotoLimits') AS Value, " +
        "(SELECT TOP (1) c.CreatedDate FROM dbo.MsmeCertifications c WHERE c.ZedId = @ZedId AND c.Certification = @Certification ORDER BY c.Id DESC) AS PaidOn;";

    public const string HandholdingCaseSql =
        "SELECT (SELECT TOP (1) s.SettingValue FROM dbo.V4Settings s WHERE s.SettingKey = 'Evidence.PhotoLimits') AS Value, " +
        "(SELECT TOP (1) c.CreatedDate FROM dbo.MsmeCertifications c WHERE c.ZedId = @ZedId AND c.Certification = @Certification " +
        "AND ISNULL(c.NcCount, 0) <= 1 ORDER BY c.Id DESC) AS PaidOn;";

    public sealed class CaseRow
    {
        public string? Value { get; init; }
        public DateTime? PaidOn { get; init; }
    }

    public static IReadOnlyList<Change> Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        try
        {
            return (JsonSerializer.Deserialize<List<Change>>(value, Json) ?? []).Where(c => Problem(c.Listed, c.Free) is null).OrderBy(c => c.From).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The numbers in force on a date; a case without its payment date goes by those now.</summary>
    public static EvidencePhotoLimits At(IReadOnlyList<Change> changes, DateTime? paidOn) =>
        changes.LastOrDefault(c => paidOn is null || c.From <= paidOn) is { } c ? new(c.Listed, c.Free) : Standard;

    /// <summary>The numbers of a case (<see cref="Standard"/> when they cannot be read).</summary>
    public static async Task<EvidencePhotoLimits> CaseAsync(ISqlExecutor db, string? zedId, string? level, ILogger log, CancellationToken ct, bool handholding = false)
    {
        if (string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(level)) return Standard;
        try
        {
            var row = (await db.QuerySqlAsync<CaseRow>(handholding ? HandholdingCaseSql : CaseSql, YesEvidenceRule.Args(zedId, level), ct)).FirstOrDefault();
            return row is null ? Standard : At(Parse(row.Value), row.PaidOn);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Evidence photo limits of {ZedId} {Level} not read: the standard ones apply", zedId, level);
            return Standard;
        }
    }

    public static async Task<EvidencePhotoLimits> NowAsync(IPortalSettings settings, CancellationToken ct) => At(Parse(await settings.GetAsync(Key, ct)), null);

    public static string? Problem(int? listed, int? free) =>
        listed is >= 1 and <= Highest && free is >= 1 and <= Highest ? null : $"Enter a whole number from 1 to {Highest} for both.";

    /// <summary>Saves the numbers for the applications paid from now on.</summary>
    public static async Task SaveAsync(IPortalSettings settings, EvidencePhotoLimits limits, DateTime now, string userId, CancellationToken ct)
    {
        var changes = Parse(await settings.GetAsync(Key, ct));
        if (At(changes, null) == limits) return;
        var next = changes.Append(new Change(new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second), limits.Listed, limits.Free));
        await settings.SetAsync(Key, JsonSerializer.Serialize(next.TakeLast(Kept), Json), userId, ct);
    }
}
