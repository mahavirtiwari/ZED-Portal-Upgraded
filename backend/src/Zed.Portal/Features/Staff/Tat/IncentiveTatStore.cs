using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.Tat;

/// <summary>
/// 2026-12-03 (approved TAT dashboard): the incentive TAT, in the main database's TAT tables of 0101 with Module 'Incentives'
/// (migration 0127). On those rows Certification is the scheme code (dbo.Incentives.SchemeCode) and the status codes are the
/// application's statuses (<see cref="TatCatalog.Incentives"/>); a relation with Certification NULL is for every scheme. Before
/// 0127 nothing is read (no incentive TAT) and nothing saved (the user is told to apply it).
/// </summary>
public static class IncentiveTatStore
{
    public const string NotSaved = "The incentive TAT could not be saved. Please ask the administrator to apply database migration 0127.";

    // 0167: the incentive TAT has no milestones; its rows are Milestone 0 (the handholding milestones live on ZED_CONSULTANT).
    internal const string StatusDaysSql = "SELECT Certification, StatusCode, Days FROM dbo.TatStatusDays WHERE Module = 'Incentives' AND Milestone = 0;";

    internal const string RelationsSql =
        "SELECT Id, Name, Certification, FromStatus, ToStatus, Days, IsActive, SortOrder FROM dbo.TatRelations WHERE Module = 'Incentives' ORDER BY SortOrder, Id;";

    internal const string SaveStatusDaySql =
        "DELETE FROM dbo.TatStatusDays WHERE Certification = @Certification AND StatusCode = @StatusCode AND Module = 'Incentives' AND Milestone = 0; " +
        "IF @Days IS NOT NULL INSERT INTO dbo.TatStatusDays (Certification, StatusCode, Days, UpdatedBy, UpdatedOn, Module, Milestone) " +
        "VALUES (@Certification, @StatusCode, @Days, @UpdatedBy, GETDATE(), 'Incentives', 0);";

    internal const string InsertRelationSql =
        "INSERT INTO dbo.TatRelations (Name, Certification, FromStatus, ToStatus, Days, IsActive, SortOrder, UpdatedBy, UpdatedOn, Module) " +
        "VALUES (@Name, @Certification, @FromStatus, @ToStatus, @Days, @IsActive, " +
        "(SELECT ISNULL(MAX(SortOrder), 0) + 1 FROM dbo.TatRelations), @UpdatedBy, GETDATE(), 'Incentives');";

    internal const string UpdateRelationSql =
        "UPDATE dbo.TatRelations SET Name = @Name, Certification = @Certification, FromStatus = @FromStatus, ToStatus = @ToStatus, " +
        "Days = @Days, IsActive = @IsActive, UpdatedBy = @UpdatedBy, UpdatedOn = GETDATE() WHERE Id = @Id AND Module = 'Incentives';";

    internal const string DeleteRelationSql = "DELETE FROM dbo.TatRelations WHERE Id = @Id AND Module = 'Incentives';";

    public sealed class StatusRow
    {
        public string? Certification { get; init; }
        public string? StatusCode { get; init; }
        public int Days { get; init; }
    }

    public sealed class RelationRow
    {
        public int Id { get; init; }
        public string? Name { get; init; }
        public string? Certification { get; init; }
        public string? FromStatus { get; init; }
        public string? ToStatus { get; init; }
        public int Days { get; init; }
        public bool IsActive { get; init; }
        public int SortOrder { get; init; }
    }

