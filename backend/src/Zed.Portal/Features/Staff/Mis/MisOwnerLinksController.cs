using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mis;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-05 (owner e-mail links, migration 0141): Admin → MIS Targets → Monthly snapshot and mail → Owner links: the links sent,
/// the owners who get one, "Send now" (anyone with "Edit targets") and the settings (the Admin only): on / off, the day of the month
/// and how many days a link works. See <see cref="MisOwnerLinks"/>.
/// </summary>
[Route(MisAccess.TargetsApi + "/owner-links")]
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin)]
[PortalSystems(PortalSystem.Main)]
public sealed class MisOwnerLinksController(ISqlExecutor db, IPortalSettings settings, MisOwnerLinkMailer mailer, ILogger<MisOwnerLinksController> log)
    : StaffApiController
{
    public sealed record LinkSettings(bool Enabled, int Day, int Days);

    public sealed record LinkView(int LinkId, int OwnerId, string OwnerName, DateTime MonthStart, string Email, DateTime SentOn, string SentBy, DateTime ExpiresOn,
        DateTime? UsedOn, bool Expired);

    public sealed record EligibleOwner(int OwnerId, string Name, string? Email, bool SentThisMonth);

    public sealed record LinksResponse(LinkSettings Settings, bool CanChangeSettings, DateTime CurrentMonth, IReadOnlyList<LinkView> Links,
        IReadOnlyList<EligibleOwner> Owners);

    public sealed record SendRequest(int? OwnerId);

    private ObjectResult Refused()
    {
        log.LogInformation("MIS owner links refused to {UserId} (role {RoleId})", ActorId, CurrentUser.RoleId);
        return new(new ProblemDetails { Title = IncentivesAdminFilter.NoAccess, Status = StatusCodes.Status403Forbidden }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    private async Task<LinkSettings> SettingsAsync(CancellationToken ct) => new(
        MisOwnerLinks.Enabled(await settings.GetAsync(MisOwnerLinks.EnabledSetting, ct)),
        MisOwnerLinks.Day(await settings.GetAsync(MisOwnerLinks.DaySetting, ct)),
        MisOwnerLinks.Days(await settings.GetAsync(MisOwnerLinks.DaysSetting, ct)));

    /// <summary>GET api/staff/mis-targets/owner-links</summary>
    [HttpGet]
    public async Task<ActionResult<LinksResponse>> Get(CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var defs = await MisStore.DefinitionsAsync(db, ct);
        var names = defs.Owners.ToDictionary(o => o.OwnerId);
        var month = MisPeriod.MonthStart(DateTime.Today);
        var list = await MisOwnerLinks.ListAsync(db, log, ct);
        var now = DateTime.Now;
        var sent = list.Where(l => l.MonthStart.Date == month).Select(l => l.OwnerId).ToHashSet();
        return new LinksResponse(await SettingsAsync(ct), MisAccess.IsAdmin(CurrentUser), month,
            list.Select(l => new LinkView(l.LinkId, l.OwnerId, names.TryGetValue(l.OwnerId, out var o) ? o.Name : "#" + l.OwnerId.ToString(CultureInfo.InvariantCulture),
                l.MonthStart, l.Email, l.SentOn, l.SentBy, l.ExpiresOn, l.UsedOn, l.ExpiresOn < now)).ToList(),
            MisOwnerLinks.Eligible(defs, await MisMeetings.ReadAsync(db, log, ct)).Select(o => new EligibleOwner(o.OwnerId, o.Name, o.Email, sent.Contains(o.OwnerId))).ToList());
    }

    /// <summary>PUT api/staff/mis-targets/owner-links/settings (the Admin only).</summary>
    [HttpPut("settings")]
    public async Task<ActionResult<MessageResponse>> SaveSettings(LinkSettings req, CancellationToken ct)
    {
        if (!MisAccess.IsAdmin(CurrentUser)) return Refused();
        if (req.Day is < 1 or > 28) return this.Problem400("The day of the month must be 1 to 28.");
        if (req.Days is < 1 or > MisOwnerLinks.MaxDays) return this.Problem400($"A link can work for 1 to {MisOwnerLinks.MaxDays} days.");
        await settings.SetAsync(MisOwnerLinks.EnabledSetting, req.Enabled ? "1" : "0", ActorId, ct);
        await settings.SetAsync(MisOwnerLinks.DaySetting, req.Day.ToString(CultureInfo.InvariantCulture), ActorId, ct);
        await settings.SetAsync(MisOwnerLinks.DaysSetting, req.Days.ToString(CultureInfo.InvariantCulture), ActorId, ct);
        log.LogInformation("MIS owner link settings saved by {By}: on {Enabled}, day {Day}, {Days} days", ActorId, req.Enabled, req.Day, req.Days);
        return new MessageResponse("Settings saved.");
    }

    /// <summary>POST api/staff/mis-targets/owner-links/send — this month's link now, to one owner or to every owner who gets one (sent again).</summary>
    [HttpPost("send")]
    public async Task<ActionResult<MessageResponse>> Send(SendRequest req, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        await using var _ = await db.LockAsync("mis-owner-links", ct);
        var result = await mailer.SendAsync(DateTime.Today, req.OwnerId, again: true, ActorId, ct);
        return result.Sent == 0 && req.OwnerId is not null ? this.Problem400(result.Message) : new MessageResponse(result.Message);
    }
}
