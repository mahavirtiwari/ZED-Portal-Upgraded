using System.Text;

namespace Zed.Core.Data;

/// <summary>
/// 2026-12-13 (Admin audit follow-up; the user: "Refuse them clearly"): text kept in the legacy varchar columns
/// (SQL_Latin1_General_CP1_CI_AS, code page 1252). A character outside that code page ("₹", Hindi letters) is stored as "?",
/// which broke saves that find their new row again by its name (incentives, documents). Such text is refused instead.
/// </summary>
public static class LegacyText
{
    private static readonly Encoding Cp1252 = CreateEncoding();

    private static Encoding CreateEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    /// <summary>Whether the text keeps every character in a varchar column (null and empty do).</summary>
    public static bool Fits(string? value)
    {
        if (string.IsNullOrEmpty(value)) return true;
        try
        {
            Cp1252.GetByteCount(value);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>The refusal for a field whose text does not fit, or null.</summary>
    public static string? Problem(string? value, string field) => Fits(value) ? null
        : $"The {field} has characters that cannot be saved (such as ₹ or Hindi letters). Please use English letters, and write \"Rs\" for ₹.";
}
