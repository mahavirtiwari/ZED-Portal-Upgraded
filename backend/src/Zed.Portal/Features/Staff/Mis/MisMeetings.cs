using System.Data.Common;
using System.Globalization;
using System.Text;
using Zed.Core.Data;
using Zed.Core.Mis;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-05 (MoM / ATR, migration 0141): the MIS module's review meetings and their action items. A meeting has a date, a title,
/// its attendees and notes; each action item an agenda point, the action, one or more owners (dbo.MisOwners), a deadline, the
/// Action Taken Report and its status (Open, In progress, Closed; overdue = not closed and the deadline has passed). The Admin and
/// anyone with "Edit targets" edit everything (<see cref="MisMeetingsController"/>); an owner writes the ATR and status of its own
/// items (My Targets, or the monthly e-mail link of an owner without a login). Everything is read at once (a year is a few hundred
/// items) and filtered on the page.
/// </summary>
public static class MisMeetings
{
    public const string Open = "Open";
    public const string InProgress = "InProgress";
    public const string Closed = "Closed";
    public static readonly IReadOnlyList<string> Statuses = [Open, InProgress, Closed];

    public sealed class MeetingRow
    {
        public int MeetingId { get; init; }
        public DateTime MeetingDate { get; init; }
        public string Title { get; init; } = "";
        public string? Attendees { get; init; }
        public string? Notes { get; init; }
        public string? CreatedBy { get; init; }
        public DateTime CreatedOn { get; init; }
        public string? UpdatedBy { get; init; }
        public DateTime? UpdatedOn { get; init; }
    }

    public sealed class ActionRow
    {
        public int ActionId { get; init; }
        public int MeetingId { get; init; }
        public int SortOrder { get; init; }
        public string Agenda { get; init; } = "";
        public string ActionText { get; init; } = "";
        public DateTime? Deadline { get; init; }
        public string? Atr { get; init; }
        public string Status { get; init; } = Open;
        public DateTime? ClosedOn { get; init; }
        public string? AtrBy { get; init; }
        public string? AtrByName { get; init; }
        public DateTime? AtrOn { get; init; }

        /// <summary>2026-12-09 (migration 0155): the indicator the item is about (optional).</summary>
        public int? IndicatorId { get; init; }
    }

    public sealed class ActionOwnerRow
    {
        public int ActionId { get; init; }
        public int OwnerId { get; init; }
    }

    public const string MeetingsSql =
        "SELECT MeetingId, MeetingDate, Title, Attendees, Notes, CreatedBy, CreatedOn, UpdatedBy, UpdatedOn FROM dbo.MisMeetings ORDER BY MeetingDate DESC, MeetingId DESC;";

    public const string ActionsSql =
        "SELECT ActionId, MeetingId, SortOrder, Agenda, ActionText, Deadline, Atr, Status, ClosedOn, AtrBy, AtrByName, AtrOn, IndicatorId FROM dbo.MisActions " +
        "ORDER BY MeetingId, SortOrder, ActionId;";

    public const string ActionOwnersSql = "SELECT ActionId, OwnerId FROM dbo.MisActionOwners;";

    internal const string InsertMeetingSql =
        "INSERT INTO dbo.MisMeetings (MeetingDate, Title, Attendees, Notes, CreatedBy) VALUES (@MeetingDate, @Title, @Attendees, @Notes, @By); " +
        "SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;";

    internal const string UpdateMeetingSql =
        "UPDATE dbo.MisMeetings SET MeetingDate = @MeetingDate, Title = @Title, Attendees = @Attendees, Notes = @Notes, UpdatedBy = @By, UpdatedOn = SYSDATETIME() " +
        "WHERE MeetingId = @MeetingId;";

    internal const string DeleteMeetingSql =
        "SET XACT_ABORT ON; BEGIN TRAN; DELETE O FROM dbo.MisActionOwners O INNER JOIN dbo.MisActions A ON A.ActionId = O.ActionId WHERE A.MeetingId = @MeetingId; " +
        "DELETE FROM dbo.MisActions WHERE MeetingId = @MeetingId; DELETE FROM dbo.MisMeetings WHERE MeetingId = @MeetingId; COMMIT;";

    internal const string InsertActionPrefix = "SET XACT_ABORT ON; BEGIN TRAN; INSERT INTO dbo.MisActions";
    internal const string UpdateActionPrefix = "SET XACT_ABORT ON; BEGIN TRAN; UPDATE dbo.MisActions";

