using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;
using Zed.Core.Email;

namespace Zed.Core.Mis;

/// <summary>
/// 2026-12-03 (approved MIS module): the monthly snapshot. At month end (Zed.Jobs, "MIS monthly snapshot"; or the Admin's "Freeze
/// now" for a past month without one) every active indicator's achieved number of the month is written to dbo.MisSnapshotValues,
/// national and per state, with the month's target, so the dashboard and its reports show that month as it was then. A month is
/// frozen only when every database could be read (otherwise nothing is written and the job tries again at its next run).
/// </summary>
public static class MisSnapshotter
{
    public enum Outcome { Frozen, AlreadyFrozen, NotPast, Unavailable }

    public sealed record Result(Outcome Outcome, int? SnapshotId = null, int Values = 0, IReadOnlyList<string>? Unavailable = null);

    public static async Task<Result> FreezeAsync(ISqlExecutor main, Func<MisDatabase, ISqlExecutor?> open, DateTime month, string frozenBy, DateTime today,
        ILogger log, CancellationToken ct)
    {
        month = MisPeriod.MonthStart(month);
        if (month >= MisPeriod.MonthStart(today)) return new Result(Outcome.NotPast);
        if ((await MisStore.SnapshotsAsync(main, log, ct)).Any(s => s.MonthStart.Date == month)) return new Result(Outcome.AlreadyFrozen);

        var defs = await MisStore.DefinitionsAsync(main, ct);
        var goals = defs.Goals.Where(g => g.IsActive).Select(g => g.GoalId).ToHashSet();
        // A measure the portal computes (the TAT dashboard's cases) is not frozen: those months are always counted live.
        var indicators = defs.Indicators.Where(i => i.IsActive && goals.Contains(i.GoalId)
            && !(i.Kind == MisKinds.System && MisMeasures.Find(i.Measure) is { Computed: true })).ToList();
        var measures = indicators.Where(i => i.Kind == MisKinds.System).Select(i => MisMeasures.Find(i.Measure)).Where(m => m is not null).Select(m => m!).ToList();
        var counted = await MisMeasures.ReadAsync(open, measures, month, month.AddMonths(1), log, ct);
        if (counted.Unavailable.Count > 0) return new Result(Outcome.Unavailable, Unavailable: counted.Unavailable);
        var entries = await main.QuerySqlAsync<MisStore.EntryRow>(MisStore.EntriesSql, new { From = month, To = month.AddMonths(1) }, ct);
        var targets = new MisTargetBook(await MisStore.TargetsAsync(main, [MisPeriod.FyOf(month)], ct), indicators);
        var values = Values(indicators, counted, entries, targets, month);

        try
        {
            var id = (await main.QuerySqlAsync<MisStore.IdRow>(MisStore.SaveSnapshotSql(values), new { MonthStart = month, FrozenBy = Cut(frozenBy, 50) }, ct))
                .FirstOrDefault()?.SnapshotId;
            log.LogInformation("MIS snapshot of {Month:yyyy-MM} frozen by {By}: {Count} values", month, frozenBy, values.Count);
            return new Result(Outcome.Frozen, id, values.Count);
        }
        catch (DbException ex) when (ex is Microsoft.Data.SqlClient.SqlException { Number: 2627 or 2601 })
        {
            log.LogInformation("MIS snapshot of {Month:yyyy-MM} was frozen meanwhile", month);
            return new Result(Outcome.AlreadyFrozen);
        }
    }

