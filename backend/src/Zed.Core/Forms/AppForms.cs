using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Core.Forms;

/// <summary>
/// A row of dbo.V4AppFormFields (migration 0017): the Admin's change of a standard field (<paramref name="Custom"/> false;
/// null columns keep the standard value, the type and section never change) or a field the Admin added (all columns set).
/// A column of a row field is stored as <c>rows/column</c>.
/// </summary>
/// <param name="Levels">V4 (migration 0030): the certification levels the field is asked for, comma-separated codes; null = all.</param>
/// <param name="NicSectors">V4 (migration 0030): the NIC 2-digit sectors of the units it is asked of, comma-separated; null = all.</param>
/// <param name="ValidationRequired">V4 (migration 0080, column NeedsVerification): the assessor checks the answer (Valid / Not valid, which raises an NC).</param>
/// <param name="MaxItems">2026-11-16 (migration 0094): the Admin's repeating entries: most entries; a photo column: most photos.
/// 2026-12-09: also an own photo field's most photos, and a standard photo field's when the Admin changed it.</param>
/// <param name="WhenField">2026-12-09 (migration 0151): an own field is asked only when this field is answered <paramref name="WhenEquals"/>.</param>
/// <param name="MaxLength">2026-12-09 (migration 0151): an own text field's most characters.</param>
/// <param name="MinValue">2026-12-09 (migration 0151): an own number field's smallest and largest answer.</param>
/// <param name="Milestones">2026-12-23 (migration 0270): an own field or section is asked at this handholding milestone only ("1" or "3"); null = both.</param>
/// <param name="CaseStudy">2026-12-23 (migration 0270): the case study's use of the answer (<see cref="AppFormCaseStudy"/>); null = none.</param>
/// <param name="CaseStudyBetter">"lower" or "higher": the better way of a before / after figure.</param>
/// <param name="CaseStudyFigure">The standard figure behind a saving (a column of ConsultancyBasicInformation).</param>
public sealed record AppFormFieldRow(string FormKey, string FieldKey, bool Custom, string? Label, string? Help, string? Type, bool? Required,
    bool Enabled, int? SortOrder, string? Section, string? OptionsJson, string? UpdatedBy, DateTime? UpdatedOn,
    string? Levels = null, string? NicSectors = null, bool? ValidationRequired = null, int? MaxItems = null,
    string? WhenField = null, string? WhenEquals = null, int? MaxLength = null, decimal? MinValue = null, decimal? MaxValue = null,
    string? Milestones = null, string? CaseStudy = null, string? CaseStudyBetter = null, string? CaseStudyFigure = null);

/// <summary>2026-12-23 (migration 0270, the user: "Those fields should be the part of final report of case study"): what the
/// handholding case study does with an own number of the consultant's Basic Information.</summary>
public static class AppFormCaseStudy
{
    /// <summary>Rupees a year, asked at milestone 3: on the Savings analysis page and in the total.</summary>
    public const string Saving = "saving";
    /// <summary>Before (milestone 1) and after (milestone 3).</summary>
    public const string Compare = "compare";
    public const string Lower = "lower";
    public const string Higher = "higher";
}

/// <summary>
/// 2026-12-23 (migration 0270): the sections of a form with several of them, which the Admin can rename, move, switch off and add
/// to: rows of dbo.V4AppFormFields with the key <c>section:&lt;key&gt;</c>.
/// </summary>
public static class AppFormSections
{
    public const string Prefix = "section:";
    /// <summary>The type of an added section's row (not an <see cref="AppFieldTypes.Custom"/> type, so it is never read as a field).</summary>
    public const string Type = "section";

    public static bool IsRow(AppFormFieldRow r) => r.FieldKey.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Only a form of several sections has sections the Admin may change (the handholding consultant app's).</summary>
    public static bool Editable(AppFormSpec spec) => spec.Sections.Count > 1;

    /// <summary>A stored milestone ("1" or "3"), or null = every milestone.</summary>
    public static int? Milestone(string? stored) => stored?.Trim() switch { "1" => 1, "3" => 3, _ => null };
}

/// <summary>
/// The unit and level a form is filled for: a field limited to other levels or NIC sectors is not shown to it (V4). The
/// level is the certification's (BronzeSurveillance and SilverMilestone2 count as Bronze and Silver); the sector is the
/// unit's NIC 2-digit code (LEFT(Msme.TwoDigitActivity, 2)), null when not known (then the sector limits do not apply).
/// </summary>
public sealed record AppFormUnit(string Level, string? NicSector)
{
    /// <summary>
    /// 2026-12-19 (migration 0253, the user: "Whatever I am adding in between will not be applicable for the application paid. It
    /// will be applicable to the new ones"): the Admin's rows of every form (dbo.V4AppFormFields) as they were when the case was
    /// paid, the case's copy (MsmeCertifications.PaidAppForms); null = no copy (before payment, or before 0253): the rows now.
    /// Set by <see cref="ForAsync"/>; <see cref="AppForms.GetAsync"/> builds the case's forms from them.
    /// </summary>
    public IReadOnlyList<AppFormFieldRow>? PaidFields { get; init; }

    /// <summary>2026-12-23 (migration 0270): the handholding milestone it is filled at (1 or 3): own fields and sections of the other
    /// one are not asked. Null = no milestone (the other systems).</summary>
    public int? Milestone { get; init; }

    /// <summary>The case's open milestone, by the rule of SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO.</summary>
    public const string MilestoneSql =
        "SELECT TOP (1) ISNULL(NcCount, 1) FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification " +
        "AND SiteAssessorId IS NOT NULL AND SaCertificateNo IS NULL ORDER BY Id DESC;";

    /// <summary><see cref="ForAsync"/> of a handholding case at its open milestone (ZED_CONSULTANT only: elsewhere NcCount is the NC round).</summary>
    public static async Task<AppFormUnit> AtMilestoneAsync(ISqlExecutor db, string zedId, string certificationType, CancellationToken ct)
    {
        var unit = await ForAsync(db, zedId, certificationType, ct);
        try
        {
            var open = (await db.QuerySqlAsync<int?>(MilestoneSql, new
            {
                ZedId = new DbString { Value = zedId.Trim(), IsAnsi = true, Length = 50 },
                Certification = new DbString { Value = certificationType.Trim(), IsAnsi = true, Length = 50 },
            }, ct)).FirstOrDefault();
            return unit with { Milestone = open };
        }
        catch (System.Data.Common.DbException)
        {
            return unit;
        }
    }

    /// <summary>The case's copy of the Admin's rows (<see cref="PaidFields"/>): the newest record of the unit's level.</summary>
    public const string PaidFieldsSql =
        "SELECT TOP 1 PaidAppForms FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC;";

