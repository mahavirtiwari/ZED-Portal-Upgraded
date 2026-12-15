using System.Globalization;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Staff.Expenditure;

/// <summary>
/// 2026-12-15 (the user approved the fixes of the invoice flow's end-to-end test: "Please go ahead with fixes"): the monthly
/// invoice mails, Razor templates editable in Admin → Email Templates (group Expenditure, main and Consultancy): uploaded (to the
/// master admin(s) who manage the agency or consultant organisation), returned (with the remarks) and approved (to the agency or
/// organisation). A mail that fails is logged; it never fails the upload or the review.
/// </summary>
public static class ExpenditureInvoiceMails
{
    /// <summary>The managers' sign-ins: Master Admins of this portal (not the Incentives Master Admin), as ExpenditureParties.</summary>
    internal const string MastersSql =
        "SELECT UserId, UserName, Email FROM dbo.Users WHERE RoleId = 7 AND ISNULL(ScreenAccess, '') <> 'incentives' AND ISNULL(IsActive, 1) = 1;";

    internal const string PartySql = "SELECT UserId, UserName, Email FROM dbo.Users WHERE UserId = @Id;";

    public sealed record UserRow(string? UserId, string? UserName, string? Email);

    public sealed record Context(ISqlExecutor Db, IHtmlTemplateRenderer Templates, IEmailSender Email, PortalHost Host, string PublicBaseUrl, ILogger Log);

    /// <summary>"agency" on main, "consultant organisation" on Consultancy.</summary>
    public static string PartyWord(PortalHost host) => host.System == PortalSystem.Consultancy ? "consultant organisation" : "agency";

    private static string Url(Context c, string path) => c.PublicBaseUrl.TrimEnd('/') + path;

    private static string Day(DateTime d) => d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>"Same as portal", "₹ 11,800 more than portal" or "₹ 500 less than portal".</summary>
    public static string Difference(decimal invoice, decimal portal) =>
        invoice == portal ? "Same as portal"
        : $"{Expenditure.Rupees(Math.Abs(invoice - portal))} {(invoice > portal ? "more" : "less")} than portal";

    /// <summary>The managers of the party: the master admin who created it, else (created by no master admin) every master admin.</summary>
    internal static async Task<List<UserRow>> ManagersAsync(Context c, ExpenditureParty party, CancellationToken ct)
    {
        var masters = (await c.Db.QuerySqlAsync<UserRow>(MastersSql, null, ct)).Where(m => !string.IsNullOrWhiteSpace(m.UserId)).ToList();
        var creator = masters.Where(m => Expenditure.Same(m.UserId, party.CreatedBy)).ToList();
        return creator.Count > 0 ? creator : masters;
    }

    public static async Task<int> SubmittedAsync(Context c, ExpenditureParty party, DateTime month, string invoiceNo, DateTime invoiceDate, decimal amount,
        ExpenditureInvoices.MonthFigures f, bool again, CancellationToken ct)
    {
        try
        {
            var sent = 0;
            foreach (var m in await ManagersAsync(c, party, ct))
            {
                if (m.Email?.Trim() is not { Length: > 0 } to) continue;
                var html = await c.Templates.RenderAsync<ExpenditureInvoiceSubmittedEmail>(new Dictionary<string, object?>
                {
                    ["ManagerName"] = string.IsNullOrWhiteSpace(m.UserName) ? "Madam/Sir" : m.UserName.Trim(),
                    ["PartyWord"] = PartyWord(c.Host), ["PartyName"] = party.Name, ["PartyId"] = party.Id,
                    ["Month"] = ExpenditureInvoices.MonthLabel(month), ["InvoiceNo"] = invoiceNo, ["InvoiceDate"] = Day(invoiceDate),
                    ["Amount"] = Expenditure.Rupees(amount), ["PortalTotal"] = Expenditure.Rupees(f.Total), ["Difference"] = Difference(amount, f.Total),
                    ["Cases"] = f.Cases.ToString(CultureInfo.InvariantCulture), ["Again"] = again,
                    ["ReviewUrl"] = Url(c, "/staff/expenditure"), ["PublicBaseUrl"] = c.PublicBaseUrl,
                });
                var subject = $"ZED monthly invoice {(again ? "uploaded again" : "uploaded")}: {party.Name} - {ExpenditureInvoices.MonthLabel(month)}";
                await c.Email.SendAsync(new EmailMessage(to, subject, html, EmailProfiles.Default), ct);
                sent++;
            }
            return sent;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            c.Log.LogWarning(ex, "Invoice mail (uploaded) of {Party} for {Month:yyyy-MM} failed", party.Id, month);
            return 0;
        }
    }

    /// <summary>The returned or approved mail to the agency (organisation); false when it has no e-mail or the mail failed.</summary>
    public static async Task<bool> ReviewedAsync(Context c, ExpenditureParty party, ExpenditureInvoices.Row row, bool approved, string? remarks,
        decimal amount, int cases, CancellationToken ct)
    {
        try
        {
            var user = (await c.Db.QuerySqlAsync<UserRow>(PartySql, new { Id = party.Id }, ct)).FirstOrDefault();
            if (user?.Email?.Trim() is not { Length: > 0 } to) return false;
            var month = ExpenditureInvoices.MonthLabel(row.InvoiceMonth);
            var values = new Dictionary<string, object?>
            {
                ["PartyName"] = party.Name, ["PartyWord"] = PartyWord(c.Host), ["Month"] = month, ["InvoiceNo"] = row.InvoiceNo ?? "",
                ["Remarks"] = remarks, ["ExpenditureUrl"] = Url(c, "/staff/expenditure/invoices"), ["PublicBaseUrl"] = c.PublicBaseUrl,
            };
            string html;
            if (approved)
            {
                values["Amount"] = Expenditure.Rupees(amount);
                values["Cases"] = cases.ToString(CultureInfo.InvariantCulture);
                html = await c.Templates.RenderAsync<ExpenditureInvoiceApprovedEmail>(values);
            }
            else html = await c.Templates.RenderAsync<ExpenditureInvoiceReturnedEmail>(values);
            var subject = $"ZED monthly invoice {(approved ? "approved" : "returned")}: {row.InvoiceNo} - {month}";
            await c.Email.SendAsync(new EmailMessage(to, subject, html, EmailProfiles.Default), ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            c.Log.LogWarning(ex, "Invoice mail ({Step}) of {Party} invoice {Id} failed", approved ? "approved" : "returned", party.Id, row.Id);
            return false;
        }
    }
}