    public static async Task<IReadOnlyList<TatStatusRule>> StatusDaysAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<StatusRow>(StatusDaysSql, null, ct))
                .Where(r => !string.IsNullOrWhiteSpace(r.Certification) && TatCatalog.FindIncentive(r.StatusCode) is not null && r.Days > 0)
                .Select(r => new TatStatusRule(r.Certification!.Trim(), TatCatalog.FindIncentive(r.StatusCode)!.Code, r.Days)).ToList();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Incentive TAT days not readable (is migration 0127 applied?)");
            return [];
        }
    }

    public static async Task<IReadOnlyList<TatRelation>> RelationsAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<RelationRow>(RelationsSql, null, ct))
                .Where(r => TatCatalog.FindIncentive(r.FromStatus) is not null && TatCatalog.FindIncentive(r.ToStatus) is not null)
                .Select(r => new TatRelation(r.Id, r.Name?.Trim() ?? "", string.IsNullOrWhiteSpace(r.Certification) ? null : r.Certification.Trim(),
                    TatCatalog.FindIncentive(r.FromStatus)!.Code, TatCatalog.FindIncentive(r.ToStatus)!.Code, r.Days, r.IsActive, r.SortOrder)).ToList();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Incentive TAT relations not readable (is migration 0127 applied?)");
            return [];
        }
    }

    public static async Task<TatRules> RulesAsync(ISqlExecutor db, ILogger log, CancellationToken ct) =>
        new(await StatusDaysAsync(db, log, ct), await RelationsAsync(db, log, ct));

    // ------------------------------------------------------------------ validation (schemes: the codes of dbo.Incentives)

    /// <summary>The stored spelling of a scheme code among <paramref name="schemes"/>; null otherwise.</summary>
    public static string? Scheme(IEnumerable<string> schemes, string? code) =>
        schemes.FirstOrDefault(s => string.Equals(s, code?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string? StatusDaysProblem(string? status, int? days)
    {
        var point = TatCatalog.FindIncentive(status);
        if (point is null) return "Please choose a valid status.";
        if (point.Final && days is not null) return $"\"{point.Name}\" is a final status: it takes no days.";
        if (days is not null and not (>= 1 and <= TatStore.MaxStatusDays)) return $"Days allowed must be 1 to {TatStore.MaxStatusDays} (blank = no TAT).";
        return null;
    }

    public static string? RelationProblem(IReadOnlyCollection<string> schemes, Func<string, string> schemeName, string? name, string? scheme, string? from,
        string? to, int? days, IEnumerable<TatRelation> others)
    {
        var n = name?.Trim() ?? "";
        if (n.Length == 0) return "Please enter the relation's name.";
        if (n.Length > TatStore.MaxName) return $"The name can have at most {TatStore.MaxName} characters.";
        if (!string.IsNullOrWhiteSpace(scheme) && Scheme(schemes, scheme) is null) return "Please choose a valid scheme (or all schemes).";
        var f = TatCatalog.FindIncentive(from);
        var t = TatCatalog.FindIncentive(to);
        if (f is null) return "Please choose the status the relation starts from.";
        if (t is null) return "Please choose the status the relation ends at.";
        if (f.Code == t.Code) return "The relation must end at another status.";
        if (f.Final) return "A relation cannot start from a final status.";
        if (days is not (>= 1 and <= TatStore.MaxRelationDays)) return $"Days must be 1 to {TatStore.MaxRelationDays}.";
        var code = string.IsNullOrWhiteSpace(scheme) ? null : Scheme(schemes, scheme);
        if (others.Any(o => string.Equals(o.Name, n, StringComparison.OrdinalIgnoreCase) && string.Equals(o.Certification, code, StringComparison.OrdinalIgnoreCase)))
            return $"A relation named \"{n}\" already exists for {(code is null ? "all schemes" : schemeName(code))}.";
        return null;
    }

    // ------------------------------------------------------------------ writes (false before migration 0127)

    public static async Task<bool> SaveStatusDaysAsync(ISqlExecutor db, string scheme, IEnumerable<(string Status, int? Days)> days, string userId,
        ILogger log, CancellationToken ct)
    {
        try
        {
            foreach (var (status, d) in days)
                await db.ExecuteSqlAsync(SaveStatusDaySql, new { Certification = scheme, StatusCode = status, Days = d, UpdatedBy = userId }, ct);
            return true;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Incentive TAT days of {Scheme} not saved (is migration 0127 applied?)", scheme);
            return false;
        }
    }

    public static async Task<bool> SaveRelationAsync(ISqlExecutor db, int? id, string name, string? scheme, string from, string to, int days, bool active,
        string userId, ILogger log, CancellationToken ct)
    {
        try
        {
            var args = new { Id = id, Name = name, Certification = scheme, FromStatus = from, ToStatus = to, Days = days, IsActive = active, UpdatedBy = userId };
            await db.ExecuteSqlAsync(id is null ? InsertRelationSql : UpdateRelationSql, args, ct);
            return true;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Incentive TAT relation {Name} not saved (is migration 0127 applied?)", name);
            return false;
        }
    }

    public static async Task<bool> DeleteRelationAsync(ISqlExecutor db, int id, ILogger log, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(DeleteRelationSql, new { Id = id }, ct);
            return true;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Incentive TAT relation {Id} not deleted (is migration 0127 applied?)", id);
            return false;
        }
    }
}
