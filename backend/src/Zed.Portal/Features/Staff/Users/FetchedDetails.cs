using Microsoft.Data.SqlClient;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2027-01-02 (rule 90, the user: "If button is off, anything can be changed with history, and if the buttons are selected as per the
/// API, whatever data is being fetched could not be deleted"): which details of an assessor (consultant) came from the training portal
/// or the other portal's API when the person was added. Kept in dbo.Users.FetchedDetails (migration 0321) as a list of the keys below:
/// <list type="bullet">
/// <item>empty: everything was typed by the agency;</item>
/// <item>NULL: not known (added before 0321). While a check is on such a person's details stay locked, as they were before.</item>
/// </list>
/// With the setting Off nothing is locked; a fetched detail changed then is a typed one from there on and leaves the list.
/// </summary>
public static class FetchedDetails
{
    public const string Certificate = "certificateNo", Pan = "pan", Name = "name", Email = "email", Mobile = "mobile";

    public static readonly IReadOnlyList<string> All = [Certificate, Pan, Name, Email, Mobile];

    internal const string ReadSql = "SELECT FetchedDetails FROM dbo.Users WHERE UserId = @UserId;";
    internal const string SaveSql = "UPDATE dbo.Users SET FetchedDetails = @Fetched WHERE UserId = @UserId;";

    /// <summary>What the Add form fetches (or checks) in a mode. The training portal knows no PAN.</summary>
    public static IReadOnlyList<string> Of(ProfessionalVerificationMode mode) => mode switch
    {
        ProfessionalVerificationMode.TrainingPortal => [Certificate, Name, Email, Mobile],
        ProfessionalVerificationMode.Api => All,
        _ => [],
    };

    /// <summary>What may not be changed or emptied now.</summary>
    /// <param name="alwaysTyped">No certified professional (an incentive agency's officer, an old technical expert).</param>
    /// <param name="fetched">The person's own list; null = not known.</param>
    public static IReadOnlyList<string> Locked(ProfessionalVerificationMode mode, bool alwaysTyped, IReadOnlyList<string>? fetched) =>
        mode == ProfessionalVerificationMode.Off || alwaysTyped ? [] : fetched ?? All;

    /// <summary>The person's list; null when not known, also before migration 0321.</summary>
    public static async Task<IReadOnlyList<string>?> OfUserAsync(ISqlExecutor db, string userId, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<string?>(ReadSql, new { UserId = userId }, ct)).FirstOrDefault() is { } stored
                ? All.Intersect(stored.Split(',', StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase).ToList() : null;
        }
        catch (SqlException ex) when (ex.Number == 207)
        {
            log.LogWarning("The fetched details of {UserId} are not known: run migration 0321", userId);
            return null;
        }
    }

    public static async Task<bool> SaveAsync(ISqlExecutor db, string userId, IEnumerable<string> fetched, ILogger log, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(SaveSql, new { UserId = userId, Fetched = string.Join(',', fetched) }, ct);
            return true;
        }
        catch (SqlException ex) when (ex.Number == 207)
        {
            log.LogWarning("The fetched details of {UserId} are not kept: run migration 0321", userId);
            return false;
        }
    }

    /// <summary>Why a locked detail was not saved.</summary>
    public static string LockedMessage(string detail, ProfessionalVerificationMode mode, bool known)
    {
        var what = detail switch { Certificate => "certificate number", Pan => "PAN", Name => "name", Email => "e-mail ID", _ => "mobile number" };
        return known
            ? $"The {what} comes from {(mode == ProfessionalVerificationMode.Api ? "the other portal" : "the training portal")} and cannot be changed or removed here."
            : $"The {what} cannot be changed or removed while certificates are checked with {(mode == ProfessionalVerificationMode.Api ? "the other portal" : "the training portal")}.";
    }
}
