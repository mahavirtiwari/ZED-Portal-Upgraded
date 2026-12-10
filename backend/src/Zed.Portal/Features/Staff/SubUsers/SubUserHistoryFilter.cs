using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Zed.Core.Data;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Monitoring;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.SubUsers;

/// <summary>
/// 2026-12-10 (sub-user permissions review: "History records the sub-user's id, not only the parent's"): a sub-user works as its owner,
/// so the lines the legacy procedures write in dbo.MsmeHistory for its decisions (the agency's or organisation's allotment and rejection,
/// the operation admin's allotment, …) named the owner or nobody. After a sub-user's successful change about one unit (a ZED ID in the
/// route or the request, <see cref="ScopeAccessFilter.Unit"/>), every History line written for that unit during the request gets
/// " - by sub-user Name (ID) of Owner (ID)", unless it already names the sub-user (the V4 lines name the actor,
/// <see cref="CaseHistory.Who"/>). A failure is logged only: the decision is saved already.
/// </summary>
public sealed class SubUserHistoryFilter(ISqlExecutor db, ILogger<SubUserHistoryFilter> log) : IAsyncActionFilter
{
    internal const string AppendSql = """
        UPDATE dbo.MsmeHistory SET Descrip = LEFT(ISNULL(Descrip, '') + @By, 2000)
        WHERE Id > @Since AND ZedId = @ZedId AND CHARINDEX(@ActingUserId, ISNULL(Descrip, '')) = 0;
        """;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        if (ZedUser.FromPrincipal(http.User) is not { IsSubUser: true } user || string.IsNullOrWhiteSpace(user.ActingUserId)
            || HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)
            || !ScopeAccessFilter.ScopedPath(http.Request.Path.Value ?? "")
            || ScopeAccessFilter.Unit(context) is not ({ Length: > 0 } zedId, _))
        {
            await next();
            return;
        }

        var since = await CaseHistory.MarkAsync(db, log, http.RequestAborted);
        var done = await next();
        if (since == long.MaxValue || done.Exception is not null && !done.ExceptionHandled) return;
        var status = done.Result is IStatusCodeActionResult r ? r.StatusCode ?? StatusCodes.Status200OK : StatusCodes.Status200OK;
        if (status >= 300) return;
        try
        {
            await db.ExecuteSqlAsync(AppendSql, new
            {
                Since = since,
                ZedId = AssessmentInput.Ansi(zedId, 50),
                ActingUserId = AssessmentInput.Ansi(user.ActingUserId.Trim(), 50),
                By = AssessmentInput.Ansi(By(user), 300),
            }, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "History of {ZedId}: sub-user {ActingUserId} of {Owner} not added to the lines", zedId, user.ActingUserId, user.UserId);
        }
    }

    /// <summary>" - by sub-user Ravi (AGENCY1S01) of Acme Assessors (AGENCY1)".</summary>
    internal static string By(ZedUser user)
    {
        var acting = user.ActingUserId!.Trim();
        var name = string.IsNullOrWhiteSpace(user.ActingUserName) || string.Equals(user.ActingUserName.Trim(), acting, StringComparison.OrdinalIgnoreCase)
            ? acting : $"{user.ActingUserName.Trim()} ({acting})";
        var owner = string.IsNullOrWhiteSpace(user.UserName) || string.Equals(user.UserName.Trim(), user.UserId, StringComparison.OrdinalIgnoreCase)
            ? user.UserId : $"{user.UserName.Trim()} ({user.UserId})";
        return $" - by sub-user {name} of {owner}";
    }
}
