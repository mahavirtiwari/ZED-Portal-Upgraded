using Zed.Core.Handholding;
using Zed.Portal.Features.Consultancy.Milestones;
using Zed.Portal.Features.Payments.Consultancy;

namespace Zed.Portal.Features.Msme.Handholding;

/// <summary>
/// 2026-12-17: when a unit's earlier round of a level is kept aside (<see cref="HandholdingRounds"/>), its files go with it: the
/// consultant app's photos and selfies (<c>{store}/{ZedId}/{Level}</c> under the portal's <c>consultancymobileapi</c> folder and
/// the app's own root, <see cref="MilestoneFiles"/>) and the portal's receipts (<c>PDFs/SA/{ZedId}/{Level}_Milestone{n}_…</c>).
/// Set once at start-up (<see cref="PortalSetup"/>); the consultant mobile API moves the photos itself before its first write of
/// the new round should this host not see them.
/// </summary>
public static class HandholdingRoundFiles
{
    private static readonly string[] Stores = ["SaPhotos", "Attendance"];
    private static IReadOnlyList<(string Root, bool AppLayout)> roots = [];
    private static string? storageRoot;

    public static void Configure(string contentRoot, string portalStorageRoot, string? appRoot)
    {
        roots = MilestoneFiles.Roots(contentRoot, portalStorageRoot, appRoot);
        storageRoot = Path.GetFullPath(Path.IsPathRooted(portalStorageRoot) ? portalStorageRoot : Path.Combine(contentRoot, portalStorageRoot));
    }

    /// <summary>Moves the files of the unit's earlier round <paramref name="round"/> of <paramref name="level"/> to its label.</summary>
    public static void Move(string zedId, string level, int round, ILogger log)
    {
        try
        {
            foreach (var (root, appLayout) in roots)
                foreach (var store in Stores)
                {
                    var unit = appLayout ? Path.Combine(root, store, zedId) : Path.Combine(root, "consultancymobileapi", store, zedId);
                    if (Directory.Exists(unit)) HandholdingRounds.MoveEarlierFolder(unit, level, round);
                }
            if (storageRoot is not null)
                HandholdingRounds.MoveEarlierReceipts(Path.Combine(storageRoot, "PDFs", "SA", string.Concat(zedId.Where(char.IsLetterOrDigit))),
                    level, round, l => ConsultancyPaymentCompletion.ReceiptFileName(l, "{n}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "Handholding {ZedId}/{Level}: the files of round {Round} were not moved", zedId, level, round);
        }
    }
}
