using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Msme.Schemes;

namespace Zed.Portal.Features.Incentives.Staff;

/// <summary>
/// 2026-12-30 (rule 50): the screenshots an assessor attaches when they mark a certificate valid: under the portal's own Uploads
/// folder (as those of the old Financial Assistance claims), per claim, with generated names; read only through the claim's pages.
/// </summary>
internal static class ValidationShots
{
    /// <summary>Screenshots of one check.</summary>
    public const int MaxFiles = 5;

    private static string Folder(int id) => $"Uploads/SchemeValidation/{id}";

    public static Task<string?> SaveAsync(string storageRoot, int id, IFormFile file, string extension, CancellationToken ct) =>
        SchemeUploads.SaveToAsync(storageRoot, Folder(id), file, extension, ct);

    /// <summary>The full path of a screenshot of this claim, null when it is not one.</summary>
    public static string? Find(string storageRoot, int id, string? name) =>
        SchemeUploads.IsGenerated(name) && MsmeFilePaths.Resolve(storageRoot, $"{Folder(id)}/{name}") is { } full && File.Exists(full) ? full : null;
}
