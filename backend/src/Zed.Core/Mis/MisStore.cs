using System.Data.Common;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Mis;

/// <summary>
/// 2026-12-03 (approved MIS module): the MIS tables of migration 0129 (ZEDCS_V2_LIVE), read by the portal and by Zed.Jobs. The
/// writes of the Admin's pages are in the portal (MisTargetsController); the snapshot's are here (<see cref="SaveSnapshotSql"/>).
/// </summary>
public static class MisStore
{
    public sealed class GoalRow
    {
        public int GoalId { get; init; }
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public int SortOrder { get; init; }
        public bool IsActive { get; init; }
    }

    public sealed class IndicatorRow
    {
        public int IndicatorId { get; init; }
        public int GoalId { get; init; }
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public string Kind { get; init; } = "";
        public string? Measure { get; init; }
        public string Unit { get; init; } = "";
        public string TargetScope { get; init; } = "";
        public int? OwnerId { get; init; }
        public decimal GreenAt { get; init; }
        public decimal AmberAt { get; init; }
        public int SortOrder { get; init; }
        public bool IsActive { get; init; }

        /// <summary>2026-12-09 (migration 0155): "Higher" (higher is better) or "Lower" (lower is better).</summary>
        public string Direction { get; init; } = MisRag.Higher;
    }

    public sealed class OwnerRow
    {
        public int OwnerId { get; init; }
        public string? UserId { get; init; }
        public string Name { get; init; } = "";
        public string? Designation { get; init; }
        public string? Email { get; init; }
        public string? MobileNo { get; init; }
        public bool IsActive { get; init; }
    }

    public sealed class TargetRow
    {
        public int IndicatorId { get; init; }
        public short FyStart { get; init; }
        public string StateCode { get; init; } = "";
        public string PeriodType { get; init; } = "";
        public byte PeriodNo { get; init; }
        public decimal Target { get; init; }
    }

    public sealed class EntryRow
    {
        public int EntryId { get; init; }
        public int IndicatorId { get; init; }
        public DateTime MonthStart { get; init; }
        public string StateCode { get; init; } = "";
        public decimal Achieved { get; init; }
        public string? Remark { get; init; }
        public string? ProofPath { get; init; }
        public string? ProofName { get; init; }
        public string EnteredBy { get; init; } = "";
        public string? EnteredByName { get; init; }
        public bool OnBehalf { get; init; }
        public DateTime EnteredOn { get; init; }
    }

    public sealed class NoteRow
    {
        public int NoteId { get; init; }
        public int IndicatorId { get; init; }
        public DateTime MonthStart { get; init; }
        public string Note { get; init; } = "";
        public string? Action { get; init; }
        public string EnteredBy { get; init; } = "";
        public string? EnteredByName { get; init; }
        public bool OnBehalf { get; init; }
        public DateTime EnteredOn { get; init; }
    }

    public sealed class SnapshotRow
    {
        public int SnapshotId { get; init; }
        public DateTime MonthStart { get; init; }
        public DateTime FrozenOn { get; init; }
        public string FrozenBy { get; init; } = "";
        public DateTime? MailedOn { get; init; }
    }

    public sealed class SnapshotValueRow
    {
        public int SnapshotId { get; init; }
        public int IndicatorId { get; init; }
        public string StateCode { get; init; } = "";
        public decimal Achieved { get; init; }
        public decimal? Target { get; init; }

        /// <summary>2026-12-09 (migration 0155): a ratio's frozen denominator (<see cref="MisCount.Base"/>); null for a total.</summary>
        public decimal? Base { get; init; }
    }

    public const string GoalsSql = "SELECT GoalId, Code, Name, SortOrder, IsActive FROM dbo.MisGoals ORDER BY SortOrder, Name;";

    public const string IndicatorsSql =
        "SELECT IndicatorId, GoalId, Code, Name, Kind, Measure, Unit, TargetScope, OwnerId, GreenAt, AmberAt, SortOrder, IsActive, Direction " +
        "FROM dbo.MisIndicators ORDER BY SortOrder, Name;";

    public const string OwnersSql = "SELECT OwnerId, UserId, Name, Designation, Email, MobileNo, IsActive FROM dbo.MisOwners ORDER BY Name;";

    public const string TargetsSql =
        "SELECT IndicatorId, FyStart, StateCode, PeriodType, PeriodNo, Target FROM dbo.MisTargets WHERE FyStart = @FyStart;";

    public const string EntriesSql =
        "SELECT EntryId, IndicatorId, MonthStart, StateCode, Achieved, Remark, ProofPath, ProofName, EnteredBy, EnteredByName, OnBehalf, EnteredOn " +
        "FROM dbo.MisEntries WHERE MonthStart >= @From AND MonthStart < @To;";

    /// <summary>Each indicator's latest note (by month) up to @To (exclusive).</summary>
    public const string LatestNotesSql =
        "SELECT NoteId, IndicatorId, MonthStart, Note, Action, EnteredBy, EnteredByName, OnBehalf, EnteredOn FROM (" +
        "SELECT N.*, ROW_NUMBER() OVER (PARTITION BY N.IndicatorId ORDER BY N.MonthStart DESC, N.NoteId DESC) AS Rn FROM dbo.MisNotes N WHERE N.MonthStart < @To" +
        ") X WHERE X.Rn = 1;";

