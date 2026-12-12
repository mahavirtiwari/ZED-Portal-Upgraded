using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mis;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-05 (programme cards, migration 0141): Admin → MIS Targets → Programme cards, for the Admin and anyone with "Edit targets":
/// a card groups several indicators under a goal (its category chip on the dashboard) and names the headline indicator it shows first.
/// An indicator is on one card at most; an indicator on no card is shown as a card of its own.
/// </summary>
[Route(MisAccess.TargetsApi + "/cards")]
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin, UserRole.Ministry, UserRole.StateCoordinator)]
[PortalSystems(PortalSystem.Main)]
public sealed partial class MisCardsController(ISqlExecutor db, ILogger<MisCardsController> log) : StaffApiController
{
    public sealed record CardView(int CardId, int GoalId, string Code, string Name, int? HeadlineIndicatorId, int SortOrder, bool IsActive, IReadOnlyList<int> IndicatorIds);

    /// <param name="IndicatorIds">In the order the card's pick list shows them.</param>
    /// <param name="HeadlineIndicatorId">One of <paramref name="IndicatorIds"/>; none = the first.</param>
    public sealed record CardRequest(int GoalId, string? Code, string? Name, int? HeadlineIndicatorId, List<int>? IndicatorIds, int SortOrder, bool IsActive = true);

    public const int MaxIndicators = 20;

    internal const string InsertPrefix = "SET XACT_ABORT ON; BEGIN TRAN; INSERT INTO dbo.MisCards";
    internal const string UpdatePrefix = "SET XACT_ABORT ON; BEGIN TRAN; UPDATE dbo.MisCards";

