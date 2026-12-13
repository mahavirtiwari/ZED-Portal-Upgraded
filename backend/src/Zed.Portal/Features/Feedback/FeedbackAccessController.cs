using System.Data.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-11 (the user: "in all users give the option for selection of feedback and rating based on modules", approved mock-up:
/// one switch per user type): Admin → User Management → "Feedback and ratings": which types of this portal's agencies and people
/// see their own feedback and ratings (V4Settings <see cref="FeedbackViewAccess.PeopleSetting"/>, each portal its own; the main
/// portal's Admin reaches the other portals' through the portal switch). An organisation then sees itself and its team, a person
/// only itself (<see cref="FeedbackViewAccess.ScopeAsync"/>). The Master Admins and the Dashboard Admin keep their ticks on their
/// own forms.
/// </summary>
[Route("api/staff/accounts/feedback-access")]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
[StaffRoles(UserRole.Admin)]
public sealed class FeedbackAccessController(IPortalSettings settings, ISqlExecutor db, PortalHost host, ILogger<FeedbackAccessController> log) : StaffApiController
{
    /// <summary>The panel's own row, read past the settings' cache (an empty result = never set).</summary>
    internal const string RowSql = "SELECT SettingValue FROM dbo.V4Settings WHERE SettingKey = @Key;";

    /// <param name="Organisation">True: sees itself and its team; false: only itself.</param>
    public sealed record TypeAccess(string Type, string Module, bool Organisation, bool Feedback, bool Ratings);

    public sealed record AccessResponse(string Portal, IReadOnlyList<TypeAccess> Types);

    /// <summary>GET api/staff/accounts/feedback-access — this portal's people types and their two switches.</summary>
    [HttpGet]
    public async Task<ActionResult<AccessResponse>> Get(CancellationToken ct)
    {
        var stored = await settings.GetAsync(FeedbackViewAccess.PeopleSetting, ct);
        // 2026-12-13 (Admin audit): the settings' cached read gives nothing when dbo.V4Settings could not be read; the panel then
        // showed every switch off and the next save (all types are sent) cleared the others. Nothing read: the row itself, past
        // the cache; a database error is an error, not "all off".
        if (stored is null)
        {
            try
            {
                var row = await db.QuerySqlAsync<string?>(RowSql, new { Key = FeedbackViewAccess.PeopleSetting }, ct);
                stored = row.Count > 0 ? row[0] : null;
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "Feedback and ratings panel of {System} not read", host.System);
                return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The switches could not be read. Please try again.");
            }
        }
        return new AccessResponse(DashboardScreens.KeyOf(host.System), FeedbackViewAccess.PeopleTypesOf(host.System).Select(t => new TypeAccess(t,
            FeedbackViewAccess.ModuleOfPeople(host.System, t), FeedbackViewAccess.IsOrganisation(t),
            FeedbackViewAccess.PeopleHave(stored, t, FeedbackViewAccess.KindFeedback), FeedbackViewAccess.PeopleHave(stored, t, FeedbackViewAccess.KindRatings))).ToList());
    }

    public sealed record TypeRequest(string? Type, bool Feedback, bool Ratings);

    public sealed record SaveRequest(IReadOnlyList<TypeRequest?>? Types);

    /// <summary>The stored value of a request (unknown types refused; a type not sent is switched off).</summary>
    public static string? Stored(PortalSystem system, IReadOnlyList<TypeRequest?> types, out string? problem)
    {
        problem = null;
        var known = FeedbackViewAccess.PeopleTypesOf(system);
        var on = new List<string>();
        foreach (var t in types)
        {
            if (t?.Type is not { } type || !known.Contains(type))
            {
                problem = "Unknown user type.";
                return null;
            }
            if (t.Feedback) on.Add(type + ":" + FeedbackViewAccess.KindFeedback);
            if (t.Ratings) on.Add(type + ":" + FeedbackViewAccess.KindRatings);
        }
        return on.Count == 0 ? null : string.Join(',', on.Distinct());
    }

    /// <summary>PUT api/staff/accounts/feedback-access — saves this portal's switches (agencies and people sign in again to see the menu change;
    /// the pages follow at once).</summary>
    [HttpPut]
    public async Task<ActionResult<AccessResponse>> Save(SaveRequest req, CancellationToken ct)
    {
        var value = Stored(host.System, req.Types ?? [], out var problem);
        if (problem is not null) return this.Problem400(problem);
        await settings.SetAsync(FeedbackViewAccess.PeopleSetting, value, ActorId, ct);
        log.LogInformation("Feedback and ratings views of {System} people set by {UserId}: {Value}", host.System, ActorId, value ?? "none");
        return await Get(ct);
    }
}
