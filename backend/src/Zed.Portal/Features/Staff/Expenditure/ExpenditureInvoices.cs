using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Portal.Features.Staff.Expenditure;

/// <summary>
/// The monthly invoices (dbo.ExpenditureInvoices, migration 0098): the agency (organisation) uploads one per month (number,
/// date, amount, PDF); the portal keeps that month's own figures with it (cases and amount at the frozen rates, plus GST); the
/// master admin who created the agency approves it or returns it with remarks; after Returned it is uploaded again.
/// Approved invoices wait for the ERP (ErpExport = Pending).
/// <para>
/// TODO(ERP): the ERP integration of today (Zed.Core.Finance.ErpFinanceService, on or off by the Admin's Invoices switch) posts the MSMEs'
/// customer invoices and receipts only; it has no vendor bill. When QCI's ERP API for vendor invoices is given, post the
/// Approved rows whose ErpExport is 'Pending' (PartyId, InvoiceNo, InvoiceDate, InvoiceAmount, PortalAmount, GstPercent, the
/// PDF) from a job behind a switch of the Admin, and set ErpExport to 'Sent' (ErpReference, ErpExportedOn) or 'Failed'.
/// Nothing is sent to the ERP now.
/// </para>
/// </summary>
public static partial class ExpenditureInvoices
{
    public const string Submitted = "Submitted";
    public const string Approved = "Approved";
    public const string Returned = "Returned";
    public const string ErpPending = "Pending";

    public const long MaxBytes = 5 * 1024 * 1024;
    public const int MaxRemarks = 2000;
    public const decimal MaxAmount = 10_000_000_000m;
    public const string Folder = "Uploads/ExpenditureInvoices";

    public sealed class Row
    {
        public int Id { get; init; }
        public string? PartyId { get; init; }
        public DateTime InvoiceMonth { get; init; }
        public string? InvoiceNo { get; init; }
        public DateTime InvoiceDate { get; init; }
        public decimal InvoiceAmount { get; init; }
        public string? FilePath { get; init; }
        public int PortalCompleted { get; init; }
        public int PortalRejected { get; init; }
        public int PortalSurveillance { get; init; }
        public int PortalMilestones { get; init; }
        public decimal PortalAmount { get; init; }
        public decimal GstPercent { get; init; }
        public decimal PortalTotal { get; init; }
        public string? Status { get; init; }
        public string? Remarks { get; init; }
        public DateTime? SubmittedOn { get; init; }
        public string? ReviewedByName { get; init; }
        public DateTime? ReviewedOn { get; init; }
        public string? ErpExport { get; init; }
        /// <summary>2026-12-15 (migration 0170): every upload and review, a JSON array of <see cref="ReviewStep"/>; NULL before 0170.</summary>
        public string? ReviewLog { get; init; }
    }

    // ------------------------------------------------------------------ 2026-12-15: the invoice's history (migration 0170)

    public const string StepUploaded = "Uploaded";

    /// <summary>One step of an invoice: "Uploaded" (number and amount), "Returned" (remarks) or "Approved".</summary>
    public sealed record ReviewStep(string Step, DateTime On, string? By, string? InvoiceNo = null, decimal? Amount = null, string? Remarks = null);

    private static readonly System.Text.Json.JsonSerializerOptions LogJson = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// The invoice's steps, oldest first: its log, or for an invoice uploaded before migration 0170 its upload and last review read
    /// from the row (the remarks of a return approved later were overwritten then).
    /// </summary>
    public static IReadOnlyList<ReviewStep> History(Row r)
    {
        if (!string.IsNullOrWhiteSpace(r.ReviewLog))
        {
            try
            {
                if (System.Text.Json.JsonSerializer.Deserialize<List<ReviewStep>>(r.ReviewLog, LogJson) is { Count: > 0 } steps) return steps;
            }
            catch (System.Text.Json.JsonException)
            {
                // A damaged log: the row's own dates below.
            }
        }
        var list = new List<ReviewStep>();
        if (r.SubmittedOn is { } on) list.Add(new ReviewStep(StepUploaded, on, null, r.InvoiceNo, r.InvoiceAmount));
        if (r.Status is Returned or Approved && r.ReviewedOn is { } reviewed)
            list.Add(new ReviewStep(r.Status, reviewed, r.ReviewedByName, Remarks: r.Remarks, Amount: r.Status == Approved ? r.InvoiceAmount : null));
        return list;
    }

