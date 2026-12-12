using System.Data.Common;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Mis;

/// <summary>
/// 2026-12-05 (programme cards, migration 0141): the cards of the MIS dashboard. A card groups several indicators under a goal (its
/// category chip), e.g. "ZED Silver Assessment" with the new applications, onsite scheduled, onsite completed, NC raised, rejected and
/// certified; the card shows its headline indicator's year-to-date achieved against the year-to-date and the annual target, with the
/// status chip from the indicator's RAG limits, and a pick list switches to another of its indicators. An active indicator that is on
/// no card is shown as a card of its own.
/// </summary>
public static class MisCardStore
{
    public sealed class CardRow
    {
        public int CardId { get; init; }
        public int GoalId { get; init; }
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public int? HeadlineIndicatorId { get; init; }
        public int SortOrder { get; init; }
        public bool IsActive { get; init; }
    }

    public sealed class MemberRow
    {
        public int CardId { get; init; }
        public int IndicatorId { get; init; }
        public int SortOrder { get; init; }
    }

    public const string CardsSql = "SELECT CardId, GoalId, Code, Name, HeadlineIndicatorId, SortOrder, IsActive FROM dbo.MisCards ORDER BY SortOrder, Name;";

    public const string MembersSql = "SELECT CardId, IndicatorId, SortOrder FROM dbo.MisCardIndicators ORDER BY CardId, SortOrder, IndicatorId;";

    public sealed record Cards(IReadOnlyList<CardRow> List, IReadOnlyList<MemberRow> Members);

    /// <summary>The cards and their indicators; none when 0141 is not applied yet (logged).</summary>
    public static async Task<Cards> ReadAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return new Cards(await db.QuerySqlAsync<CardRow>(CardsSql, null, ct), await db.QuerySqlAsync<MemberRow>(MembersSql, null, ct));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "MIS cards not read (is migration 0141 applied?)");
            return new Cards([], []);
        }
    }
}

/// <summary>An indicator of a card: its year-to-date figures.</summary>
/// <param name="YtdAchieved">From the financial year's April to the current month (the whole year once it has ended).</param>
/// <param name="YtdTarget">The targets of the same months added up; null when none is set.</param>
/// <param name="AnnualTarget">The year's target; null when none is set.</param>
/// <param name="Rag">Of the year-to-date percentage, by the indicator's RAG limits.</param>
/// <param name="Months">2026-12-12 (approved MIS redesign): the figure of each month of the year, April to March (null after the
/// current month), for the card's month bars.</param>
public sealed record MisCardItem(int IndicatorId, string Code, string Name, string Kind, string Unit, int? OwnerId, string? OwnerName,
    decimal? YtdAchieved, decimal? YtdTarget, decimal? AnnualTarget, decimal? Percent, string? Rag, bool Unavailable, string Direction = MisRag.Higher,
    IReadOnlyList<decimal?>? Months = null);

/// <param name="CardId">Null for an indicator shown as a card of its own.</param>
public sealed record MisCardView(int? CardId, string Code, string Name, int GoalId, string GoalName, int HeadlineIndicatorId, IReadOnlyList<MisCardItem> Items);

public static class MisCards
{
    /// <summary>The months of a financial year counted year to date on <paramref name="today"/>: April up to the current month.</summary>
    public static IReadOnlyList<DateTime> YtdMonths(int fyStart, DateTime today)
    {
        var current = MisPeriod.MonthStart(today);
        return new MisPeriod(MisPeriod.Year, fyStart, 0).Months.Where(m => m <= current).ToList();
    }

