using System.Globalization;
using System.Text.RegularExpressions;
using Zed.Core.Data;
using Zed.Core.Mis;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-09 (MIS improvements, approved by the product owner): "Upload targets (Excel)" on MIS Targets. The template is a row per
/// active indicator (a state-wise one: a row per state) for a financial year, with the targets already set filled in. A row fills
/// the year only, or the four quarters, or the twelve months (the year is then taken from them); a row with nothing filled is left
/// out. The check reports every row (new, changed, the same, left out, or its errors) and saves nothing; apply checks the file
/// again and saves all its rows in one transaction, or nothing while any row has an error.
/// </summary>
public static partial class MisTargetUpload
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const int CodeCol = 0, FyCol = 1, StateCol = 2, NameCol = 3, StateNameCol = 4, YearCol = 5, Q1Col = 6, M1Col = 10;

    public static readonly string[] MonthNames = ["Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec", "Jan", "Feb", "Mar"];

    public static readonly SheetSpec Spec = new("MIS targets", "mis-targets",
    [
        new SheetColumn("Indicator code", "The indicator's code, as in the template (the active indicators)."),
        new SheetColumn("Financial year", "The financial year as 2026-27 (April 2026 to March 2027)."),
        new SheetColumn("State code", "Empty for a national target; the state's code (LGD) for a state-wise indicator.", Optional: true),
        new SheetColumn("Indicator", "The indicator's name, for reading only (taken from the code).", MayBeAbsent: true),
        new SheetColumn("State", "The state's name, for reading only (taken from the code).", MayBeAbsent: true),
        new SheetColumn("Year", "The year's target. Leave it empty when you fill the quarters or the months: it is taken from them.", Optional: true),
        .. Enumerable.Range(1, 4).Select(q => new SheetColumn($"Q{q}", $"Quarter {q} (Q1 = April to June). Fill all four quarters, or none.", Optional: true, MayBeAbsent: true)),
        .. MonthNames.Select(m => new SheetColumn(m, $"The {m} target. Fill all twelve months, or none (not with the quarters).", Optional: true, MayBeAbsent: true)),
    ], 3, "A row is matched by indicator code, financial year and state code, and replaces that year's target. A row with no target is left out. " +
        "Nothing is saved while any row has an error.", KeyForm);

    private static string KeyForm(int column, string value) => column switch
    {
        CodeCol => value.ToUpperInvariant(),
        FyCol => FyOf(value) is { } fy ? FyText(fy) : value,
        StateCol => value.Length == 0 ? "" : MisMeasures.NormaliseState(value) is { Length: > 0 } code ? code : value,
        _ => value,
    };

    [GeneratedRegex(@"^(?:FY\s*)?(\d{4})(?:\s*[-/–]\s*(\d{2}|\d{4}))?$", RegexOptions.IgnoreCase)]
    private static partial Regex FyPattern();

    /// <summary>"2026-27", "FY 2026-27", "2026-2027" or "2026" → 2026; null when not a financial year (or the second year does not follow).</summary>
    public static int? FyOf(string? value)
    {
        var m = FyPattern().Match(value?.Trim() ?? "");
        if (!m.Success) return null;
        var start = int.Parse(m.Groups[1].Value, Inv);
        if (start is < 2000 or > 2100) return null;
        if (m.Groups[2].Success)
        {
            var end = int.Parse(m.Groups[2].Value, Inv);
            if (end != (m.Groups[2].Value.Length == 2 ? (start + 1) % 100 : start + 1)) return null;
        }
        return start;
    }

    public static string FyText(int fyStart) => $"{fyStart}-{(fyStart + 1) % 100:00}";

    public static string Number(decimal value) => value.ToString("0.##", Inv);

    public static string StateName(string code) => MisUpload.StateName(code);

    /// <summary>A stored target as a sheet row: the year, and its split's values.</summary>
    public static string?[] Row(MisStore.IndicatorRow ind, int fyStart, string state, MisTargetsController.TargetState? stored)
    {
        var row = new string?[M1Col + 12];
        row[CodeCol] = ind.Code;
        row[FyCol] = FyText(fyStart);
        row[StateCol] = state;
        row[NameCol] = ind.Name;
        row[StateNameCol] = StateName(state);
        for (var c = YearCol; c < row.Length; c++) row[c] = "";
        if (stored is not null)
        {
            row[YearCol] = Number(stored.Year);
            var first = stored.Split switch { MisPeriod.Quarter => Q1Col, MisPeriod.Month => M1Col, _ => -1 };
            if (first >= 0) for (var i = 0; i < stored.Values.Count; i++) row[first + i] = Number(stored.Values[i]);
        }
        return row;
    }

    /// <summary>Every stored target of the allowed indicators, as sheet rows (what an uploaded row is compared with).</summary>
    public static IEnumerable<string?[]> Current(IReadOnlyList<MisStore.IndicatorRow> allowed, IEnumerable<MisStore.TargetRow> targets)
    {
        var byId = allowed.ToDictionary(i => i.IndicatorId);
        return targets.Where(t => byId.ContainsKey(t.IndicatorId)).GroupBy(t => (t.IndicatorId, Fy: (int)t.FyStart))
            .SelectMany(g => MisTargetsController.StatesOf(g).Select(s => Row(byId[g.Key.IndicatorId], g.Key.Fy, s.StateCode, s)));
    }

    /// <summary>The template of a financial year: a row per allowed indicator (a state-wise one: per state), the targets set filled in.</summary>
    public static Microsoft.AspNetCore.Mvc.FileContentResult Template(IReadOnlyList<MisStore.IndicatorRow> allowed, IReadOnlyList<MisStore.TargetRow> targets, int fyStart)
    {
        var states = StateMaster.ByCode.Where(s => s.Key != "-").OrderBy(s => s.Value, StringComparer.OrdinalIgnoreCase).Select(s => s.Key).ToList();
        var rows = new List<string?[]>();
        foreach (var ind in allowed)
        {
            var stored = MisTargetsController.StatesOf(targets.Where(t => t.IndicatorId == ind.IndicatorId && t.FyStart == fyStart)).ToDictionary(s => s.StateCode);
            foreach (var state in ind.TargetScope == MisKinds.State ? states : [""])
                rows.Add(Row(ind, fyStart, state, stored.GetValueOrDefault(state)));
        }
        var file = MasterSheet.Export(Spec, rows);
        file.FileDownloadName = $"mis-targets-{FyText(fyStart)}.xlsx";
        return file;
    }

    /// <summary>The split a checked row fills ("Year", "Quarter", "Month") and its values; null split = nothing filled.</summary>
    public sealed record Filled(string? Split, IReadOnlyList<decimal> Values);

    /// <summary>Checks one row (its key cells already in stored form), fills in the names and the year taken from the split.</summary>
    public static void Validate(SheetRowContext row, IReadOnlyDictionary<string, MisStore.IndicatorRow> indicators)
    {
        if (!indicators.TryGetValue(row.Cells[CodeCol], out var ind))
        {
            row.Errors.Add($"Indicator code {row.Cells[CodeCol]} is not an active indicator.");
            return;
        }
        row.Cells[NameCol] = ind.Name;
        if (FyOf(row.Cells[FyCol]) is null) row.Errors.Add("Financial year must be like 2026-27.");
        var state = row.Cells[StateCol];
        if (ind.TargetScope == MisKinds.State)
        {
            if (state.Length == 0 || !StateMaster.ByCode.ContainsKey(state)) row.Errors.Add("This indicator's target is set per state: please give the state's code.");
            else row.Cells[StateNameCol] = StateName(state);
        }
        else if (state.Length > 0) row.Errors.Add("This indicator's target is national: leave the state code empty.");
        else row.Cells[StateNameCol] = StateName("");

        var numbers = new decimal?[M1Col + 12];
        for (var c = YearCol; c < numbers.Length; c++)
        {
            var raw = row.Cells[c];
            if (raw.Length == 0) continue;
            if (!decimal.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands, Inv, out var v) || v < 0 || v > 999_999_999_999m)
                row.Errors.Add($"{Spec.Columns[c].Name} must be a number, 0 or more.");
            else if (v != decimal.Round(v, 2)) row.Errors.Add($"{Spec.Columns[c].Name} can have at most 2 decimals.");
            else
            {
                numbers[c] = v;
                row.Cells[c] = Number(v);
            }
        }
        var quarters = Enumerable.Range(Q1Col, 4).Count(c => row.Cells[c].Length > 0);
        var months = Enumerable.Range(M1Col, 12).Count(c => row.Cells[c].Length > 0);
        if (quarters > 0 && months > 0) row.Errors.Add("Fill the quarters or the months, not both.");
        else if (quarters is > 0 and < 4) row.Errors.Add("Fill all four quarters, or none.");
        else if (months is > 0 and < 12) row.Errors.Add("Fill all twelve months, or none.");
        if (row.Errors.Count > 0) return;
        var filled = FilledOf(row.Cells);
        if (filled.Split is null) row.Notes.Add("No target: the row is left out.");
        else if (filled.Split != MisPeriod.Year)
        {
            var year = MisAggregates.OverTime(MisAggregates.Of(ind), filled.Values.Select(v => (decimal?)v)) ?? 0;
            if (row.Cells[YearCol].Length > 0 && numbers[YearCol] != year)
                row.Notes.Add($"Year is taken from the {(filled.Split == MisPeriod.Quarter ? "quarters" : "months")}: {Number(year)}.");
            row.Cells[YearCol] = Number(year);
        }
    }

    /// <summary>What a checked row fills (the months, else the quarters, else the year).</summary>
    public static Filled FilledOf(IReadOnlyList<string> cells)
    {
        decimal N(int c) => decimal.Parse(cells[c], Inv);
        if (cells[M1Col].Length > 0) return new(MisPeriod.Month, Enumerable.Range(M1Col, 12).Select(N).ToList());
        if (cells[Q1Col].Length > 0) return new(MisPeriod.Quarter, Enumerable.Range(Q1Col, 4).Select(N).ToList());
        return cells[YearCol].Length > 0 ? new(MisPeriod.Year, [N(YearCol)]) : new(null, []);
    }

    /// <param name="Skipped">Rows with no target (left out).</param>
    public sealed record UploadCheck(IReadOnlyList<string> Columns, string MatchRule, int New, int Changed, int Unchanged, int Skipped, int Errors,
        IReadOnlyList<SheetRow> Rows);

    /// <param name="Saved">False when nothing was saved (rows with errors, or nothing to change); the check says why.</param>
    public sealed record UploadApplied(bool Saved, string Message, int Added, int Updated, UploadCheck Check);

    public static string ResultOf(SheetRowContext r) =>
        r.Errors.Count > 0 ? "error"
        : FilledOf(r.Cells).Split is null ? "skipped"
        : r.Current is null ? "new"
        : Changed(r).Count == 0 ? "same" : "changed";

    private static List<string> Changed(SheetRowContext r) =>
        r.Current is null ? []
        : Enumerable.Range(YearCol, M1Col + 12 - YearCol)
            .Where(c => !string.Equals(r.Cells[c], c < r.Current.Length ? r.Current[c] ?? "" : "", StringComparison.Ordinal))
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

    /// <summary>Every stored target (all the years), what the rows are compared with.</summary>
    internal const string AllTargetsSql = "SELECT IndicatorId, FyStart, StateCode, PeriodType, PeriodNo, Target FROM dbo.MisTargets;";

    /// <summary>Reads and checks the uploaded file; the rows, or what is wrong with the file.</summary>
    public static async Task<(List<SheetRowContext>? Rows, string? Error)> CheckAsync(ISqlExecutor db, Microsoft.AspNetCore.Http.IFormFile? file,
        IReadOnlyList<MisStore.IndicatorRow> allowed, CancellationToken ct)
    {
        var (sheet, error) = await MasterSheet.ReadAsync(file, ct);
        if (error is not null) return (null, error);
        var targets = await db.QuerySqlAsync<MisStore.TargetRow>(AllTargetsSql, null, ct);
        var byCode = allowed.GroupBy(i => i.Code, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var (_, rows, checkError) = MasterSheet.Check(Spec, sheet!, Current(allowed, targets), r => Validate(r, byCode));
        return checkError is not null ? (null, checkError) : (rows, null);
    }

    /// <summary>The statement that saves the new and changed rows (one transaction).</summary>
    public static string ApplySql(IEnumerable<SheetRowContext> rows, IReadOnlyList<MisStore.IndicatorRow> allowed)
    {
        var byCode = allowed.GroupBy(i => i.Code, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var sql = new System.Text.StringBuilder("SET XACT_ABORT ON; BEGIN TRAN; ");
        foreach (var r in rows)
        {
            var ind = byCode[r.Cells[CodeCol]];
            var filled = FilledOf(r.Cells);
            sql.Append(MisTargetsController.TargetRowsSql(ind.IndicatorId, FyOf(r.Cells[FyCol])!.Value, r.Cells[StateCol], filled.Split!, filled.Values,
                MisAggregates.Of(ind)));
        }
        return sql.Append("COMMIT;").ToString();
    }

    /// <summary>Checks the file again and saves it: every row, or none while any row has an error.</summary>
    public static async Task<(UploadApplied? Result, string? Error)> ApplyAsync(ISqlExecutor db, Microsoft.AspNetCore.Http.IFormFile? file,
        IReadOnlyList<MisStore.IndicatorRow> allowed, string by, ILogger log, CancellationToken ct)
    {
        await using var _ = await db.LockAsync("mis-targets-upload", ct);
        var (rows, error) = await CheckAsync(db, file, allowed, ct);
        if (error is not null) return (null, error);
        var check = Report(rows!);
        if (check.Errors > 0)
            return (new UploadApplied(false, $"Nothing was saved: {check.Errors} row(s) have errors. Please correct them and upload the file again.", 0, 0, check), null);
        var save = rows!.Where(r => ResultOf(r) is "new" or "changed").ToList();
        if (save.Count == 0) return (new UploadApplied(false, "Nothing to change: the file has the targets already set.", 0, 0, check), null);
        await db.ExecuteSqlAsync(ApplySql(save, allowed), new { By = MisMeetings.Cut(by, 50) }, ct);
        log.LogInformation("MIS targets upload by {By}: {New} new and {Changed} changed target(s) saved", by, check.New, check.Changed);
        return (new UploadApplied(true, $"{check.New} added, {check.Changed} updated.", check.New, check.Changed, check), null);
    }
}
