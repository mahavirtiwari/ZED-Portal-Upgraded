using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Payments;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Fees;

/// <summary>
/// 2026-12-03: the joining reward on or off for the portal of the Admin's switch (Admin → Master → Payments), in that portal's
/// own dbo.V4Settings (<see cref="JoiningRewardSwitch"/>). Served by the three hosts: the main pages reach the Consultancy and
/// Surveillance ones through the portal switch (api/staff/fees is a switched API). Admin only; every change is logged with the
/// Admin's user id, and the row keeps who changed it last and when.
/// 2026-12-29 (the user): and its effective dates (PUT dates). The unit's own limit, 1 year from registration, is fixed: no
/// setting here changes it.
/// </summary>
[Route("api/staff/fees/joining-reward")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class JoiningRewardSwitchController(ISqlExecutor db, IPortalSettings settings, PortalHost host, ILoggerFactory loggers) : StaffApiController
{
    /// <param name="UpdatedBy">The Admin who last changed it (null: never changed, on by default).</param>
    /// <param name="UpdatedOn">When, UTC.</param>
    /// <param name="From">The first day (yyyy-MM-dd), null: no start date.</param>
    /// <param name="To">The last day (yyyy-MM-dd), null: no end date.</param>
    /// <param name="Status">Today: "on", "off" (switched off), "future" (on, starts later) or "ended" (on, the last day is over).</param>
    public sealed record SwitchResponse(bool Enabled, string? UpdatedBy, DateTime? UpdatedOn, string? From, string? To, string Status);

    public sealed record SettingRow(string SettingKey, string SettingValue, string? UpdatedBy, DateTime UpdatedOn);

    internal const string ReadSql =
        "SELECT SettingKey, SettingValue, UpdatedBy, UpdatedOn FROM dbo.V4Settings WHERE SettingKey IN ('" +
        JoiningRewardSwitch.EnabledKey + "', '" + JoiningRewardSwitch.FromKey + "', '" + JoiningRewardSwitch.ToKey + "');";

    internal static string StatusOf(JoiningRewardRule rule, DateOnly today) =>
        !rule.Enabled ? "off" : rule.From > today ? "future" : rule.To < today ? "ended" : "on";

    [HttpGet]
    public async Task<SwitchResponse> Get(CancellationToken ct)
    {
        try
        {
            var (rule, last) = await StoredAsync(ct);
            return new SwitchResponse(rule.Enabled, last?.UpdatedBy, last?.UpdatedOn, Iso(rule.From), Iso(rule.To), StatusOf(rule, JoiningRewardSwitch.Today));
        }
        catch (DbException ex)
        {
            // No settings table yet (migration 0011): the reward is on, as the payments read it.
            loggers.CreateLogger<JoiningRewardSwitchController>().LogWarning(ex, "Joining reward switch not readable on {System}", host.System);
            return new SwitchResponse(true, null, null, null, null, "on");
        }
    }

    public sealed record SwitchRequest(bool Enabled);

    [HttpPut]
    public async Task<ActionResult<MessageResponse>> Save(SwitchRequest req, CancellationToken ct)
    {
        JoiningRewardRule rule;
        try
        {
            await settings.SetAsync(JoiningRewardSwitch.EnabledKey, req.Enabled ? "1" : "0", UserId, ct);
            rule = (await StoredAsync(ct)).Rule with { Enabled = req.Enabled };
        }
        catch (DbException ex)
        {
            return NotSaved(ex);
        }
        loggers.CreateLogger(AssessmentFeesController.AuditCategory)
            .LogWarning("Joining reward switched {State} by {Actor} (system {System})", req.Enabled ? "on" : "off", UserId, host.System);
        return new MessageResponse(StatusOf(rule, JoiningRewardSwitch.Today) switch
        {
            "on" => "The joining reward is on: units that have not used it can apply it on the payment page and in the ZED MSME app, within 1 year from their registration (within a minute).",
            "future" => $"The joining reward is switched on. Units can apply it from {Dmy(rule.From)}, the start date set here.",
            "ended" => $"The joining reward is switched on, but its end date ({Dmy(rule.To)}) is over, so units still do not see it. Please change the dates.",
            _ => "The joining reward is off: units no longer see it on the payment page or in the ZED MSME app (within a minute). Payments already made keep their reward.",
        });
    }

    /// <param name="From">yyyy-MM-dd, or blank: no start date.</param>
    /// <param name="To">yyyy-MM-dd (this day kept), or blank: no end date.</param>
    public sealed record DatesRequest(string? From, string? To);

    /// <summary>The effective dates; the switch stays as it is (its row is saved again, so it keeps who changed the reward last).</summary>
    [HttpPut("dates")]
    public async Task<ActionResult<MessageResponse>> SaveDates(DatesRequest req, CancellationToken ct)
    {
        if (!JoiningRewardSwitch.TryDate(req.From, out var from) || !JoiningRewardSwitch.TryDate(req.To, out var to) || Unlikely(from) || Unlikely(to))
            return this.Problem400("Please enter a valid date.");
        if (to < from) return this.Problem400("The end date cannot be before the start date.");
        JoiningRewardRule before, rule;
        try
        {
            before = (await StoredAsync(ct)).Rule;
            rule = before with { From = from, To = to };
            await settings.SetManyAsync(
            [
                new(JoiningRewardSwitch.EnabledKey, rule.Enabled ? "1" : "0"),
                new(JoiningRewardSwitch.FromKey, Iso(from)),
                new(JoiningRewardSwitch.ToKey, Iso(to)),
            ], UserId, ct);
        }
        catch (DbException ex)
        {
            return NotSaved(ex);
        }
        loggers.CreateLogger(AssessmentFeesController.AuditCategory)
            .LogWarning("Joining reward dates changed from {OldFrom} - {OldTo} to {From} - {To} by {Actor} (system {System})",
                Iso(before.From) ?? "none", Iso(before.To) ?? "none", Iso(from) ?? "none", Iso(to) ?? "none", UserId, host.System);
        return new MessageResponse("Dates saved. " + StatusOf(rule, JoiningRewardSwitch.Today) switch
        {
            "on" => "The joining reward is on today" + (to is null ? ", with no end date." : $", up to {Dmy(to)}."),
            "future" => $"Units can apply the joining reward from {Dmy(from)}.",
            "ended" => $"The end date ({Dmy(to)}) is over, so units do not see the joining reward.",
            _ => "The joining reward is still switched off.",
        });
    }

    /// <summary>The rule as stored now (not through the cache), and the switch's own row (who changed it last).</summary>
    private async Task<(JoiningRewardRule Rule, SettingRow? Last)> StoredAsync(CancellationToken ct)
    {
        var rows = await db.QuerySqlAsync<SettingRow>(ReadSql, null, ct);
        string? Value(string key) => rows.FirstOrDefault(r => string.Equals(r.SettingKey, key, StringComparison.OrdinalIgnoreCase))?.SettingValue;
        return (JoiningRewardSwitch.Rule(Value(JoiningRewardSwitch.EnabledKey), Value(JoiningRewardSwitch.FromKey), Value(JoiningRewardSwitch.ToKey)),
            rows.MaxBy(r => r.UpdatedOn));
    }

    private ActionResult<MessageResponse> NotSaved(DbException ex)
    {
        loggers.CreateLogger<JoiningRewardSwitchController>().LogError(ex, "Joining reward setting not saved on {System}", host.System);
        return this.Problem400("The setting could not be saved. Please try again.");
    }

    /// <summary>A year typed wrongly (0026, 20226).</summary>
    private static bool Unlikely(DateOnly? date) => date is { Year: < 2020 or > 2100 };

    private static string? Iso(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Dmy(DateOnly? date) => date?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "";
}
