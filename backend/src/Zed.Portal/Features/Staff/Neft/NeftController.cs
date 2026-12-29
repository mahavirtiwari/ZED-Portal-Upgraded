using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Schemes;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Staff.Neft;

/// <summary>
/// NEFT reimbursement of financial assistance (StateCoordinator landing pages). Port of NeftController
/// (Views/Neft/NewTransactions, ApprovedTransactions, RejectedTransactions) over
/// SP_NEFT_TRANSACTIONS_BY_STATUS and SP_NEFT_UPDATE_TRANSACTION_STATUS.
/// <para>
/// "Transactions" are FinancialAssistance rows whose verification the agency approved
/// (VerificationStatus 4). Approving one records the NEFT payment details and moves it to 6
/// (reimbursed), then mails the MSME.
/// </para>
/// <para>Differences from the MVC actions (see the security notes in the report):</para>
/// <list type="bullet">
/// <item>The procedure lists every state's applications; here a coordinator sees and approves only units
/// whose state (Msme.StateId or PStateId) is the StateCode of their sign-in. User ids listed under
/// <c>Neft:AllStatesUserIds</c> see all states (the legacy national NEFT desk).</item>
/// <item>The browser no longer chooses the status: the only action is "approve", allowed once, for an
/// application still at VerificationStatus 4 and not already approved or rejected. The ZED ID,
/// certification and row are taken from the procedure's list, not from the request.</item>
/// <item><c>SendMail</c> was a public action (any coordinator could trigger mails for any ZED ID); it is
/// no longer reachable. The legacy reject path also sent the "reimbursed" mail; reject was hidden in
/// the legacy page and is not offered.</item>
/// <item>Who approved is recorded in MsmeHistory and the log.</item>
/// </list>
/// <para>
/// Also served by Consultancy, where the rows are Technology Upgradation reimbursements (same statuses; the procedure adds
/// the unit's eligible technologies, CertId and the TU status). Their rows open the TU verification page.
/// </para>
/// </summary>
[Route("api/staff/neft")]
[StaffRoles(UserRole.StateCoordinator)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy)]
public sealed partial class NeftController(
    ISqlExecutor db,
    PortalHost host,
    IEmailSender email,
    IHtmlTemplateRenderer templates,
    IOptions<PortalOptions> portal,
    IOptions<EmailOptions> emailOptions,
    IConfiguration config,
    ILogger<NeftController> log) : StaffApiController
{
    public const int ApprovedByAgency = 4;
    public const int Reimbursed = 6;
    public const int TransactionApproved = 1;
    public const int TransactionRejected = 2;

    /// <summary>
    /// Columns shown on the three pages (the procedure returns Msme.*, MsmeBasicInformation's Udyog Aadhaar, employees,
    /// gender and social category, and FinancialAssistance.*). The legacy Rejected page also had GSTIN / TAN / UTR columns;
    /// those are in MsmePaymentInfo, which only the procedure's commented-out query joined (on ZedId), so they were always
    /// blank there: the main Rejected list adds them with <see cref="PaymentInfoSql"/>.
    /// </summary>
    public static readonly string[] Columns =
    [
        "TransactionId", "ZedId", "PUnitName", "EnterpriseName", "StateName", "PStateName", "CertificationType",
        "UdyogAadharNo", "TotalEmp", "Gender", "SocialCategoryName", "IsCouponUsed",
        "CategoryOfCertificate", "NameOfCertficate", "CertificationAgency", "CertficateNumber", "DateOfIssue", "ValidityOfCertificate",
        "ExpenditureCertficate", "AgencyOrSupplier", "InvoiceNo", "InvoiceBillDate", "AmountPaid", "EligibleAmount", "ModeOfPayment",
        "AccountNo", "IfscCode", "BranchAddress", "BankName", "VerificationStatus", "TransactionStatus",
        "ApproverDateOfReceiptOfPayment", "ApproverReferenceNo", "ApproverAmount", "Comments",
    ];

    /// <summary>Consultancy (ZED_CONSULTANT SP_NEFT_TRANSACTIONS_BY_STATUS): the Technology Upgradation columns.</summary>
    public static readonly string[] ConsultancyColumns =
    [
        "CertId", "FinancialAssistanceId", "TechnologyName", "NameOfTheManufacturer", "MakeOrModelName", "TechUpgradeStatus", "TotalPaidAfterQc",
    ];

    /// <summary>
    /// Main's Rejected page: GstinNumber, TanNumber and UtrNumber from the payment records of the listed units, joined on
    /// ZedId as the procedure's commented-out query did. A unit has one per paid level (and possibly retries): the row's
    /// own level (FinancialAssistance.CertificationType) is preferred, then the latest.
    /// </summary>
    internal const string PaymentInfoSql = """
        SELECT P.Id, P.ZedId, P.Certification, P.GstinNumber, P.TanNumber, P.UtrNumber
        FROM OPENJSON(@ZedIds) WITH (ZedId varchar(50) '$') J
        JOIN dbo.MsmePaymentInfo P ON P.ZedId = J.ZedId
        """;

    private sealed record PaymentInfoRow(int Id, string? ZedId, string? Certification, string? GstinNumber, string? TanNumber, string? UtrNumber);

    public enum NeftList { New, Approved, Rejected }

    public sealed record TransactionsResponse(IReadOnlyList<Dictionary<string, object?>> Transactions);

    /// <summary>GET api/staff/neft/transactions?list=new|approved|rejected</summary>
    [HttpGet("transactions")]
    public async Task<ActionResult<TransactionsResponse>> Transactions([FromQuery] string? list, CancellationToken ct)
    {
        if (!Enum.TryParse<NeftList>(list ?? "new", ignoreCase: true, out var which) || !Enum.IsDefined(which))
            return this.Problem400("Invalid list.");
        if (!CoordinatorAreas.HasList(CurrentUser, host.System)) return Forbid();

        var rows = await LoadAsync(which == NeftList.Approved ? "1" : "0", ct);
        var selected = rows.Where(r => which switch
        {
            NeftList.Approved => SchemeRows.Int(r, "VerificationStatus") == Reimbursed,
            NeftList.Rejected => SchemeRows.Int(r, "VerificationStatus") == ApprovedByAgency && SchemeRows.Int(r, "TransactionStatus") == TransactionRejected,
            _ => SchemeRows.Int(r, "VerificationStatus") == ApprovedByAgency && SchemeRows.Int(r, "TransactionStatus") is not (TransactionApproved or TransactionRejected),
        });
        string[] columns = host.System == PortalSystem.Consultancy ? [.. Columns, .. ConsultancyColumns] : Columns;
        var selectedRows = selected.ToList();
        var picked = selectedRows.Select(r => SchemeRows.Pick(r, columns)).ToList();
        if (host.System == PortalSystem.Main) await AddSchemeDetailsAsync(selectedRows, picked, ct);
        if (which == NeftList.Rejected && host.System == PortalSystem.Main && picked.Count > 0)
            await AddPaymentInfoAsync(picked, ct);
        return new TransactionsResponse(picked);
    }

    /// <summary>
    /// 2026-11-27 (incentive workflow check): an incentive scheme's application shares dbo.FinancialAssistance, so it is listed here
    /// too, but its claim is in FormAnswers: the certificate and invoice columns were blank, CertificationType showed the scheme's
    /// code and two schemes of one unit could not be told apart (a payment was recorded on the wrong one). Its row now carries the
    /// scheme (SchemeCode, SchemeName), the level it was granted for (CertificationType = SchemeLevel), the amount its agency approved
    /// (ApprovedAmount: the most the approval accepts) and the claim's identifying answers (ClaimDetails: the form's unique fields,
    /// e.g. invoice numbers, as a list of "Label: value").
    /// 2026-12-29 (the user): the same bill for another certificate is accepted, so a row also carries the unit's other claims with
    /// its bill number: ClaimDetailUses (one list per ClaimDetails line) or, on an old row, BillUsedIn. One read for the whole list.
    /// 2026-12-29 (rule 19): a Financial Assistance row, and a row of a scheme with dates that must be after the unit's registration in
    /// ZED, carries that day (RegisteredOn, yyyy-MM-dd); a scheme's row also those dates (ClaimDates: label and yyyy-MM-dd).
    /// </summary>
    private async Task AddSchemeDetailsAsync(IReadOnlyList<IDictionary<string, object?>> source, List<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        var store = HttpContext.RequestServices.GetService<Incentives.SchemeStore>();
        var bills = await Incentives.Staff.BillUses.ReadAsync(db, source.Select(r => r.Text("ZedId")), log, ct);
        var registered = await RegistrationDaysAsync(source.Select(r => r.Text("ZedId")), ct);
        var schemes = store is null ? [] : (await store.AllAsync(ct)).ToDictionary(d => d.Code, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < rows.Count; i++)
        {
            var code = source[i].Text("SchemeCode").Trim();
            var row = rows[i];
            var zedId = source[i].Text("ZedId");
            var id = SchemeRows.Int(source[i], "TransactionId") ?? 0;
            if (code.Length == 0)
            {
                var used = bills.Of(schemes.GetValueOrDefault(Incentives.SchemeTemplates.FaCode), zedId, id,
                    Incentives.Applicant.SchemeApplicantService.LegacyInvoiceField, source[i].Text("InvoiceNo"));
                if (used.Count > 0) row["BillUsedIn"] = used;
                row["RegisteredOn"] = registered.GetValueOrDefault(zedId.Trim());
                continue;
            }
            var def = schemes.GetValueOrDefault(code);
            row["SchemeCode"] = code;
            row["SchemeName"] = def?.Name is { Length: > 0 } name ? name : code;
            if (source[i].Text("SchemeLevel").Trim() is { Length: > 0 } level) row["CertificationType"] = level;
            row["ApprovedAmount"] = SchemeRows.Decimal(source[i], "ApprovedAmount");
            if (def is null) continue;
            var answers = Incentives.FormAnswers.Parse(source[i].Text("FormAnswers"));
            var details = Incentives.Applicant.ApplicantForm.UniqueValues(def.Form, answers)
                .Select(u => (Text: $"{u.Field.Label}: {u.Value}", Uses: u.With is null ? [] : bills.Of(def, zedId, id, u.Field.Key, u.Value)))
                .Where((d, n) => n < 6 || d.Uses.Count > 0).ToList();
            row["ClaimDetails"] = details.Count == 0 ? null : details.Select(d => d.Text).ToList();
            if (details.Any(d => d.Uses.Count > 0)) row["ClaimDetailUses"] = details.Select(d => d.Uses).ToList();
            var dates = def.Form.Sections.SelectMany(s => (answers.Sections.GetValueOrDefault(s.Key) ?? []).Where(item => item.Saved || !s.Repeating)
                    .SelectMany(item => s.Fields.Where(Incentives.SchemeRules.IsAfterRegistration).Select(f => new ClaimDate(f.Label, item.Values.GetValueOrDefault(f.Key)))))
                .Where(d => !string.IsNullOrWhiteSpace(d.Date)).ToList();
            if (dates.Count == 0) continue;
            row["ClaimDates"] = dates;
            row["RegisteredOn"] = registered.GetValueOrDefault(zedId.Trim());
        }
    }

    public sealed record ClaimDate(string Label, string? Date);

    /// <summary>The registration day in ZED of the units (the earliest row of a ZED ID).</summary>
    internal const string RegistrationDaysSql = """
        SELECT J.ZedId, MIN(M.CreatedDate) AS RegisteredOn FROM OPENJSON(@ZedIds) WITH (ZedId varchar(50) '$') J
        JOIN dbo.Msme M ON M.ZedId = J.ZedId GROUP BY J.ZedId;
        """;

    public sealed class RegistrationRow
    {
        public string? ZedId { get; init; }
        public DateTime? RegisteredOn { get; init; }
    }

    /// <summary>Information only: when it cannot be read the list opens without it.</summary>
    private async Task<Dictionary<string, string?>> RegistrationDaysAsync(IEnumerable<string> zedIds, CancellationToken ct)
    {
        var ids = zedIds.Select(z => z.Trim()).Where(z => z.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var days = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (ids.Count == 0) return days;
        try
        {
            foreach (var r in await db.QuerySqlAsync<RegistrationRow>(RegistrationDaysSql,
                new { ZedIds = new Dapper.DbString { Value = System.Text.Json.JsonSerializer.Serialize(ids), IsAnsi = false, Length = -1 } }, ct))
                days[r.ZedId?.Trim() ?? ""] = Incentives.Staff.SchemeReview.IsoDay(r.RegisteredOn);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "The registration days of {Units} unit(s) were not read", ids.Count);
        }
        return days;
    }

    private async Task AddPaymentInfoAsync(List<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        var zedIds = rows.Select(r => r.Text("ZedId").Trim()).Where(z => z.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var payments = (await db.QuerySqlAsync<PaymentInfoRow>(PaymentInfoSql,
                new { ZedIds = new Dapper.DbString { Value = System.Text.Json.JsonSerializer.Serialize(zedIds), IsAnsi = false, Length = -1 } }, ct))
            .ToLookup(p => p.ZedId?.Trim() ?? "", StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var level = row.Text("CertificationType");
            var payment = payments[row.Text("ZedId").Trim()]
                .OrderByDescending(p => SchemeRows.Same(p.Certification, level))
                .ThenByDescending(p => p.Id)
                .FirstOrDefault();
            row["GstinNumber"] = payment?.GstinNumber;
            row["TanNumber"] = payment?.TanNumber;
            row["UtrNumber"] = payment?.UtrNumber;
        }
    }

    public sealed record ApproveRequest(string? ZedId, string? DateOfReceiptOfPayment, string? ReferenceNo, string? Amount);

    /// <summary>POST api/staff/neft/transactions/{id}/approve — records the NEFT payment of one reimbursement.</summary>
    [HttpPost("transactions/{id:int}/approve")]
    public async Task<ActionResult<MessageResponse>> Approve(int id, ApproveRequest req, CancellationToken ct)
    {
        if (!CoordinatorAreas.HasList(CurrentUser, host.System)) return Forbid();
        if (!DateOnly.TryParseExact(req.DateOfReceiptOfPayment?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var paidOn) ||
            paidOn > DateOnly.FromDateTime(DateTime.Now) || paidOn.Year < 2020)
            return this.Problem400("Please enter a valid date of receipt of payment (not in the future).");
        var reference = req.ReferenceNo?.Trim() ?? "";
        if (!ReferencePattern().IsMatch(reference))
            return this.Problem400("Please enter a valid reference number (letters, digits, - / . _ up to 100 characters).");
        if (!decimal.TryParse(req.Amount?.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ||
            amount <= 0 || amount > 100_000_000m || decimal.Round(amount, 2) != amount)
            return this.Problem400("Please enter a valid amount (up to 2 decimals).");

        await using (await SchemeLocks.EnterAsync(db, ct))
        {
            // Re-read the list inside the lock: the row, its unit and its current status come from the database.
            var row = (await LoadAsync("0", ct)).FirstOrDefault(r => SchemeRows.Int(r, "TransactionId") == id);
            if (row is null || !SchemeRows.Same(row.Text("ZedId"), req.ZedId))
            {
                log.LogWarning("NEFT approve refused for {UserId}: transaction {Id} not found in scope", UserId, id);
                return NotFound();
            }
            if (SchemeRows.Int(row, "VerificationStatus") != ApprovedByAgency ||
                SchemeRows.Int(row, "TransactionStatus") is TransactionApproved or TransactionRejected)
                return this.Problem400("This transaction has already been processed.");

            // 2026-11-20: an incentive scheme's application is paid at most the amount its agency approved (ApprovedAmount).
            if (row.Text("SchemeCode").Length > 0)
            {
                var approved = SchemeRows.Decimal(row, "ApprovedAmount");
                if (approved is >= 0 && amount > approved)
                    return this.Problem400($"The amount cannot be more than the amount approved by the agency (Rs. {approved.Value.ToString("0.##", CultureInfo.InvariantCulture)}).");
            }
            else if (SchemeRows.Decimal(row, "EligibleAmount") is > 0 and var eligible && amount > eligible)
            {
                // Admin review (2026-12-18): an old Financial Assistance / Technology Upgradation row was capped only by the unit's
                // invoice (an invoice of 1,00,000 with 50,000 eligible could be paid 1,00,000); it is paid at most its eligible amount.
                return this.Problem400($"The amount cannot be more than the eligible amount (Rs. {eligible.ToString("0.##", CultureInfo.InvariantCulture)}).");
            }
            var paid = SchemeRows.Decimal(row, "AmountPaid");
            if (paid is > 0 && amount > paid)
                return this.Problem400($"The amount cannot be more than the amount paid by the unit (Rs. {paid.Value.ToString("0.##", CultureInfo.InvariantCulture)}).");

            var zedId = row.Text("ZedId");
            var certification = row.Text("CertificationType");
            try
            {
                await db.ExecuteProcAsync("SP_NEFT_UPDATE_TRANSACTION_STATUS", new
                {
                    ZedId = zedId,
                    TransactionId = id.ToString(CultureInfo.InvariantCulture),
                    Status = TransactionApproved.ToString(CultureInfo.InvariantCulture),
                    DateOfReceiptOfPayment = paidOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ApproverReferenceNo = reference,
                    ApproverAmount = amount.ToString("0.00", CultureInfo.InvariantCulture),
                    Comments = (string?)null,
                }, ct);
            }
            catch (DbException ex)
            {
                log.LogError(ex, "SP_NEFT_UPDATE_TRANSACTION_STATUS failed for {ZedId} transaction {Id}", zedId, id);
                return this.Problem400("The transaction could not be updated. Please try again.");
            }

            await SchemeRows.AuditAsync(db, log, zedId, certification,
                $"Financial assistance reimbursement approved (NEFT) by {UserId}: ref {reference}, Rs. {amount.ToString("0.00", CultureInfo.InvariantCulture)}, paid on {paidOn:yyyy-MM-dd}", ct);

            var mailer = new SchemeMailer(db, email, templates, portal, emailOptions, log);
            var details = await mailer.DetailsAsync(zedId, certification, ct);
            var scheme = host.System == PortalSystem.Consultancy ? "Technology Upgradation" : "Financial Assistance";
            var category = details?.Text("CategoryOfCertificate") ?? "";
            var schemeCode = row.Text("SchemeCode").Trim();
            if (schemeCode.Length > 0)
            {
                // 2026-11-20 (incentive schemes): a scheme application names its scheme and the level it claims for.
                var definition = await HttpContext.RequestServices.GetRequiredService<Features.Incentives.SchemeStore>().FindAsync(schemeCode, ct);
                scheme = definition?.Name is { Length: > 0 } n ? n : schemeCode;
                var level = row.Text("SchemeLevel").Trim();
                category = level.Length == 0 ? "" : LevelRegistry.Find(level)?.Name ?? level;
                certification = category;
                if (string.IsNullOrWhiteSpace(details?.Text("EmailId")) && await Features.Incentives.Staff.SchemeCases.UnitAsync(db, zedId, ct) is { } unit)
                    details = new Dictionary<string, object?> { ["EmailId"] = unit.EmailId, ["PUnitName"] = unit.Name };
            }
            // 2026-12-03 (Feedback module): the unit is asked how the incentive went (its request mail goes with the main sweep).
            await Features.Feedback.FeedbackRecorder.IncentivePaidAsync(db, host.System, id, scheme, log, ct);
            await mailer.SendAsync<StaffNeftReimbursementEmail>(details?.Text("EmailId"),
                schemeCode.Length > 0
                    ? $"Reimbursement towards {scheme}{(category.Length > 0 ? " on " + category : "")} - {zedId}"
                    : $"Reimbursement towards the Certification Cost for {scheme} on {category} - {zedId}",
                new()
                {
                    [nameof(StaffNeftReimbursementEmail.Scheme)] = scheme,
                    [nameof(StaffNeftReimbursementEmail.ZedId)] = zedId,
                    [nameof(StaffNeftReimbursementEmail.UnitName)] = details?.UnitName() ?? "",
                    [nameof(StaffNeftReimbursementEmail.CategoryOfCertificate)] = category,
                    [nameof(StaffNeftReimbursementEmail.Certification)] = certification,
                    [nameof(StaffNeftReimbursementEmail.Amount)] = amount.ToString("0.00", CultureInfo.InvariantCulture),
                    [nameof(StaffNeftReimbursementEmail.PaymentDate)] = paidOn.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture),
                    [nameof(StaffNeftReimbursementEmail.ReferenceNo)] = reference,
                }, ct);
        }
        return new MessageResponse("Transaction Approved.");
    }

    /// <summary>The procedure's rows limited to the coordinator's state.</summary>
    private async Task<IEnumerable<IDictionary<string, object?>>> LoadAsync(string status, CancellationToken ct)
    {
        var rows = (await db.QueryProcMultipleAsync("SP_NEFT_TRANSACTIONS_BY_STATUS", new { Status = status }, ct))[0];
        if (SeesAllStates()) return rows;
        // Its states, districts and category (2026-11-07; before, its one state).
        var area = await CoordinatorAreas.ForAsync(HttpContext, config, db, CurrentUser, ct);
        if (area.States.Count == 0)
        {
            log.LogWarning("State coordinator {UserId} has no state; NEFT list is empty", UserId);
            return [];
        }
        return rows.Where(area.Contains);
    }

    private bool SeesAllStates() => SeesAllStates(config, UserId, CurrentUser.StateCode);

    /// <summary>
    /// Users.StateCode of a NEFT Admin: the national NEFT desk, created by the Admin in User Management (2026-11-07) as an
    /// MSME DFO with every state.
    /// </summary>
    public const string AllStates = "ALL";

    /// <summary>
    /// The national NEFT desk sees every state (also in the reports): a NEFT Admin (StateCode <see cref="AllStates"/>), or a
    /// user id listed under <c>Neft:AllStatesUserIds</c> (the setting of before).
    /// </summary>
    public static bool SeesAllStates(IConfiguration config, string userId, string? stateCode = null) =>
        string.Equals(stateCode?.Trim(), AllStates, StringComparison.OrdinalIgnoreCase)
        || (config.GetSection("Neft:AllStatesUserIds").Get<string[]>() ?? [])
            .Any(u => string.Equals(u?.Trim(), userId, StringComparison.OrdinalIgnoreCase));

    /// <summary>State codes are LGD numbers ("9", "09"); compare them as numbers.</summary>
    public static string? NormaliseState(string? code) =>
        int.TryParse(code?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n.ToString(CultureInfo.InvariantCulture) : null;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 ./_\-]{0,99}$")]
    private static partial Regex ReferencePattern();
}
