namespace Zed.Jobs;

/// <summary>
/// Jobs:IndexMaintenance (2026-12-15, index review). SQL Server Express has no SQL Agent and so no maintenance plan: once a
/// week this runs dbo.SP_V4_INDEX_MAINTENANCE (migration 0177) in each ZED database, one step per database, each step
/// independent of the others. The procedure rebuilds heaps with many forwarded rows, rebuilds or reorganises fragmented
/// indexes of 1,000 pages or more and updates the statistics that changed; a failed action fails the step (dbo.V4JobRuns
/// shows the first one). Unlike the converted Agent jobs it is on by default, so a server whose own appsettings.json (kept
/// by every update) has no IndexMaintenance section runs it as well; set "Enabled": false there to stop it.
/// </summary>
public sealed class IndexMaintenanceOptions
{
    public const string JobName = "Index maintenance";
    public const string Procedure = "SP_V4_INDEX_MAINTENANCE";

    /// <summary>The databases it runs in, in this order, when Jobs:Databases has them.</summary>
    public static readonly IReadOnlyList<string> Order = ["Main", "Consultancy", "Surveillance"];

    public bool Enabled { get; set; } = true;
    /// <summary>Days of the week; none = Sunday.</summary>
    public List<string> DaysOfWeek { get; set; } = [];
    /// <summary>Local times of day; none = 05:00 (the quietest hour, after the nightly jobs).</summary>
    public List<string> DailyAt { get; set; } = [];
    public string? Note { get; set; }

    internal JobDefinition AsJob(IEnumerable<string> databases)
    {
        var served = databases.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new()
        {
            Name = JobName,
            Database = "Main",
            Steps = [.. Order.Where(served.Contains).Select(d => new JobStep { Database = d, Procedure = Procedure, ContinueOnFailure = true })],
            DaysOfWeek = DaysOfWeek.Count > 0 ? DaysOfWeek : ["Sunday"],
            DailyAt = DailyAt.Count > 0 ? DailyAt : ["05:00"],
            Enabled = Enabled,
        };
    }
}