    private static readonly System.Text.Json.JsonSerializerOptions PaidJson = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The rows of a copy (a JSON array of <see cref="AppFormFieldRow"/>); null when it cannot be read.</summary>
    public static IReadOnlyList<AppFormFieldRow>? ParsePaidFields(string? json)
    {
        if (json is null) return null;
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<AppFormFieldRow>>(json, PaidJson)?
                .Where(r => !string.IsNullOrWhiteSpace(r.FormKey) && !string.IsNullOrWhiteSpace(r.FieldKey)).ToList();
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public static string LevelOf(string certificationType)
    {
        var t = certificationType.Trim();
        var cut = t.IndexOf("Surveillance", StringComparison.OrdinalIgnoreCase);
        if (cut < 0) cut = t.IndexOf("Milestone", StringComparison.OrdinalIgnoreCase);
        return cut > 0 ? t[..cut] : t;
    }

    public static string? SectorOf(string? twoDigitActivity)
    {
        var t = twoDigitActivity?.TrimStart() ?? "";
        return t.Length >= 2 && char.IsAsciiDigit(t[0]) && char.IsAsciiDigit(t[1]) ? t[..2] : null;
    }

    public const string SectorSql = "SELECT TOP 1 TwoDigitActivity FROM dbo.Msme WHERE ZedId = @ZedId;";

    /// <summary>
    /// The unit of a request, its sector read from the database (null when it cannot be read), with the case's copy of the
    /// Admin's rows (<see cref="PaidFields"/>; none when it cannot be read). A rejected copy of a record (ZEDMSME000123_R_45) has its
    /// own copy of the rows; its sector is the unit's.
    /// </summary>
    public static async Task<AppFormUnit> ForAsync(ISqlExecutor db, string zedId, string certificationType, CancellationToken ct)
    {
        string? sector = null;
        try
        {
            sector = SectorOf((await db.QuerySqlAsync<string?>(SectorSql, new { ZedId = zedId.Split('_')[0] }, ct)).FirstOrDefault());
        }
        catch (SqlException)
        {
            // This system's database has no Msme sector (consultancy): the level limits still apply.
        }
        IReadOnlyList<AppFormFieldRow>? paid = null;
        try
        {
            paid = ParsePaidFields((await db.QuerySqlAsync<string?>(PaidFieldsSql, new
            {
                ZedId = new DbString { Value = zedId.Trim(), IsAnsi = true, Length = 50 },
                Certification = new DbString { Value = certificationType.Trim(), IsAnsi = true, Length = 50 },
            }, ct)).FirstOrDefault());
        }
        catch (System.Data.Common.DbException)
        {
            // Before migration 0253: the Admin's rows now.
        }
        return new AppFormUnit(LevelOf(certificationType), sector) { PaidFields = paid };
    }

    public static IReadOnlyList<string> Split(string? csv) =>
        (csv ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    public static string? Join(IEnumerable<string>? values) =>
        values?.Select(v => v.Trim()).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList()
            is { Count: > 0 } list ? string.Join(",", list) : null;
}

/// <summary>An answer to an Admin's field (dbo.V4AppFormValues); several answers are a JSON array of strings.</summary>
public sealed record AppFormValueRow(string FormKey, string ZedId, string CertificationType, string FieldKey, string? Value,
    string? SubmittedBy, DateTime? UpdatedOn);

public interface IAppFormStore
{
    /// <summary>The Admin's rows of a form; none (the standard form) when the table cannot be read.</summary>
    Task<IReadOnlyList<AppFormFieldRow>> FieldsAsync(string formKey, CancellationToken ct = default);

    Task SaveFieldAsync(AppFormFieldRow row, string userId, CancellationToken ct = default);

    /// <summary>New positions of fields; a standard field without a row gets one that only holds its position.</summary>
    Task SaveOrderAsync(string formKey, IReadOnlyList<(string FieldKey, int SortOrder)> order, string userId, CancellationToken ct = default);

    /// <summary>A standard field back to the catalogue (its row is removed; rows of the Admin's own fields are never removed).</summary>
    Task ResetAsync(string formKey, string fieldKey, CancellationToken ct = default);

    /// <summary>2026-11-16: a column of the Admin's repeating entries taken out (its answers stay in the entries already sent).</summary>
    Task DeleteCustomAsync(string formKey, string fieldKey, CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): this store writing through <paramref name="db"/> (the executor of a transaction,
    /// <see cref="ISqlExecutor.InTransactionAsync{T}"/>), so a field and its condition, limits and columns are saved together.
    /// </summary>
    IAppFormStore On(ISqlExecutor db) => this;

    /// <summary>Answers of one submit; a null value removes the stored answer.</summary>
    Task SaveValuesAsync(string formKey, string zedId, string certification, IReadOnlyDictionary<string, string?> values, string submittedBy,
        CancellationToken ct = default);

    Task<IReadOnlyList<AppFormValueRow>> ValuesAsync(string zedId, string certification, CancellationToken ct = default);

    /// <summary>2026-12-23 (migration 0271, ZED_CONSULTANT): the answers of one submit at a handholding milestone; the other milestone's stay.</summary>
    Task SaveMilestoneValuesAsync(string formKey, string zedId, string certification, int milestone, IReadOnlyDictionary<string, string?> values,
        string submittedBy, CancellationToken ct = default) => SaveValuesAsync(formKey, zedId, certification, values, submittedBy, ct);

    /// <summary>The answers of a handholding case with their milestone (0 = before migration 0271).</summary>
    async Task<IReadOnlyList<AppFormMilestoneValue>> MilestoneValuesAsync(string zedId, string certification, CancellationToken ct = default) =>
        (await ValuesAsync(zedId, certification, ct)).Select(v => new AppFormMilestoneValue(v.FormKey, v.FieldKey, v.Value, 0)).ToList();

    /// <summary>Whether any case has an answer to one of these fields (an added section with answers is kept).</summary>
    Task<bool> HasAnswersAsync(string formKey, IReadOnlyList<string> fieldKeys, CancellationToken ct = default) => Task.FromResult(false);
}

/// <summary>2026-12-23: an answer of a handholding case and the milestone it was given at.</summary>
public sealed record AppFormMilestoneValue(string FormKey, string FieldKey, string? Value, int Milestone);

public sealed class SqlAppFormStore(ISqlExecutor db, ILogger<SqlAppFormStore> log) : IAppFormStore
{
    public const string FieldsSql =
        "SELECT FormKey, FieldKey, Custom, Label, Help, Type, Required, Enabled, SortOrder, Section, OptionsJson, UpdatedBy, UpdatedOn, Levels, NicSectors, " +
        "NeedsVerification AS ValidationRequired, MaxItems, WhenField, WhenEquals, MaxLength, MinValue, MaxValue, Milestones, CaseStudy, CaseStudyBetter, CaseStudyFigure " +
        "FROM dbo.V4AppFormFields WHERE FormKey = @FormKey;";

    /// <summary>The columns of migration 0270 as NULL (the statements before it).</summary>
    private const string No0270 =
        ", CAST(NULL AS varchar(10)) AS Milestones, CAST(NULL AS varchar(20)) AS CaseStudy, CAST(NULL AS varchar(10)) AS CaseStudyBetter, CAST(NULL AS varchar(50)) AS CaseStudyFigure ";

    /// <summary>Before migration 0270 (no milestones or case study yet): the missing columns as NULL.</summary>
    public const string FieldsSql0151 =
        "SELECT FormKey, FieldKey, Custom, Label, Help, Type, Required, Enabled, SortOrder, Section, OptionsJson, UpdatedBy, UpdatedOn, Levels, NicSectors, " +
        "NeedsVerification AS ValidationRequired, MaxItems, WhenField, WhenEquals, MaxLength, MinValue, MaxValue" + No0270 +
        "FROM dbo.V4AppFormFields WHERE FormKey = @FormKey;";

    /// <summary>Before migration 0151 (no conditions or limits of own fields yet): the missing columns as NULL.</summary>
    public const string FieldsSql0094 =
        "SELECT FormKey, FieldKey, Custom, Label, Help, Type, Required, Enabled, SortOrder, Section, OptionsJson, UpdatedBy, UpdatedOn, Levels, NicSectors, " +
        "NeedsVerification AS ValidationRequired, MaxItems, " +
        "CAST(NULL AS varchar(100)) AS WhenField, CAST(NULL AS nvarchar(100)) AS WhenEquals, CAST(NULL AS int) AS MaxLength, CAST(NULL AS decimal(19,6)) AS MinValue, CAST(NULL AS decimal(19,6)) AS MaxValue" + No0270 +
        "FROM dbo.V4AppFormFields WHERE FormKey = @FormKey;";

    /// <summary>Before migration 0094 (no MaxItems yet): the missing column as NULL.</summary>
    public const string FieldsSql0080 =
        "SELECT FormKey, FieldKey, Custom, Label, Help, Type, Required, Enabled, SortOrder, Section, OptionsJson, UpdatedBy, UpdatedOn, Levels, NicSectors, " +
        "NeedsVerification AS ValidationRequired, CAST(NULL AS int) AS MaxItems, " +
        "CAST(NULL AS varchar(100)) AS WhenField, CAST(NULL AS nvarchar(100)) AS WhenEquals, CAST(NULL AS int) AS MaxLength, CAST(NULL AS decimal(19,6)) AS MinValue, CAST(NULL AS decimal(19,6)) AS MaxValue" + No0270 +
        "FROM dbo.V4AppFormFields WHERE FormKey = @FormKey;";

    /// <summary>
    /// Before migration 0080 (no ValidationRequired yet). Every column of <see cref="AppFormFieldRow"/>'s constructor is
    /// selected (Dapper matches the constructor by its full signature), the missing ones as NULL.
    /// </summary>
    public const string FieldsSql0030 =
        "SELECT FormKey, FieldKey, Custom, Label, Help, Type, Required, Enabled, SortOrder, Section, OptionsJson, UpdatedBy, UpdatedOn, Levels, NicSectors, " +
        "CAST(NULL AS bit) AS ValidationRequired, CAST(NULL AS int) AS MaxItems, " +
        "CAST(NULL AS varchar(100)) AS WhenField, CAST(NULL AS nvarchar(100)) AS WhenEquals, CAST(NULL AS int) AS MaxLength, CAST(NULL AS decimal(19,6)) AS MinValue, CAST(NULL AS decimal(19,6)) AS MaxValue" + No0270 +
        "FROM dbo.V4AppFormFields WHERE FormKey = @FormKey;";

    /// <summary>Before migration 0030 (no Levels / NicSectors yet); the missing columns as NULL, as above.</summary>
    public const string FieldsSql0017 =
        "SELECT FormKey, FieldKey, Custom, Label, Help, Type, Required, Enabled, SortOrder, Section, OptionsJson, UpdatedBy, UpdatedOn, " +
        "CAST(NULL AS varchar(400)) AS Levels, CAST(NULL AS varchar(400)) AS NicSectors, CAST(NULL AS bit) AS ValidationRequired, CAST(NULL AS int) AS MaxItems, " +
        "CAST(NULL AS varchar(100)) AS WhenField, CAST(NULL AS nvarchar(100)) AS WhenEquals, CAST(NULL AS int) AS MaxLength, CAST(NULL AS decimal(19,6)) AS MinValue, CAST(NULL AS decimal(19,6)) AS MaxValue" + No0270 +
        "FROM dbo.V4AppFormFields WHERE FormKey = @FormKey;";

    public const string ValuesSql =
        "SELECT FormKey, ZedId, CertificationType, FieldKey, Value, SubmittedBy, UpdatedOn FROM dbo.V4AppFormValues " +
        "WHERE ZedId = @ZedId AND CertificationType = @CertificationType;";

    private static DbString Ansi(string? value, int length) => new() { Value = value, IsAnsi = true, Length = length };

    public IAppFormStore On(ISqlExecutor transaction) => new SqlAppFormStore(transaction, log);

    private static string User(string userId) => userId.Length <= 50 ? userId : userId[..50];

    public async Task<IReadOnlyList<AppFormFieldRow>> FieldsAsync(string formKey, CancellationToken ct = default)
    {
        try
        {
            // The newest statement first; an invalid column (207) means a migration not applied yet: the one before it.
            foreach (var sql in (string[])[FieldsSql, FieldsSql0151, FieldsSql0094, FieldsSql0080, FieldsSql0030])
            {
                try
                {
                    return await db.QuerySqlAsync<AppFormFieldRow>(sql, new { FormKey = Ansi(formKey, 50) }, ct);
                }
                catch (SqlException ex) when (ex.Number == 207)
                {
                }
            }
            return await db.QuerySqlAsync<AppFormFieldRow>(FieldsSql0017, new { FormKey = Ansi(formKey, 50) }, ct);
        }
        catch (SqlException ex)
        {
            log.LogWarning(ex, "Could not read dbo.V4AppFormFields (is migration 0017 applied?); the standard form {Form} is used.", formKey);
            return [];
        }
    }

    public const string MaxItemsSql = "UPDATE dbo.V4AppFormFields SET MaxItems = @MaxItems WHERE FormKey = @FormKey AND FieldKey = @FieldKey;";

    /// <summary>2026-12-09 (migration 0151): an own field's condition and limits.</summary>
    public const string ConditionSql =
        "UPDATE dbo.V4AppFormFields SET WhenField = @WhenField, WhenEquals = @WhenEquals, MaxLength = @MaxLength, MinValue = @MinValue, MaxValue = @MaxValue " +
        "WHERE FormKey = @FormKey AND FieldKey = @FieldKey;";

    /// <summary>2026-12-23 (migration 0270): an own field's or section's milestone and its use in the case study.</summary>
    public const string MilestoneSql =
        "UPDATE dbo.V4AppFormFields SET Milestones = @Milestones, CaseStudy = @CaseStudy, CaseStudyBetter = @CaseStudyBetter, CaseStudyFigure = @CaseStudyFigure " +
        "WHERE FormKey = @FormKey AND FieldKey = @FieldKey;";

    public async Task SaveFieldAsync(AppFormFieldRow row, string userId, CancellationToken ct = default)
    {
        await MergeFieldAsync(row, userId, ct);
        try
        {
            await db.ExecuteSqlAsync(ConditionSql, new
            {
                WhenField = Ansi(row.WhenField, 100), WhenEquals = row.WhenEquals, row.MaxLength, row.MinValue, row.MaxValue,
                FormKey = Ansi(row.FormKey, 50), FieldKey = Ansi(row.FieldKey, 100),
            }, ct);
        }
        catch (SqlException ex) when (ex.Number == 207)
        {
            if (row.WhenField is not null || row.MaxLength is not null || row.MinValue is not null || row.MaxValue is not null)
                log.LogWarning("V4AppFormFields.WhenField missing (is migration 0151 applied?); {Key} keeps no condition or limits", row.FieldKey);
        }
        try
        {
            await db.ExecuteSqlAsync(MilestoneSql, new
            {
                Milestones = Ansi(row.Milestones, 10), CaseStudy = Ansi(row.CaseStudy, 20), CaseStudyBetter = Ansi(row.CaseStudyBetter, 10),
                CaseStudyFigure = Ansi(row.CaseStudyFigure, 50), FormKey = Ansi(row.FormKey, 50), FieldKey = Ansi(row.FieldKey, 100),
            }, ct);
        }
        catch (SqlException ex) when (ex.Number == 207 && row.Milestones is null && row.CaseStudy is null)
        {
            // Migration 0270 not applied yet, and nothing of it to keep. With a milestone the save is refused: a field of milestone 3
            // must not be asked at milestone 1 too.
        }
        try
        {
            await db.ExecuteSqlAsync(MaxItemsSql, new { row.MaxItems, FormKey = Ansi(row.FormKey, 50), FieldKey = Ansi(row.FieldKey, 100) }, ct);
        }
        catch (SqlException ex) when (ex.Number == 207)
        {
            if (row.MaxItems is not null) log.LogWarning("V4AppFormFields.MaxItems missing (is migration 0094 applied?); {Key} keeps the default limit", row.FieldKey);
        }
    }

    public Task DeleteCustomAsync(string formKey, string fieldKey, CancellationToken ct = default) => db.ExecuteSqlAsync(
        "DELETE FROM dbo.V4AppFormFields WHERE FormKey = @FormKey AND FieldKey = @FieldKey AND Custom = 1;",
        new { FormKey = Ansi(formKey, 50), FieldKey = Ansi(fieldKey, 100) }, ct);

    private Task MergeFieldAsync(AppFormFieldRow row, string userId, CancellationToken ct) => db.ExecuteSqlAsync(
        "MERGE dbo.V4AppFormFields AS t USING (SELECT @FormKey AS FormKey, @FieldKey AS FieldKey) AS s " +
        "ON t.FormKey = s.FormKey AND t.FieldKey = s.FieldKey " +
        "WHEN MATCHED THEN UPDATE SET Custom = @Custom, Label = @Label, Help = @Help, Type = @Type, Required = @Required, Enabled = @Enabled, " +
        "SortOrder = @SortOrder, Section = @Section, OptionsJson = @OptionsJson, Levels = @Levels, NicSectors = @NicSectors, " +
        "NeedsVerification = @ValidationRequired, UpdatedBy = @UpdatedBy, UpdatedOn = SYSUTCDATETIME() " +
        "WHEN NOT MATCHED THEN INSERT (FormKey, FieldKey, Custom, Label, Help, Type, Required, Enabled, SortOrder, Section, OptionsJson, Levels, NicSectors, " +
        "NeedsVerification, UpdatedBy) " +
        "VALUES (@FormKey, @FieldKey, @Custom, @Label, @Help, @Type, @Required, @Enabled, @SortOrder, @Section, @OptionsJson, @Levels, @NicSectors, " +
        "@ValidationRequired, @UpdatedBy);",
        new
        {
            FormKey = Ansi(row.FormKey, 50), FieldKey = Ansi(row.FieldKey, 100), row.Custom, row.Label, row.Help, Type = Ansi(row.Type, 20),
            row.Required, row.Enabled, row.SortOrder, Section = Ansi(row.Section, 50), row.OptionsJson,
            Levels = Ansi(row.Levels, 300), NicSectors = Ansi(row.NicSectors, 2000), row.ValidationRequired, UpdatedBy = Ansi(User(userId), 50),
        }, ct);

    public async Task SaveOrderAsync(string formKey, IReadOnlyList<(string FieldKey, int SortOrder)> order, string userId, CancellationToken ct = default)
    {
        if (order.Count == 0) return;
        // One statement per field (Dapper runs it for each element).
        await db.ExecuteSqlAsync(
            "MERGE dbo.V4AppFormFields AS t USING (SELECT @FormKey AS FormKey, @FieldKey AS FieldKey) AS s " +
            "ON t.FormKey = s.FormKey AND t.FieldKey = s.FieldKey " +
            "WHEN MATCHED THEN UPDATE SET SortOrder = @SortOrder, UpdatedBy = @UpdatedBy, UpdatedOn = SYSUTCDATETIME() " +
            "WHEN NOT MATCHED THEN INSERT (FormKey, FieldKey, Custom, Enabled, SortOrder, UpdatedBy) VALUES (@FormKey, @FieldKey, 0, 1, @SortOrder, @UpdatedBy);",
            order.Select(o => new { FormKey = Ansi(formKey, 50), FieldKey = Ansi(o.FieldKey, 100), o.SortOrder, UpdatedBy = Ansi(User(userId), 50) }).ToList(), ct);
    }

    public Task ResetAsync(string formKey, string fieldKey, CancellationToken ct = default) => db.ExecuteSqlAsync(
        "DELETE FROM dbo.V4AppFormFields WHERE FormKey = @FormKey AND FieldKey = @FieldKey AND Custom = 0;",
        new { FormKey = Ansi(formKey, 50), FieldKey = Ansi(fieldKey, 100) }, ct);

    public async Task SaveValuesAsync(string formKey, string zedId, string certification, IReadOnlyDictionary<string, string?> values, string submittedBy,
        CancellationToken ct = default)
    {
        var rows = values.Select(v => new
        {
            FormKey = Ansi(formKey, 50), ZedId = Ansi(zedId, 50), CertificationType = Ansi(certification, 50), FieldKey = Ansi(v.Key, 100),
            v.Value, SubmittedBy = Ansi(User(submittedBy), 50),
        }).ToList();
        var saved = rows.Where(r => r.Value is not null).ToList();
        var cleared = rows.Where(r => r.Value is null).ToList();
        if (saved.Count > 0)
            await db.ExecuteSqlAsync(
                "MERGE dbo.V4AppFormValues AS t USING (SELECT @FormKey AS FormKey, @ZedId AS ZedId, @CertificationType AS CertificationType, @FieldKey AS FieldKey) AS s " +
                "ON t.FormKey = s.FormKey AND t.ZedId = s.ZedId AND t.CertificationType = s.CertificationType AND t.FieldKey = s.FieldKey " +
                "WHEN MATCHED THEN UPDATE SET Value = @Value, SubmittedBy = @SubmittedBy, UpdatedOn = SYSUTCDATETIME() " +
                "WHEN NOT MATCHED THEN INSERT (FormKey, ZedId, CertificationType, FieldKey, Value, SubmittedBy) " +
                "VALUES (@FormKey, @ZedId, @CertificationType, @FieldKey, @Value, @SubmittedBy);", saved, ct);
        if (cleared.Count > 0)
            await db.ExecuteSqlAsync(
                "DELETE FROM dbo.V4AppFormValues WHERE FormKey = @FormKey AND ZedId = @ZedId AND CertificationType = @CertificationType AND FieldKey = @FieldKey;",
                cleared, ct);
    }

    public async Task SaveMilestoneValuesAsync(string formKey, string zedId, string certification, int milestone,
        IReadOnlyDictionary<string, string?> values, string submittedBy, CancellationToken ct = default)
    {
        const string Where = "FormKey = @FormKey AND ZedId = @ZedId AND CertificationType = @CertificationType AND FieldKey = @FieldKey AND Milestone = @Milestone";
        var rows = values.Select(v => new
        {
            FormKey = Ansi(formKey, 50), ZedId = Ansi(zedId, 50), CertificationType = Ansi(certification, 50), FieldKey = Ansi(v.Key, 100),
            Milestone = milestone, v.Value, SubmittedBy = Ansi(User(submittedBy), 50),
        }).ToList();
        if (rows.Count == 0) return;
        try
        {
            await db.ExecuteSqlAsync(
                $"DELETE FROM dbo.V4AppFormValues WHERE {Where} AND @Value IS NULL; " +
                $"UPDATE dbo.V4AppFormValues SET Value = @Value, SubmittedBy = @SubmittedBy, UpdatedOn = SYSUTCDATETIME() WHERE {Where} AND @Value IS NOT NULL; " +
                "IF @@ROWCOUNT = 0 AND @Value IS NOT NULL INSERT dbo.V4AppFormValues (FormKey, ZedId, CertificationType, FieldKey, Milestone, Value, SubmittedBy) " +
                "VALUES (@FormKey, @ZedId, @CertificationType, @FieldKey, @Milestone, @Value, @SubmittedBy);", rows, ct);
        }
        catch (SqlException ex) when (ex.Number == 207)
        {
            log.LogWarning("V4AppFormValues.Milestone missing (is migration 0271 applied?); the answers of {ZedId} are kept without their milestone", zedId);
            await SaveValuesAsync(formKey, zedId, certification, values, submittedBy, ct);
        }
    }

    public const string MilestoneValuesSql =
        "SELECT FormKey, FieldKey, Value, Milestone FROM dbo.V4AppFormValues WHERE ZedId = @ZedId AND CertificationType = @CertificationType;";

    public async Task<IReadOnlyList<AppFormMilestoneValue>> MilestoneValuesAsync(string zedId, string certification, CancellationToken ct = default)
    {
        try
        {
            return await db.QuerySqlAsync<AppFormMilestoneValue>(MilestoneValuesSql, new { ZedId = Ansi(zedId, 50), CertificationType = Ansi(certification, 50) }, ct);
        }
        catch (SqlException ex)
        {
            if (ex.Number != 207) log.LogWarning(ex, "Could not read dbo.V4AppFormValues of {ZedId}", zedId);
            return ex.Number != 207 ? [] : (await ValuesAsync(zedId, certification, ct)).Select(v => new AppFormMilestoneValue(v.FormKey, v.FieldKey, v.Value, 0)).ToList();
        }
    }

    public async Task<bool> HasAnswersAsync(string formKey, IReadOnlyList<string> fieldKeys, CancellationToken ct = default) =>
        fieldKeys.Count > 0 && (await db.QuerySqlAsync<int>(
            "SELECT TOP (1) 1 FROM dbo.V4AppFormValues WHERE FormKey = @FormKey AND FieldKey IN @Keys;", new { FormKey = Ansi(formKey, 50), Keys = fieldKeys }, ct)).Any();

    public async Task<IReadOnlyList<AppFormValueRow>> ValuesAsync(string zedId, string certification, CancellationToken ct = default)
    {
        try
        {
            return await db.QuerySqlAsync<AppFormValueRow>(ValuesSql, new { ZedId = Ansi(zedId, 50), CertificationType = Ansi(certification, 50) }, ct);
        }
        catch (SqlException ex)
        {
            log.LogWarning(ex, "Could not read dbo.V4AppFormValues (is migration 0017 applied?)");
            return [];
        }
    }
}

/// <summary>A field as the app shows it (with the Admin's changes), plus what the Admin page needs.</summary>
public sealed record AppField
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public string? Help { get; init; }
    public string? Heading { get; init; }
    public required string Type { get; init; }
    public bool Required { get; init; }
    public bool Enabled { get; init; } = true;
    /// <summary>Enabled, and the field it depends on (<see cref="When"/>) is shown: sent to the apps and checked.</summary>
    public bool Active { get; init; } = true;
    public bool Custom { get; init; }
    public required string Section { get; init; }
    public int Order { get; init; }
    public IReadOnlyList<string>? Options { get; init; }
    public string? OptionsSource { get; init; }
    public string? Separator { get; init; }
    public int? MaxItems { get; init; }
    public int? MaxLength { get; init; }
    public decimal? Min { get; init; }
    public decimal? Max { get; init; }
    public AppFieldCondition? When { get; init; }
    public IReadOnlyList<AppField>? Columns { get; init; }
    /// <summary>The catalogue field (null for the Admin's own fields).</summary>
    public AppFormFieldSpec? Standard { get; init; }
    /// <summary>The Admin saved something for this field.</summary>
    public bool Customised { get; init; }
    public string? UpdatedBy { get; init; }
    public DateTime? UpdatedOn { get; init; }
    /// <summary>V4: the levels it is asked for (empty = all) and the NIC sectors of the units it is asked of (empty = all).</summary>
    public IReadOnlyList<string> Levels { get; init; } = [];
    public IReadOnlyList<string> NicSectors { get; init; } = [];
    /// <summary>V4 (migration 0080): the assessor checks the answer (the Admin's own fields of a form the unit fills in).</summary>
    public bool ValidationRequired { get; init; }

    /// <summary>2026-12-23 (migration 0270): asked at this handholding milestone only (its own, or its section's); null = both.</summary>
    public int? Milestone { get; init; }
    /// <summary>What the case study does with the answer (<see cref="AppFormCaseStudy"/>), the better way, and the figure behind a saving.</summary>
    public string? CaseStudy { get; init; }
    public string? CaseStudyBetter { get; init; }
    public string? CaseStudyFigure { get; init; }

    /// <summary>Asked of this unit at this level (no unit: the form as a whole, every field applies).</summary>
    public bool AppliesTo(AppFormUnit? unit) =>
        unit is null
        || ((Milestone is null || unit.Milestone is null || Milestone == unit.Milestone)
            && (Levels.Count == 0 || Levels.Contains(unit.Level, StringComparer.OrdinalIgnoreCase))
            && (NicSectors.Count == 0 || unit.NicSector is null || NicSectors.Contains(unit.NicSector, StringComparer.Ordinal)));
}

/// <summary>2026-12-23 (migration 0270): a section with the Admin's changes, or one the Admin added (<paramref name="Custom"/>).</summary>
/// <param name="Active">Enabled and asked at the unit's milestone: sent to the app.</param>
/// <param name="Milestone">Asked at this handholding milestone only; null = both. A standard section is always asked at both.</param>
/// <param name="StandardLabel">The catalogue's name (null for an added section).</param>
public sealed record AppSection(string Key, string Label, string? Help, bool Enabled, bool Active, bool Custom, int Order, int? Milestone,
    string? StandardLabel, bool Customised);

/// <summary>A form as it stands on one system: the catalogue merged with the Admin's rows.</summary>
public sealed class EffectiveAppForm
{
    private EffectiveAppForm(AppFormSpec spec, PortalSystem system, IReadOnlyList<AppSection> sections, IReadOnlyList<AppField> fields, DateTime? updatedOn)
    {
        Sections = sections;
        Spec = spec;
        System = system;
        Fields = fields;
        UpdatedOn = updatedOn;
        Version = ComputeVersion(AppJsonBody());
    }

    public AppFormSpec Spec { get; }
    public PortalSystem System { get; }
    /// <summary>The sections in display order, those switched off included.</summary>
    public IReadOnlyList<AppSection> Sections { get; }
    /// <summary>Top-level fields in display order, disabled ones included.</summary>
    public IReadOnlyList<AppField> Fields { get; }
    public DateTime? UpdatedOn { get; }
    /// <summary>2026-12-29 (migration 0303): customers, capacity and utilisation are asked of each product (<see cref="AppFormProducts"/>).</summary>
    public bool ProductWise { get; private init; }
    /// <summary>Changes whenever anything the apps see changes (hash of the definition).</summary>
    public string Version { get; }

    public IEnumerable<AppField> CustomFields => Fields.Where(f => f.Custom);

    /// <summary>A top-level field, or a column as <c>rows/column</c>.</summary>
    public AppField? Find(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var parts = key.Split(AppFormCatalogue.ColumnSeparator, 2);
        var field = Fields.FirstOrDefault(f => string.Equals(f.Key, parts[0], StringComparison.OrdinalIgnoreCase));
        return parts.Length == 1 ? field : field?.Columns?.FirstOrDefault(c => string.Equals(c.Key, parts[1], StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The stored key of a field or column in its catalogue spelling (<c>rows/column</c> for a column), or null.</summary>
    public string? KeyOf(string? key)
    {
        if (Find(key) is not { } field) return null;
        var parts = key!.Split(AppFormCatalogue.ColumnSeparator, 2);
        return parts.Length == 1 ? field.Key : Find(parts[0])!.Key + AppFormCatalogue.ColumnSeparator + field.Key;
    }

    /// <summary>Shown and required (a missing field that is not shown, or optional, must be accepted).</summary>
    public bool IsRequired(string key) => Find(key) is { Active: true, Required: true };

    /// <summary>No shown field under this key prefix is required (a whole group of the request may then be left out).</summary>
    public bool NothingRequiredUnder(string prefix) =>
        !Fields.Any(f => f.Active && f.Required && f.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 2026-12-23: this form with a field required only where <paramref name="shown"/>, the form the app had on screen, requires it too: an app
    /// that loads the form without a unit shows the Admin's form of today, and the case is checked by the form of its payment.
    /// </summary>
    public EffectiveAppForm RequiredAsShownBy(EffectiveAppForm shown) => new(Spec, System, Sections, Fields.Select(f => f with
    {
        Required = f.Required && shown.IsRequired(f.Key),
        Columns = f.Columns?.Select(c => c with { Required = c.Required && shown.IsRequired(f.Key + AppFormCatalogue.ColumnSeparator + c.Key) }).ToList(),
    }).ToList(), UpdatedOn) { ProductWise = ProductWise };

    private static List<AppSection> SectionsOf(AppFormSpec spec, Dictionary<string, AppFormFieldRow> saved, AppFormUnit? unit)
    {
        var editable = AppFormSections.Editable(spec);
        bool At(int? milestone) => milestone is null || unit?.Milestone is null || milestone == unit.Milestone;
        var list = spec.Sections.Select((s, i) =>
        {
            var r = editable ? saved.GetValueOrDefault(AppFormSections.Prefix + s.Key) : null;
            var enabled = r?.Enabled ?? true;
            return new AppSection(s.Key, r?.Label is { Length: > 0 } label ? label : s.Label, r?.Help is { Length: > 0 } help ? help : null, enabled, enabled,
                false, r?.SortOrder ?? (i + 1) * 10, null, s.Label, r is not null);
        }).ToList();
        if (!editable) return list;
        foreach (var r in saved.Values.Where(r => r.Custom && r.Type == AppFormSections.Type && AppFormSections.IsRow(r)))
        {
            var key = r.FieldKey[AppFormSections.Prefix.Length..];
            if (key.Length == 0 || list.Any(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase))) continue;
            var milestone = AppFormSections.Milestone(r.Milestones);
            list.Add(new AppSection(key, r.Label is { Length: > 0 } label ? label : key, r.Help is { Length: > 0 } help ? help : null, r.Enabled,
                r.Enabled && At(milestone), true, r.SortOrder ?? 1000, milestone, null, true));
        }
        return list.OrderBy(s => s.Order).ThenBy(s => s.Custom).ThenBy(s => s.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// 2026-12-23: the Admin's rows for an app that asks for the form without a unit (the builds before the sections could be added): without
    /// the added sections and their fields, and without what is asked at one milestone only. Such a build cannot complete a section it
    /// does not know, and would ask milestone 3's fields at milestone 1.
    /// </summary>
    public static IEnumerable<AppFormFieldRow> WithoutUnit(AppFormSpec spec, IEnumerable<AppFormFieldRow> rows)
    {
        // 2026-12-29: only an app that names the case can ask the details of each product; the builds before it do not know them.
        rows = rows.Where(r => !AppFormProducts.IsMarker(r));
        if (!AppFormSections.Editable(spec)) return rows;
        return rows.Where(r => !r.Custom
            || (!AppFormSections.IsRow(r) && AppFormSections.Milestone(r.Milestones) is null
                && spec.Sections.Any(s => string.Equals(s.Key, r.Section, StringComparison.OrdinalIgnoreCase))));
    }

    /// <param name="unit">The unit and level it is filled for: fields limited to other levels or sectors are not shown (V4).</param>
    public static EffectiveAppForm Build(AppFormSpec spec, PortalSystem system, IEnumerable<AppFormFieldRow> rows, AppFormUnit? unit = null)
    {
        var saved = new Dictionary<string, AppFormFieldRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows.Where(r => string.Equals(r.FormKey, spec.Key, StringComparison.OrdinalIgnoreCase))) saved[r.FieldKey] = r;
        var productWise = AppFormProducts.On(spec, saved.Values);
        var standard = AppFormCatalogue.FieldsOn(spec, system, productWise).ToList();
        var standardKeys = standard.Select(s => s.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var all = SectionsOf(spec, saved, unit);
        var sections = all.Select(s => s.Key).ToList();

        var fields = new List<AppField>();
        foreach (var s in standard)
        {
            var field = FromStandard(s, saved.GetValueOrDefault(s.Key));
            if (s.Columns is { } columns)
                field = field with
                {
                    Columns = columns.Select(c => FromStandard(c, saved.GetValueOrDefault(s.Key + AppFormCatalogue.ColumnSeparator + c.Key)))
                        .OrderBy(c => c.Order).ThenBy(c => c.Key, StringComparer.Ordinal).ToList(),
                };
            fields.Add(field);
        }
        foreach (var r in saved.Values.Where(r => r.Custom && !standardKeys.Contains(r.FieldKey) && !r.FieldKey.Contains(AppFormCatalogue.ColumnSeparator)
                                                  && AppFieldTypes.Custom.Contains(r.Type ?? "")))
        {
            // A section that no longer exists puts the field in the first one.
            var field = FromCustom(r, sections.FirstOrDefault(x => string.Equals(x, r.Section, StringComparison.OrdinalIgnoreCase)) ?? spec.Sections[0].Key);
            // 2026-12-23: a field of a section asked at one milestone is asked there too.
            if (all.First(x => x.Key == field.Section).Milestone is { } only) field = field with { Milestone = only };
            // 2026-11-16: the Admin's repeating entries and their columns ({field}/{column}).
            if (field.Type == AppFieldTypes.Rows)
            {
                var prefix = r.FieldKey + AppFormCatalogue.ColumnSeparator;
                field = field with
                {
                    Columns = saved.Values
                        .Where(c => c.Custom && c.FieldKey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && AppFieldTypes.CustomColumn.Contains(c.Type ?? ""))
                        .Select(c => FromCustom(c with { FieldKey = c.FieldKey[prefix.Length..] }, field.Section))
                        .OrderBy(c => c.Order).ThenBy(c => c.Key, StringComparer.Ordinal).ToList(),
                };
            }
            fields.Add(field);
        }

        fields = fields.OrderBy(f => sections.IndexOf(f.Section)).ThenBy(f => f.Order).ThenBy(f => f.Custom).ThenBy(f => f.Key, StringComparer.Ordinal).ToList();

        // A field shown only for another field's answer is not shown when that field is not shown.
        var byKey = fields.ToDictionary(f => f.Key, StringComparer.OrdinalIgnoreCase);
        var off = all.Where(s => !s.Active).Select(s => s.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Shown(AppField f, int depth) => f.Enabled && !off.Contains(f.Section) && f.AppliesTo(unit) && (f.When is null || depth > 5 || Controls(f.When.Field, depth + 1));
        bool Controls(string key, int depth)
        {
            var parts = key.Split(AppFormCatalogue.ColumnSeparator, 2);
            if (!byKey.TryGetValue(parts[0], out var parent) || !Shown(parent, depth)) return false;
            return parts.Length == 1 || parent.Columns?.FirstOrDefault(c => string.Equals(c.Key, parts[1], StringComparison.OrdinalIgnoreCase)) is { Enabled: true };
        }
        fields = fields.Select(f =>
        {
            var active = Shown(f, 0);
            return f with { Active = active, Columns = f.Columns?.Select(c => c with { Active = active && ColumnShown(f, c) }).ToList() };
        }).ToList();

        // 2026-12-29: on the form with the details of each product a column follows its levels and sectors, and the column it depends on.
        bool ColumnShown(AppField rowsField, AppField c) => c.Enabled
            && (!productWise || rowsField.Custom || (c.AppliesTo(unit)
                && (c.When is null || rowsField.Columns!.FirstOrDefault(x => x.Key == AppFormRules.ColumnOf(rowsField, c.When)) is { Enabled: true } on && on.AppliesTo(unit))));

        var updated = saved.Values.Select(r => r.UpdatedOn).Where(d => d is not null).DefaultIfEmpty(null).Max();
        return new EffectiveAppForm(spec, system, all, fields, updated) { ProductWise = productWise };
    }

    private static AppField FromStandard(AppFormFieldSpec s, AppFormFieldRow? r) => new()
    {
        Key = s.Key,
        Label = r?.Label is { Length: > 0 } label ? label : s.Label,
        Help = r?.Help is { Length: > 0 } help ? help : s.Help,
        Heading = s.Heading,
        Type = s.Type,
        Required = r?.Required ?? s.Required,
        Enabled = r?.Enabled ?? true,
        Section = s.Section,
        Order = r?.SortOrder ?? s.Order,
        Options = s.Options,
        OptionsSource = s.OptionsSource,
        Separator = s.Separator,
        // 2026-12-09: a photo field whose number of photos the Admin may change (MaxItemsLimit) takes the saved number.
        MaxItems = s.MaxItemsLimit is { } limit && r?.MaxItems is { } chosen ? Math.Clamp(chosen, 1, limit) : s.MaxItems,
        MaxLength = s.MaxLength,
        Min = s.Min,
        Max = s.Max,
        When = s.When,
        Standard = s,
        Customised = r is not null,
        UpdatedBy = r?.UpdatedBy,
        UpdatedOn = r?.UpdatedOn,
        Levels = AppFormUnit.Split(r?.Levels),
        NicSectors = AppFormUnit.Split(r?.NicSectors),
        // 2026-11-16: a standard field with one answer can be "Validation required" too (AppFormStandardAnswers).
        ValidationRequired = r?.ValidationRequired == true,
    };

    private static AppField FromCustom(AppFormFieldRow r, string section) => new()
    {
        Key = r.FieldKey,
        Label = r.Label is { Length: > 0 } label ? label : r.FieldKey,
        Help = r.Help is { Length: > 0 } help ? help : null,
        Type = r.Type!,
        Required = r.Required ?? false,
        Enabled = r.Enabled,
        Custom = true,
        Section = section,
        Order = r.SortOrder ?? 1000,
        Options = AppFieldTypes.IsChoice(r.Type) ? AppFormRules.ParseOptions(r.OptionsJson) : null,
        MaxItems = r.Type == AppFieldTypes.Rows ? r.MaxItems ?? AppFieldTypes.DefaultRows
            : r.Type == AppFieldTypes.Photo ? r.MaxItems ?? AppFieldTypes.DefaultPhotos : null,
        // 2026-12-09 (migration 0151): the Admin's limits and condition.
        MaxLength = r.Type == AppFieldTypes.Text ? r.MaxLength : null,
        Min = r.Type is AppFieldTypes.Number or AppFieldTypes.Decimal ? r.MinValue : null,
        Max = r.Type is AppFieldTypes.Number or AppFieldTypes.Decimal ? r.MaxValue : null,
        When = r.WhenField is { Length: > 0 } wf && r.WhenEquals is { Length: > 0 } we ? new AppFieldCondition(wf, we) : null,
        Customised = true,
        UpdatedBy = r.UpdatedBy,
        UpdatedOn = r.UpdatedOn,
        Levels = AppFormUnit.Split(r.Levels),
        NicSectors = AppFormUnit.Split(r.NicSectors),
        ValidationRequired = r.ValidationRequired == true,
        Milestone = AppFormSections.Milestone(r.Milestones),
        CaseStudy = r.Type is AppFieldTypes.Number or AppFieldTypes.Decimal && r.CaseStudy is AppFormCaseStudy.Saving or AppFormCaseStudy.Compare ? r.CaseStudy : null,
        CaseStudyBetter = r.CaseStudyBetter,
        CaseStudyFigure = r.CaseStudyFigure,
    };

    // ---------- The definition the apps get (docs/mobile/APP-FORMS.md) ----------

    /// <summary><c>{ status, form, name, numbered, version, updatedOn, sections, fields }</c>: shown fields only, nulls left out.</summary>
    public JsonObject ToAppJson()
    {
        var body = AppJsonBody();
        var result = new JsonObject { ["status"] = "1" };
        foreach (var (k, v) in body) result[k] = v?.DeepClone();
        result["version"] = Version;
        result["updatedOn"] = UpdatedOn?.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        // 2026-12-29: the details are asked of each product. Not part of the body, so that it never changes a version.
        if (ProductWise) result["productWise"] = true;
        return result;
    }

    private JsonObject AppJsonBody() => new()
    {
        ["form"] = Spec.Key,
        ["name"] = Spec.Name,
        ["numbered"] = Spec.Numbered,
        ["sections"] = new JsonArray([.. Sections.Where(s => s.Active).Select(s => (JsonNode)SectionJson(s))]),
        ["fields"] = new JsonArray([.. Fields.Where(f => f.Active).Select(f => (JsonNode)FieldJson(f))]),
    };

    private static JsonObject SectionJson(AppSection s)
    {
        var o = new JsonObject { ["key"] = s.Key, ["label"] = s.Label };
        // 2026-12-23: only where the Admin set them, so the other forms' version stays.
        if (s.Help is { } help) o["help"] = help;
        if (s.Custom) o["custom"] = true;
        return o;
    }

    private static JsonObject FieldJson(AppField f)
    {
        var o = new JsonObject
        {
            ["key"] = f.Key,
            ["label"] = f.Label,
            ["type"] = f.Type,
            ["required"] = f.Required,
            ["custom"] = f.Custom,
            ["section"] = f.Section,
            ["order"] = f.Order,
        };
        void Add(string name, JsonNode? value) { if (value is not null) o[name] = value; }
        Add("help", f.Help);
        Add("heading", f.Heading);
        Add("options", f.Options is { } options ? new JsonArray([.. options.Select(x => (JsonNode)x)]) : null);
        Add("optionsSource", f.OptionsSource);
        Add("separator", f.Separator);
        Add("maxItems", f.MaxItems);
        Add("maxLength", f.MaxLength);
        Add("min", f.Min);
        Add("max", f.Max);
        Add("when", f.When is { } w ? new JsonObject { ["field"] = w.Field, ["equals"] = w.EqualsValue } : null);
        // 2026-12-23: a saving in rupees a year; the app shows their total.
        if (f.CaseStudy == AppFormCaseStudy.Saving) o["saving"] = true;
        Add("columns", f.Columns is { } columns ? new JsonArray([.. columns.Where(c => c.Active).Select(c => (JsonNode)FieldJson(c))]) : null);
        // V4: where the field applies (for an app that filters itself; a definition asked for a unit is already filtered).
        Add("levels", f.Levels.Count > 0 ? new JsonArray([.. f.Levels.Select(x => (JsonNode)x)]) : null);
        Add("nicSectors", f.NicSectors.Count > 0 ? new JsonArray([.. f.NicSectors.Select(x => (JsonNode)x)]) : null);
        return o;
    }

    private static string ComputeVersion(JsonObject body) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body.ToJsonString())))[..16];
}

/// <summary>The forms of a system with the Admin's changes (read on each call: the table is small and keyed by form).</summary>
public sealed class AppForms(IAppFormStore store)
{
    public IAppFormStore Store => store;

    /// <summary>
    /// Null when the form is not one of this system's. With a unit: the fields asked of it, and since 2026-12-19 (migration 0253)
    /// the Admin's rows as they were when its case was paid (<see cref="AppFormUnit.PaidFields"/>), else those now.
    /// </summary>
    public async Task<EffectiveAppForm?> GetAsync(PortalSystem system, string? formKey, CancellationToken ct = default, AppFormUnit? unit = null) =>
        AppFormCatalogue.Find(system, formKey) is { } spec ? EffectiveAppForm.Build(spec, system, await RowsAsync(spec, unit, ct), unit) : null;

    /// <summary>
    /// The form of a case on every level and sector (the answers it already has: NCs, corrections, the staff's lists), with the
    /// Admin's rows of its payment (<see cref="AppFormUnit.PaidFields"/>), else those now.
    /// </summary>
    public async Task<EffectiveAppForm?> GetEveryLevelAsync(PortalSystem system, string? formKey, AppFormUnit? unit, CancellationToken ct = default) =>
        AppFormCatalogue.Find(system, formKey) is { } spec ? EffectiveAppForm.Build(spec, system, await RowsAsync(spec, unit, ct), null) : null;

    /// <summary>2026-12-23: the form for an app that names no unit (<see cref="EffectiveAppForm.WithoutUnit"/>): the Admin's form of today.</summary>
    public async Task<EffectiveAppForm?> GetWithoutUnitAsync(PortalSystem system, string? formKey, CancellationToken ct = default) =>
        AppFormCatalogue.Find(system, formKey) is { } spec
            ? EffectiveAppForm.Build(spec, system, EffectiveAppForm.WithoutUnit(spec, await store.FieldsAsync(spec.Key, ct))) : null;

    private async Task<IReadOnlyList<AppFormFieldRow>> RowsAsync(AppFormSpec spec, AppFormUnit? unit, CancellationToken ct) =>
        unit?.PaidFields is { } paid
            ? paid.Where(r => string.Equals(r.FormKey, spec.Key, StringComparison.OrdinalIgnoreCase)).ToList()
            : await store.FieldsAsync(spec.Key, ct);
}

/// <summary>
/// The standard answers of a submit, for the checks of a request that names its <c>formVersion</c>: per field key (and
/// <c>rows/column</c>), the values sent (one per photo, list item or row; blanks included). A key not given is not checked.
/// </summary>
public sealed class AppFormAnswers : Dictionary<string, IReadOnlyList<string?>>
{
    public AppFormAnswers() : base(StringComparer.OrdinalIgnoreCase) { }

    public static IReadOnlyList<string?> One(string? value) => [value];
}

/// <summary>Outcome of the checks: the refusal to answer with, or the Admin's fields' answers to store (null: remove).</summary>
public sealed record AppFormCheck(string? Error, IReadOnlyDictionary<string, string?> CustomValues)
{
    public bool Ok => Error is null;
}

public static partial class AppFormRules
{
    public const int MaxTextLength = 4000;
    public const int MaxOptions = 50;
    public const int MaxOptionLength = 100;

    public static IReadOnlyList<string> ParseOptions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json)?.Where(o => !string.IsNullOrWhiteSpace(o)).ToList() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Several answers as stored: a JSON array of strings.</summary>
    public static string ToJsonArray(IEnumerable<string> values) => JsonSerializer.Serialize(values.ToList());

    /// <summary>A stored answer as text for staff (several answers joined with ", "; repeating entries counted).</summary>
    public static string Display(string type, string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (type == AppFieldTypes.Rows)
        {
            var n = EntryCount(value);
            return n == 1 ? "1 entry" : $"{n} entries";
        }
        if (type == AppFieldTypes.Photo)
        {
            var n = ParseOptions(value).Count;
            return n == 1 ? "1 photo" : $"{n} photos";
        }
        if (AppFieldTypes.Multiple.Contains(type) || value.StartsWith('['))
        {
            try
            {
                if (JsonSerializer.Deserialize<List<string>>(value) is { } list) return string.Join(", ", list);
            }
            catch (JsonException) { }
        }
        return value;
    }

    /// <summary>
    /// Checks a submit against the form. Answers to the Admin's fields are always checked against their type and options;
    /// answers for keys that are not shown fields of the Admin are ignored. <paramref name="strict"/> (the request named its
    /// formVersion): required fields, the Admin's and the standard ones in <paramref name="standard"/>, must be answered, and
    /// an Admin's field left out is stored as unanswered. Without it (builds that do not know the form) nothing is required
    /// and only the answers sent are stored.
    /// </summary>
    public static AppFormCheck Check(EffectiveAppForm form, IReadOnlyDictionary<string, JsonElement>? custom, AppFormAnswers? standard, bool strict)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var sent = custom is null ? new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, JsonElement>(custom, StringComparer.OrdinalIgnoreCase);

        // 2026-12-09: "asked only when ... is ...": the answers a condition looks at, own (as sent) and standard.
        bool? Asked(AppFieldCondition? when, int depth = 0)
        {
            if (when is null) return true;
            if (depth > 5) return null;
            var parts = when.Field.Split(AppFormCatalogue.ColumnSeparator, 2);
            var target = form.Find(parts[0]);
            if (target is null || !target.Active) return false;
            if (Asked(target.When, depth + 1) is not true and var shown) return shown;
            if (target.Custom)
            {
                if (parts.Length > 1) return null;
                if (!sent.TryGetValue(target.Key, out var raw)) return strict ? false : null;
                var (value, error) = Normalise(target, raw);
                if (error is not null || value is null) return false;
                var answers = AppFieldTypes.Multiple.Contains(target.Type) ? ParseOptions(value) : [value];
                return answers.Any(v => Same(v, when.EqualsValue));
            }
            if (standard is null || !standard.TryGetValue(when.Field, out var given)) return standard is null ? null : false;
            return given.Any(v => Same(v, when.EqualsValue));
        }

        foreach (var f in form.CustomFields.Where(f => f.Active))
        {
            var asked = Asked(f.When);
            if (asked == false)
            {
                // Not asked of this unit (the answer it depends on is another): nothing is stored.
                if (strict || sent.ContainsKey(f.Key)) values[f.Key] = null;
                continue;
            }
            if (!sent.TryGetValue(f.Key, out var raw))
            {
                if (!strict) continue;
                if (f.Required && asked == true) return Refuse($"Please fill in: {f.Label}.");
                values[f.Key] = null;
                continue;
            }
            var (value, error) = Normalise(f, raw);
            if (error is not null) return Refuse($"{f.Label}: {error}");
            if (value is null && strict && f.Required && asked == true) return Refuse($"Please fill in: {f.Label}.");
            values[f.Key] = value;
        }

        if (strict && standard is not null)
        {
            foreach (var f in form.Fields.Where(f => f.Active && !f.Custom))
            {
                if (!standard.TryGetValue(f.Key, out var answers)) continue;
                if (f.When is { } when && Asked(when) != true) continue;
                var given = answers.Count(v => !string.IsNullOrWhiteSpace(v));
                if (f.Required && given == 0) return Refuse($"Please fill in: {f.Label}.");
                // 2026-12-09: the Admin's number of photos (Site Exterior Photos) is a limit the server keeps too.
                if (f.Type == AppFieldTypes.Photo && f.Standard?.MaxItemsLimit is not null && f.MaxItems is { } most && given > most)
                    return Refuse(most == 1 ? $"{f.Label}: one photo at most." : $"{f.Label}: {most} photos at most.");
                if (f.Type != AppFieldTypes.Rows || f.Columns is null) continue;
                if (form.ProductWise && f.Key == AppFormProducts.List)
                {
                    if (ProductError(f, standard) is { } product) return Refuse(product);
                    continue;
                }
                foreach (var col in f.Columns.Where(col => col.Active && col.Required))
                    if (standard.TryGetValue(f.Key + AppFormCatalogue.ColumnSeparator + col.Key, out var cells) && cells.Any(string.IsNullOrWhiteSpace))
                        return Refuse($"Please fill in {col.Label} for every entry of {f.Label}.");
            }
        }
        return new AppFormCheck(null, values);

        static AppFormCheck Refuse(string message) => new(message, new Dictionary<string, string?>());
    }

    /// <summary>The column of the same entry that a column's condition looks at (<c>rows/column</c>), or null.</summary>
    internal static string? ColumnOf(AppField rows, AppFieldCondition? when)
    {
        var parts = when?.Field.Split(AppFormCatalogue.ColumnSeparator, 2);
        return parts is { Length: 2 } && string.Equals(parts[0], rows.Key, StringComparison.OrdinalIgnoreCase) ? parts[1] : null;
    }

    /// <summary>
    /// 2026-12-29: what is missing or wrong in a product, or null: its required details (a detail asked only for another answer of the
    /// same product, the international customers of an exported one, is not asked otherwise), its number and choice answers, and the
    /// utilisation against its own capacity.
    /// </summary>
    internal static string? ProductError(AppField products, AppFormAnswers answers)
    {
        IReadOnlyList<string?> Cells(string column) => answers.GetValueOrDefault(products.Key + AppFormCatalogue.ColumnSeparator + column) ?? [];
        string? Cell(string column, int row) => Cells(column).ElementAtOrDefault(row)?.Trim() is { Length: > 0 } v ? v : null;
        var columns = (products.Columns ?? []).Where(c => c.Active).ToList();
        for (var i = 0; i < (answers.GetValueOrDefault(products.Key)?.Count ?? 0); i++)
        {
            var name = Cell(AppFormProducts.ProductName, i) ?? $"Product {i + 1}";
            foreach (var c in columns)
            {
                if (ColumnOf(products, c.When) is { } on && !Same(Cell(on, i), c.When!.EqualsValue)) continue;
                var value = Cell(c.Key, i);
                if (value is null)
                {
                    if (c.Required) return $"Please fill in {c.Label} for the product {name}.";
                    continue;
                }
                if (c.Options is { Count: > 0 } options && !options.Contains(value, StringComparer.OrdinalIgnoreCase)) return $"{name}: {c.Label}: please choose from the list.";
                if (c.Type == AppFieldTypes.Number && !value.All(char.IsAsciiDigit)) return $"{name}: {c.Label}: please enter a whole number.";
                if (c.MaxLength is { } most && value.Length > most) return $"{name}: {c.Label}: {most} characters at most.";
            }
            if (AppFormProducts.CapacityError(name, Cell(AppFormProducts.CapacityUnits, i), Cell(AppFormProducts.CapacityValue, i),
                    Cell(AppFormProducts.UtilizationUnits, i), Cell(AppFormProducts.UtilizationValue, i)) is { } error) return error;
        }
        return null;
    }

    /// <summary>What is missing or wrong in the details of one product (<see cref="AppFormProducts.Keys"/>; not its name and photos), or null.</summary>
    /// <param name="values">Its answers by column key, with the product's name and whether it is exported.</param>
    public static string? ProductDetailsError(EffectiveAppForm form, IReadOnlyDictionary<string, string?> values)
    {
        if (form.Find(AppFormProducts.List) is not { Active: true, Columns: { } columns } products) return null;
        var answers = new AppFormAnswers { [products.Key] = [values.GetValueOrDefault(AppFormProducts.ProductName) ?? ""] };
        foreach (var (key, value) in values) answers[products.Key + AppFormCatalogue.ColumnSeparator + key] = [value];
        return ProductError(products with { Columns = columns.Where(c => AppFormProducts.Keys.Contains(c.Key)).ToList() }, answers);
    }

    private static bool Same(string? a, string b) => string.Equals(a?.Trim(), b, StringComparison.OrdinalIgnoreCase);

    // ---------- 2026-11-16: the Admin's repeating entries ("Add more") and photo columns ----------

    /// <summary>One entry of the Admin's repeating entries, as staff see it: per column its label, its text and its photo ids.</summary>
    public sealed record EntryCell(string Key, string Label, string Type, string Text, IReadOnlyList<string> Photos);

    private static int EntryCount(string value)
    {
        try
        {
            return JsonSerializer.Deserialize<JsonElement>(value) is { ValueKind: JsonValueKind.Array } a ? a.GetArrayLength() : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    /// <summary>The stored entries of a repeating field, by its columns (a column taken out since is left out).</summary>
    public static IReadOnlyList<IReadOnlyList<EntryCell>> Entries(AppField f, string? value)
    {
        if (string.IsNullOrEmpty(value) || f.Columns is not { } columns) return [];
        JsonElement array;
        try
        {
            array = JsonSerializer.Deserialize<JsonElement>(value);
        }
        catch (JsonException)
        {
            return [];
        }
        if (array.ValueKind != JsonValueKind.Array) return [];
        var result = new List<IReadOnlyList<EntryCell>>();
        foreach (var entry in array.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object))
        {
            var cells = new List<EntryCell>();
            foreach (var c in columns)
            {
                if (!entry.TryGetProperty(c.Key, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) { cells.Add(new(c.Key, c.Label, c.Type, "", [])); continue; }
                var items = v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.ToString()).ToList() : [v.ToString()];
                cells.Add(c.Type == AppFieldTypes.Photo ? new(c.Key, c.Label, c.Type, "", items) : new(c.Key, c.Label, c.Type, string.Join(", ", items), []));
            }
            result.Add(cells);
        }
        return result;
    }

    /// <summary>A photo id as the apps make them (the file is uploaded with the Basic Information photos).</summary>
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.\-]{0,99}$")] public static partial Regex PhotoId();

    private static (string? Value, string? Error) NormalisePhotos(AppField f, JsonElement raw)
    {
        var ids = new List<string>();
        if (raw.ValueKind == JsonValueKind.String) { if (raw.GetString()?.Trim() is { Length: > 0 } one) ids.Add(one); }
        else if (raw.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in raw.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) return (null, "the photo is not valid.");
                if (item.GetString()?.Trim() is { Length: > 0 } id && !ids.Contains(id)) ids.Add(id);
            }
        }
        else return (null, "the photo is not valid.");
        if (ids.Any(id => !PhotoId().IsMatch(id))) return (null, "the photo is not valid.");
        var max = f.MaxItems ?? AppFieldTypes.DefaultPhotos;
        if (ids.Count > max) return (null, max == 1 ? "one photo at most." : $"{max} photos at most.");
        return (ids.Count == 0 ? null : ToJsonArray(ids), null);
    }

    private static (string? Value, string? Error) NormaliseRows(AppField f, JsonElement raw)
    {
        var array = raw;
        if (raw.ValueKind == JsonValueKind.String)
        {
            var text = raw.GetString()?.Trim() ?? "";
            if (text.Length == 0) return (null, null);
            try
            {
                array = JsonSerializer.Deserialize<JsonElement>(text);
            }
            catch (JsonException)
            {
                return (null, "the entries are not valid.");
            }
        }
        if (array.ValueKind != JsonValueKind.Array) return (null, "the entries are not valid.");
        var columns = (f.Columns ?? []).Where(c => c.Active && c.Enabled).ToList();
        var entries = new JsonArray();
        foreach (var entry in array.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) return (null, "the entries are not valid.");
            var props = entry.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);
            var stored = new JsonObject();
            foreach (var c in columns)
            {
                var (value, error) = props.TryGetValue(c.Key, out var v) ? Normalise(c, v) : (null, null);
                if (error is not null) return (null, $"{c.Label}: {error}");
                if (value is null)
                {
                    if (c.Required) return (null, $"please fill in {c.Label} for every entry.");
                    continue;
                }
                stored[c.Key] = c.Type == AppFieldTypes.Photo || AppFieldTypes.Multiple.Contains(c.Type) ? JsonNode.Parse(value) : value;
            }
            if (stored.Count > 0) entries.Add(stored);
        }
        var max = f.MaxItems ?? AppFieldTypes.DefaultRows;
        if (entries.Count > max) return (null, $"{max} entries at most.");
        return (entries.Count == 0 ? null : entries.ToJsonString(), null);
    }

