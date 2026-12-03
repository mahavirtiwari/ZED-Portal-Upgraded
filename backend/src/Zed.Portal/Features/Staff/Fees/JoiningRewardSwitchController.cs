using System.Data.Common;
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
/// </summary>
[Route("api/staff/fees/joining-reward")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class JoiningRewardSwitchController(ISqlExecutor db, IPortalSettings settings, PortalHost host, ILoggerFactory loggers) : StaffApiController
{
    /// <param name="UpdatedBy">The Admin who last switched it (null: never switched, on by default).</param>
    /// <param name="UpdatedOn">When, UTC.</param>
    public sealed record SwitchResponse(bool Enabled, string? UpdatedBy, DateTime? UpdatedOn);

    public sealed record SettingRow(string SettingValue, string? UpdatedBy, DateTime UpdatedOn);

    internal const string ReadSql = "SELECT SettingValue, UpdatedBy, UpdatedOn FROM dbo.V4Settings WHERE SettingKey = @SettingKey;";

    [HttpGet]
    public async Task<SwitchResponse> Get(CancellationToken ct)
    {
        try
        {
            var row = (await db.QuerySqlAsync<SettingRow>(ReadSql, new { SettingKey = JoiningRewardSwitch.EnabledKey }, ct)).FirstOrDefault();
            return row is null ? new SwitchResponse(true, null, null) : new SwitchResponse(JoiningRewardSwitch.IsOn(row.SettingValue), row.UpdatedBy, row.UpdatedOn);
        }
        catch (DbException ex)
        {
            // No settings table yet (migration 0011): the reward is on, as the payments read it.
            loggers.CreateLogger<JoiningRewardSwitchController>().LogWarning(ex, "Joining reward switch not readable on {System}", host.System);
            return new SwitchResponse(true, null, null);
        }
    }

    public sealed record SwitchRequest(bool Enabled);

    [HttpPut]
    public async Task<ActionResult<MessageResponse>> Save(SwitchRequest req, CancellationToken ct)
    {
        try
        {
            await settings.SetAsync(JoiningRewardSwitch.EnabledKey, req.Enabled ? "1" : "0", UserId, ct);
        }
        catch (DbException ex)
        {
            loggers.CreateLogger<JoiningRewardSwitchController>().LogError(ex, "Joining reward switch not saved on {System}", host.System);
            return this.Problem400("The setting could not be saved. Please try again.");
        }
        loggers.CreateLogger(AssessmentFeesController.AuditCategory)
            .LogWarning("Joining reward switched {State} by {Actor} (system {System})", req.Enabled ? "on" : "off", UserId, host.System);
        return new MessageResponse(req.Enabled
            ? "The joining reward is on: units that have not used it can apply it on the payment page and in the ZED MSME app again (within a minute)."
            : "The joining reward is off: units no longer see it on the payment page or in the ZED MSME app (within a minute). Payments already made keep their reward.");
    }
}
