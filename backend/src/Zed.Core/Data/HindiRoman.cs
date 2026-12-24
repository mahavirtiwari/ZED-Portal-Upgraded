using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Zed.Core.Data;

/// <summary>
/// Hindi in English letters (2026-12-24, the user: "I do not want to write Hindi word in my database ... if I am saying Mera, you type
/// MERA"): मेरा → mera, मशीन ठीक है → machine theek hai, ₹ → Rs. Not a translation. The apps do it as the words are spoken
/// (mobile/packages/shared/src/speech/hindiRoman.ts); this copy is for what still comes from an app of an older version or a Hindi
/// keyboard. Keep both the same: hindiRoman.cases.json tests both, and hindiWords.json is the same file.
/// </summary>
public static partial class HindiRoman
{
    private static readonly Dictionary<char, string> Consonants = new()
    {
        ['क'] = "k", ['ख'] = "kh", ['ग'] = "g", ['घ'] = "gh", ['ङ'] = "n", ['च'] = "ch", ['छ'] = "chh", ['ज'] = "j", ['झ'] = "jh", ['ञ'] = "n",
        ['ट'] = "t", ['ठ'] = "th", ['ड'] = "d", ['ढ'] = "dh", ['ण'] = "n", ['त'] = "t", ['थ'] = "th", ['द'] = "d", ['ध'] = "dh", ['न'] = "n",
        ['\u0929'] = "n", ['प'] = "p", ['फ'] = "f", ['ब'] = "b", ['भ'] = "bh", ['म'] = "m", ['य'] = "y", ['र'] = "r", ['\u0931'] = "r", ['ल'] = "l",
        ['ळ'] = "l", ['\u0934'] = "l", ['व'] = "v", ['श'] = "sh", ['ष'] = "sh", ['स'] = "s", ['ह'] = "h", ['\u0979'] = "z", ['\u097A'] = "y",
        ['\u097B'] = "g", ['\u097C'] = "j", ['\u097D'] = "", ['\u097E'] = "d", ['\u097F'] = "b",
    };

    private static readonly Dictionary<char, string> Vowels = new()
    {
        ['अ'] = "a", ['आ'] = "A", ['इ'] = "i", ['ई'] = "I", ['उ'] = "u", ['ऊ'] = "U", ['ऋ'] = "ri", ['\u0960'] = "ri", ['\u090C'] = "li", ['\u090D'] = "e",
        ['\u090E'] = "e", ['ए'] = "e", ['ऐ'] = "ai", ['ऑ'] = "o", ['\u0912'] = "o", ['ओ'] = "o", ['औ'] = "au", ['\u0904'] = "a", ['\u0972'] = "e",
    };

    private static readonly Dictionary<char, string> Signs = new()
    {
        ['\u093E'] = "A", ['\u093F'] = "i", ['\u0940'] = "I", ['\u0941'] = "u", ['\u0942'] = "U", ['\u0943'] = "ri", ['\u0944'] = "ri", ['\u0945'] = "e",
        ['\u0946'] = "e", ['\u0947'] = "e", ['\u0948'] = "ai", ['\u0949'] = "o", ['\u094A'] = "o", ['\u094B'] = "o", ['\u094C'] = "au", ['\u0962'] = "li",
    };

    private const char Nukta = '\u093C', Virama = '\u094D';
    /// <summary>U+0958..U+095F: the letters that carry their dot in one character.</summary>
    private const string Dotted = "कखगजडढफय";

