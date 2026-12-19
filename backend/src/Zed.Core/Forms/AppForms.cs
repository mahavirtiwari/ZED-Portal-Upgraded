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
public sealed record AppFormFieldRow(string FormKey, string FieldKey, bool Custom, string? Label, string? Help, string? Type, bool? Required,
    bool Enabled, int? SortOrder, string? Section, string? OptionsJson, string? UpdatedBy, DateTime? UpdatedOn,
    string? Levels = null, string? NicSectors = null, bool? ValidationRequired = null, int? MaxItems = null,
    string? WhenField = null, string? WhenEquals = null, int? MaxLength = null, decimal? MinValue = null, decimal? MaxValue = null);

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
    /// Admin's rows (<see cref="PaidFields"/>; none when it cannot be read).
    /// </summary>
    public static async Task<AppFormUnit> ForAsync(ISqlExecutor db, string zedId, string certificationType, CancellationToken ct)
    {
        string? sector = null;
        try
        {
            sector = SectorOf((await db.QuerySqlAsync<string?>(SectorSql, new { ZedId = zedId }, ct)).FirstOrDefault());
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
}

public sealed class SqlAppFormStore(ISqlExecutor db, ILogger<SqlAppFormStore> log) : IAppFormStore
{
    public const string FieldsSql =
        "SELECT FormKey, FieldKey, Custom, Label, Help, Type, Required, Enabled, SortOrder, Section, OptionsJson, UpdatedBy, UpdatedOn, Levels, NicSectors, " +
        "NeedsVerification AS ValidationRequired, MaxItems, WhenField, WhenEquals, MaxLength, MinValue, MaxValue FROM dbo.V4AppFormFields WHERE FormKey = @FormKey;";

    /// <summary>Before migration 0151 (no conditions or limits of own fields yet): the missing columns as NULL.</summary>
    public const string FieldsSql0094 =
        "SELECT FormKey, FieldKey, Custom, Label, Help, Type, Required, Enabled, SortOrder, Section, OptionsJson, UpdatedBy, UpdatedOn, Levels, NicSectors, " +
        "NeedsVerification AS ValidationRequired, MaxItems, " +
        "CAST(NULL AS varchar(100)) AS WhenField, CAST(NULL AS nvarchar(100)) AS WhenEquals, CAST(NULL AS int) AS MaxLength, CAST(NULL AS decimal(19,6)) AS MinValue, CAST(NULL AS decimal(19,6)) AS MaxValue " +
        "FROM dbo.V4AppFormFields WHERE FormKey = @FormKey;";

    /// <summary>Before migration 0094 (no MaxItems yet): the missing column as NULL.</summary>
    public const string FieldsSql0080 =
        "SELECT FormKey, FieldKey, Custom, Label, Help, Type, Required, Enabled, SortOrder, Section, OptionsJson, UpdatedBy, UpdatedOn, Levels, NicSectors, " +
        "NeedsVerification AS ValidationRequired, CAST(NULL AS int) AS MaxItems, " +
        "CAST(NULL AS varchar(100)) AS WhenField, CAST(NULL AS nvarchar(100)) AS WhenEquals, CAST(NULL AS int) AS MaxLength, CAST(NULL AS decimal(19,6)) AS MinValue, CAST(NULL AS decimal(19,6)) AS MaxValue " +
        "FROM dbo.V4AppFormFields WHERE FormKey = @FormKey;";

    /// <summary>
    /// Before migration 0080 (no ValidationRequired yet). Every column of <see cref="AppFormFieldRow"/>'s constructor is
    /// selected (Dapper matches the constructor by its full signature), the missing ones as NULL.
    /// </summary>
    public const string FieldsSql0030 =
        "SELECT FormKey, FieldKey, Custom, Label, Help, Type, Required, Enabled, SortOrder, Section, OptionsJson, UpdatedBy, UpdatedOn, Levels, NicSectors, " +
        "CAST(NULL AS bit) AS ValidationRequired, CAST(NULL AS int) AS MaxItems, " +
        "CAST(NULL AS varchar(100)) AS WhenField, CAST(NULL AS nvarchar(100)) AS WhenEquals, CAST(NULL AS int) AS MaxLength, CAST(NULL AS decimal(19,6)) AS MinValue, CAST(NULL AS decimal(19,6)) AS MaxValue " +
        "FROM dbo.V4AppFormFields WHERE FormKey = @FormKey;";

    /// <summary>Before migration 0030 (no Levels / NicSectors yet); the missing columns as NULL, as above.</summary>
    public const string FieldsSql0017 =
        "SELECT FormKey, FieldKey, Custom, Label, Help, Type, Required, Enabled, SortOrder, Section, OptionsJson, UpdatedBy, UpdatedOn, " +
        "CAST(NULL AS varchar(400)) AS Levels, CAST(NULL AS varchar(400)) AS NicSectors, CAST(NULL AS bit) AS ValidationRequired, CAST(NULL AS int) AS MaxItems, " +
        "CAST(NULL AS varchar(100)) AS WhenField, CAST(NULL AS nvarchar(100)) AS WhenEquals, CAST(NULL AS int) AS MaxLength, CAST(NULL AS decimal(19,6)) AS MinValue, CAST(NULL AS decimal(19,6)) AS MaxValue " +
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
            try
            {
                try
                {
                    try
                    {
                        return await db.QuerySqlAsync<AppFormFieldRow>(FieldsSql, new { FormKey = Ansi(formKey, 50) }, ct);
                    }
                    catch (SqlException ex1) when (ex1.Number == 207)
                    {
                        // Migration 0151 not applied yet: own fields have no conditions or limits.
                        return await db.QuerySqlAsync<AppFormFieldRow>(FieldsSql0094, new { FormKey = Ansi(formKey, 50) }, ct);
                    }
                }
                catch (SqlException ex0) when (ex0.Number == 207)
                {
                    // Migration 0094 not applied yet: no repeating entries of the Admin's own have limits.
                    return await db.QuerySqlAsync<AppFormFieldRow>(FieldsSql0080, new { FormKey = Ansi(formKey, 50) }, ct);
                }
            }
            catch (SqlException ex) when (ex.Number == 207)
            {
                try
                {
                    // Invalid column: migration 0080 not applied yet; no field is validated.
                    return await db.QuerySqlAsync<AppFormFieldRow>(FieldsSql0030, new { FormKey = Ansi(formKey, 50) }, ct);
                }
                catch (SqlException ex2) when (ex2.Number == 207)
                {
                    // Nor 0030: the fields apply to every level and sector.
                    return await db.QuerySqlAsync<AppFormFieldRow>(FieldsSql0017, new { FormKey = Ansi(formKey, 50) }, ct);
                }
            }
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

    /// <summary>Asked of this unit at this level (no unit: the form as a whole, every field applies).</summary>
    public bool AppliesTo(AppFormUnit? unit) =>
        unit is null
        || ((Levels.Count == 0 || Levels.Contains(unit.Level, StringComparer.OrdinalIgnoreCase))
            && (NicSectors.Count == 0 || unit.NicSector is null || NicSectors.Contains(unit.NicSector, StringComparer.Ordinal)));
}

/// <summary>A form as it stands on one system: the catalogue merged with the Admin's rows.</summary>
public sealed class EffectiveAppForm
{
    private EffectiveAppForm(AppFormSpec spec, PortalSystem system, IReadOnlyList<AppField> fields, DateTime? updatedOn)
    {
        Spec = spec;
        System = system;
        Fields = fields;
        UpdatedOn = updatedOn;
        Version = ComputeVersion(AppJsonBody());
    }

    public AppFormSpec Spec { get; }
    public PortalSystem System { get; }
    /// <summary>Top-level fields in display order, disabled ones included.</summary>
    public IReadOnlyList<AppField> Fields { get; }
    public DateTime? UpdatedOn { get; }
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

    /// <param name="unit">The unit and level it is filled for: fields limited to other levels or sectors are not shown (V4).</param>
    public static EffectiveAppForm Build(AppFormSpec spec, PortalSystem system, IEnumerable<AppFormFieldRow> rows, AppFormUnit? unit = null)
    {
        var saved = new Dictionary<string, AppFormFieldRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows.Where(r => string.Equals(r.FormKey, spec.Key, StringComparison.OrdinalIgnoreCase))) saved[r.FieldKey] = r;
        var standard = AppFormCatalogue.FieldsOn(spec, system).ToList();
        var standardKeys = standard.Select(s => s.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sections = spec.Sections.Select(s => s.Key).ToList();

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
            var field = FromCustom(r, sections.FirstOrDefault(x => string.Equals(x, r.Section, StringComparison.OrdinalIgnoreCase)) ?? sections[0]);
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
        bool Shown(AppField f, int depth) => f.Enabled && f.AppliesTo(unit) && (f.When is null || depth > 5 || Controls(f.When.Field, depth + 1));
        bool Controls(string key, int depth)
        {
            var parts = key.Split(AppFormCatalogue.ColumnSeparator, 2);
            if (!byKey.TryGetValue(parts[0], out var parent) || !Shown(parent, depth)) return false;
            return parts.Length == 1 || parent.Columns?.FirstOrDefault(c => string.Equals(c.Key, parts[1], StringComparison.OrdinalIgnoreCase)) is { Enabled: true };
        }
        fields = fields.Select(f =>
        {
            var active = Shown(f, 0);
            return f with { Active = active, Columns = f.Columns?.Select(c => c with { Active = active && c.Enabled }).ToList() };
        }).ToList();

        var updated = saved.Values.Select(r => r.UpdatedOn).Where(d => d is not null).DefaultIfEmpty(null).Max();
        return new EffectiveAppForm(spec, system, fields, updated);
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
        return result;
    }

    private JsonObject AppJsonBody() => new()
    {
        ["form"] = Spec.Key,
        ["name"] = Spec.Name,
        ["numbered"] = Spec.Numbered,
        ["sections"] = new JsonArray([.. Spec.Sections.Select(s => (JsonNode)new JsonObject { ["key"] = s.Key, ["label"] = s.Label })]),
        ["fields"] = new JsonArray([.. Fields.Where(f => f.Active).Select(f => (JsonNode)FieldJson(f))]),
    };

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
                foreach (var col in f.Columns.Where(col => col.Active && col.Required))
                    if (standard.TryGetValue(f.Key + AppFormCatalogue.ColumnSeparator + col.Key, out var cells) && cells.Any(string.IsNullOrWhiteSpace))
                        return Refuse($"Please fill in {col.Label} for every entry of {f.Label}.");
            }
        }
        return new AppFormCheck(null, values);

        static AppFormCheck Refuse(string message) => new(message, new Dictionary<string, string?>());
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