    internal const string DeleteActionSql =
        "SET XACT_ABORT ON; BEGIN TRAN; DELETE FROM dbo.MisActionOwners WHERE ActionId = @ActionId; DELETE FROM dbo.MisActions WHERE ActionId = @ActionId; COMMIT;";

    /// <summary>Closed keeps the first closing time; another status clears it.</summary>
    private const string ClosedOnSet = "ClosedOn = CASE WHEN @Status = 'Closed' THEN ISNULL(ClosedOn, SYSDATETIME()) ELSE NULL END";

    /// <summary>The owner's (or an editor's) Action Taken Report and status of one item.</summary>
    internal const string SaveAtrSql =
        "UPDATE dbo.MisActions SET Atr = @Atr, Status = @Status, " + ClosedOnSet + ", AtrBy = @By, AtrByName = @ByName, AtrOn = SYSDATETIME(), " +
        "UpdatedBy = @By, UpdatedOn = SYSDATETIME() WHERE ActionId = @ActionId;";

    public sealed record All(IReadOnlyList<MeetingRow> Meetings, IReadOnlyList<ActionRow> Actions, IReadOnlyList<ActionOwnerRow> Owners);

    /// <summary>Every meeting, item and item owner; none when 0141 is not applied yet (logged).</summary>
    public static async Task<All> ReadAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return new All(await db.QuerySqlAsync<MeetingRow>(MeetingsSql, null, ct), await db.QuerySqlAsync<ActionRow>(ActionsSql, null, ct),
                await db.QuerySqlAsync<ActionOwnerRow>(ActionOwnersSql, null, ct));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "MIS meetings not read (is migration 0141 applied?)");
            return new All([], [], []);
        }
    }

    public sealed record OwnerRef(int OwnerId, string Name);

    /// <param name="Overdue">Not closed and the deadline is before today.</param>
    /// <param name="IndicatorId">2026-12-09: the indicator the item is about (its latest figure: the page's figures).</param>
    public sealed record ActionView(int ActionId, int MeetingId, int SortOrder, string Agenda, string Action, DateTime? Deadline, string? Atr, string Status,
        bool Overdue, DateTime? ClosedOn, string? AtrBy, string? AtrByName, DateTime? AtrOn, IReadOnlyList<OwnerRef> Owners, int? IndicatorId = null);

    /// <summary>
    /// 2026-12-09: an indicator's latest figure on an action item linked to it: the current financial year to date, for the viewer's
    /// states (target, achieved, % and status as on the scorecard).
    /// </summary>
    public sealed record IndicatorFigure(int IndicatorId, string Name, string Unit, string Direction, string Period, decimal? Target, decimal? Achieved,
        decimal? Percent, string? Rag, bool Unavailable);

    /// <summary>An item linked to an indicator that is not closed yet, with its meeting (the scorecard's "open actions").</summary>
    public sealed record OpenActionView(ActionView Item, DateTime MeetingDate, string MeetingTitle);

    /// <summary>The items not closed, per indicator linked to (the open ones by deadline).</summary>
    public static IReadOnlyList<OpenActionView> OpenLinked(All all, IReadOnlyList<MisStore.OwnerRow> owners, IReadOnlyCollection<int> indicators, DateTime today)
    {
        var names = owners.ToDictionary(o => o.OwnerId);
        var meetings = all.Meetings.ToDictionary(m => m.MeetingId);
        return all.Actions.Where(a => a.Status != Closed && a.IndicatorId is { } i && indicators.Contains(i) && meetings.ContainsKey(a.MeetingId))
            .OrderBy(a => a.Deadline ?? DateTime.MaxValue).ThenBy(a => a.ActionId)
            .Select(a => new OpenActionView(View(a, all.Owners, names, today), meetings[a.MeetingId].MeetingDate, meetings[a.MeetingId].Title)).ToList();
    }

    public sealed record MeetingView(int MeetingId, DateTime MeetingDate, string Title, string? Attendees, string? Notes, string? UpdatedBy, DateTime? UpdatedOn,
        IReadOnlyList<ActionView> Actions);

    /// <summary>An item of an owner, with its meeting (My Targets and the e-mail link).</summary>
    public sealed record MyActionView(ActionView Item, DateTime MeetingDate, string MeetingTitle);

    public static bool IsOverdue(ActionRow a, DateTime today) => a.Status != Closed && a.Deadline is { } d && d.Date < today.Date;

    public static ActionView View(ActionRow a, IEnumerable<ActionOwnerRow> owners, IReadOnlyDictionary<int, MisStore.OwnerRow> names, DateTime today) =>
        new(a.ActionId, a.MeetingId, a.SortOrder, a.Agenda, a.ActionText, a.Deadline, a.Atr, a.Status, IsOverdue(a, today), a.ClosedOn, a.AtrBy, a.AtrByName, a.AtrOn,
            owners.Where(o => o.ActionId == a.ActionId).Select(o => new OwnerRef(o.OwnerId, names.TryGetValue(o.OwnerId, out var n) ? n.Name : "#" + o.OwnerId))
                .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList(), a.IndicatorId);

    public static IReadOnlyList<MeetingView> Views(All all, IReadOnlyList<MisStore.OwnerRow> owners, DateTime today)
    {
        var names = owners.ToDictionary(o => o.OwnerId);
        return all.Meetings.Select(m => new MeetingView(m.MeetingId, m.MeetingDate, m.Title, m.Attendees, m.Notes, m.UpdatedBy ?? m.CreatedBy, m.UpdatedOn ?? m.CreatedOn,
            all.Actions.Where(a => a.MeetingId == m.MeetingId).OrderBy(a => a.SortOrder).ThenBy(a => a.ActionId)
                .Select(a => View(a, all.Owners, names, today)).ToList())).ToList();
    }

    /// <summary>The items of one owner (the open ones first, then by deadline).</summary>
    public static IReadOnlyList<MyActionView> Mine(All all, IReadOnlyList<MisStore.OwnerRow> owners, int ownerId, DateTime today)
    {
        var names = owners.ToDictionary(o => o.OwnerId);
        var meetings = all.Meetings.ToDictionary(m => m.MeetingId);
        var mine = all.Owners.Where(o => o.OwnerId == ownerId).Select(o => o.ActionId).ToHashSet();
        return all.Actions.Where(a => mine.Contains(a.ActionId) && meetings.ContainsKey(a.MeetingId))
            .OrderBy(a => a.Status == Closed ? 1 : 0).ThenBy(a => a.Deadline ?? DateTime.MaxValue).ThenBy(a => a.ActionId)
            .Select(a => new MyActionView(View(a, all.Owners, names, today), meetings[a.MeetingId].MeetingDate, meetings[a.MeetingId].Title)).ToList();
    }

    // ------------------------------------------------------------------ checks

    public sealed record MeetingRequest(DateTime? MeetingDate, string? Title, string? Attendees, string? Notes);

    public sealed record ActionRequest(string? Agenda, string? Action, List<int>? OwnerIds, DateTime? Deadline, string? Atr, string? Status, int SortOrder = 0,
        int? IndicatorId = null);

    public sealed record AtrRequest(string? Atr, string? Status);

    internal sealed record MeetingValues(DateTime MeetingDate, string Title, string? Attendees, string? Notes);

    internal sealed record ActionValues(string Agenda, string Action, IReadOnlyList<int> OwnerIds, DateTime? Deadline, string? Atr, string Status, int SortOrder,
        int? IndicatorId = null);

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>A status of the page ("Open", "InProgress" / "In progress", "Closed"), else null.</summary>
    public static string? StatusOf(string? value)
    {
        var v = Blank(value)?.Replace(" ", "", StringComparison.Ordinal);
        return Statuses.FirstOrDefault(s => string.Equals(s, v, StringComparison.OrdinalIgnoreCase));
    }

    internal static (MeetingValues? Values, string? Problem) Validate(MeetingRequest req, DateTime today)
    {
        if (req.MeetingDate is not { } date || date.Year < 2000) return (null, "Please enter the meeting's date.");
        if (date.Date > today.Date.AddYears(1)) return (null, "The meeting's date is too far ahead.");
        var title = Blank(req.Title);
        if (title is null || title.Length > 200) return (null, "Please enter the meeting's title (at most 200 characters).");
        if (Blank(req.Attendees) is { Length: > 2000 }) return (null, "The attendees can have at most 2000 characters.");
        if (Blank(req.Notes) is { Length: > 4000 }) return (null, "The notes can have at most 4000 characters.");
        return (new MeetingValues(date.Date, title, Blank(req.Attendees), Blank(req.Notes)), null);
    }

    /// <param name="indicators">The indicators an item may be linked to (null: not checked); one already linked may stay when switched off.</param>
    /// <param name="currentIndicator">The item's indicator now.</param>
    internal static (ActionValues? Values, string? Problem) Validate(ActionRequest req, IReadOnlyList<MisStore.OwnerRow> owners, IReadOnlyCollection<int> current,
        IReadOnlyList<MisStore.IndicatorRow>? indicators = null, int? currentIndicator = null)
    {
        var agenda = Blank(req.Agenda);
        var action = Blank(req.Action);
        if (agenda is null || agenda.Length > 1000) return (null, "Please enter the agenda point (at most 1000 characters).");
        if (action is null || action.Length > 2000) return (null, "Please enter the action (at most 2000 characters).");
        var ids = (req.OwnerIds ?? []).Distinct().ToList();
        if (ids.Count == 0) return (null, "Please choose at least one owner.");
        // An owner switched off later stays on the items it already had; a new one must be active.
        if (ids.Any(i => !owners.Any(o => o.OwnerId == i && (o.IsActive || current.Contains(i))))) return (null, "Please choose the owners from the list.");
        if (req.Deadline is { Year: < 2000 }) return (null, "Please enter a valid deadline.");
        if (Blank(req.Atr) is { Length: > 4000 }) return (null, "The Action Taken Report can have at most 4000 characters.");
        var status = req.Status is null ? Open : StatusOf(req.Status);
        if (status is null) return (null, "Please choose the status: Open, In progress or Closed.");
        if (req.SortOrder is < 0 or > 9999) return (null, "The order must be 0 to 9999.");
        var indicator = req.IndicatorId is > 0 ? req.IndicatorId : null;
        if (indicator is { } ind && indicators is not null && !indicators.Any(i => i.IndicatorId == ind && (i.IsActive || ind == currentIndicator)))
            return (null, "Please choose the indicator from the list.");
        return (new ActionValues(agenda, action, ids, req.Deadline?.Date, Blank(req.Atr), status, req.SortOrder, indicator), null);
    }

    internal static (string? Atr, string? Status, string? Problem) Validate(AtrRequest req)
    {
        var atr = Blank(req.Atr);
        if (atr is { Length: > 4000 }) return (null, null, "The Action Taken Report can have at most 4000 characters.");
        var status = StatusOf(req.Status);
        if (status is null) return (null, null, "Please choose the status: Open, In progress or Closed.");
        if (status == Closed && atr is null) return (null, null, "Please write the Action Taken Report before closing the item.");
        return (atr, status, null);
    }

    /// <summary>The statement that saves an item and replaces its owners (checked numbers, written as literals).</summary>
    internal static string SaveActionSql(int? actionId, IReadOnlyList<int> owners)
    {
        var inv = CultureInfo.InvariantCulture;
        var sql = new StringBuilder();
        if (actionId is null)
            sql.Append(InsertActionPrefix).Append(" (MeetingId, SortOrder, Agenda, ActionText, Deadline, Atr, Status, ClosedOn, AtrBy, AtrByName, AtrOn, CreatedBy, IndicatorId) ")
                .Append("VALUES (@MeetingId, @SortOrder, @Agenda, @ActionText, @Deadline, @Atr, @Status, CASE WHEN @Status = 'Closed' THEN SYSDATETIME() END, ")
                .Append("CASE WHEN @Atr IS NOT NULL THEN @By END, CASE WHEN @Atr IS NOT NULL THEN @ByName END, CASE WHEN @Atr IS NOT NULL THEN SYSDATETIME() END, @By, @IndicatorId); ")
                .Append("DECLARE @Id int = SCOPE_IDENTITY(); ");
        else
            sql.Append(UpdateActionPrefix).Append(" SET SortOrder = @SortOrder, Agenda = @Agenda, ActionText = @ActionText, Deadline = @Deadline, IndicatorId = @IndicatorId, ")
                .Append("AtrBy = CASE WHEN ISNULL(Atr, N'') <> ISNULL(@Atr, N'') THEN @By ELSE AtrBy END, ")
                .Append("AtrByName = CASE WHEN ISNULL(Atr, N'') <> ISNULL(@Atr, N'') THEN @ByName ELSE AtrByName END, ")
                .Append("AtrOn = CASE WHEN ISNULL(Atr, N'') <> ISNULL(@Atr, N'') THEN SYSDATETIME() ELSE AtrOn END, ")
                .Append("Atr = @Atr, Status = @Status, ").Append(ClosedOnSet).Append(", UpdatedBy = @By, UpdatedOn = SYSDATETIME() WHERE ActionId = @ActionId; ")
                .Append("DECLARE @Id int = @ActionId; DELETE FROM dbo.MisActionOwners WHERE ActionId = @Id; ");
        sql.Append("INSERT INTO dbo.MisActionOwners (ActionId, OwnerId) VALUES ")
            .Append(string.Join(", ", owners.Select(o => $"(@Id, {o.ToString(inv)})")))
            .Append("; COMMIT; SELECT @Id AS Id;");
        return sql.ToString();
    }

    public static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}
