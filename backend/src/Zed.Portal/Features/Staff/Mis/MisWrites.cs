using System.Globalization;
using System.Security.Cryptography;
using Zed.Core.Data;
using Zed.Core.Mis;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-03 (approved MIS module): the owner-entered values and the monthly notes, saved by the owner (My Targets) or, for an
/// owner (with or without a login), by someone with "Edit targets" (MIS Targets; the record keeps who entered it, "on behalf").
/// A value of a month that is frozen (its snapshot taken) is not changed any more; a month after the current one is refused.
/// </summary>
public static class MisWrites
{
    public const string ProofFolder = "Uploads/MisProofs";
    public const long ProofMaxBytes = 5 * 1024 * 1024;

    /// <summary>The proof's types (as the other uploads of the staff pages): PDF, JPG, PNG.</summary>
    public static readonly MasterUploads.FileType[] ProofTypes = MasterUploads.DocumentTypes.Where(t => t.Extension is ".pdf" or ".jpg" or ".png").ToArray();

    internal const string SaveEntrySql =
        "MERGE dbo.MisEntries AS T USING (SELECT @IndicatorId AS IndicatorId, @MonthStart AS MonthStart, @StateCode AS StateCode) AS S " +
        "ON T.IndicatorId = S.IndicatorId AND T.MonthStart = S.MonthStart AND T.StateCode = S.StateCode " +
        "WHEN MATCHED THEN UPDATE SET Achieved = @Achieved, Remark = @Remark, ProofPath = COALESCE(@ProofPath, T.ProofPath), " +
        "ProofName = COALESCE(@ProofName, T.ProofName), EnteredBy = @EnteredBy, EnteredByName = @EnteredByName, OnBehalf = @OnBehalf, EnteredOn = SYSDATETIME() " +
        "WHEN NOT MATCHED THEN INSERT (IndicatorId, MonthStart, StateCode, Achieved, Remark, ProofPath, ProofName, EnteredBy, EnteredByName, OnBehalf) " +
        "VALUES (@IndicatorId, @MonthStart, @StateCode, @Achieved, @Remark, @ProofPath, @ProofName, @EnteredBy, @EnteredByName, @OnBehalf);";

    internal const string DeleteEntrySql =
        "DELETE FROM dbo.MisEntries WHERE IndicatorId = @IndicatorId AND MonthStart = @MonthStart AND StateCode = @StateCode;";

    internal const string SaveNoteSql =
        "MERGE dbo.MisNotes AS T USING (SELECT @IndicatorId AS IndicatorId, @MonthStart AS MonthStart) AS S " +
        "ON T.IndicatorId = S.IndicatorId AND T.MonthStart = S.MonthStart " +
        "WHEN MATCHED THEN UPDATE SET Note = @Note, Action = @Action, EnteredBy = @EnteredBy, EnteredByName = @EnteredByName, OnBehalf = @OnBehalf, EnteredOn = SYSDATETIME() " +
        "WHEN NOT MATCHED THEN INSERT (IndicatorId, MonthStart, Note, Action, EnteredBy, EnteredByName, OnBehalf) " +
        "VALUES (@IndicatorId, @MonthStart, @Note, @Action, @EnteredBy, @EnteredByName, @OnBehalf);";

    internal const string EntrySql =
        "SELECT EntryId, IndicatorId, MonthStart, StateCode, Achieved, Remark, ProofPath, ProofName, EnteredBy, EnteredByName, OnBehalf, EnteredOn " +
        "FROM dbo.MisEntries WHERE EntryId = @EntryId;";

    internal const string IndicatorEntriesSql =
        "SELECT EntryId, IndicatorId, MonthStart, StateCode, Achieved, Remark, ProofPath, ProofName, EnteredBy, EnteredByName, OnBehalf, EnteredOn " +
        "FROM dbo.MisEntries WHERE IndicatorId = @IndicatorId AND MonthStart >= @From AND MonthStart < @To ORDER BY MonthStart, StateCode;";

    internal const string IndicatorNotesSql =
        "SELECT NoteId, IndicatorId, MonthStart, Note, Action, EnteredBy, EnteredByName, OnBehalf, EnteredOn " +
        "FROM dbo.MisNotes WHERE IndicatorId = @IndicatorId AND MonthStart >= @From AND MonthStart < @To ORDER BY MonthStart;";

    /// <summary>The value the page sends (multipart form: the proof is optional).</summary>
    public sealed class EntryForm
    {
        /// <summary>"yyyy-MM".</summary>
        public string? Month { get; set; }
        public string? StateCode { get; set; }
        public decimal? Achieved { get; set; }
        public string? Remark { get; set; }
        public IFormFile? Proof { get; set; }
    }

    public sealed record NoteRequest(string? Month, string? Note, string? Action);

