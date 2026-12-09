using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// 2026-12-09 (the user: "When desktop assessor is exempting any parameter, he has to provide verification url and screenshot for
/// the same"; migration 0156): the proof of a parameter's exemption from the remote / site assessment, kept in columns of the
/// unit's own dbo.MsmeSections row (first round, NcCount 0):
/// <list type="bullet">
/// <item>the verification URL (http / https, at most <see cref="MaxUrlLength"/> characters) and optional remarks;</item>
/// <item>one to <see cref="EvidenceUploads.MaxFiles"/> screenshots (PDF / JPG / PNG, checked like the evidence validation
/// screenshots by <see cref="EvidenceUploads.CheckAsync"/>), stored under <see cref="Folder"/> with generated names, the names
/// joined by '|' in ExemptionScreenshots;</item>
/// <item>who saved it and when; and, once the exemption goes back to No, who withdrew it and when (the proof is kept).</item>
/// </list>
/// Read by the desktop assessment page, the site assessment review pages and the assessment report (<see cref="LoadAsync"/>).
/// </summary>
public static class ExemptionProofs
{
    public const int MaxUrlLength = 500;
    public const int MaxRemarksLength = 1000;

    /// <summary>One section's proof (a class, not a positional record: Dapper maps it by name).</summary>
    public sealed class Row
    {
        public long Id { get; init; }
        public string? SectionCode { get; init; }
        public string? IsAssessmentExcempted { get; init; }
        public string? ExemptionUrl { get; init; }
        public string? ExemptionRemarks { get; init; }
        public string? ExemptionScreenshots { get; init; }
        public string? ExemptedBy { get; init; }
        public DateTime? ExemptedOn { get; init; }
        public string? ExemptionWithdrawnBy { get; init; }
        public DateTime? ExemptionWithdrawnOn { get; init; }

        /// <summary>The exemption stands (Yes) and was not withdrawn since its proof was saved.</summary>
        public bool Withdrawn => !string.Equals(IsAssessmentExcempted?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase) || ExemptionWithdrawnOn is not null;
    }

    /// <summary>The first-round sections of a record that have a proof (saved at least once).</summary>
    public const string Sql =
        "SELECT CAST(Id AS bigint) AS Id, SectionCode, IsAssessmentExcempted, ExemptionUrl, ExemptionRemarks, ExemptionScreenshots, " +
        "ExemptedBy, ExemptedOn, ExemptionWithdrawnBy, ExemptionWithdrawnOn FROM dbo.MsmeSections " +
        "WHERE ZedId = @ZedId AND SectionType = @Level AND ISNULL(NcCount, 0) = 0 AND ExemptedOn IS NOT NULL";

    /// <summary>
    /// The exemption with its proof: the section row's exemption, then (Yes) the proof saved and any earlier withdrawal cleared,
    /// or (No) the proof kept and marked withdrawn. The legacy procedure is called as before (Id and value only: with the ZED ID
    /// it would also reset the case's status), in one transaction with the proof.
    /// </summary>
    public const string SaveSql =
        "SET XACT_ABORT ON;\n" +
        "BEGIN TRANSACTION;\n" +
        "EXEC dbo.SP_ASSESSMENT_DA_UPDATE_PARAMETER @Id = @IdText, @IsAssessmentExcempted = @Value;\n" +
        "IF @Value = 'Yes'\n" +
        "    UPDATE dbo.MsmeSections SET ExemptionUrl = @Url, ExemptionRemarks = @Remarks, ExemptionScreenshots = @Screenshots, " +
        "ExemptedBy = @UserId, ExemptedOn = GETDATE(), ExemptionWithdrawnBy = NULL, ExemptionWithdrawnOn = NULL WHERE Id = @Id;\n" +
        "ELSE\n" +
        "    UPDATE dbo.MsmeSections SET ExemptionWithdrawnBy = @UserId, ExemptionWithdrawnOn = GETDATE() " +
        "WHERE Id = @Id AND ExemptedOn IS NOT NULL AND ExemptionWithdrawnOn IS NULL;\n" +
        "COMMIT TRANSACTION;";

    /// <summary>Folder of a section's exemption screenshots, relative to the storage root (beside the evidence screenshots).</summary>
    public static string Folder(string zedId, string level, string sectionCode, PortalSystem system = PortalSystem.Main) =>
        DaFiles.ExemptionFolder(zedId, level, sectionCode, system);

    /// <summary>The verification URL checked: absolute http(s), at most <see cref="MaxUrlLength"/> characters; else the message.</summary>
    public static (string? Url, string? Error) CheckUrl(string? raw)
    {
        var value = raw?.Trim();
        if (string.IsNullOrEmpty(value)) return (null, "Please enter the verification URL.");
        if (value.Length > MaxUrlLength) return (null, $"The verification URL must be at most {MaxUrlLength} characters.");
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(uri.Host) || value.Any(char.IsWhiteSpace))
            return (null, "Please enter a valid verification URL starting with http:// or https://.");
        return (value, null);
    }

    /// <summary>The stored screenshot names (generated by <see cref="EvidenceUploads.SaveAsync"/>).</summary>
    public static IReadOnlyList<string> Names(string? stored) =>
        string.IsNullOrWhiteSpace(stored) ? [] : stored.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static async Task<IReadOnlyList<Row>> LoadAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        try
        {
            return await db.QuerySqlAsync<Row>(Sql, new { ZedId = AssessmentInput.Ansi(zedId), Level = AssessmentInput.Ansi(level) }, ct);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 207)
        {
            // Before migration 0156 (no proof columns): nothing to show.
            log.LogWarning("Exemption proofs of {ZedId} {Level} not read: migration 0156 is not applied", zedId, level);
            return [];
        }
    }

    /// <summary>The proof as the pages show it: link, remarks, screenshots (addresses served by the desktop assessment's file action).</summary>
    public static Dictionary<string, object?> ToJson(Row r, string zedId, string level, PortalSystem system)
    {
        var folder = EvidenceUploads.IsCode(r.SectionCode) ? Folder(zedId, level, r.SectionCode!, system) : null;
        return new Dictionary<string, object?>
        {
            ["Url"] = r.ExemptionUrl,
            ["Remarks"] = r.ExemptionRemarks,
            ["Screenshots"] = folder is null ? new List<Dictionary<string, object?>>() : Names(r.ExemptionScreenshots)
                .Select((n, i) => new Dictionary<string, object?>
                {
                    ["Name"] = n,
                    ["Url"] = DaFiles.Url(zedId, level, $"{folder}/{n}", system),
                    ["IsPdf"] = n.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase),
                })
                .Where(x => x["Url"] is not null).ToList(),
            ["ExemptedBy"] = r.ExemptedBy,
            ["ExemptedOn"] = r.ExemptedOn,
            ["Withdrawn"] = r.Withdrawn,
            ["WithdrawnBy"] = r.ExemptionWithdrawnBy,
            ["WithdrawnOn"] = r.ExemptionWithdrawnOn,
        };
    }

    /// <summary>Adds "Exemption" (see <see cref="ToJson"/>) to the sections (by parameter code) that have a proof.</summary>
    public static void AttachTo(IEnumerable<Dictionary<string, object?>> sections, IReadOnlyList<Row> rows, string zedId, string level, PortalSystem system)
    {
        if (rows.Count == 0) return;
        var byCode = rows.Where(r => r.SectionCode is not null).GroupBy(r => r.SectionCode!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var s in sections)
            if (byCode.TryGetValue(s.Text("SectionCode").Trim(), out var r)) s["Exemption"] = ToJson(r, zedId, level, system);
    }
}
