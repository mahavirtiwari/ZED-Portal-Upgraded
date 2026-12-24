using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Zed.Core.Data;

/// <summary>
/// 2026-12-24 (the owner: a case's picture folder had a superscript digit in its ZED ID, so its pictures did not show): IDs and
/// numbers in plain letters and digits. Phone keyboards and copied text give look-alikes: superscript (²), subscript, full-width and
/// circled digits, digits of other scripts, long dashes and characters that cannot be seen. SQL Server takes many of them for the
/// plain one, so the unit is found and signed in, but a folder or file named with the text as typed is another one than the stored
/// ID's. The apps change them as they are typed (mobile/packages/shared/src/forms/plainIds.ts, the same rule); this covers older
/// apps. Free text (names, remarks, comments) is never touched.
/// </summary>
public static class PlainIds
{
    private const int MaxLength = 200;

    /// <summary>Fields of the apps' requests that name a unit, a user or an agency.</summary>
    private static readonly HashSet<string> IdFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "zedId", "baseZedId", "userName", "userId", "saId", "assessorId", "siteAssessorId", "coAssessorId", "desktopAssessorId",
        "assigneeId", "agencyId", "facilitatorAgencyId", "assistedCoId",
    };

    /// <summary>Fields with a number or code of letters and digits.</summary>
    private static readonly HashSet<string> NumberFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "certificateNo", "certficateNumber", "mobile", "mobileNo", "phone", "phoneNumber", "contactPersonMobile", "representativeMobile",
        "agencyMobile", "otp", "pincode", "udyamNumber", "udyogAadharNo", "plantIdNo", "gstin", "unitGstin", "pan", "panNo", "tan",
        "ifscCode", "accountNo", "utrNumber",
    };

    public static bool IsPlain(string value) => Ascii.IsValid(value);

    /// <summary>
    /// The text in plain letters and digits, without the characters that cannot be seen and the spaces around it. A letter that has
    /// no plain form stays (the caller refuses it, or it matches nothing).
    /// </summary>
    public static string Of(string value)
    {
        if (IsPlain(value) || value.Length > MaxLength) return value.Trim();
        string text;
        try { text = value.Normalize(NormalizationForm.FormKD); }
        catch (ArgumentException) { return value; }   // half of a surrogate pair: not a text
        var plain = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.IsAscii) { plain.Append((char)rune.Value); continue; }
            switch (Rune.GetUnicodeCategory(rune))
            {
                case UnicodeCategory.DecimalDigitNumber: plain.Append((char)('0' + (int)Rune.GetNumericValue(rune))); break;
                case UnicodeCategory.DashPunctuation: plain.Append('-'); break;
                case UnicodeCategory.SpaceSeparator: plain.Append(' '); break;
                case UnicodeCategory.Format or UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator: break;
                default:
                    if (rune.Value is 0x2212) plain.Append('-');                                       // the minus sign
                    else if (rune.Value is not (>= 0x0300 and <= 0x036F or >= 0xFE00 and <= 0xFE0F))   // accents, variation selectors
                        plain.Append(rune.ToString());
                    break;
            }
        }
        return plain.ToString().Trim();
    }

    /// <summary>
    /// An ID as <see cref="Of"/>. A Latin, Greek or Cyrillic letter or a sign without a plain form becomes "?", which no ID has and
    /// no folder can be named with: SQL Server would take some of them for a plain letter (Γ for G). Hindi letters and emoji stay for
    /// the Mobile API's own filters (EnglishLetters, NoEmoji).
    /// </summary>
    public static string Id(string value)
    {
        var plain = Of(value);
        return IsPlain(plain) ? plain : string.Concat(plain.Select(c => c is >= '\u0080' and < '\u0590' or >= '\u2000' and < '\u2300' ? '?' : c));
    }

    /// <summary>The ID and number fields of a request (by name, at any depth) in plain letters and digits; changed in place.</summary>
    public static void InRequest(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (key, value) in o.ToList())
                {
                    if (value is not JsonValue v) { InRequest(value); continue; }
                    var id = IdFields.Contains(key);
                    if ((!id && !NumberFields.Contains(key)) || !v.TryGetValue<string>(out var text)) continue;
                    var plain = id ? Id(text) : Of(text);
                    if (!string.Equals(plain, text, StringComparison.Ordinal)) o[key] = plain;
                }
                break;
            case JsonArray a:
                foreach (var item in a) InRequest(item);
                break;
        }
    }
}
