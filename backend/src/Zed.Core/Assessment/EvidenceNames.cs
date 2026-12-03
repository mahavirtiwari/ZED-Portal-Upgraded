namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-03 (the owner: "restrict evidence Name maximum by 100 character everywhere including all mobile app. Only for
/// evidence name (picture captured name)"): the name typed for a captured picture or an evidence photo (the ZED SA and
/// Consultant apps' evidence names and site tour remarks, the Bronze surveillance site tour photo name, the remote assessment
/// page's photo name) is at most 100 characters once trimmed. Names already stored stay as they are (SaPhotos.Name is
/// varchar(200); a site tour photo's stored name also carries its section, "3. Utilities - remark").
/// </summary>
public static class EvidenceNames
{
    public const int MaxLength = 100;

    /// <summary>The refusal shown to the apps and the web page.</summary>
    public static readonly string TooLong = $"The evidence name can be at most {MaxLength} characters. Please shorten it.";

    /// <summary>Whether a typed name (trimmed) is longer than <see cref="MaxLength"/>; a missing name is not.</summary>
    public static bool IsTooLong(string? name) => (name?.Trim().Length ?? 0) > MaxLength;

    /// <summary><see cref="TooLong"/> when any of the names is too long, else null.</summary>
    public static string? Problem(IEnumerable<string?> names) => names.Any(IsTooLong) ? TooLong : null;

    /// <summary><see cref="TooLong"/> when the name is too long, else null.</summary>
    public static string? Problem(string? name) => IsTooLong(name) ? TooLong : null;
}
