using Zed.Core.Forms;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-21 (the user: own photo fields can be "Validation required"): new photos for an App Forms photo field found Not valid,
/// sent as one multipart request: the unit's NC answer (Msme/SubmitNcFormFieldPhotos) and the site assessor's correction for the
/// agency (SA/SubmitFormCorrectionPhotos). Every photo is checked before any is written (1 to the field's number, JPEG or PNG by
/// its bytes, at most Mobile:MaxFileBytes); they are stored as {id}.jpg next to the form's other Basic Information photos, under
/// ids made here (never the app's file names), and the ids become the field's new answer.
/// </summary>
internal static class FormFieldPhotos
{
    /// <summary>What is wrong with the photos sent for <paramref name="label"/> (at most <paramref name="max"/>), or null.</summary>
    public static async Task<string?> ProblemAsync(IReadOnlyList<Microsoft.AspNetCore.Http.IFormFile>? files, string label, int max, long maxBytes,
        CancellationToken ct)
    {
        var sent = (files ?? []).Where(f => f is not null).ToList();
        if (sent.Count == 0 || sent.All(f => f.Length == 0)) return $"{label}: please take the photo.";
        if (sent.Count > max) return max == 1 ? $"{label}: one photo at most." : $"{label}: {max} photos at most.";
        foreach (var f in sent)
        {
            if (f.Length == 0) return $"{label}: a photo is empty. Please take it again.";
            if (f.Length > maxBytes) return $"{label}: a photo is too large.";
            if (!MobileStorage.IsImage(await MobileStorage.HeadAsync(f, ct))) return $"{label}: a photo is not a JPEG or PNG image.";
        }
        return null;
    }

    /// <summary>Stores the photos (checked by <see cref="ProblemAsync"/>) in the folder; their new ids, in order.</summary>
    public static async Task<List<string>> SaveAsync(MobileStorage storage, IReadOnlyList<Microsoft.AspNetCore.Http.IFormFile> files, string prefix,
        string[] folder, CancellationToken ct)
    {
        var dir = storage.Folder(folder);
        var ids = new List<string>();
        try
        {
            foreach (var f in files.Where(f => f is { Length: > 0 }))
            {
                var id = $"{prefix}-{Guid.NewGuid():N}";
                if (!AppFormRules.PhotoId().IsMatch(id)) throw new UnsafePathException($"'{id}' is not a photo id.");
                await storage.SaveAsync(f, dir, MobileStorage.FileName(id, ".jpg"), ct, overwrite: false);
                ids.Add(id);
            }
        }
        catch
        {
            Delete(storage, ids, folder);
            throw;
        }
        return ids;
    }

    /// <summary>Takes back photos stored for an answer that was then refused (best effort).</summary>
    public static void Delete(MobileStorage storage, IEnumerable<string> ids, string[] folder)
    {
        foreach (var id in ids)
        {
            try
            {
                var path = storage.Target(storage.Folder(folder), MobileStorage.FileName(id, ".jpg"));
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