    private static readonly Lazy<Dictionary<string, string>> Words = new(() =>
    {
        using var stream = typeof(HindiRoman).Assembly.GetManifestResourceStream("Zed.Core.Data.hindiWords.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    });

    /// <summary>A consonant (may be none) and its vowel: "*" the unwritten "a", "" none (joined to the next consonant).</summary>
    private sealed class Unit
    {
        public string C = "", V = "", Tail = "";
        public bool Nasal;
    }

    [GeneratedRegex("[\u0900-\u0963\u0970-\u097F\u200C\u200D]+")] private static partial Regex Word();
    [GeneratedRegex("\u20B9\\s*")] private static partial Regex Rupee();
    [GeneratedRegex("\\s*[\u0964\u0965]")] private static partial Regex FullStop();
    [GeneratedRegex("[\u0966-\u096F]")] private static partial Regex Digit();

    /// <summary>Whether the text holds Hindi script or the rupee sign.</summary>
    public static bool Has(string? text) => text is not null && (text.AsSpan().IndexOfAnyInRange('\u0900', '\u097F') >= 0 || text.Contains('\u20B9'));

    /// <summary>The text with its Hindi words in English letters; everything else stays as it is.</summary>
    public static string Convert(string text)
    {
        if (!Has(text)) return text;
        text = Rupee().Replace(text, "Rs ");
        text = FullStop().Replace(text, ".");
        text = Digit().Replace(text, m => ((char)('0' + m.Value[0] - '\u0966')).ToString());
        return Word().Replace(text, m => Has(m.Value) ? RomanWord(m.Value) : m.Value);
    }

    private static string RomanWord(string raw)
    {
        var b = new StringBuilder(raw.Length + 4);
        foreach (var ch in raw)
        {
            if (ch is '\u200C' or '\u200D') continue;
            if (ch is >= '\u0958' and <= '\u095F') b.Append(Dotted[ch - '\u0958']).Append(Nukta);
            else b.Append(ch);
        }
        var word = b.ToString();
        if (Words.Value.TryGetValue(word, out var known) || Words.Value.TryGetValue(word.Replace(Nukta.ToString(), ""), out known)) return known;
        var units = ToUnits(word.Replace("ज" + Virama + "ञ", "ग" + Virama + "य"));
        DropUnwrittenA(units);
        return Spell(units);
    }

    private static List<Unit> ToUnits(string word)
    {
        var units = new List<Unit>();
        foreach (var ch in word)
        {
            var last = units.Count > 0 ? units[^1] : null;
            if (Consonants.TryGetValue(ch, out var c)) units.Add(new Unit { C = c, V = "*" });
            else if (Vowels.TryGetValue(ch, out var v)) units.Add(new Unit { V = v });
            else if (ch == '\u0950') units.Add(new Unit { V = "o", Tail = "m" });
            else if (last is null) continue;
            else if (Signs.TryGetValue(ch, out var s)) last.V = s;
            else if (ch == Virama) last.V = "";
            else if (ch == Nukta) last.C = last.C == "j" ? "z" : last.C;
            else if (ch is '\u0900' or '\u0901' or '\u0902') last.Nasal = true;
            else if (ch == '\u0903') last.Tail = "h";
        }
        return units;
    }

    /// <summary>The "a" that is not spoken: at the end (काम → kaam) and between two syllables (करना → karna).</summary>
    private static void DropUnwrittenA(List<Unit> units)
    {
        var n = units.Count - 1;
        if (n > 0 && units[n] is { V: "*", Nasal: false, Tail: "" } last && !(units[n - 1].V == "" && last.C is ("y" or "r" or "l" or "v" or "n")))
            last.V = "";
        for (var i = n - 1; i > 0; i--)
        {
            var u = units[i];
            if (u.V != "*" || u.Nasal || u.Tail != "" || u.C == "") continue;
            if (units[i - 1].V != "" && !units[i - 1].Nasal && units[i + 1].V != "" && units[i + 1].C != "") u.V = "";
        }
    }

    private static string Spell(List<Unit> units)
    {
        var only = units.Count(u => u.V != "") == 1;
        var b = new StringBuilder();
        for (var i = 0; i < units.Count; i++)
        {
            var u = units[i];
            var next = i + 1 < units.Count ? units[i + 1] : null;
            var end = next is null && !u.Nasal;
            var c = u.C;
            if (c == "chh" && next is null && u.V == "") c = "ch";
            if (c == "ch" && u.V == "") c = next?.C == "chh" ? "" : next?.C == "ch" ? "c" : c;
            var v = u.V switch
            {
                "*" => "a",
                "A" => only && (!end || c == "") ? "aa" : "a",
                "I" => only && next is not null ? "ee" : "i",
                "U" => only && !end ? "oo" : "u",
                _ => u.V,
            };
            if (u.C == "" && i > 0)
            {
                var before = units[i - 1];
                if (u.V == "e" && !before.Nasal && before.V is ("i" or "I" or "A" or "*")) v = "ye";
                else if (u.V == "I" && before.V == "*") v = "yi";
            }
            b.Append(c).Append(v);
            if (u.Nasal) b.Append(next is { C.Length: > 0 } && next.C[0] is ('p' or 'f' or 'b' or 'm') ? 'm' : 'n');
            b.Append(u.Tail);
        }
        return b.ToString();
    }
}