    /// <summary>An entry as the pages show it (no stored path: the proof opens through its own link).</summary>
    public sealed record EntryView(int EntryId, DateTime MonthStart, string StateCode, decimal Achieved, string? Remark, string? ProofName, string EnteredBy,
        string? EnteredByName, bool OnBehalf, DateTime EnteredOn, bool Frozen);

    public sealed record NoteView(int NoteId, int IndicatorId, DateTime MonthStart, string Note, string? Action, string EnteredBy, string? EnteredByName, bool OnBehalf,
        DateTime EnteredOn);

    public static EntryView View(MisStore.EntryRow e, IReadOnlySet<DateTime> frozen) =>
        new(e.EntryId, e.MonthStart, e.StateCode, e.Achieved, e.Remark, e.ProofName, e.EnteredBy, e.EnteredByName, e.OnBehalf, e.EnteredOn, frozen.Contains(e.MonthStart.Date));

    public static NoteView View(MisStore.NoteRow n) => new(n.NoteId, n.IndicatorId, n.MonthStart, n.Note, n.Action, n.EnteredBy, n.EnteredByName, n.OnBehalf, n.EnteredOn);

    /// <summary>"yyyy-MM" → the month's first day; null when not a month.</summary>
    public static DateTime? Month(string? value) =>
        DateTime.TryParseExact(value?.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is >= 2000 and <= 2100 ? d : null;

    /// <summary>The checked state of an entry: "" (national) or a state code of the master, for a state-wise indicator.</summary>
    public static (string? Code, string? Problem) State(MisStore.IndicatorRow ind, string? value)
    {
        var raw = value?.Trim() ?? "";
        if (raw.Length == 0) return ("", null);
        if (ind.TargetScope != MisKinds.State) return (null, "This indicator is national: enter its value for all India.");
        var code = MisMeasures.NormaliseState(raw);
        return code.Length > 0 && StateMaster.ByCode.ContainsKey(code) ? (code, null) : (null, "Please choose the state from the list.");
    }

    /// <summary>The checks shared by entries and notes: an active indicator, a month up to the current one.</summary>
    public static string? MonthProblem(DateTime? month, DateTime today) =>
        month is null ? "Please choose the month."
        : month.Value > MisPeriod.MonthStart(today) ? "A month after the current one cannot be entered yet."
        : null;

    /// <summary>True when the month is frozen, or when the snapshots could not be read (shown read-only then).</summary>
    public static async Task<bool> FrozenAsync(ISqlExecutor db, DateTime month, ILogger log, CancellationToken ct) =>
        await FrozenProblemAsync(db, month, log, ct) is not null;

    /// <summary>
    /// Why the month's values cannot be changed: frozen, or (2026-12-13, code review) the snapshots could not be read, so whether it is
    /// frozen is unknown; null when it may be changed.
    /// </summary>
    public static async Task<string?> FrozenProblemAsync(ISqlExecutor db, DateTime month, ILogger log, CancellationToken ct) =>
        await MisStore.SnapshotsOrNullAsync(db, log, ct) switch
        {
            null => NotCheckedProblem,
            var snapshots when snapshots.Any(s => s.MonthStart.Date == month.Date) => FrozenProblem,
            _ => null,
        };

    public const string FrozenProblem = "This month's figures are frozen (its monthly snapshot was taken): the value cannot be changed any more.";

    public const string NotCheckedProblem = "Whether this month's figures are frozen could not be checked. Please try again in a moment.";

    /// <summary>Saves an owner-entered value (and its proof). Returns the problem, or null when saved.</summary>
    public static async Task<string?> SaveEntryAsync(ISqlExecutor db, string storageRoot, MisStore.IndicatorRow ind, EntryForm form, string by, string? byName,
        bool onBehalf, DateTime today, ILogger log, CancellationToken ct)
    {
        if (ind.Kind != MisKinds.Owner) return "This indicator is counted by the portal: its value cannot be entered.";
        if (!ind.IsActive) return "This indicator is not active.";
        var month = Month(form.Month);
        if (MonthProblem(month, today) is { } mp) return mp;
        var (state, sp) = State(ind, form.StateCode);
        if (sp is not null) return sp;
        if (form.Achieved is not { } achieved || achieved < 0 || achieved > 999_999_999_999m) return "Please enter the achieved number (0 or more).";
        if (achieved != decimal.Round(achieved, 2)) return "Please enter the number with at most 2 decimals.";
        var remark = form.Remark?.Trim();
        if (remark is { Length: > 1000 }) return "The remark can have at most 1000 characters.";
        if (await FrozenProblemAsync(db, month!.Value, log, ct) is { } frozen) return frozen;

        string? path = null, name = null;
        if (form.Proof is { Length: > 0 } file)
        {
            var (type, error) = await MasterUploads.CheckAsync(file, ProofTypes, ProofMaxBytes, ct);
            if (error is not null) return "The proof: " + char.ToLowerInvariant(error[0]) + error[1..];
            var folder = $"{ProofFolder}/{ind.IndicatorId.ToString(CultureInfo.InvariantCulture)}";
            var fileName = $"{month:yyyyMM}_{(state!.Length == 0 ? "IN" : state)}_{DateTime.Now:yyyyMMddHHmmss}_{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}{type!.Extension}";
            await MasterUploads.SaveAsync(file, storageRoot, folder, fileName, ct);
            path = $"{folder}/{fileName}";
            name = Path.GetFileName(file.FileName) is { Length: > 0 } original ? (original.Length > 200 ? original[^200..] : original) : fileName;
        }
        await db.ExecuteSqlAsync(SaveEntrySql, new
        {
            ind.IndicatorId, MonthStart = month.Value, StateCode = state!, Achieved = achieved, Remark = string.IsNullOrEmpty(remark) ? null : remark,
            ProofPath = path, ProofName = name, EnteredBy = Cut(by, 50), EnteredByName = byName is null ? null : Cut(byName, 150), OnBehalf = onBehalf,
        }, ct);
        log.LogInformation("MIS value of indicator {Indicator} for {Month:yyyy-MM} {State} saved by {By} (on behalf: {OnBehalf})", ind.IndicatorId, month, state, by, onBehalf);
        return null;
    }

    public static async Task<string?> DeleteEntryAsync(ISqlExecutor db, MisStore.IndicatorRow ind, string? monthValue, string? stateValue, string by, DateTime today,
        ILogger log, CancellationToken ct)
    {
        var month = Month(monthValue);
        if (MonthProblem(month, today) is { } mp) return mp;
        var (state, sp) = State(ind, stateValue);
        if (sp is not null) return sp;
        if (await FrozenProblemAsync(db, month!.Value, log, ct) is { } frozen) return frozen;
        await db.ExecuteSqlAsync(DeleteEntrySql, new { ind.IndicatorId, MonthStart = month.Value, StateCode = state! }, ct);
        log.LogInformation("MIS value of indicator {Indicator} for {Month:yyyy-MM} {State} removed by {By}", ind.IndicatorId, month, state, by);
        return null;
    }

    /// <summary>Saves the month's note and action of an indicator (any kind). Returns the problem, or null when saved.</summary>
    public static async Task<string?> SaveNoteAsync(ISqlExecutor db, MisStore.IndicatorRow ind, NoteRequest req, string by, string? byName, bool onBehalf, DateTime today,
        ILogger log, CancellationToken ct)
    {
        var month = Month(req.Month);
        if (MonthProblem(month, today) is { } mp) return mp;
        var note = req.Note?.Trim() ?? "";
        var action = req.Action?.Trim();
        if (note.Length == 0) return "Please write the note.";
        if (note.Length > 2000 || action is { Length: > 2000 }) return "The note and the action can have at most 2000 characters each.";
        await db.ExecuteSqlAsync(SaveNoteSql, new
        {
            ind.IndicatorId, MonthStart = month!.Value, Note = note, Action = string.IsNullOrEmpty(action) ? null : action,
            EnteredBy = Cut(by, 50), EnteredByName = byName is null ? null : Cut(byName, 150), OnBehalf = onBehalf,
        }, ct);
        log.LogInformation("MIS note of indicator {Indicator} for {Month:yyyy-MM} saved by {By}", ind.IndicatorId, month, by);
        return null;
    }

    /// <summary>The stored proof, only inside the proofs folder of the storage root; null otherwise.</summary>
    public static string? Resolve(string root, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        var baseDir = Path.GetFullPath(Path.Combine(root, ProofFolder.Replace('/', Path.DirectorySeparatorChar))) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
    }

    public static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        _ => "image/jpeg",
    };

    /// <summary>A financial year's entries and notes of one indicator, with the frozen months.</summary>
    public sealed record History(IReadOnlyList<EntryView> Entries, IReadOnlyList<NoteView> Notes, IReadOnlyList<DateTime> FrozenMonths);

    public static async Task<History> HistoryAsync(ISqlExecutor db, int indicatorId, int fyStart, ILogger log, CancellationToken ct)
    {
        var period = new MisPeriod(MisPeriod.Year, fyStart, 0);
        var frozen = (await MisStore.SnapshotsAsync(db, log, ct)).Select(s => s.MonthStart.Date).ToHashSet();
        var p = new { IndicatorId = indicatorId, period.From, period.To };
        var entries = await db.QuerySqlAsync<MisStore.EntryRow>(IndicatorEntriesSql, p, ct);
        var notes = await db.QuerySqlAsync<MisStore.NoteRow>(IndicatorNotesSql, p, ct);
        return new History(entries.Select(e => View(e, frozen)).ToList(), notes.Select(View).ToList(),
            frozen.Where(m => m >= period.From && m < period.To).Order().ToList());
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}