    /// <summary>The log with one more step (the row's history first, so an invoice from before 0170 keeps its upload).</summary>
    public static string LogWith(Row? r, ReviewStep step) =>
        System.Text.Json.JsonSerializer.Serialize((r is null ? [] : History(r)).Append(step).ToList(), LogJson);

    private const string Columns =
        "Id, PartyId, InvoiceMonth, InvoiceNo, InvoiceDate, InvoiceAmount, FilePath, PortalCompleted, PortalRejected, PortalSurveillance, " +
        "PortalMilestones, PortalAmount, GstPercent, PortalTotal, Status, Remarks, SubmittedOn, ReviewedByName, ReviewedOn, ErpExport, ReviewLog";

    internal const string ListSql = "SELECT TOP (1000) " + Columns + " FROM dbo.ExpenditureInvoices WHERE (@PartyId IS NULL OR PartyId = @PartyId) " +
                                    "ORDER BY InvoiceMonth DESC, Id DESC;";
    internal const string FindSql = "SELECT " + Columns + " FROM dbo.ExpenditureInvoices WHERE Id = @Id;";

    /// <summary>2026-12-15: the invoices of a period (a financial year) without a cap, for the list's own filters and pages.</summary>
    internal const string PeriodSql = "SELECT " + Columns + " FROM dbo.ExpenditureInvoices WHERE (@PartyId IS NULL OR PartyId = @PartyId) " +
                                      "AND InvoiceMonth >= @From AND InvoiceMonth < @To;";

    /// <summary>2026-12-15: every invoice waiting for someone (to review, returned), whatever its year.</summary>
    internal const string OpenSql = "SELECT " + Columns + " FROM dbo.ExpenditureInvoices WHERE (@PartyId IS NULL OR PartyId = @PartyId) " +
                                    "AND Status IN ('Submitted', 'Returned');";

    /// <summary>2026-12-15: the month of the first invoice (the first financial year to offer).</summary>
    internal const string FirstSql = "SELECT MIN(InvoiceMonth) FROM dbo.ExpenditureInvoices WHERE (@PartyId IS NULL OR PartyId = @PartyId);";

    /// <summary>
    /// 2026-12-15: a submitted invoice that was returned before (the return's remarks stay on the row until it is approved): "Uploaded
    /// again after return".
    /// </summary>
    public static bool Resubmitted(Row r) =>
        r.Status == Submitted && (History(r).Any(s => s.Step == Returned) || (r.ReviewLog is null && !string.IsNullOrWhiteSpace(r.Remarks)));

    /// <summary>2026-12-15: the days a submitted invoice has waited for its review (Indian dates).</summary>
    public static int? WaitDays(Row r) =>
        r.Status == Submitted && r.SubmittedOn is { } on ? Math.Max(0, (Expenditure.Today - on.AddMinutes(330).Date).Days) : null;

    private const string Figures =
        "PortalCompleted = @Completed, PortalRejected = @Rejected, PortalSurveillance = @Surveillance, PortalMilestones = @Milestones, " +
        "PortalAmount = @Amount, GstPercent = @Gst, PortalTotal = @Total";

    internal const string InsertSql =
        "INSERT INTO dbo.ExpenditureInvoices (PartyId, InvoiceMonth, InvoiceNo, InvoiceDate, InvoiceAmount, FilePath, PortalCompleted, PortalRejected, " +
        "PortalSurveillance, PortalMilestones, PortalAmount, GstPercent, PortalTotal, Status, SubmittedBy, SubmittedOn, ReviewLog) " +
        "SELECT @PartyId, @Month, @InvoiceNo, @InvoiceDate, @InvoiceAmount, @FilePath, @Completed, @Rejected, @Surveillance, @Milestones, @Amount, @Gst, @Total, " +
        "'Submitted', @By, SYSUTCDATETIME(), @Log WHERE NOT EXISTS (SELECT 1 FROM dbo.ExpenditureInvoices WHERE PartyId = @PartyId AND InvoiceMonth = @Month);";

