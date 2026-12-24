using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Expenditure;

/// <summary>
/// The "Expenditure" tab (2026-11-18, approved design): main = the assessment agencies (assessment cases and surveillance
/// visits), Consultancy = the consultant organisations (milestones; the Admin reaches it from main by the portal hand-over).
/// The Admin sees every agency (organisation), a master admin those it created (<see cref="ExpenditureParties"/>). Also the
/// master admin's review of the monthly invoices (approve, or return with remarks) and the invoices' PDFs.
/// <para>
/// 2026-11-18 (the user: the agency "is not able to view the performance of his agency"): the agency (consultant
/// organisation) reads the same figures, cases, POs and its own invoices, scoped by <see cref="ExpenditureParties"/> to
/// itself (another agency's ID is not found); the invoice list, approval and return stay the managers'. Also the agency's
/// one-time tax details (<see cref="ExpenditureTax"/>), read-only here, with their documents.
/// </para>
/// </summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy)]
[Route("api/staff/expenditure")]
[StaffRoles(UserRole.Admin, UserRole.MasterAdmin, UserRole.Agency)]
public sealed class ExpenditureController(
    ISqlExecutor db, PortalHost host, IWebHostEnvironment env, IOptions<PortalOptions> portal, ILogger<ExpenditureController> log,
    IHtmlTemplateRenderer templates, IEmailSender email) : StaffApiController
{
    private ExpenditureInvoiceMails.Context Mails => new(db, templates, email, host, portal.Value.PublicBaseUrl, log);

    public sealed record Option(string Code, string Name);

    /// <param name="Invoiced">The payable of the cases whose month has a submitted or approved invoice.</param>
    public sealed record Cards(int PoCases, int Completed, int Rejected, int Surveillance, int Milestones, decimal Payable, decimal Approved,
        decimal Invoiced = 0, decimal Outstanding = 0, int NoRate = 0);

    /// <param name="Balance">The PO's cases left (PO cases less those used and in progress); null without a PO.</param>
    /// <param name="PoState">NoPo, Open, Low (amber) or Stopped (red).</param>
    /// <param name="NoRate">2026-12-24: the counted cases the Admin has set no rate for (not in Payable).</param>
    public sealed record SummaryRow(string PartyId, string PartyName, string Level, string LevelName, string? PoLabel, int PoCases, int Completed,
        int Rejected, int Surveillance, int Milestones, int Used, int InProgress, int? Balance, string PoState, decimal Payable, decimal Invoiced,
        decimal Outstanding, int NoRate = 0);

    /// <param name="Tax">With one agency (organisation) chosen: its one-time GSTIN and PAN.</param>
    public sealed record SummaryResponse(string Kind, IReadOnlyList<Option> Parties, IReadOnlyList<Option> Levels, IReadOnlyList<string> States,
        Cards Cards, IReadOnlyList<SummaryRow> Rows, ExpenditureTax.View? Tax = null);

    [HttpGet("summary")]
    public async Task<ActionResult<SummaryResponse>> Summary(string? partyId, string? level, string? state, string? from, string? to, CancellationToken ct)
    {
        if (!Filter(partyId, level, state, from, to, out var f, out var problem)) return this.Problem400(problem!);
        var parties = await ExpenditureParties.ForAsync(db, CurrentUser, await LoginUserScope.ForAsync(HttpContext, ct), ct);
        if (f.PartyId is not null && !parties.Any(p => Expenditure.Same(p.Id, f.PartyId))) return NotFound();
        await ExpenditureSweep.RunAsync(db, host, log, ct);

        var visible = parties.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        // 2026-12-24 (Consultancy Master Admin audit): a login limited to some levels sees the figures of those levels only.
        var scope = await HttpContext.LoginScopeAsync(ct);
        var counts = (await ExpenditureQueries.CountsAsync(db, host, f, log, ct))
            .Where(c => c.PartyId is not null && visible.ContainsKey(c.PartyId.Trim()) && scope.AllowsLevel(c.Level)).ToList();
        var po = (await PoLimits.StatusAsync(db, host, f.PartyId, f.Level, log, ct)).Where(s => visible.ContainsKey(s.PartyId) && scope.AllowsLevel(s.Level)).ToList();
        var poNumbers = await PoNumbersAsync(f.PartyId, ct);

        var keys = counts.Select(c => (Party: c.PartyId!.Trim(), Level: c.Level?.Trim() ?? ""))
            .Concat(po.Select(s => (Party: s.PartyId, Level: s.Level)))
            .Distinct(new KeyComparer()).ToList();
        var rows = keys.Select(k =>
        {
            var mine = counts.Where(c => Expenditure.Same(c.PartyId, k.Party) && Expenditure.Same(c.Level, k.Level)).ToList();
            int Of(string kind) => mine.Where(c => c.Kind == kind).Sum(c => c.Cases);
            var s = po.FirstOrDefault(x => Expenditure.Same(x.PartyId, k.Party) && Expenditure.Same(x.Level, k.Level));
            var payable = mine.Sum(c => c.Amount);
            var invoiced = mine.Sum(c => c.Invoiced);
            var numbers = poNumbers.Where(n => Expenditure.Same(n.PartyId, k.Party) && Expenditure.Same(n.Level, k.Level)).Select(n => n.PoNumber).ToList();
            return new SummaryRow(k.Party, visible[k.Party].Name, k.Level, LevelRegistry.NameOf(k.Level),
                numbers.Count == 0 ? null : string.Join(", ", numbers), s?.Cases ?? 0, Of(Expenditure.Completed), Of(Expenditure.Rejected),
                Of(Expenditure.Surveillance), Of(Expenditure.Milestone), s?.Used ?? 0, s?.InProgress ?? 0, s?.HasPo == true ? s.Left : null,
                s?.State ?? "NoPo", payable, invoiced, payable - invoiced, mine.Sum(c => c.NoRate));
        }).OrderBy(r => r.PartyName).ThenBy(r => LevelOrder(r.Level)).ToList();

        var approved = await ApprovedAsync(f, visible, ct);
        var cards = new Cards(rows.Sum(r => r.PoCases), rows.Sum(r => r.Completed), rows.Sum(r => r.Rejected), rows.Sum(r => r.Surveillance),
            rows.Sum(r => r.Milestones), rows.Sum(r => r.Payable), approved, rows.Sum(r => r.Invoiced), rows.Sum(r => r.Outstanding), rows.Sum(r => r.NoRate));
        IEnumerable<string> levels = host.System == PortalSystem.Consultancy ? LevelRegistry.Handholding : LevelRegistry.All.Select(l => l.Code);
        levels = levels.Where(scope.AllowsLevel);
        if (f.PartyId is not null) levels = await PartyLevelsAsync(f, levels, counts, po, visible, ct);
        return new SummaryResponse(Expenditure.KindOf(host), parties.Select(p => new Option(p.Id, p.Name)).ToList(),
            levels.Select(l => new Option(l, LevelRegistry.NameOf(l))).ToList(),
            Dashboard.DashboardFilters.StateNames.Where(n => !Masters.StateMaster.FormerNames.Contains(n, StringComparer.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).ToList(), cards, rows,
            f.PartyId is null ? null : await ExpenditureTax.ViewAsync(db, visible[f.PartyId].Id, log, ct));
    }

    /// <summary>
    /// 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): with an agency (organisation) chosen,
    /// the Level list holds its levels only: those with a counted case (any state, any date) or a purchase order. The figures already
    /// read are reused when no level, state or date narrowed them.
    /// </summary>
    private async Task<IEnumerable<string>> PartyLevelsAsync(ExpenditureFilter f, IEnumerable<string> levels, IReadOnlyList<ExpenditureCount> counts,
        IReadOnlyList<PoLevelStatus> po, IReadOnlyDictionary<string, ExpenditureParty> visible, CancellationToken ct)
    {
        var wide = f with { Level = null, State = null, From = ExpenditureFilter.Start, To = ExpenditureFilter.End };
        var partyCounts = wide == f ? counts
            : (await ExpenditureQueries.CountsAsync(db, host, wide, log, ct)).Where(c => c.PartyId is not null && visible.ContainsKey(c.PartyId.Trim())).ToList();
        var partyPo = f.Level is null ? po : await PoLimits.StatusAsync(db, host, f.PartyId, null, log, ct);
        var own = partyCounts.Where(c => Expenditure.Same(c.PartyId, f.PartyId)).Select(c => c.Level?.Trim() ?? "")
            .Concat(partyPo.Where(x => Expenditure.Same(x.PartyId, f.PartyId)).Select(x => x.Level)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return levels.Where(own.Contains).ToList();
    }

    public sealed record CaseView(string ZedId, string? UnitName, string? State, string Level, string Kind, int? Milestone, string? CountedOn, decimal? Rate);

    /// <summary>The counted cases of one agency (organisation) and level with their dates and frozen rates ("Cases").</summary>
    [HttpGet("cases")]
    public async Task<ActionResult<IReadOnlyList<CaseView>>> Cases(string? partyId, string? level, string? state, string? from, string? to, CancellationToken ct)
    {
        if (!Filter(partyId, level, state, from, to, out var f, out var problem)) return this.Problem400(problem!);
        if (f.PartyId is null || await ExpenditureParties.FindAsync(db, CurrentUser, await LoginUserScope.ForAsync(HttpContext, ct), f.PartyId, ct) is null) return NotFound();
        await ExpenditureSweep.RunAsync(db, host, log, ct);
        var scope = await HttpContext.LoginScopeAsync(ct);
        return (await ExpenditureQueries.CasesAsync(db, host, f, log, ct)).Where(c => scope.AllowsLevel(c.Level))
            .Select(c => new CaseView(c.ZedId?.Trim() ?? "", c.UnitName, c.State, c.Level ?? "", c.Kind ?? "", c.Milestone,
                c.CountedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), c.Rate)).ToList();
    }

    /// <summary>
    /// 2026-11-27 (the owner): the cases counted 'Completed' before they were certified (the sweep counted any status 6 until that day's
    /// fix). Migration 0118 un-counted the ones not yet invoiced; the ones in a submitted / approved invoice stay and are listed here for
    /// the Master Admin to settle with the agency. Main only (Consultancy counts milestones).
    /// </summary>
    internal const string EarlyCountsSql =
        "SELECT C.ZedId, M.PUnitName AS UnitName, C.Certification AS Level, LTRIM(RTRIM(C.ExpAgencyId)) AS PartyId, C.ExpCountedOn AS CountedOn, " +
        "C.ExpRate AS Rate, C.CertificationStatus AS Status, I.InvoiceNo, I.Status AS InvoiceStatus, C.AssessmentFlow AS CaseFlow " +
        "FROM dbo.MsmeCertifications C OUTER APPLY (SELECT TOP (1) PUnitName FROM dbo.Msme WHERE ZedId = C.ZedId) M " +
        "LEFT JOIN dbo.ExpenditureInvoices I ON I.PartyId = C.ExpAgencyId AND I.InvoiceMonth = DATEFROMPARTS(YEAR(C.ExpCountedOn), MONTH(C.ExpCountedOn), 1) " +
        "AND I.Status IN ('Submitted', 'Approved') " +
        "WHERE C.ExpCaseKind = 'Completed' AND NOT " + ExpenditureSweep.MainCertified + " ORDER BY C.ExpCountedOn;";

    public sealed record EarlyCountRow(string? ZedId, string? UnitName, string? Level, string? PartyId, DateTime? CountedOn, decimal? Rate, int? Status,
        string? InvoiceNo, string? InvoiceStatus, string? CaseFlow = null);

    public sealed record EarlyCountView(string ZedId, string? UnitName, string Level, string PartyId, string PartyName, string? CountedOn, decimal? Rate,
        int? Status, string? InvoiceNo, string? InvoiceStatus);

    [HttpGet("review")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin)]
    public async Task<ActionResult<IReadOnlyList<EarlyCountView>>> Review(CancellationToken ct)
    {
        if (host.System != PortalSystem.Main) return Array.Empty<EarlyCountView>();
        var visible = (await ExpenditureParties.ForAsync(db, CurrentUser, await LoginUserScope.ForAsync(HttpContext, ct), ct)).ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<EarlyCountRow> rows;
        try
        {
            rows = await db.QuerySqlAsync<EarlyCountRow>(EarlyCountsSql, null, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Cases counted before their visit not read");
            return Array.Empty<EarlyCountView>();
        }
        // 2026-12-09: a case counted at the status the Admin chose for its flow (Expenditure rates → "When each rate applies") is not early.
        var rules = await ExpenditureCountRules.ReadAsync(db, host, log, ct);
        var flows = rules.Completed.Count == 0 ? null : await ExpenditureSweep.LevelFlowsAsync(db, log, ct);
        bool ByRule(EarlyCountRow r) => flows is not null && r.Status is { } s
            && rules.ReachedCodes(CaseFlows.FlowOf(r.CaseFlow, flows.GetValueOrDefault(r.Level?.Trim() ?? "", LevelFlows.DesktopOnsite))) is { } reached && reached.Contains(s);
        return rows.Where(r => r.PartyId is not null && visible.ContainsKey(r.PartyId) && !ByRule(r))
            .Select(r => new EarlyCountView(r.ZedId?.Trim() ?? "", r.UnitName, r.Level ?? "", r.PartyId!, visible[r.PartyId!].Name,
                r.CountedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), r.Rate, r.Status, r.InvoiceNo, r.InvoiceStatus)).ToList();
    }

    public sealed record RateLineView(string Kind, string Level, string LevelName, int? Milestone, decimal? Rate, string? RateFrom, int Cases, decimal Amount);

    /// <param name="Live">For a submitted invoice: the month's figures now (they become the invoice's at approval).</param>
    /// <param name="Tax">The agency's one-time GSTIN and PAN (shown on every review).</param>
    public sealed record InvoiceDetail(ExpenditureInvoices.View Invoice, ExpenditureInvoices.MonthFigures Live, decimal LiveDifference,
        IReadOnlyList<RateLineView> Lines, ExpenditureTax.View? Tax = null);

    [HttpGet("invoices")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin)]
    public async Task<ActionResult<IReadOnlyList<ExpenditureInvoices.View>>> Invoices(string? partyId, string? status, CancellationToken ct)
    {
        var parties = (await ExpenditureParties.ForAsync(db, CurrentUser, await LoginUserScope.ForAsync(HttpContext, ct), ct)).ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(partyId) && !parties.ContainsKey(partyId.Trim())) return NotFound();
        if (status is not (null or "" or ExpenditureInvoices.Submitted or ExpenditureInvoices.Approved or ExpenditureInvoices.Returned))
            return this.Problem400("Invalid filter.");
        IReadOnlyList<ExpenditureInvoices.Row> rows;
        try
        {
            rows = await db.QuerySqlAsync<ExpenditureInvoices.Row>(ExpenditureInvoices.ListSql, new { PartyId = string.IsNullOrWhiteSpace(partyId) ? null : partyId.Trim() }, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Invoices not read (is migration 0098 applied?)");
            return Array.Empty<ExpenditureInvoices.View>();
        }
        return rows.Where(r => r.PartyId is not null && parties.ContainsKey(r.PartyId.Trim()) && (string.IsNullOrEmpty(status) || r.Status == status))
            .Select(r => ExpenditureInvoices.ToView(r, parties[r.PartyId!.Trim()].Name, parties[r.PartyId!.Trim()].CanManage)).ToList();
    }

    // ------------------------------------------------------------------ 2026-12-15: the monthly invoices built for many records

    public const int InvoicePageSize = 25;
    public const string Differs = "Differs";

    /// <param name="WaitDays">A submitted invoice: the days it has waited for its review.</param>
    /// <param name="Resubmitted">Submitted again after it was returned.</param>
    public sealed record InvoiceListRow(ExpenditureInvoices.View Invoice, int? WaitDays, bool Resubmitted);

    /// <param name="ToReview">Every submitted invoice (any year), <paramref name="OldestDays"/> the longest wait.</param>
    /// <param name="Returned">Every returned invoice waiting for the agency (any year).</param>
    /// <param name="ApprovedAmount">The invoice amounts approved for the months of the financial year.</param>
    /// <param name="MonthsWithoutInvoice">Ended months of the financial year with counted cases and no invoice (per agency and month).</param>
    public sealed record InvoiceFigures(int ToReview, int? OldestDays, int Returned, decimal ApprovedAmount, int MonthsWithoutInvoice);

    /// <param name="Differs">The invoice amount is not the portal's total.</param>
    public sealed record InvoiceCounts(int All, int ToReview, int Returned, int Approved, int Differs);

    public sealed record InvoicePage(IReadOnlyList<InvoiceListRow> Rows, int Total, int Page, int PageSize, InvoiceCounts Counts, InvoiceFigures Figures,
        IReadOnlyList<Option> Parties, IReadOnlyList<Option> Years, int Fy);

    /// <summary>
    /// 2026-12-15 (approved design "Monthly invoices: built for many records"): the invoices of one financial year, filtered and paged
    /// on the server: the search (invoice number, agency name or ID), the agency, the month, the status (or "Differs": the invoice amount
    /// is not the portal's total) and the sort ("review": to review first, the longest waiting at the top; "newest"; "oldest"; "amount").
    /// The chips' counts follow every filter but the status; the figures are the scope's (and the agency's when one is chosen).
    /// </summary>
    [HttpGet("invoices/list")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin)]
    public async Task<ActionResult<InvoicePage>> InvoiceList(string? partyId, string? status, string? q, int? fy, string? month, string? sort, int? page,
        int? pageSize, CancellationToken ct)
    {
        var parties = (await ExpenditureParties.ForAsync(db, CurrentUser, await LoginUserScope.ForAsync(HttpContext, ct), ct)).ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        var party = string.IsNullOrWhiteSpace(partyId) ? null : partyId.Trim();
        if (party is not null && !parties.ContainsKey(party)) return NotFound();
        if (status is not (null or "" or ExpenditureInvoices.Submitted or ExpenditureInvoices.Approved or ExpenditureInvoices.Returned or Differs))
            return this.Problem400("Invalid filter.");
        if (sort is not (null or "" or "review" or "newest" or "oldest" or "amount")) return this.Problem400("Invalid filter.");
        var currentFy = Expenditure.FyOf(Expenditure.Today);
        var year = fy ?? currentFy;
        if (year < 2000 || year > currentFy) return this.Problem400("Please choose a financial year.");
        var from = Expenditure.FyStart(year);
        DateTime? onlyMonth = null;
        if (!string.IsNullOrWhiteSpace(month))
        {
            if (!DateTime.TryParseExact(month.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m) || m < from || m >= from.AddYears(1))
                return this.Problem400("Please choose a month of the financial year.");
            onlyMonth = m;
        }
        var size = Math.Clamp(pageSize ?? InvoicePageSize, 5, 100);

        List<ExpenditureInvoices.Row> period, open;
        DateTime? first;
        try
        {
            var args = new { PartyId = party, From = from, To = from.AddYears(1) };
            period = [.. await db.QuerySqlAsync<ExpenditureInvoices.Row>(ExpenditureInvoices.PeriodSql, args, ct)];
            open = [.. await db.QuerySqlAsync<ExpenditureInvoices.Row>(ExpenditureInvoices.OpenSql, args, ct)];
            first = (await db.QuerySqlAsync<DateTime?>(ExpenditureInvoices.FirstSql, new { PartyId = (string?)null }, ct)).FirstOrDefault();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Invoices not read (is migration 0098 applied?)");
            period = [];
            open = [];
            first = null;
        }
        bool Visible(ExpenditureInvoices.Row r) => r.PartyId is not null && parties.ContainsKey(r.PartyId.Trim());
        period = period.Where(Visible).ToList();
        open = open.Where(Visible).ToList();

        // The figures.
        var waits = open.Select(ExpenditureInvoices.WaitDays).Where(d => d is not null).ToList();
        var counted = await ExpenditureQueries.PartyMonthsAsync(db, host, party, from, from.AddYears(1), log, ct);
        var current = new DateTime(Expenditure.Today.Year, Expenditure.Today.Month, 1);
        var missing = counted.Where(c => c.PartyId is not null && parties.ContainsKey(c.PartyId) && c.Month >= from && c.Month < from.AddYears(1)
                && c.Month < current && c.Cases > 0)
            .Select(c => (Party: c.PartyId!.ToUpperInvariant(), c.Month)).Distinct()
            .Count(k => !period.Any(r => Expenditure.Same(r.PartyId, k.Party) && r.InvoiceMonth.Year == k.Month.Year && r.InvoiceMonth.Month == k.Month.Month));
        var figures = new InvoiceFigures(open.Count(r => r.Status == ExpenditureInvoices.Submitted), waits.Count == 0 ? null : waits.Max(),
            open.Count(r => r.Status == ExpenditureInvoices.Returned), period.Where(r => r.Status == ExpenditureInvoices.Approved).Sum(r => r.InvoiceAmount), missing);

        // Every filter but the status: the chips' counts.
        var text = q?.Trim();
        var matching = period.Where(r =>
            (onlyMonth is null || (r.InvoiceMonth.Year == onlyMonth.Value.Year && r.InvoiceMonth.Month == onlyMonth.Value.Month)) &&
            (string.IsNullOrEmpty(text) || (r.InvoiceNo ?? "").Contains(text, StringComparison.OrdinalIgnoreCase)
             || r.PartyId!.Trim().Contains(text, StringComparison.OrdinalIgnoreCase)
             || parties[r.PartyId!.Trim()].Name.Contains(text, StringComparison.OrdinalIgnoreCase))).ToList();
        static bool Differ(ExpenditureInvoices.Row r) => r.InvoiceAmount != r.PortalTotal;
        var counts = new InvoiceCounts(matching.Count, matching.Count(r => r.Status == ExpenditureInvoices.Submitted),
            matching.Count(r => r.Status == ExpenditureInvoices.Returned), matching.Count(r => r.Status == ExpenditureInvoices.Approved), matching.Count(Differ));
        var rows = string.IsNullOrEmpty(status) ? matching : status == Differs ? matching.Where(Differ).ToList() : matching.Where(r => r.Status == status).ToList();
        IEnumerable<ExpenditureInvoices.Row> sorted = (sort ?? "") switch
        {
            "newest" => rows.OrderByDescending(r => r.InvoiceMonth).ThenBy(r => parties[r.PartyId!.Trim()].Name),
            "oldest" => rows.OrderBy(r => r.InvoiceMonth).ThenBy(r => parties[r.PartyId!.Trim()].Name),
            "amount" => rows.OrderByDescending(r => r.InvoiceAmount).ThenByDescending(r => r.InvoiceMonth),
            // To review first (the longest waiting at the top), then returned, then the rest by month, newest first.
            _ => rows.OrderBy(r => r.Status == ExpenditureInvoices.Submitted ? 0 : r.Status == ExpenditureInvoices.Returned ? 1 : 2)
                .ThenBy(r => r.Status == ExpenditureInvoices.Submitted ? r.SubmittedOn ?? DateTime.MaxValue : DateTime.MaxValue)
                .ThenByDescending(r => r.InvoiceMonth).ThenBy(r => parties[r.PartyId!.Trim()].Name),
        };
        var last = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)size));
        var pageNo = Math.Clamp(page ?? 1, 1, last);
        var shown = sorted.Skip((pageNo - 1) * size).Take(size).Select(r =>
        {
            var p = parties[r.PartyId!.Trim()];
            return new InvoiceListRow(ExpenditureInvoices.ToView(r, p.Name, p.CanManage), ExpenditureInvoices.WaitDays(r), ExpenditureInvoices.Resubmitted(r));
        }).ToList();
        var firstFy = Math.Min(currentFy, first is { } f ? Expenditure.FyOf(f) : currentFy);
        var years = Enumerable.Range(firstFy, currentFy - firstFy + 1).Reverse().Select(y => new Option(y.ToString(CultureInfo.InvariantCulture), Expenditure.FyLabel(y))).ToList();
        return new InvoicePage(shown, rows.Count, pageNo, size, counts, figures,
            parties.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(p => new Option(p.Id, p.Name)).ToList(), years, year);
    }

    /// <summary>One invoice for the review pop-up: the portal's figures now and per rate ("41 cases × ₹ 3,000 from 01-11-2026").</summary>
    [HttpGet("invoices/{id:int}")]
    public async Task<ActionResult<InvoiceDetail>> Invoice(int id, CancellationToken ct)
    {
        var (row, party) = await InvoiceAsync(id, ct);
        if (row is null || party is null) return NotFound();
        await ExpenditureSweep.RunAsync(db, host, log, ct);
        var live = await LiveAsync(party.Id, row.InvoiceMonth, ct);
        var lines = (await ExpenditureQueries.BreakdownAsync(db, host, party.Id, row.InvoiceMonth, log, ct))
            .Select(l => new RateLineView(l.Kind ?? "", l.Level ?? "", LevelRegistry.NameOf(l.Level), l.Milestone, l.Rate,
                l.RateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), l.Cases, l.Amount)).ToList();
        var tax = await ExpenditureTax.ViewAsync(db, party.Id, log, ct);
        return new InvoiceDetail(ExpenditureInvoices.ToView(row, party.Name, party.CanManage), live, row.InvoiceAmount - live.Total, lines, tax);
    }

    public sealed record ReviewRequest(string? Remarks);

    [HttpPost("invoices/{id:int}/approve")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> Approve(int id, ReviewRequest req, CancellationToken ct)
    {
        var (row, party) = await InvoiceAsync(id, ct);
        if (row is null || party is null) return NotFound();
        if (!party.CanManage) return Forbidden();
        var remarks = req.Remarks?.Trim() ?? "";
        if (remarks.Length > ExpenditureInvoices.MaxRemarks) return this.Problem400($"Remarks can be up to {ExpenditureInvoices.MaxRemarks} characters.");
        await ExpenditureSweep.RunAsync(db, host, log, ct, force: true);
        var f = await LiveAsync(party.Id, row.InvoiceMonth, ct);
        var note = remarks.Length == 0 ? null : remarks;
        var changed = await db.ExecuteSqlAsync(ExpenditureInvoices.ApproveSql, new
        {
            Id = id, Remarks = note, By = ActorId, ByName = ActorName,
            f.Completed, f.Rejected, f.Surveillance, f.Milestones, f.Amount, Gst = f.Gst, f.Total,
            // 2026-12-15 (migration 0170): the approval is a step of the invoice's history (it overwrote the return's remarks).
            Log = ExpenditureInvoices.LogWith(row, new ExpenditureInvoices.ReviewStep(ExpenditureInvoices.Approved, DateTime.UtcNow, ActorName,
                Amount: row.InvoiceAmount, Remarks: note)),
        }, ct);
        if (changed == 0) return this.Problem400(AlreadyReviewed);
        // TODO(ERP): the approved invoice now waits with ErpExport = 'Pending' (see ExpenditureInvoices).
        log.LogInformation("{Actor} approved invoice {Id} of {Party} ({Total})", ActorId, id, party.Id, f.Total);
        var mailed = await ExpenditureInvoiceMails.ReviewedAsync(Mails, party, row, true, note, row.InvoiceAmount, f.Cases, ct);
        return new MessageResponse($"Invoice {row.InvoiceNo} approved.{(mailed ? $" The {ExpenditureInvoiceMails.PartyWord(host)} has been mailed." : "")}");
    }

    [HttpPost("invoices/{id:int}/return")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> Return(int id, ReviewRequest req, CancellationToken ct)
    {
        var (row, party) = await InvoiceAsync(id, ct);
        if (row is null || party is null) return NotFound();
        if (!party.CanManage) return Forbidden();
        var remarks = req.Remarks?.Trim() ?? "";
        if (remarks.Length == 0) return this.Problem400($"Please enter the remarks: they tell the {ExpenditureInvoiceMails.PartyWord(host)} what to correct.");
        if (remarks.Length > ExpenditureInvoices.MaxRemarks) return this.Problem400($"Remarks can be up to {ExpenditureInvoices.MaxRemarks} characters.");
        var changed = await db.ExecuteSqlAsync(ExpenditureInvoices.ReturnSql, new
        {
            Id = id, Remarks = remarks, By = ActorId, ByName = ActorName,
            Log = ExpenditureInvoices.LogWith(row, new ExpenditureInvoices.ReviewStep(ExpenditureInvoices.Returned, DateTime.UtcNow, ActorName, Remarks: remarks)),
        }, ct);
        if (changed == 0) return this.Problem400(AlreadyReviewed);
        log.LogInformation("{Actor} returned invoice {Id} of {Party}", ActorId, id, party.Id);
        var mailed = await ExpenditureInvoiceMails.ReviewedAsync(Mails, party, row, false, remarks, row.InvoiceAmount, 0, ct);
        return new MessageResponse($"Invoice {row.InvoiceNo} returned.{(mailed ? $" The {ExpenditureInvoiceMails.PartyWord(host)} has been mailed." : "")}");
    }

    /// <summary>
    /// The invoice's PDF: to the managers who see the agency, and to the agency itself. (Until 2026-11-18 a second
    /// [StaffRoles] here could not widen the controller's: authorisation attributes add up, so the agency got 403.)
    /// </summary>
    [HttpGet("invoices/{id:int}/file")]
    public async Task<IActionResult> File(int id, CancellationToken ct)
    {
        var (row, _) = await InvoiceAsync(id, ct);
        if (row is null) return NotFound();
        var full = ExpenditureInvoices.Resolve(ExpenditureInvoices.StorageRoot(env, portal.Value), row.FilePath);
        if (full is null) return NotFound();
        return PhysicalFile(full, "application/pdf", $"Invoice-{row.InvoiceMonth:yyyy-MM}.pdf", enableRangeProcessing: true);
    }

    /// <summary>The agency's one-time tax details, read-only: to the managers who see it, and to the agency itself.</summary>
    [HttpGet("tax")]
    public async Task<ActionResult<ExpenditureTax.View>> Tax(string? partyId, CancellationToken ct)
    {
        var party = await ExpenditureParties.FindAsync(db, CurrentUser, await LoginUserScope.ForAsync(HttpContext, ct), partyId, ct);
        if (party is null) return NotFound();
        return await ExpenditureTax.ViewAsync(db, party.Id, log, ct);
    }

    /// <summary>The GST registration certificate (<paramref name="which"/> = gst) or the PAN card (pan) of the agency.</summary>
    [HttpGet("tax/{which}")]
    public async Task<IActionResult> TaxFile(string which, string? partyId, CancellationToken ct)
    {
        if (which is not (ExpenditureTax.GstFile or ExpenditureTax.PanFile)) return NotFound();
        var party = await ExpenditureParties.FindAsync(db, CurrentUser, await LoginUserScope.ForAsync(HttpContext, ct), partyId, ct);
        if (party is null) return NotFound();
        var (row, _) = await ExpenditureTax.ReadAsync(db, party.Id, log, ct);
        if (row?.TaxSubmittedOn is null) return NotFound();
        var full = ExpenditureTax.Resolve(ExpenditureInvoices.StorageRoot(env, portal.Value), which == ExpenditureTax.GstFile ? row.TaxGstFile : row.TaxPanFile);
        if (full is null) return NotFound();
        var name = (which == ExpenditureTax.GstFile ? "GST-certificate-" : "PAN-card-") + party.Id + Path.GetExtension(full).ToLowerInvariant();
        return PhysicalFile(full, ExpenditureTax.ContentType(full), name, enableRangeProcessing: true);
    }

    // ------------------------------------------------------------------ helpers

    private const string AlreadyReviewed = "This invoice has already been reviewed. Please reload the page.";

    /// <summary>2026-12-15: "consultant organisation" on Consultancy (it said "this agency" there too).</summary>
    private ObjectResult Forbidden() =>
        this.Problem(title: $"Only the master admin who created this {ExpenditureInvoiceMails.PartyWord(host)} can review its invoices.", statusCode: 403);

    /// <summary>The invoice and its party, when the signed-in user may see it (the agency: only its own).</summary>
    private async Task<(ExpenditureInvoices.Row? Row, ExpenditureParty? Party)> InvoiceAsync(int id, CancellationToken ct)
    {
        ExpenditureInvoices.Row? row;
        try { row = (await db.QuerySqlAsync<ExpenditureInvoices.Row>(ExpenditureInvoices.FindSql, new { Id = id }, ct)).FirstOrDefault(); }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Invoice {Id} not read", id);
            return (null, null);
        }
        if (row?.PartyId is null) return (null, null);
        var party = await ExpenditureParties.FindAsync(db, CurrentUser, await LoginUserScope.ForAsync(HttpContext, ct), row.PartyId, ct);
        return party is null ? (null, null) : (row, party);
    }

    private async Task<ExpenditureInvoices.MonthFigures> LiveAsync(string partyId, DateTime month, CancellationToken ct)
    {
        var m = new DateTime(month.Year, month.Month, 1);
        var counts = await ExpenditureQueries.MonthsAsync(db, host, partyId, m, m.AddMonths(1), log, ct);
        var rates = await ExpenditureRates.ListAsync(db, host, log, ct);
        return ExpenditureInvoices.Figure(m, counts, ExpenditureQueries.GstOn(rates, Expenditure.KindOf(host), m.AddMonths(1).AddDays(-1)));
    }

    private async Task<decimal> ApprovedAsync(ExpenditureFilter f, Dictionary<string, ExpenditureParty> visible, CancellationToken ct)
    {
        try
        {
            var from = new DateTime(f.From.Year, f.From.Month, 1);
            return (await db.QuerySqlAsync<ExpenditureInvoices.Row>(ExpenditureInvoices.ListSql, new { f.PartyId }, ct))
                .Where(r => r.Status == ExpenditureInvoices.Approved && r.PartyId is not null && visible.ContainsKey(r.PartyId.Trim())
                            && r.InvoiceMonth >= from && r.InvoiceMonth < f.To)
                .Sum(r => r.PortalAmount);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Approved invoices not read");
            return 0;
        }
    }

    public sealed class PoNumberRow
    {
        public string? PartyId { get; init; }
        public string? Level { get; init; }
        public string? PoNumber { get; init; }
    }

    internal const string PoNumbersSql =
        "SELECT PartyId, Level, PoNumber FROM dbo.PurchaseOrders WHERE (@PartyId IS NULL OR PartyId = @PartyId) ORDER BY PoDate, Id;";

    private async Task<IReadOnlyList<PoNumberRow>> PoNumbersAsync(string? partyId, CancellationToken ct)
    {
        try { return await db.QuerySqlAsync<PoNumberRow>(PoNumbersSql, new { PartyId = partyId }, ct); }
        catch (DbException) { return []; }
    }

    private static int LevelOrder(string level) => LevelRegistry.Find(level)?.OrderNo ?? int.MaxValue;

    private bool Filter(string? partyId, string? level, string? state, string? from, string? to, out ExpenditureFilter f, out string? problem)
    {
        f = new ExpenditureFilter(null, null, null, ExpenditureFilter.Start, ExpenditureFilter.End);
        problem = "Invalid filter.";
        var party = string.IsNullOrWhiteSpace(partyId) ? null : partyId.Trim();
        if (party is { Length: > 50 }) return false;
        string? lv = null;
        if (!string.IsNullOrWhiteSpace(level))
        {
            IEnumerable<string> levels = host.System == PortalSystem.Consultancy ? LevelRegistry.Handholding : LevelRegistry.All.Select(l => l.Code);
            lv = levels.FirstOrDefault(l => Expenditure.Same(l, level.Replace("-", "")));
            if (lv is null) return false;
        }
        string? st = null;
        if (!string.IsNullOrWhiteSpace(state))
        {
            st = Dashboard.DashboardFilters.StateNames.FirstOrDefault(s => Expenditure.Same(s, state));
            if (st is null) return false;
        }
        var start = ExpenditureFilter.Start;
        var end = ExpenditureFilter.End;
        if (!string.IsNullOrWhiteSpace(from))
        {
            if (Expenditure.Day(from) is not { } d) return false;
            start = d;
        }
        if (!string.IsNullOrWhiteSpace(to))
        {
            if (Expenditure.Day(to) is not { } d) return false;
            end = d.AddDays(1);
        }
        if (end <= start)
        {
            problem = "The end date is before the start date.";
            return false;
        }
        f = new ExpenditureFilter(party, lv, st, start, end);
        problem = null;
        return true;
    }

    private sealed class KeyComparer : IEqualityComparer<(string Party, string Level)>
    {
        public bool Equals((string Party, string Level) a, (string Party, string Level) b) => Expenditure.Same(a.Party, b.Party) && Expenditure.Same(a.Level, b.Level);
        public int GetHashCode((string Party, string Level) k) => HashCode.Combine(k.Party.ToUpperInvariant(), k.Level.ToUpperInvariant());
    }
}
