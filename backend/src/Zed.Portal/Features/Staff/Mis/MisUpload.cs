using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Mis;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-05 (monthly Excel upload, migration 0141): the owner-entered values of many indicators and months in one .xlsx, on MIS
/// Targets (anyone with "Edit targets", for every owner: "on behalf") and on My Targets (an owner, its own indicators). The template
/// is the month's rows (the values already entered filled in); the check reports every row (new, changed, the same, left out, or its
/// errors) and saves nothing; apply checks the file again and saves all its rows in one transaction, or nothing while any row has an
/// error. A proof file is not uploaded this way (it is added on the indicator's own page).
/// </summary>
public static class MisUpload
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const int CodeCol = 0, MonthCol = 1, StateCol = 2, NameCol = 3, StateNameCol = 4, AchievedCol = 5, RemarkCol = 6;

    public const string AllIndia = "All India";

    public static readonly SheetSpec Spec = new("MIS values", "mis-values",
    [
        new SheetColumn("Indicator code", "The indicator's code, as in the template (only the active indicators entered by their owner)."),
        new SheetColumn("Month", "The month as YYYY-MM, e.g. 2026-11. A month after the current one, or a frozen month, cannot be entered."),
        new SheetColumn("State code", "Empty for the all-India value; the state's code (LGD) for a state of a state-wise indicator.", Optional: true),
        new SheetColumn("Indicator", "The indicator's name, for reading only (taken from the code).", MayBeAbsent: true),
        new SheetColumn("State", "The state's name, for reading only (taken from the code).", MayBeAbsent: true),
        new SheetColumn("Achieved", "The number achieved in the month: 0 or more, at most 2 decimals. Leave it empty to leave the row out."),
        new SheetColumn("Remark", "Optional, at most 1000 characters.", MayBeAbsent: true, KeepWhenAbsent: true),
    ], 3, "A row is matched by indicator code, month and state code, and replaces that month's value. Nothing is saved while any row has an error.",
        KeyForm);

    private static string KeyForm(int column, string value) => column switch
    {
        CodeCol => value.ToUpperInvariant(),
        MonthCol => MonthText(value) ?? value,
        StateCol => value.Length == 0 ? "" : MisMeasures.NormaliseState(value) is { Length: > 0 } code ? code : value,
        _ => value,
    };

    private static readonly string[] MonthFormats =
        ["yyyy-MM", "yyyy-M", "yyyy/MM", "yyyy/M", "MM-yyyy", "M-yyyy", "MM/yyyy", "M/yyyy", "MMM-yyyy", "MMM yyyy", "MMMM yyyy", "MMMM-yyyy", "MMM-yy",
         "yyyy-MM-dd", "dd-MM-yyyy", "dd/MM/yyyy", "d/M/yyyy", "dd-MMM-yyyy", "d-MMM-yyyy"];

    /// <summary>A month cell as "yyyy-MM": typed text in the usual forms, or an Excel date (its serial number); null when not a month.</summary>
    public static string? MonthText(string? value)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0) return null;
        DateTime d;
        if (DateTime.TryParseExact(v, MonthFormats, Inv, DateTimeStyles.None, out d)) return Valid(d);
        if (double.TryParse(v, NumberStyles.Float, Inv, out var serial) && serial is >= 36526 and < 73051) return Valid(DateTime.FromOADate(serial));
        if (DateTime.TryParse(v, Inv, DateTimeStyles.None, out d)) return Valid(d);
        return null;
        static string? Valid(DateTime d) => d.Year is >= 2000 and <= 2100 ? d.ToString("yyyy-MM", Inv) : null;
    }

    public static string Number(decimal value) => value.ToString("0.##", Inv);

    /// <summary>What the rows are checked against: the indicators the user may enter (by code), the frozen months and today.</summary>
    public sealed record Context(IReadOnlyDictionary<string, MisStore.IndicatorRow> Indicators, IReadOnlySet<DateTime> Frozen, DateTime Today);

    public static Context ContextOf(IEnumerable<MisStore.IndicatorRow> allowed, IEnumerable<MisStore.SnapshotRow> snapshots, DateTime today) =>
        new(allowed.GroupBy(i => i.Code, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase),
            snapshots.Select(s => s.MonthStart.Date).ToHashSet(), today);

    /// <summary>The indicators a user may upload: the active owner-entered ones (of <paramref name="ownerId"/> when given).</summary>
    public static IReadOnlyList<MisStore.IndicatorRow> Allowed(MisStore.Definitions defs, int? ownerId) =>
        defs.Indicators.Where(i => i.IsActive && i.Kind == MisKinds.Owner && (ownerId is null || i.OwnerId == ownerId))
            .OrderBy(i => i.Code, StringComparer.OrdinalIgnoreCase).ToList();

    public static string StateName(string code) => code.Length == 0 ? AllIndia : StateMaster.ByCode.GetValueOrDefault(code) ?? code;

    /// <summary>A stored value as a sheet row (the columns' order).</summary>
    public static string?[] Row(MisStore.IndicatorRow ind, DateTime month, string state, decimal? achieved, string? remark) =>
        [ind.Code, month.ToString("yyyy-MM", Inv), state, ind.Name, StateName(state), achieved is { } a ? Number(a) : "", remark ?? ""];

    /// <summary>Checks one row (its key cells already in stored form) and fills in the indicator's and the state's names.</summary>
    public static void Validate(SheetRowContext row, Context ctx)
    {
        if (!ctx.Indicators.TryGetValue(row.Cells[CodeCol], out var ind))
        {
            row.Errors.Add($"Indicator code {row.Cells[CodeCol]} is not one of the indicators you may enter (active, entered by their owner).");
            return;
        }
        row.Cells[NameCol] = ind.Name;
        var month = MisWrites.Month(row.Cells[MonthCol]);
        if (month is null) row.Errors.Add("Month must be YYYY-MM, e.g. 2026-11.");
        else if (MisWrites.MonthProblem(month, ctx.Today) is { } mp) row.Errors.Add(mp);
        else if (ctx.Frozen.Contains(month.Value.Date)) row.Errors.Add(MisWrites.FrozenProblem);
        var (state, sp) = MisWrites.State(ind, row.Cells[StateCol]);
        if (sp is not null) row.Errors.Add(sp);
        else
        {
            row.Cells[StateCol] = state!;
            row.Cells[StateNameCol] = StateName(state!);
        }
        var raw = row.Cells[AchievedCol];
        if (raw.Length == 0) row.Notes.Add("No achieved number: the row is left out.");
        else if (!decimal.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands, Inv, out var achieved) || achieved < 0 || achieved > 999_999_999_999m)
            row.Errors.Add("Achieved must be a number, 0 or more.");
        else if (achieved != decimal.Round(achieved, 2)) row.Errors.Add("Achieved can have at most 2 decimals.");
        else row.Cells[AchievedCol] = Number(achieved);
        if (row.Cells[RemarkCol].Length > 1000) row.Errors.Add("Remark can have at most 1000 characters.");
    }

    /// <param name="Result">new, changed, same, skipped (no achieved number) or error.</param>
    public sealed record UploadCheck(IReadOnlyList<string> Columns, string MatchRule, int New, int Changed, int Unchanged, int Skipped, int Errors,
        IReadOnlyList<SheetRow> Rows);

    /// <param name="Saved">False when nothing was saved (rows with errors, or nothing to change); the check says why.</param>
    public sealed record UploadApplied(bool Saved, string Message, int Added, int Updated, UploadCheck Check);

    public static string ResultOf(SheetRowContext r) =>
        r.Errors.Count > 0 ? "error"
        : r.Cells[AchievedCol].Length == 0 ? "skipped"
        : r.Current is null ? "new"
        : Changed(r).Count == 0 ? "same" : "changed";

    private static List<string> Changed(SheetRowContext r) =>
        r.Current is null ? [] : new[] { AchievedCol, RemarkCol }.Where(c => !string.Equals(r.Cells[c], c < r.Current.Length ? r.Current[c] : "", StringComparison.Ordinal))
            .Select(c => Spec.Columns[c].Name).ToList();

    public static UploadCheck Report(IReadOnlyList<SheetRowContext> rows)
    {
        var list = rows.Select(r =>
        {
            var result = ResultOf(r);
            return new SheetRow(r.Row, r.Cells, result, result == "changed" ? Changed(r) : [], r.Current, r.Errors.Distinct().ToList(), r.Notes);
        }).ToList();
        return new UploadCheck(Spec.Columns.Select(c => c.Name).ToList(), Spec.MatchRule, list.Count(r => r.Result == "new"), list.Count(r => r.Result == "changed"),
            list.Count(r => r.Result == "same"), list.Count(r => r.Result == "skipped"), list.Count(r => r.Result == "error"), list);
    }

    /// <summary>Every stored value of the allowed indicators, as sheet rows (what an uploaded row is compared with).</summary>
    public static async Task<IReadOnlyList<MisStore.EntryRow>> EntriesAsync(ISqlExecutor db, CancellationToken ct) =>
        await db.QuerySqlAsync<MisStore.EntryRow>(MisStore.EntriesSql, new { From = new DateTime(2000, 1, 1), To = new DateTime(2101, 1, 1) }, ct);

    public static IEnumerable<string?[]> Current(IReadOnlyList<MisStore.IndicatorRow> allowed, IEnumerable<MisStore.EntryRow> entries)
    {
        var byId = allowed.ToDictionary(i => i.IndicatorId);
        return entries.Where(e => byId.ContainsKey(e.IndicatorId))
            .Select(e => Row(byId[e.IndicatorId], e.MonthStart, MisMeasures.NormaliseState(e.StateCode), e.Achieved, e.Remark));
    }

    /// <summary>
    /// The template: a row per allowed indicator for <paramref name="month"/> (a state-wise one: a row per state), with the value
    /// already entered, so the file can be filled in and uploaded as it is.
    /// </summary>
    public static FileContentResult Template(IReadOnlyList<MisStore.IndicatorRow> allowed, IEnumerable<MisStore.EntryRow> entries, DateTime month)
    {
        var stored = entries.Where(e => e.MonthStart.Date == month.Date)
            .ToDictionary(e => (e.IndicatorId, MisMeasures.NormaliseState(e.StateCode)));
        var states = StateMaster.ByCode.OrderBy(s => s.Value, StringComparer.OrdinalIgnoreCase).Select(s => s.Key).ToList();
        var rows = new List<string?[]>();
        foreach (var ind in allowed)
            foreach (var state in ind.TargetScope == MisKinds.State ? states : [""])
            {
                var e = stored.GetValueOrDefault((ind.IndicatorId, state));
                rows.Add(Row(ind, month, state, e?.Achieved, e?.Remark));
            }
        var file = MasterSheet.Export(Spec, rows);
        file.FileDownloadName = $"mis-values-{month:yyyy-MM}.xlsx";
        return file;
    }

    /// <summary>Saves the new and changed rows in one statement (all or none).</summary>
    internal const string ApplySql =
        "SET XACT_ABORT ON; BEGIN TRAN; " +
        "MERGE dbo.MisEntries WITH (HOLDLOCK) AS T USING (SELECT IndicatorId, MonthStart, StateCode, Achieved, Remark FROM OPENJSON(@Rows) WITH " +
        "(IndicatorId int '$.i', MonthStart date '$.m', StateCode varchar(10) '$.s', Achieved decimal(18, 2) '$.a', Remark nvarchar(1000) '$.r')) AS S " +
        "ON T.IndicatorId = S.IndicatorId AND T.MonthStart = S.MonthStart AND T.StateCode = S.StateCode " +
        "WHEN MATCHED THEN UPDATE SET Achieved = S.Achieved, Remark = S.Remark, EnteredBy = @EnteredBy, EnteredByName = @EnteredByName, OnBehalf = @OnBehalf, " +
        "EnteredOn = SYSDATETIME() " +
        "WHEN NOT MATCHED THEN INSERT (IndicatorId, MonthStart, StateCode, Achieved, Remark, EnteredBy, EnteredByName, OnBehalf) " +
        "VALUES (S.IndicatorId, S.MonthStart, S.StateCode, S.Achieved, S.Remark, @EnteredBy, @EnteredByName, @OnBehalf); COMMIT;";

    /// <summary>The JSON rows of <see cref="ApplySql"/>.</summary>
    public static string RowsJson(IEnumerable<SheetRowContext> rows, Context ctx) =>
        JsonSerializer.Serialize(rows.Select(x => new
        {
            i = ctx.Indicators[x.Cells[CodeCol]].IndicatorId,
            m = x.Cells[MonthCol] + "-01",
            s = x.Cells[StateCol],
            a = decimal.Parse(x.Cells[AchievedCol], Inv),
            r = x.Cells[RemarkCol].Length == 0 ? null : x.Cells[RemarkCol],
        }));

    /// <summary>Reads and checks the uploaded file; the rows, or what is wrong with the file.</summary>
    public static async Task<(List<SheetRowContext>? Rows, string? Error)> CheckAsync(IFormFile? file, IReadOnlyList<MisStore.IndicatorRow> allowed,
        IEnumerable<MisStore.EntryRow> entries, Context ctx, CancellationToken ct)
    {
        var (sheet, error) = await MasterSheet.ReadAsync(file, ct);
        if (error is not null) return (null, error);
        var (_, rows, checkError) = MasterSheet.Check(Spec, sheet!, Current(allowed, entries), r => Validate(r, ctx));
        return checkError is not null ? (null, checkError) : (rows, null);
    }

    /// <summary>Checks the file again and saves it: every row, or none while any row has an error.</summary>
    public static async Task<(UploadApplied? Result, string? Error)> ApplyAsync(ISqlExecutor db, IFormFile? file, IReadOnlyList<MisStore.IndicatorRow> allowed,
        DateTime today, string by, string? byName, bool onBehalf, ILogger log, CancellationToken ct)
    {
        await using var _ = await db.LockAsync("mis-upload", ct);
        // 2026-12-13 (code review): unread snapshots would let a frozen month be overwritten, so nothing is saved then.
        if (await MisStore.SnapshotsOrNullAsync(db, log, ct) is not { } snapshots) return (null, MisWrites.NotCheckedProblem);
        var ctx = ContextOf(allowed, snapshots, today);
        var (rows, error) = await CheckAsync(file, allowed, await EntriesAsync(db, ct), ctx, ct);
        if (error is not null) return (null, error);
        var check = Report(rows!);
        if (check.Errors > 0)
            return (new UploadApplied(false, $"Nothing was saved: {check.Errors} row(s) have errors. Please correct them and upload the file again.", 0, 0, check), null);
        var save = rows!.Where(r => ResultOf(r) is "new" or "changed").ToList();
        if (save.Count == 0) return (new UploadApplied(false, "Nothing to change: the file has the values already entered.", 0, 0, check), null);
        await db.ExecuteSqlAsync(ApplySql, new
        {
            Rows = RowsJson(save, ctx), EnteredBy = MisMeetings.Cut(by, 50), EnteredByName = byName is null ? null : MisMeetings.Cut(byName, 150), OnBehalf = onBehalf,
        }, ct);
        log.LogInformation("MIS upload by {By} (on behalf: {OnBehalf}): {New} new and {Changed} changed value(s) saved", by, onBehalf, check.New, check.Changed);
        return (new UploadApplied(true, $"{check.New} added, {check.Changed} updated.", check.New, check.Changed, check), null);
    }

    /// <summary>"yyyy-MM" of the template, or the current month.</summary>
    public static DateTime? TemplateMonth(string? value, DateTime today) =>
        string.IsNullOrWhiteSpace(value) ? MisPeriod.MonthStart(today) : MisWrites.Month(value);

    /// <summary>GET …/upload/template?month=yyyy-MM</summary>
    public static async Task<IActionResult> TemplateAsync(ControllerBase c, ISqlExecutor db, IReadOnlyList<MisStore.IndicatorRow> allowed, string? month, CancellationToken ct)
    {
        if (TemplateMonth(month, DateTime.Today) is not { } m) return c.Problem(title: "Please choose the month.", statusCode: StatusCodes.Status400BadRequest);
        if (allowed.Count == 0) return c.Problem(title: "There is no active indicator entered by its owner.", statusCode: StatusCodes.Status400BadRequest);
        return Template(allowed, await EntriesAsync(db, ct), m);
    }

    /// <summary>POST …/upload/check (multipart "file"): the report of every row; nothing is saved.</summary>
    public static async Task<ActionResult<UploadCheck>> CheckAsync(ControllerBase c, ISqlExecutor db, IFormFile? file, IReadOnlyList<MisStore.IndicatorRow> allowed,
        ILogger log, CancellationToken ct)
    {
        var ctx = ContextOf(allowed, await MisStore.SnapshotsAsync(db, log, ct), DateTime.Today);
        var (rows, error) = await CheckAsync(file, allowed, await EntriesAsync(db, ct), ctx, ct);
        return error is not null ? c.Problem(title: error, statusCode: StatusCodes.Status400BadRequest) : Report(rows!);
    }

    /// <summary>POST …/upload/apply (multipart "file"): saves every row, or nothing while any row has an error.</summary>
    public static async Task<ActionResult<UploadApplied>> ApplyAsync(ControllerBase c, ISqlExecutor db, IFormFile? file, IReadOnlyList<MisStore.IndicatorRow> allowed,
        string by, string? byName, bool onBehalf, ILogger log, CancellationToken ct)
    {
        var (result, error) = await ApplyAsync(db, file, allowed, DateTime.Today, by, byName, onBehalf, log, ct);
        return error is not null ? c.Problem(title: error, statusCode: StatusCodes.Status400BadRequest) : result!;
    }
}