    /// <summary>Uploaded again after Returned: the same row, Submitted again (the return's remarks stay until the next review).</summary>
    internal const string ResubmitSql =
        "UPDATE dbo.ExpenditureInvoices SET InvoiceNo = @InvoiceNo, InvoiceDate = @InvoiceDate, InvoiceAmount = @InvoiceAmount, FilePath = @FilePath, " +
        Figures + ", Status = 'Submitted', SubmittedBy = @By, SubmittedOn = SYSUTCDATETIME(), ReviewedBy = NULL, ReviewedByName = NULL, ReviewedOn = NULL, ReviewLog = @Log " +
        "WHERE Id = @Id AND Status = 'Returned';";

    /// <summary>Approved with the month's figures as they are at approval (the cases' rates are final from then on).</summary>
    internal const string ApproveSql =
        "UPDATE dbo.ExpenditureInvoices SET Status = 'Approved', " + Figures + ", Remarks = @Remarks, ReviewedBy = @By, ReviewedByName = @ByName, ReviewedOn = SYSUTCDATETIME(), " +
        "ErpExport = 'Pending', ReviewLog = @Log WHERE Id = @Id AND Status = 'Submitted';";

    internal const string ReturnSql =
        "UPDATE dbo.ExpenditureInvoices SET Status = 'Returned', Remarks = @Remarks, ReviewedBy = @By, ReviewedByName = @ByName, ReviewedOn = SYSUTCDATETIME(), ReviewLog = @Log " +
        "WHERE Id = @Id AND Status = 'Submitted';";

    /// <summary>A month's figures as the portal works them out.</summary>
    public sealed record MonthFigures(DateTime Month, int Completed, int Rejected, int Surveillance, int Milestones, decimal Amount, decimal Gst, decimal Total)
    {
        public int Cases => Completed + Rejected + Surveillance + Milestones;
    }

    public static MonthFigures Figure(DateTime month, IEnumerable<ExpenditureQueries.MonthCount> counts, decimal gst)
    {
        var mine = counts.Where(c => c.Month.Year == month.Year && c.Month.Month == month.Month).ToList();
        int Of(string kind) => mine.Where(c => c.Kind == kind).Sum(c => c.Cases);
        var amount = mine.Sum(c => c.Amount);
        return new MonthFigures(month, Of(Expenditure.Completed), Of(Expenditure.Rejected), Of(Expenditure.Surveillance), Of(Expenditure.Milestone),
            amount, gst, Total(amount, gst));
    }

    public static decimal Total(decimal amount, decimal gst) => decimal.Round(amount * (100 + gst) / 100, 2, MidpointRounding.AwayFromZero);

    public sealed record View(
        int Id, string PartyId, string PartyName, string Month, string MonthLabel, string InvoiceNo, string InvoiceDate, decimal InvoiceAmount,
        int PortalCompleted, int PortalRejected, int PortalSurveillance, int PortalMilestones, int PortalCases, decimal PortalAmount, decimal GstPercent,
        decimal PortalTotal, decimal Difference, string Status, string? Remarks, DateTime? SubmittedOn, string? ReviewedBy, DateTime? ReviewedOn,
        string? ErpExport, bool CanReview, IReadOnlyList<ReviewStep>? History = null);

