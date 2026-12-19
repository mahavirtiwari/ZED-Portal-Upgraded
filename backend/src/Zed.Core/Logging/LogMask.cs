namespace Zed.Core.Logging;

/// <summary>
/// 2026-12-19 (security review L-03): identifiers in the server log (Admin → Server Logs, kept 30 days) are masked: PAN and
/// GSTIN show only their last characters, enough to tell two apart, never enough to use one.
/// </summary>
public static class LogMask
{
    /// <summary>"ABCDE1234F" → "******234F"; "(none)" when empty.</summary>
    public static string Tail(string? value, int keep = 4)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0) return "(none)";
        return v.Length <= keep ? new string('*', v.Length) : new string('*', v.Length - keep) + v[^keep..];
    }
}