    /// <summary>The rows of a month's snapshot: per indicator, national ("") and per state, with the month's targets.</summary>
    public static IReadOnlyList<MisStore.SnapshotValueRow> Values(IReadOnlyList<MisStore.IndicatorRow> indicators, MisMeasures.Result counted,
        IReadOnlyList<MisStore.EntryRow> entries, MisTargetBook targets, DateTime month)
    {
        var period = MisPeriod.OfMonth(month);
        var rows = new List<MisStore.SnapshotValueRow>();
        foreach (var ind in indicators)
        {
            var system = ind.Kind == MisKinds.System;
            var cell = system
                ? MisFigures.SystemCell(counted.Counts.GetValueOrDefault(ind.Measure ?? "") ?? [], month)
                : MisFigures.OwnerCell(entries.Where(e => e.IndicatorId == ind.IndicatorId && e.MonthStart.Date == month));
            var stateTargets = ind.TargetScope == MisKinds.State
                ? targets.States(ind.IndicatorId, period.FyStart).ToDictionary(s => s, s => targets.Of(ind.IndicatorId, period, s))
                : new Dictionary<string, decimal?>();
            var states = cell.States.Keys.Concat(system ? stateTargets.Keys : []).Distinct();
            var ratio = MisAggregates.Of(ind) == MisAggregation.Ratio;
            foreach (var s in states.Where(s => s.Length > 0 && s.All(char.IsAsciiDigit) && s.Length <= 10))
                rows.Add(new MisStore.SnapshotValueRow
                {
                    IndicatorId = ind.IndicatorId, StateCode = s, Achieved = cell.States.GetValueOrDefault(s), Target = stateTargets.GetValueOrDefault(s),
                    Base = ratio ? cell.StateBases?.GetValueOrDefault(s) ?? 0 : null,
                });
            if (cell.Total is { } total)
                rows.Add(new MisStore.SnapshotValueRow
                {
                    IndicatorId = ind.IndicatorId, StateCode = "", Achieved = total, Target = targets.For(ind, period, null), Base = ratio ? cell.BaseTotal ?? 0 : null,
                });
        }
        return rows;
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}

/// <summary>
/// 2026-12-03 (approved MIS module): the optional monthly summary to the owners, sent by Zed.Jobs after the month's snapshot when
/// the Admin's switch is on (Admin → MIS Targets → Settings, dbo.V4Settings 'Mis.MonthlyMail'). One mail per owner with an e-mail
/// (a portal login or a person without one): its indicators with the month's target, achieved number and RAG. Its own template in
/// Admin → Email Templates (group MIS, key <see cref="TemplateKey"/>): switched off there it is not sent; the Admin's subject and
/// text may use {{OwnerName}}, {{Month}}, {{IndicatorCount}}, {{StandardSubject}} and {{StandardBody}}. The mails wait in
/// dbo.V4MailOutbox, which Zed.Jobs sends (with the portal's mail settings).
/// </summary>
public static class MisMonthlyMail
{
    public const string TemplateKey = "MisMonthlySummaryEmail";

    /// <summary>The outbox's Source of these mails (no "db:" template of that name: the text is final when queued).</summary>
    public const string Source = "MIS_MONTHLY_SUMMARY";

    public static readonly string[] Placeholders = ["OwnerName", "Month", "IndicatorCount"];

    public const string TemplateSql =
        "SELECT TemplateKey, Enabled, Subject, BodyHtml, UpdatedBy, UpdatedOn FROM dbo.V4EmailTemplates WHERE TemplateKey = @TemplateKey;";

    public const string QueueSql =
        "INSERT INTO dbo.V4MailOutbox (Recipients, Subject, Body, BodyFormat, Source) VALUES (@Recipients, @Subject, @Body, 'HTML', @Source);";

    public sealed record Mail(int OwnerId, string To, string Subject, string Body);

    public enum Outcome { Sent, SwitchedOff, TemplateOff, NotFrozen }

    public sealed record Result(Outcome Outcome, int Mails = 0);

    /// <summary>Queues the month's mails and marks the snapshot mailed (once).</summary>
    public static async Task<Result> SendAsync(ISqlExecutor main, Func<MisDatabase, ISqlExecutor?> open, DateTime month, DateTime today, ILogger log,
        CancellationToken ct)
    {
        month = MisPeriod.MonthStart(month);
        var settings = await PortalSettings.ReadAsync(main, log, ct);
        if (!MisStore.MonthlyMail(settings.GetValueOrDefault(MisStore.MonthlyMailKey))) return new Result(Outcome.SwitchedOff);
        var snapshot = (await MisStore.SnapshotsAsync(main, log, ct)).FirstOrDefault(s => s.MonthStart.Date == month);
        if (snapshot is null) return new Result(Outcome.NotFrozen);
        if (snapshot.MailedOn is not null) return new Result(Outcome.Sent);
        EmailTemplateOverride? template = null;
        try { template = (await main.QuerySqlAsync<EmailTemplateOverride>(TemplateSql, new { TemplateKey }, ct)).FirstOrDefault(); }
        catch (DbException ex) { log.LogWarning(ex, "Email Templates not read (is migration 0015 applied?): the standard MIS summary is sent"); }
        if (template is { Enabled: false })
        {
            log.LogInformation("MIS monthly summary of {Month:yyyy-MM} not sent: switched off in Email Templates", month);
            return new Result(Outcome.TemplateOff);
        }

        var defs = await MisStore.DefinitionsAsync(main, ct);
        var period = MisPeriod.OfMonth(month);
        var targets = new MisTargetBook(await MisStore.TargetsAsync(main, [period.FyStart], ct), defs.Indicators);
        var figures = await MisFigures.LoadAsync(main, defs.Indicators.Where(i => i.IsActive).ToList(), [month], today,
            (measures, from, to) => MisMeasures.ReadAsync(open, measures, from, to, log, ct), log, ct);
        var rows = MisScorecard.Build(defs, targets, figures, period, null, today);
        var mails = Build(defs, rows, period, template);
        foreach (var m in mails)
            await main.ExecuteSqlAsync(QueueSql, new { Recipients = m.To, m.Subject, m.Body, Source }, ct);
        await main.ExecuteSqlAsync(MisStore.MarkMailedSql, new { snapshot.SnapshotId }, ct);
        log.LogInformation("MIS monthly summary of {Month:yyyy-MM}: {Count} mail(s) queued", month, mails.Count);
        return new Result(Outcome.Sent, mails.Count);
    }