    public static View ToView(Row r, string partyName, bool canReview) => new(
        r.Id, r.PartyId?.Trim() ?? "", partyName, r.InvoiceMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture), MonthLabel(r.InvoiceMonth),
        r.InvoiceNo ?? "", r.InvoiceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), r.InvoiceAmount,
        r.PortalCompleted, r.PortalRejected, r.PortalSurveillance, r.PortalMilestones,
        r.PortalCompleted + r.PortalRejected + r.PortalSurveillance + r.PortalMilestones, r.PortalAmount, r.GstPercent, r.PortalTotal,
        r.InvoiceAmount - r.PortalTotal, r.Status ?? "", r.Remarks, r.SubmittedOn, r.ReviewedByName, r.ReviewedOn, r.ErpExport,
        canReview && r.Status == Submitted, History(r));

    public static string MonthLabel(DateTime m) => m.ToString("MMM yyyy", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 /\-_.]{0,59}$")]
    private static partial Regex InvoiceNoPattern();

    public static bool ValidInvoiceNo(string? value) => value is not null && InvoiceNoPattern().IsMatch(value.Trim());

    private static readonly MasterUploads.FileType[] Pdf =
    [
        new(".pdf", ["application/pdf"], h => h.Length >= 5 && h[0] == '%' && h[1] == 'P' && h[2] == 'D' && h[3] == 'F' && h[4] == '-'),
    ];

    /// <summary>Null when the file is a PDF of at most 5 MB (extension, declared type and content); otherwise why not.</summary>
    public static async Task<string?> CheckAsync(IFormFile? file, CancellationToken ct)
    {
        var (_, error) = await MasterUploads.CheckAsync(file, Pdf, MaxBytes, ct);
        if (error is not null) return error.Replace("Allowed types: .pdf", "Please upload the invoice as a PDF.");
        return await PdfCompleteAsync(file!, ct) ? null : "The file is not a complete PDF. Please upload the invoice PDF again.";
    }

    /// <summary>The end of a PDF: "%%EOF" in its last kilobyte (a truncated or disguised file has none).</summary>
    public static async Task<bool> PdfCompleteAsync(IFormFile file, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        var tail = new byte[Math.Min(1024, (int)Math.Min(file.Length, 1024))];
        s.Seek(-tail.Length, SeekOrigin.End);
        await s.ReadExactlyAsync(tail, ct);
        return System.Text.Encoding.ASCII.GetString(tail).Contains("%%EOF", StringComparison.Ordinal);
    }

    public static string StorageRoot(IWebHostEnvironment env, PortalOptions portal) => Path.GetFullPath(Path.Combine(env.ContentRootPath, portal.StorageRoot));

    /// <summary>Saves the PDF as Uploads/ExpenditureInvoices/{party}/Invoice_{yyyyMM}_{time}_{random}.pdf; returns that relative path.</summary>
    public static async Task<string> SaveAsync(IFormFile file, string root, string partyId, DateTime month, CancellationToken ct)
    {
        var party = new string(partyId.Where(char.IsAsciiLetterOrDigit).ToArray());
        if (party.Length == 0) throw new InvalidOperationException("No party folder.");
        var folder = $"{Folder}/{party}";
        var name = $"Invoice_{month:yyyyMM}_{DateTime.Now:yyyyMMddHHmmss}_{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}.pdf";
        await MasterUploads.SaveAsync(file, root, folder, name, ct);
        return $"{folder}/{name}";
    }

    /// <summary>The stored file, only inside the invoices folder of the storage root; null otherwise.</summary>
    public static string? Resolve(string root, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        var baseDir = Path.GetFullPath(Path.Combine(root, Folder.Replace('/', Path.DirectorySeparatorChar))) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
    }
}

