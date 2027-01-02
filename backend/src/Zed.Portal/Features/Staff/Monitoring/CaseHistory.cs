using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.Monitoring;

/// <summary>
/// 2026-12-01 (the user, ZED ID History of ZEDM000023: "when case send back to assessor is not recorded. Check in all history
/// section"): the case decisions whose procedures leave no line, or a line without who and why, in dbo.MsmeHistory, the table
/// every history view reads (ZED ID / Customer History, the assessor app's notices, the MSME's progress).
/// <list type="bullet">
/// <item>SP_MONITORING_SEND_BACK_TO_ASSESSOR (main, surveillance) writes the quality-check send back (status 5 / 15) only to
/// BackendChangesHistory, which no page reads; from a rejection (7 / 17) it writes "Agency send back to Assessor On …" or
/// "MasterAdmin send back …" chosen by the last round's status, not by who sent it, and never the remarks.</item>
/// <item>The consultancy copy writes "CO send back to Consultant On …" without the remarks; SP_MONITORING_REJECT_FINAL_SUBMIT
/// "Unit Rejected due to Non submission of docs in nc5 On …" without who confirmed it.</item>
/// <item>The Master Admin's send back to the agency for re-allocation and NC step back write only BackendChangesHistory, the NC
/// closure extension rewrites the closure date line only.</item>
/// </list>
/// After the procedure, inside the decision lock, the line it wrote for this decision (an Id above the one read before it ran,
/// with the procedure's StatusType) gets the full text; when it wrote none, the line is added. The StatusType stays the legacy
/// one where there is one (the assessor app's notices read 'Agency Send back to Assessor' and
/// 'MasterAdmin Send back to Assessor from Rejection'). The decision is saved before this runs, so a failure is logged only.
/// </summary>
public static class CaseHistory
{
    public const string AgencySendBack = "Agency Send back to Assessor";
    public const string MasterAdminSendBack = "MasterAdmin Send back to Assessor from Rejection";
    /// <summary>The Master Admin's name in the lines (<see cref="Who"/>).</summary>
    public const string MasterAdminName = "Master Admin";
    public const string CoSendBack = "CO Send back to Consultant";
    public const string Rejected = "Unit Rejected due to NCs";
    public const string SentBackToAgency = "MasterAdmin Send back to Agency for Reallocation";
    public const string NcSteppedBack = "MasterAdmin NC Step Back";
    public const string NcClosureExtended = "MasterAdmin NC Closure Extended";
    /// <summary>2026-12-17: the agency moved an allotted visit to another date (SiteAssessmentController.ChangeVisitDate).</summary>
    public const string VisitDateChanged = "Agency Changed Visit Date";
    /// <summary>2026-12-29: the remote assessment was started, so the unit can proceed in its app (RemoteAssessmentController.Start).</summary>
    public const string RemoteStarted = "Remote Assessment Started";

    /// <summary>The procedures' own StatusType patterns of the lines <see cref="RecordAsync"/> completes.</summary>
    public const string SendBackLines = "%Send back to Assessor%";
    public const string CoSendBackLines = "%Send back to Consultant%";
    public const string RejectedLines = Rejected;

    public const string LastIdSql = "SELECT CAST(ISNULL(MAX(Id), 0) AS bigint) FROM dbo.MsmeHistory;";

    public const string RecordSql = """
        UPDATE dbo.MsmeHistory SET Descrip = @Descrip, StatusType = @StatusType
        WHERE Id > @Since AND ZedId = @ZedId AND CertificationType = @Certification AND StatusType LIKE @ProcLines;
        IF @@ROWCOUNT = 0
            INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType)
            VALUES (@ZedId, @Descrip, GETDATE(), @Certification, @StatusType);
        """;

    /// <summary>The last history Id before the procedure runs (long.MaxValue when unreadable: the line is then added).</summary>
    public static async Task<long> MarkAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<long>(LastIdSql, null, ct)).FirstOrDefault();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "History mark not readable");
            return long.MaxValue;
        }
    }

    /// <param name="procLines">The StatusType pattern of the line the procedure wrote for this decision; null when it writes none.</param>
    public static async Task RecordAsync(ISqlExecutor db, ILogger log, long since, string zedId, string level, string statusType,
        string description, string? procLines, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(RecordSql, new
            {
                Since = since,
                ZedId = Ansi(zedId, 50),
                Certification = Ansi(level, 50),
                StatusType = Ansi(statusType, 2000),
                Descrip = Ansi(description, 2000),
                // A plain string: Dapper refuses a null DbString (null here: the procedure writes no line, LIKE NULL matches none).
                ProcLines = procLines,
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "History line {StatusType} of {ZedId} {Level} not recorded", statusType, zedId, level);
        }
    }

    /// <summary>"Agency ABC Pvt Ltd (AG001)": the role, the name and the login ID of who acted (the role once when the name has it).</summary>
    public static string Who(string role, string? name, string id) =>
        string.IsNullOrWhiteSpace(name) || string.Equals(name.Trim(), id.Trim(), StringComparison.OrdinalIgnoreCase) ? $"{role} {id.Trim()}"
        : NamedAs(name.Trim(), role) ? $"{name.Trim()} ({id.Trim()})"
        : $"{role} {name.Trim()} ({id.Trim()})";

    /// <summary>The name begins with the role as a word ("Master Admin (walkthrough)"; not "AGENCY1 …").</summary>
    private static bool NamedAs(string name, string role) =>
        name.StartsWith(role, StringComparison.OrdinalIgnoreCase) && (name.Length == role.Length || !char.IsLetterOrDigit(name[role.Length]));

    /// <summary>" Remarks: …" (new lines as spaces), or empty.</summary>
    public static string Remarks(string? remarks) =>
        string.IsNullOrWhiteSpace(remarks) ? "" : " Remarks: " + string.Join(' ', remarks.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();

    private static Dapper.DbString Ansi(string value, int length) =>
        new() { Value = value.Length > length ? value[..length] : value, IsAnsi = true, Length = length };
}
