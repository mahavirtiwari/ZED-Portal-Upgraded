using System.Globalization;
using System.Text.RegularExpressions;
using Zed.Core.Maintenance;

namespace Zed.Core.Mobile;

/// <summary>
/// 2026-12-14 (the user: "Add a minimum app version", after the head-turned selfie of the punch face check): the least version of
/// the ZED SA and ZED Consultant apps the server takes, set by the Admin (Admin → Face Check) in main's dbo.V4Settings and read by
/// the app APIs through IMainSettings. An app below it cannot sign in or punch (status "2": the app asks to update). The apps send
/// their versionName as <c>version</c> with every request; APKs built by GitHub Actions are named 2.0.&lt;build&gt; (the commit
/// count), the older ones sent "2.0". Versions are compared number by number (2.0.789 &gt; 2.0 = 2.0.0).
/// </summary>
public static partial class AppVersions
{
    public const string AssessorKey = "MobileApp.MinVersion.Assessor";
    public const string ConsultantKey = "MobileApp.MinVersion.Consultant";

    [GeneratedRegex(@"^\d{1,6}(\.\d{1,6}){0,3}$")]
    private static partial Regex Shape();

    /// <summary>A version as the Admin may enter it: up to four numbers with dots (2, 2.0, 2.0.789).</summary>
    public static bool IsVersion(string? value) => value is not null && Shape().IsMatch(value.Trim());

    /// <summary>The two versions compared number by number; a missing number is 0. Both must be <see cref="IsVersion"/>.</summary>
    public static int Compare(string a, string b)
    {
        var x = Parts(a);
        var y = Parts(b);
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var c = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
            if (c != 0) return c;
        }
        return 0;
    }

    private static int[] Parts(string v) => v.Trim().Split('.').Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();

    /// <summary>
    /// True when the app's <paramref name="sent"/> version is below <paramref name="minimum"/>. No minimum (blank or not a
    /// version): never. A version the app did not send, or not a version: below.
    /// </summary>
    public static bool IsBelow(string? sent, string? minimum) =>
        IsVersion(minimum) && (!IsVersion(sent) || Compare(sent!, minimum!) < 0);

    /// <summary>The Admin's minimum for an app (<see cref="AssessorKey"/> or <see cref="ConsultantKey"/>), or null.</summary>
    public static async Task<string?> MinimumAsync(IMainSettings settings, string key, CancellationToken ct)
    {
        var stored = (await settings.GetAsync(key, ct))?.Trim();
        return IsVersion(stored) ? stored : null;
    }
}