    public const string NotesSql =
        "SELECT NoteId, IndicatorId, MonthStart, Note, Action, EnteredBy, EnteredByName, OnBehalf, EnteredOn FROM dbo.MisNotes " +
        "WHERE MonthStart >= @From AND MonthStart < @To;";

    public const string SnapshotsSql = "SELECT SnapshotId, MonthStart, FrozenOn, FrozenBy, MailedOn FROM dbo.MisSnapshots ORDER BY MonthStart;";

    public const string SnapshotValuesSql =
        "SELECT V.SnapshotId, V.IndicatorId, V.StateCode, V.Achieved, V.Target, V.Base FROM dbo.MisSnapshotValues V " +
        "INNER JOIN dbo.MisSnapshots S ON S.SnapshotId = V.SnapshotId WHERE S.MonthStart >= @From AND S.MonthStart < @To;";

    public const string MarkMailedSql = "UPDATE dbo.MisSnapshots SET MailedOn = SYSDATETIME() WHERE SnapshotId = @SnapshotId AND MailedOn IS NULL;";

    /// <summary>The goals, indicators and owners (everything, the inactive ones too).</summary>
    public sealed record Definitions(IReadOnlyList<GoalRow> Goals, IReadOnlyList<IndicatorRow> Indicators, IReadOnlyList<OwnerRow> Owners);

    public static async Task<Definitions> DefinitionsAsync(ISqlExecutor db, CancellationToken ct) => new(
        await db.QuerySqlAsync<GoalRow>(GoalsSql, null, ct),
        await db.QuerySqlAsync<IndicatorRow>(IndicatorsSql, null, ct),
        await db.QuerySqlAsync<OwnerRow>(OwnersSql, null, ct));

    /// <summary>The targets of the financial years of a range of months.</summary>
    public static async Task<IReadOnlyList<TargetRow>> TargetsAsync(ISqlExecutor db, IEnumerable<int> fyStarts, CancellationToken ct)
    {
        var all = new List<TargetRow>();
        foreach (var fy in fyStarts.Distinct()) all.AddRange(await db.QuerySqlAsync<TargetRow>(TargetsSql, new { FyStart = (short)fy }, ct));
        return all;
    }

    /// <summary>
    /// The snapshot of a month and its values in one batch, all or nothing (XACT_ABORT). The values are numbers and state codes
    /// this code made (checked digits), written as literals: one statement whatever the number of rows. The header's unique month
    /// refuses a second snapshot of the month (error 2627/2601).
    /// </summary>
    public static string SaveSnapshotSql(IReadOnlyList<SnapshotValueRow> values)
    {
        var sql = new StringBuilder("SET XACT_ABORT ON; BEGIN TRAN; ")
            .Append("INSERT INTO dbo.MisSnapshots (MonthStart, FrozenBy) VALUES (@MonthStart, @FrozenBy); ")
            .Append("DECLARE @Id int = SCOPE_IDENTITY(); ");
        foreach (var chunk in values.Chunk(900))
        {
            sql.Append("INSERT INTO dbo.MisSnapshotValues (SnapshotId, IndicatorId, StateCode, Achieved, Target, Base) VALUES ");
            sql.Append(string.Join(", ", chunk.Select(v =>
                $"(@Id, {v.IndicatorId.ToString(CultureInfo.InvariantCulture)}, '{SafeState(v.StateCode)}', {Number(v.Achieved)}, " +
                $"{(v.Target is { } t ? Number(t) : "NULL")}, {(v.Base is { } b ? Number(b) : "NULL")})")));
            sql.Append("; ");
        }
        return sql.Append("COMMIT; SELECT @Id AS SnapshotId;").ToString();
    }

    private static string Number(decimal d) => decimal.Round(d, 2).ToString("0.##", CultureInfo.InvariantCulture);

    private static string SafeState(string code) =>
        code.Length == 0 ? "" : code.Length <= 10 && code.All(char.IsAsciiDigit) ? code : throw new ArgumentException("Not a state code.", nameof(code));

    public sealed class IdRow
    {
        public int SnapshotId { get; init; }
    }

    /// <summary>The settings of the module (dbo.V4Settings).</summary>
    public const string MonthlyMailKey = "Mis.MonthlyMail";
    public const string FreezeDayKey = "Mis.FreezeDay";

    /// <summary>The day of the next month from which the job freezes a month (1–28; none or not a number = 1).</summary>
    public static int FreezeDay(string? value) => int.TryParse(value, out var d) && d is >= 1 and <= 28 ? d : 1;

    public static bool MonthlyMail(string? value) => value?.Trim() == "1";

    /// <summary>The snapshots, or none when 0129 is not applied yet (logged).</summary>
    public static async Task<IReadOnlyList<SnapshotRow>> SnapshotsAsync(ISqlExecutor db, ILogger log, CancellationToken ct) =>
        await SnapshotsOrNullAsync(db, log, ct) ?? [];

    /// <summary>
    /// The snapshots, or null when they could not be read (logged). 2026-12-13 (code review): a write must not treat an unread list as
    /// "nothing frozen", so the write paths refuse on null instead.
    /// </summary>
    public static async Task<IReadOnlyList<SnapshotRow>?> SnapshotsOrNullAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return await db.QuerySqlAsync<SnapshotRow>(SnapshotsSql, null, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "MIS snapshots not read (is migration 0129 applied?)");
            return null;
        }
    }
}