    /// <summary>One mail per active owner with an e-mail and at least one active indicator.</summary>
    public static IReadOnlyList<Mail> Build(MisStore.Definitions defs, IReadOnlyList<MisScoreRow> rows, MisPeriod period, EmailTemplateOverride? template)
    {
        var mails = new List<Mail>();
        foreach (var owner in defs.Owners.Where(o => o.IsActive && IsEmail(o.Email)))
        {
            var mine = rows.Where(r => r.OwnerId == owner.OwnerId).ToList();
            if (mine.Count == 0) continue;
            var subject = $"ZED MIS: your indicators for {period.Label}";
            var body = StandardBody(owner.Name, period.Label, mine);
            if (template is { Enabled: true })
            {
                var fields = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["OwnerName"] = owner.Name, ["Month"] = period.Label, ["IndicatorCount"] = mine.Count,
                };
                var raw = new Dictionary<string, string> { [EmailPlaceholders.StandardSubject] = subject, [EmailPlaceholders.StandardBody] = body };
                if (!string.IsNullOrWhiteSpace(template.Subject)) subject = EmailPlaceholders.Fill(template.Subject, fields, html: false, raw);
                if (!string.IsNullOrWhiteSpace(template.BodyHtml)) body = EmailPlaceholders.Fill(template.BodyHtml, fields, html: true, raw);
            }
            mails.Add(new Mail(owner.OwnerId, owner.Email!.Trim(), subject, body));
        }
        return mails;
    }

    public static bool IsEmail(string? s) =>
        s is { Length: > 3 and <= 100 } && System.Text.RegularExpressions.Regex.IsMatch(s.Trim(), @"^[^@\s<>()]+@[^@\s<>()]+\.[A-Za-z]{2,}$");

    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");

    public static string Amount(decimal? value, string unit) => value is not { } v ? "–" : unit switch
    {
        MisMeasures.Inr => "₹ " + v.ToString("N0", India),
        MisMeasures.Percent => v.ToString("0.#", CultureInfo.InvariantCulture) + "%",
        MisMeasures.Days => v.ToString("0.#", CultureInfo.InvariantCulture) + " days",
        MisMeasures.Rating => v.ToString("0.0#", CultureInfo.InvariantCulture) + " / 5",
        _ => v.ToString("N0", India),
    };

    private static string StandardBody(string owner, string month, IReadOnlyList<MisScoreRow> rows)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        const string th = "padding:8px 10px;background:#24666b;color:#fff;text-align:left;font-size:13px";
        const string td = "padding:8px 10px;border-bottom:1px solid #dde7e8;font-size:13px";
        var html = new StringBuilder()
            .Append("<div style=\"font-family:Arial,Helvetica,sans-serif;color:#17373b\">")
            .Append($"<p>Dear {E(owner)},</p><p>Here are the MIS figures of your indicators for <b>{E(month)}</b>, as frozen at the month's end.</p>")
            .Append("<table style=\"border-collapse:collapse;width:100%;max-width:720px\"><thead><tr>")
            .Append($"<th style=\"{th}\">Indicator</th><th style=\"{th}\">Target</th><th style=\"{th}\">Achieved</th><th style=\"{th}\">%</th><th style=\"{th}\">Status</th>")
            .Append("</tr></thead><tbody>");
        foreach (var r in rows)
        {
            var (label, colour) = r.Rag switch
            {
                MisRag.Green => ("On track", "#1e7b3a"),
                MisRag.Amber => ("Watch", "#a86b00"),
                MisRag.Red => ("Behind", "#c0392b"),
                _ => ("No target", "#6f8487"),
            };
            html.Append("<tr>")
                .Append($"<td style=\"{td}\">{E(r.Name)}<br><span style=\"color:#6f8487;font-size:12px\">{E(r.GoalName)}</span></td>")
                .Append($"<td style=\"{td}\">{E(Amount(r.Target, r.Unit))}</td><td style=\"{td}\">{E(Amount(r.Achieved, r.Unit))}</td>")
                .Append($"<td style=\"{td}\">{(r.Percent is { } p ? E(p.ToString("0.#", CultureInfo.InvariantCulture) + "%") : "–")}</td>")
                .Append($"<td style=\"{td};color:{colour};font-weight:bold\">{label}</td></tr>");
        }
        return html.Append("</tbody></table>")
            .Append("<p>Please add this month's note and action on the ZED portal (My Targets), or send them to the ZED team.</p>")
            .Append("<p>Regards,<br>ZED team</p></div>").ToString();
    }
}