    public static MisCardItem Item(MisStore.IndicatorRow ind, IReadOnlyDictionary<int, MisStore.OwnerRow> owners, MisTargetBook targets, MisFigures figures,
        int fyStart, IReadOnlyCollection<string>? scope, DateTime today)
    {
        var system = ind.Kind == MisKinds.System;
        var months = YtdMonths(fyStart, today);
        var achieved = MisAggregates.Over(ind, months.Select(m => figures[ind.IndicatorId, m]).ToList(), scope);
        var ytd = MisAggregates.OverTime(MisAggregates.Of(ind), months.Select(m => targets.For(ind, MisPeriod.OfMonth(m), scope)));
        decimal? ytdTarget = ytd is { } y ? decimal.Round(y, 2) : null;
        var annual = targets.For(ind, new MisPeriod(MisPeriod.Year, fyStart, 0), scope);
        var percent = MisRag.Percent(achieved, ytdTarget);
        var owner = ind.OwnerId is { } oid && owners.TryGetValue(oid, out var o) ? o : null;
        var direction = MisRag.Direction(ind.Direction);
        var current = MisPeriod.MonthStart(today);
        var perMonth = new MisPeriod(MisPeriod.Year, fyStart, 0).Months
            .Select(m => m <= current ? MisAggregates.Over(ind, [figures[ind.IndicatorId, m]], scope) : null).ToList();
        return new MisCardItem(ind.IndicatorId, ind.Code, ind.Name, ind.Kind, ind.Unit, owner?.OwnerId, owner?.Name, achieved, ytdTarget, annual, percent,
            MisRag.Of(achieved, ytdTarget, ind.GreenAt, ind.AmberAt, direction), system && figures.Unavailable.Contains(ind.Measure ?? "", StringComparer.OrdinalIgnoreCase),
            direction, perMonth);
    }

    /// <summary>
    /// The cards of the active goals: the active cards with at least one active indicator (the headline first if it is one of them,
    /// else the card's first), then every other active indicator as a card of its own; by the goals' order, then the cards'.
    /// </summary>
    public static IReadOnlyList<MisCardView> Build(MisStore.Definitions defs, MisCardStore.Cards cards, MisTargetBook targets, MisFigures figures, int fyStart,
        IReadOnlyCollection<string>? scope, DateTime today)
    {
        var goals = defs.Goals.Where(g => g.IsActive).ToDictionary(g => g.GoalId);
        var owners = defs.Owners.ToDictionary(o => o.OwnerId);
        var indicators = defs.Indicators.Where(i => i.IsActive && goals.ContainsKey(i.GoalId)).ToDictionary(i => i.IndicatorId);
        var built = new List<(int GoalOrder, string GoalName, int Order, string Name, MisCardView Card)>();
        var placed = new HashSet<int>();
        foreach (var card in cards.List.Where(c => c.IsActive && goals.ContainsKey(c.GoalId)))
        {
            var members = cards.Members.Where(m => m.CardId == card.CardId && indicators.ContainsKey(m.IndicatorId))
                .OrderBy(m => m.SortOrder).ThenBy(m => m.IndicatorId).Select(m => indicators[m.IndicatorId]).ToList();
            if (members.Count == 0) continue;
            var headline = members.FirstOrDefault(i => i.IndicatorId == card.HeadlineIndicatorId) ?? members[0];
            members.Remove(headline);
            members.Insert(0, headline);
            placed.UnionWith(members.Select(i => i.IndicatorId));
            var goal = goals[card.GoalId];
            built.Add((goal.SortOrder, goal.Name, card.SortOrder, card.Name, new MisCardView(card.CardId, card.Code, card.Name, goal.GoalId, goal.Name,
                headline.IndicatorId, members.Select(i => Item(i, owners, targets, figures, fyStart, scope, today)).ToList())));
        }
        foreach (var ind in indicators.Values.Where(i => !placed.Contains(i.IndicatorId)))
        {
            var goal = goals[ind.GoalId];
            built.Add((goal.SortOrder, goal.Name, 10_000 + ind.SortOrder, ind.Name, new MisCardView(null, ind.Code, ind.Name, goal.GoalId, goal.Name, ind.IndicatorId,
                [Item(ind, owners, targets, figures, fyStart, scope, today)])));
        }
        return built.OrderBy(b => b.GoalOrder).ThenBy(b => b.GoalName, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.Order)
            .ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).Select(b => b.Card).ToList();
    }
}
