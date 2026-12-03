using System.Data.Common;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-03 (the product owner on Admin → Questionnaire: "I want to show the selective one only to applicant"; migration
/// 0132): the "Ask in MSME app" tick of each evidence of the ZED Certification questionnaire (dbo.Evidences.AskInApp, main
/// database only; 0 = not asked, NULL / 1 = asked). The payment still copies every evidence to the unit (dbo.MsmeEvidences,
/// legacy procedures unchanged); the portal leaves the unticked ones out of the ZED MSME app's Documents Upload and out of
/// the final submit's "not synced" check, and the assessor pages show them as not asked from the unit.
/// <para>
/// A unit's row is matched to the questionnaire by level + parameter + requirement + evidence name (trimmed): the
/// questionnaire's save renumbers the evidence codes (mandatory first), so a code alone may point at another evidence for a
/// unit that paid earlier. An evidence renamed since the unit paid matches nothing and stays asked.
/// </para>
/// </summary>
public static class EvidenceAsk
{
    /// <summary>The final submit's refusal (SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT) when an evidence without validation is not uploaded.</summary>
    public const string NotSyncedMessage = "One of the evidences are not synced. Please review.";

    public const string HiddenSql =
        "SELECT LTRIM(RTRIM(SectionCode)) AS SectionCode, LTRIM(RTRIM(RequirementCode)) AS RequirementCode, LTRIM(RTRIM(EvidenceName)) AS EvidenceName " +
        "FROM dbo.Evidences WHERE SectionType = @Level AND AskInApp = 0;";

    /// <summary>
    /// The unit's evidences the final submit waits for (as SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT: no validation, not uploaded),
    /// leaving out the ones not asked in the app.
    /// </summary>
    public const string MissingSql =
        "SELECT COUNT(*) AS Missing FROM dbo.MsmeEvidences X WHERE X.ZedId = @ZedId AND X.SectionType = @Level AND X.ValidationRequired = 0 " +
        "AND X.SyncedDate IS NULL AND NOT EXISTS (SELECT 1 FROM dbo.Evidences E WHERE E.SectionType = X.SectionType AND E.AskInApp = 0 " +
        "AND LTRIM(RTRIM(E.SectionCode)) = LTRIM(RTRIM(X.SectionCode)) AND LTRIM(RTRIM(E.RequirementCode)) = LTRIM(RTRIM(X.RequirementCode)) " +
        "AND LTRIM(RTRIM(E.EvidenceName)) = LTRIM(RTRIM(X.EvidenceName)));";

    public sealed record HiddenRow(string? SectionCode, string? RequirementCode, string? EvidenceName);
    public sealed record MissingRow(int Missing);

    /// <summary>The evidences of a level that are not asked in the app.</summary>
    public sealed class Hidden
    {
        public static readonly Hidden None = new([]);
        private readonly HashSet<string> keys;

        public Hidden(IEnumerable<HiddenRow> rows) =>
            keys = rows.Select(r => Key(r.SectionCode, r.RequirementCode, r.EvidenceName)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        public int Count => keys.Count;

        public bool Contains(string? sectionCode, string? requirementCode, string? evidenceName) =>
            keys.Count > 0 && keys.Contains(Key(sectionCode, requirementCode, evidenceName));

        private static string Key(string? s, string? r, string? e) => $"{(s ?? "").Trim()}\u001f{(r ?? "").Trim()}\u001f{(e ?? "").Trim()}";
    }

    /// <summary>
    /// The level's unticked evidences (main database). A surveillance round or an unknown level has none, and so has a
    /// database without migration 0132 (every evidence is asked then).
    /// </summary>
    public static async Task<Hidden> LoadAsync(ISqlExecutor db, string? level, ILogger? log, CancellationToken ct)
    {
        if (LevelRegistry.Canonical(level?.Trim()) is not { } code) return Hidden.None;
        try
        {
            return new Hidden(await db.QuerySqlAsync<HiddenRow>(HiddenSql, new { Level = code }, ct));
        }
        catch (DbException ex)
        {
            log?.LogWarning(ex, "Evidences not asked in the app not readable (is migration 0132 applied?)");
            return Hidden.None;
        }
    }

    /// <summary>
    /// True when the final submit was refused only for evidences not asked in the app: every other evidence without
    /// validation is uploaded. The procedure checks the evidences last, so its other checks have passed then.
    /// </summary>
    public static async Task<bool> OnlyHiddenMissingAsync(ISqlExecutor db, string? zedId, string? level, string? refusal, ILogger? log, CancellationToken ct)
    {
        if (!string.Equals(refusal?.Trim(), NotSyncedMessage, StringComparison.Ordinal)) return false;
        if (string.IsNullOrWhiteSpace(zedId) || LevelRegistry.Canonical(level?.Trim()) is not { } code) return false;
        if ((await LoadAsync(db, code, log, ct)).Count == 0) return false;
        try
        {
            var row = (await db.QuerySqlAsync<MissingRow>(MissingSql, new { ZedId = zedId.Trim(), Level = code }, ct)).FirstOrDefault();
            return row is { Missing: 0 };
        }
        catch (DbException ex)
        {
            log?.LogWarning(ex, "Evidences of {ZedId} {Level} not checked against the app tick", zedId, code);
            return false;
        }
    }
}