/// <summary>The agency's (consultant organisation's) own invoices: its sign-in on main (Consultancy).</summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy)]
[Route("api/staff/expenditure/my")]
[StaffRoles(UserRole.Agency)]
public sealed class MyInvoicesController(
    ISqlExecutor db, PortalHost host, IWebHostEnvironment env, IOptions<PortalOptions> portal, ILogger<MyInvoicesController> log,
    IHtmlTemplateRenderer templates, IEmailSender email) : StaffApiController
{

    /// <param name="GstAmount">The GST on <paramref name="Amount"/> (Total less Amount).</param>
    /// <param name="Ended">False for the current month: its figures are shown, its invoice is uploaded once it has ended.</param>
    /// <param name="CanUpload">The month has ended, has cases and no invoice, or its invoice was returned. Uploading also needs
    /// the tax details (<see cref="MyResponse.Tax"/>). 2026-12-06 (Consultant Organisation audit): a month without cases has
    /// nothing to invoice (it offered Upload Invoice on every empty month).</param>
    public sealed record MonthView(string Month, string Label, int Completed, int Rejected, int Surveillance, int Milestones, int Cases,
        decimal Amount, decimal GstPercent, decimal GstAmount, decimal Total, ExpenditureInvoices.View? Invoice, bool Ended, bool CanUpload, int NoRate = 0);

    /// <param name="Fy">2026-12-15: the financial year shown (its first year: 2026 = FY 2026-27).</param>
    /// <param name="Years">The financial years to switch to, newest first: from the first counted case or invoice to the current one.</param>
    public sealed record MyResponse(string PartyId, string PartyName, string Kind, ExpenditureTax.View Tax, IReadOnlyList<MonthView> Months,
        int Fy = 0, IReadOnlyList<ExpenditureController.Option>? Years = null);

    /// <summary>
    /// The months of one financial year (2026-12-15, approved design "Monthly invoices: built for many records"; it listed the current
    /// month and the 12 before it, so an older month with cases and no invoice could not be reached): April to the current month in
    /// the current year, April to March in an earlier one. A month with an approved invoice shows the invoice's frozen figures (a
    /// case counted later goes to the first month not approved, see ExpenditureSweep).
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<MyResponse>> Get(int? fy, CancellationToken ct)
    {
        var party = (await ExpenditureParties.ForAsync(db, CurrentUser, ct)).FirstOrDefault();
        if (party is null) return NotFound();
        var currentFy = Expenditure.FyOf(Expenditure.Today);
        var year = fy ?? currentFy;
        if (year < 2000 || year > currentFy) return this.Problem400("Please choose a financial year.");
        await ExpenditureSweep.RunAsync(db, host, log, ct);
        IReadOnlyList<ExpenditureInvoices.Row> invoices;
        try { invoices = await db.QuerySqlAsync<ExpenditureInvoices.Row>(ExpenditureInvoices.ListSql, new { PartyId = party.Id }, ct); }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Invoices of {Party} not read (is migration 0098 applied?)", party.Id);
            invoices = [];
        }
        var current = new DateTime(Expenditure.Today.Year, Expenditure.Today.Month, 1);
        var start = Expenditure.FyStart(year);
        var last = year == currentFy ? current : start.AddMonths(11);
        var months = Enumerable.Range(0, (last.Year - start.Year) * 12 + last.Month - start.Month + 1).Select(i => last.AddMonths(-i)).ToList();
        var counts = await ExpenditureQueries.MonthsAsync(db, host, party.Id, start, last.AddMonths(1), log, ct);
        var firstCase = await ExpenditureQueries.FirstCountedAsync(db, host, party.Id, log, ct);
        var firstFy = new[] { currentFy, firstCase is { } fc ? Expenditure.FyOf(fc) : currentFy }
            .Concat(invoices.Select(i => Expenditure.FyOf(i.InvoiceMonth))).Min();
        var years = Enumerable.Range(firstFy, currentFy - firstFy + 1).Reverse()
            .Select(y => new ExpenditureController.Option(y.ToString(CultureInfo.InvariantCulture), Expenditure.FyLabel(y))).ToList();
        var rates = await ExpenditureRates.ListAsync(db, host, log, ct);
        var tax = await ExpenditureTax.ViewAsync(db, party.Id, log, ct);
        return new MyResponse(party.Id, party.Name, Expenditure.KindOf(host), tax, months.Select(m =>
        {
            var inv = invoices.FirstOrDefault(i => i.InvoiceMonth.Year == m.Year && i.InvoiceMonth.Month == m.Month);
            // 2026-12-15: an approved month keeps the figures it was approved with (never live figures above them).
            var f = inv?.Status == ExpenditureInvoices.Approved
                ? new ExpenditureInvoices.MonthFigures(m, inv.PortalCompleted, inv.PortalRejected, inv.PortalSurveillance, inv.PortalMilestones,
                    inv.PortalAmount, inv.GstPercent, inv.PortalTotal)
                : ExpenditureInvoices.Figure(m, counts, ExpenditureQueries.GstOn(rates, Expenditure.KindOf(host), m.AddMonths(1).AddDays(-1)));
            var ended = m < current;
            return new MonthView(m.ToString("yyyy-MM", CultureInfo.InvariantCulture), ExpenditureInvoices.MonthLabel(m), f.Completed, f.Rejected, f.Surveillance,
                f.Milestones, f.Cases, f.Amount, f.Gst, f.Total - f.Amount, f.Total, inv is null ? null : ExpenditureInvoices.ToView(inv, party.Name, false),
                ended, ended && (inv is null ? f.Cases > 0 : inv.Status == ExpenditureInvoices.Returned),
                inv?.Status == ExpenditureInvoices.Approved ? 0 : counts.Where(c => c.Month.Year == m.Year && c.Month.Month == m.Month).Sum(c => c.NoRate));
        }).ToList(), year, years);
    }

    /// <summary>
    /// The one-time tax details (migration 0100): GSTIN, PAN (characters 3-12 of the GSTIN), the GST registration certificate
    /// and the PAN card, and the declaration. Locked once submitted: a second submission is refused.
    /// </summary>
    [HttpPost("tax")]
    [RequestSizeLimit(2 * ExpenditureTax.MaxBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 2 * ExpenditureTax.MaxBytes + 64 * 1024)]
    public async Task<ActionResult<MessageResponse>> SubmitTax([FromForm] string? gstin, [FromForm] string? pan, [FromForm] string? declaration,
        IFormFile? gstFile, IFormFile? panFile, CancellationToken ct)
    {
        var party = (await ExpenditureParties.ForAsync(db, CurrentUser, ct)).FirstOrDefault();
        if (party is null) return NotFound();
        var (row, available) = await ExpenditureTax.ReadAsync(db, party.Id, log, ct);
        if (!available) return this.Problem400("The tax details cannot be saved yet. Please try again later.");
        if (row?.TaxSubmittedOn is { } on) return Locked(on);

        var g = gstin?.Trim().ToUpperInvariant();
        if (ExpenditureTax.GstinProblem(g) is { } gp) return this.Problem400(gp);
        var p = pan?.Trim().ToUpperInvariant();
        if (ExpenditureTax.PanProblem(p, g!) is { } pp) return this.Problem400(pp);
        var (gstType, gstError) = await ExpenditureTax.CheckAsync(gstFile, "GST registration certificate", ct);
        if (gstError is not null) return this.Problem400(gstError);
        var (panType, panError) = await ExpenditureTax.CheckAsync(panFile, "PAN card", ct);
        if (panError is not null) return this.Problem400(panError);
        if (!string.Equals(declaration?.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            return this.Problem400("Please tick the declaration: the details are correct and cannot be changed later.");

        var root = ExpenditureInvoices.StorageRoot(env, portal.Value);
        var gstPath = await ExpenditureTax.SaveAsync(gstFile!, root, party.Id, "GstCertificate", gstType!.Extension, ct);
        var panPath = await ExpenditureTax.SaveAsync(panFile!, root, party.Id, "PanCard", panType!.Extension, ct);
        var changed = await db.ExecuteSqlAsync(ExpenditureTax.SubmitSql,
            new { PartyId = party.Id, Gstin = g, Pan = p, GstFile = gstPath, PanFile = panPath, By = ActorId }, ct);
        if (changed == 0)
        {
            // Submitted meanwhile (another tab or sub-user): the first submission stays.
            ExpenditureTax.Discard(root, gstPath, panPath);
            return Locked((await ExpenditureTax.ReadAsync(db, party.Id, log, ct)).Row?.TaxSubmittedOn ?? DateTime.UtcNow);
        }
        log.LogInformation("{Actor} submitted the tax details of {Party} (GSTIN {Gstin})", ActorId, party.Id, g);
        return new MessageResponse("Your GSTIN and PAN are saved. You can now upload your invoices.");
    }

    public const string TaxFirst =
        "Please submit your GSTIN and PAN with the GST registration certificate and PAN card first (once): invoices can be uploaded after that.";

    private ObjectResult Locked(DateTime on) => this.Problem(
        title: $"Your GSTIN and PAN were submitted on {on.AddMinutes(330).ToString("dd MMM yyyy", CultureInfo.InvariantCulture)} and cannot be changed.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>Uploads the month's invoice (or uploads it again after Returned).</summary>
    [HttpPost("invoices")]
    [RequestSizeLimit(ExpenditureInvoices.MaxBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = ExpenditureInvoices.MaxBytes + 64 * 1024)]
    public async Task<ActionResult<MessageResponse>> Upload([FromForm] string? month, [FromForm] string? invoiceNo, [FromForm] string? invoiceDate,
        [FromForm] string? invoiceAmount, IFormFile? file, CancellationToken ct)
    {
        var party = (await ExpenditureParties.ForAsync(db, CurrentUser, ct)).FirstOrDefault();
        if (party is null) return NotFound();
        // 2026-11-18 (the user): the GSTIN and PAN (with their documents) come first, once.
        if ((await ExpenditureTax.ReadAsync(db, party.Id, log, ct)).Row?.TaxSubmittedOn is null)
            return this.Problem400(TaxFirst);
        var current = new DateTime(Expenditure.Today.Year, Expenditure.Today.Month, 1);
        if (Expenditure.Month(month) is not { } m || m >= current || m < current.AddYears(-3))
            return this.Problem400("Please choose a month that has ended.");
        if (!ExpenditureInvoices.ValidInvoiceNo(invoiceNo)) return this.Problem400("Please enter the invoice number (letters, digits and / - _ . only, up to 60 characters).");
        if (Expenditure.Day(invoiceDate) is not { } date || date < m || date > Expenditure.Today)
            return this.Problem400("Please enter the invoice date (in or after the month, not in the future).");
        if (!decimal.TryParse(invoiceAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0
            || amount > ExpenditureInvoices.MaxAmount || decimal.Round(amount, 2) != amount)
            return this.Problem400("Please enter the invoice amount in rupees, GST included (at most two decimals).");
        if (await ExpenditureInvoices.CheckAsync(file, ct) is { } fileProblem) return this.Problem400(fileProblem);

        var existing = (await db.QuerySqlAsync<ExpenditureInvoices.Row>(ExpenditureInvoices.ListSql, new { PartyId = party.Id }, ct))
            .FirstOrDefault(i => i.InvoiceMonth.Year == m.Year && i.InvoiceMonth.Month == m.Month);
        if (existing is not null && existing.Status != ExpenditureInvoices.Returned)
            return this.Problem400($"The invoice for {ExpenditureInvoices.MonthLabel(m)} is already {existing.Status!.ToLowerInvariant()}.");

        await ExpenditureSweep.RunAsync(db, host, log, ct, force: true);
        var counts = await ExpenditureQueries.MonthsAsync(db, host, party.Id, m, m.AddMonths(1), log, ct);
        var rates = await ExpenditureRates.ListAsync(db, host, log, ct);
        var f = ExpenditureInvoices.Figure(m, counts, ExpenditureQueries.GstOn(rates, Expenditure.KindOf(host), m.AddMonths(1).AddDays(-1)));
        if (existing is null && f.Cases == 0)
            return this.Problem400($"There is nothing to invoice for {ExpenditureInvoices.MonthLabel(m)}: no case counted in that month.");
        var path = await ExpenditureInvoices.SaveAsync(file!, ExpenditureInvoices.StorageRoot(env, portal.Value), party.Id, m, ct);
        var args = new
        {
            Id = existing?.Id ?? 0, PartyId = party.Id, Month = m, InvoiceNo = invoiceNo!.Trim(), InvoiceDate = date, InvoiceAmount = amount, FilePath = path,
            f.Completed, f.Rejected, f.Surveillance, f.Milestones, f.Amount, Gst = f.Gst, f.Total, By = ActorId,
            // 2026-12-15 (migration 0170): each upload is a step of the invoice's history.
            Log = ExpenditureInvoices.LogWith(existing, new ExpenditureInvoices.ReviewStep(ExpenditureInvoices.StepUploaded, DateTime.UtcNow, ActorName,
                invoiceNo!.Trim(), amount)),
        };
        var changed = await db.ExecuteSqlAsync(existing is null ? ExpenditureInvoices.InsertSql : ExpenditureInvoices.ResubmitSql, args, ct);
        if (changed == 0) return this.Problem400("This month's invoice was submitted meanwhile. Please reload the page.");
        log.LogInformation("{Actor} submitted invoice {No} of {Party} for {Month:yyyy-MM} ({Amount})", ActorId, args.InvoiceNo, party.Id, m, amount);
        await ExpenditureInvoiceMails.SubmittedAsync(new ExpenditureInvoiceMails.Context(db, templates, email, host, portal.Value.PublicBaseUrl, log),
            party, m, args.InvoiceNo, date, amount, f, existing is not null, ct);
        return new MessageResponse($"Invoice for {ExpenditureInvoices.MonthLabel(m)} submitted.");
    }
}