    /// <summary>An answer in its stored form (null: not answered), or what is wrong with it.</summary>
    public static (string? Value, string? Error) Normalise(AppField f, JsonElement raw)
    {
        if (raw.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return (null, null);
        if (f.Type == AppFieldTypes.Rows) return NormaliseRows(f, raw);
        if (f.Type == AppFieldTypes.Photo) return NormalisePhotos(f, raw);

        if (AppFieldTypes.Multiple.Contains(f.Type))
        {
            var items = new List<string>();
            JsonElement array = raw;
            if (raw.ValueKind == JsonValueKind.String)
            {
                var text = raw.GetString()?.Trim() ?? "";
                if (text.Length == 0) return (null, null);
                try
                {
                    array = JsonSerializer.Deserialize<JsonElement>(text);
                }
                catch (JsonException)
                {
                    return (null, "please choose from the list.");
                }
            }
            if (array.ValueKind != JsonValueKind.Array) return (null, "please choose from the list.");
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) return (null, "please choose from the list.");
                var option = Option(f, item.GetString());
                if (option is null) return (null, $"\"{item.GetString()}\" is not one of the choices.");
                if (!items.Contains(option)) items.Add(option);
            }
            return (items.Count == 0 ? null : ToJsonArray(items), null);
        }

        var s = raw.ValueKind switch
        {
            JsonValueKind.String => raw.GetString(),
            JsonValueKind.Number => raw.GetRawText(),
            JsonValueKind.True => f.Type == AppFieldTypes.YesNo ? "Yes" : "true",
            JsonValueKind.False => f.Type == AppFieldTypes.YesNo ? "No" : "false",
            _ => null,
        };
        if (s is null) return (null, "the answer is not valid.");
        s = s.Trim();
        if (s.Length == 0) return (null, null);