    internal const string DeleteSql =
        "SET XACT_ABORT ON; BEGIN TRAN; DELETE FROM dbo.MisCardIndicators WHERE CardId = @CardId; DELETE FROM dbo.MisCards WHERE CardId = @CardId; COMMIT;";

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]{1,39}$")]
    private static partial Regex CodePattern();

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private ObjectResult Refused()
    {
        log.LogInformation("MIS cards refused to {UserId} (role {RoleId})", ActorId, CurrentUser.RoleId);
        return new(new ProblemDetails { Title = IncentivesAdminFilter.NoAccess, Status = StatusCodes.Status403Forbidden }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    public static IReadOnlyList<CardView> Views(MisCardStore.Cards cards) =>
        cards.List.Select(c => new CardView(c.CardId, c.GoalId, c.Code, c.Name, c.HeadlineIndicatorId, c.SortOrder, c.IsActive,
            cards.Members.Where(m => m.CardId == c.CardId).OrderBy(m => m.SortOrder).ThenBy(m => m.IndicatorId).Select(m => m.IndicatorId).ToList())).ToList();

    /// <summary>GET api/staff/mis-targets/cards</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CardView>>> Get(CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        return Ok(Views(await MisCardStore.ReadAsync(db, log, ct)));
    }

    [HttpPost]
    public Task<ActionResult<MisTargetsController.IdResponse>> Add(CardRequest req, CancellationToken ct) => SaveAsync(null, req, ct);

    [HttpPut("{id:int}")]
    public Task<ActionResult<MisTargetsController.IdResponse>> Update(int id, CardRequest req, CancellationToken ct) => SaveAsync(id, req, ct);

    [HttpDelete("{id:int}")]
    public async Task<ActionResult<MessageResponse>> Delete(int id, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        if ((await MisCardStore.ReadAsync(db, log, ct)).List.All(c => c.CardId != id)) return NotFound();
        await db.ExecuteSqlAsync(DeleteSql, new { CardId = id }, ct);
        log.LogInformation("MIS card {Id} removed by {By}", id, ActorId);
        return new MessageResponse("Card removed. Its indicators are shown as cards of their own.");
    }

    internal sealed record CardValues(int GoalId, string Code, string Name, int Headline, IReadOnlyList<int> Indicators, int SortOrder, bool IsActive);

    /// <summary>The checked card; the problem when one value is not valid.</summary>
    internal static (CardValues? Values, string? Problem) Validate(int? id, CardRequest req, MisStore.Definitions defs, MisCardStore.Cards cards)
    {
        var code = Blank(req.Code)?.ToUpperInvariant();
        var name = Blank(req.Name);
        if (defs.Goals.All(g => g.GoalId != req.GoalId)) return (null, "Please choose the category (goal).");
        if (code is null || !CodePattern().IsMatch(code)) return (null, "Please enter a code: capital letters, digits and _ (2 to 40), starting with a letter.");
        if (name is null || name.Length > 200) return (null, "Please enter the card's name (at most 200 characters).");
        var ids = (req.IndicatorIds ?? []).Distinct().ToList();
        if (ids.Count == 0) return (null, "Please choose the card's indicators.");
        if (ids.Count > MaxIndicators) return (null, $"A card can have at most {MaxIndicators} indicators.");
        if (ids.Any(i => defs.Indicators.All(x => x.IndicatorId != i))) return (null, "Please choose the indicators from the list.");
        foreach (var i in ids)
        {
            var other = cards.Members.FirstOrDefault(m => m.IndicatorId == i && m.CardId != id);
            if (other is not null)
            {
                var ind = defs.Indicators.First(x => x.IndicatorId == i).Name;
                var card = cards.List.FirstOrDefault(c => c.CardId == other.CardId)?.Name ?? other.CardId.ToString(CultureInfo.InvariantCulture);
                return (null, $"{ind} is already on the card {card}. Remove it there first.");
            }
        }
        var headline = req.HeadlineIndicatorId ?? ids[0];
        if (!ids.Contains(headline)) return (null, "The headline indicator must be one of the card's indicators.");
        if (req.SortOrder is < 0 or > 9999) return (null, "The order must be 0 to 9999.");
        return (new CardValues(req.GoalId, code, name, headline, ids, req.SortOrder, req.IsActive), null);
    }

    /// <summary>The statement that saves a card and replaces its indicators (their ids are checked numbers, written as literals).</summary>
    internal static string SaveSql(int? cardId, IReadOnlyList<int> indicators)
    {
        var inv = CultureInfo.InvariantCulture;
        var sql = new StringBuilder();
        if (cardId is null)
            sql.Append(InsertPrefix).Append(" (GoalId, Code, Name, HeadlineIndicatorId, SortOrder, IsActive, CreatedBy) ")
                .Append("VALUES (@GoalId, @Code, @Name, @HeadlineIndicatorId, @SortOrder, @IsActive, @By); DECLARE @Id int = SCOPE_IDENTITY(); ");
        else
            sql.Append(UpdatePrefix).Append(" SET GoalId = @GoalId, Code = @Code, Name = @Name, HeadlineIndicatorId = @HeadlineIndicatorId, SortOrder = @SortOrder, ")
                .Append("IsActive = @IsActive, UpdatedBy = @By, UpdatedOn = SYSDATETIME() WHERE CardId = @CardId; DECLARE @Id int = @CardId; ")
                .Append("DELETE FROM dbo.MisCardIndicators WHERE CardId = @Id; ");
        sql.Append("INSERT INTO dbo.MisCardIndicators (CardId, IndicatorId, SortOrder) VALUES ")
            .Append(string.Join(", ", indicators.Select((i, n) => $"(@Id, {i.ToString(inv)}, {((n + 1) * 10).ToString(inv)})")))
            .Append("; COMMIT; SELECT @Id AS Id;");
        return sql.ToString();
    }

    private async Task<ActionResult<MisTargetsController.IdResponse>> SaveAsync(int? id, CardRequest req, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var defs = await MisStore.DefinitionsAsync(db, ct);
        var cards = await MisCardStore.ReadAsync(db, log, ct);
        if (id is { } cid && cards.List.All(c => c.CardId != cid)) return NotFound();
        var (values, problem) = Validate(id, req, defs, cards);
        if (problem is not null) return this.Problem400(problem);
        var v = values!;
        try
        {
            var newId = (await db.QuerySqlAsync<MisTargetsController.IdRow>(SaveSql(id, v.Indicators), new
            {
                CardId = id ?? 0, v.GoalId, v.Code, v.Name, HeadlineIndicatorId = v.Headline, v.SortOrder, v.IsActive, By = ActorId,
            }, ct)).FirstOrDefault()?.Id ?? id ?? 0;
            log.LogInformation("MIS card {Code} ({Count} indicators) saved by {By}", v.Code, v.Indicators.Count, ActorId);
            return new MisTargetsController.IdResponse(newId, id is null ? "Card added." : "Card saved.");
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            return this.Problem400("This code is already used by another card, or an indicator is already on another card.");
        }
    }
}