        switch (f.Type)
        {
            case AppFieldTypes.Number:
                return !WholeNumber().IsMatch(s) ? (null, "please enter a whole number.") : InRange(f, s);
            case AppFieldTypes.Decimal:
                return !DecimalNumber().IsMatch(s) ? (null, "please enter a number.") : InRange(f, s);
            case AppFieldTypes.Date:
                return DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                    ? (d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null)
                    : (null, "please enter a date (yyyy-MM-dd).");
            case AppFieldTypes.YesNo:
                return Same(s, "Yes") ? ("Yes", null) : Same(s, "No") ? ("No", null) : (null, "please answer Yes or No.");
            case AppFieldTypes.Dropdown:
                return Option(f, s) is { } o ? (o, null) : (null, $"\"{s}\" is not one of the choices.");
            default:
                var most = Math.Min(f.MaxLength ?? MaxTextLength, MaxTextLength);
                return s.Length <= most ? (s, null) : (null, $"the answer is too long ({most} characters at most).");
        }
    }

    /// <summary>2026-12-09: a number within the Admin's smallest and largest answer.</summary>
    private static (string? Value, string? Error) InRange(AppField f, string s)
    {
        if (!decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)) return (s, null);
        if (f.Min is { } min && n < min) return (null, $"at least {min.ToString("0.######", CultureInfo.InvariantCulture)}.");
        if (f.Max is { } max && n > max) return (null, $"at most {max.ToString("0.######", CultureInfo.InvariantCulture)}.");
        return (s, null);
    }

    private static string? Option(AppField f, string? value) =>
        f.Options?.FirstOrDefault(o => string.Equals(o.Trim(), value?.Trim(), StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"^-?\d{1,18}$")] private static partial Regex WholeNumber();
    [GeneratedRegex(@"^-?(\d{1,18}(\.\d{1,6})?|\.\d{1,6})$")] private static partial Regex DecimalNumber();
}
