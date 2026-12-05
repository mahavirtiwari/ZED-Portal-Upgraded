using System.Text.RegularExpressions;

namespace Zed.Portal.Features.Staff.DataHealth;

/// <summary>
/// 2026-12-05 (after the Master Admin audit: an e-mail typo on two Operation Managers, test agencies and POs named "fsdvsdg", an
/// assessor named "MASTER ADMIN"): the checks of Administration → Data health that need no database, so they are tested on their
/// own. They only point at records that look wrong; the Admin decides.
/// </summary>
public static partial class DataHealthRules
{
    // ------------------------------------------------------------------ e-mail addresses

    /// <summary>The problems of one address (a login may have several; duplicates are found across the list).</summary>
    public const string EmailMissing = "emailMissing";
    public const string EmailFormat = "emailFormat";
    public const string EmailDomain = "emailDomain";
    public const string EmailName = "emailName";
    public const string EmailDuplicate = "emailDuplicate";

    /// <summary>
    /// Mail domains that are never "a typo of another domain" (a real provider one letter away from another: ymail / gmail), and
    /// that the domains in use are compared with.
    /// </summary>
    public static readonly IReadOnlyList<string> KnownDomains =
    [
        "gmail.com", "googlemail.com", "yahoo.com", "yahoo.co.in", "yahoo.in", "ymail.com", "rocketmail.com", "outlook.com", "outlook.in",
        "hotmail.com", "live.com", "msn.com", "icloud.com", "me.com", "rediffmail.com", "rediff.com", "aol.com", "protonmail.com",
        "proton.me", "zoho.com", "zohomail.in", "mail.com", "gmx.com", "yandex.com", "qcin.org", "qci.org.in", "nic.in", "gov.in",
    ];

    /// <summary>A domain used by at least this many logins is taken as right, and others are compared with it.</summary>
    public const int TrustedUses = 3;

    // Deliberately plain: one @, something before it, a dotted domain with letters at the end, no spaces, no doubled or edge dots.
    [GeneratedRegex(@"^[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+(\.[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+)*@([A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?\.)+[A-Za-z]{2,}$")]
    private static partial Regex EmailPattern();

    public static string Normal(string? email) => (email ?? "").Trim().ToLowerInvariant();

    public static bool IsWellFormed(string? email) => Normal(email) is { Length: > 0 and <= 254 } e && EmailPattern().IsMatch(e);

    public static string? DomainOf(string? email)
    {
        var e = Normal(email);
        var at = e.LastIndexOf('@');
        return at > 0 && at < e.Length - 1 ? e[(at + 1)..] : null;
    }

    /// <summary>
    /// The domain <paramref name="domain"/> is probably a typo of (a known domain or one used by at least <see cref="TrustedUses"/>
    /// logins, one or two letters away); null when it is fine. <paramref name="uses"/>: logins per domain in the whole list.
    /// </summary>
    public static string? LikelyDomain(string domain, IReadOnlyDictionary<string, int> uses)
    {
        if (KnownDomains.Contains(domain) || uses.GetValueOrDefault(domain) >= TrustedUses || domain.Length < 5) return null;
        var mine = uses.GetValueOrDefault(domain);
        var candidates = KnownDomains.Concat(uses.Where(u => u.Value >= TrustedUses && u.Value > mine).Select(u => u.Key)).Distinct();
        string? best = null;
        var bestDistance = int.MaxValue;
        foreach (var c in candidates)
        {
            if (c == domain) continue;
            var d = Distance(domain, c);
            // Two letters only for longer names (qcin.org vs qcni.org is one transposition; "nic.in" vs "gov.in" is not a typo).
            if (d == 0 || d > (Math.Min(domain.Length, c.Length) >= 8 ? 2 : 1)) continue;
            if (d < bestDistance || (d == bestDistance && uses.GetValueOrDefault(c) > uses.GetValueOrDefault(best ?? ""))) { best = c; bestDistance = d; }
        }
        return best;
    }

    [GeneratedRegex(@"[a-z]+")]
    private static partial Regex Letters();

    /// <summary>
    /// A part of the address that is the login's own name with two letters swapped or one letter missing or extra
    /// ("kashvi.suir" for "Kashvi Suri"): the name part it should have been; null when nothing looks swapped.
    /// </summary>
    public static string? NameSlip(string? email, string? name)
    {
        var e = Normal(email);
        var at = e.IndexOf('@');
        if (at <= 0 || string.IsNullOrWhiteSpace(name)) return null;
        var nameTokens = Letters().Matches(name.ToLowerInvariant()).Select(m => m.Value).Where(t => t.Length >= 3).Distinct().ToList();
        if (nameTokens.Count < 2) return null;   // one word (an agency's short name) says too little
        foreach (var part in Letters().Matches(e[..at]).Select(m => m.Value).Where(t => t.Length >= 4))
        {
            if (nameTokens.Contains(part)) continue;
            foreach (var n in nameTokens)
                if (IsTransposition(part, n) || (Math.Min(part.Length, n.Length) >= 5 && Math.Abs(part.Length - n.Length) == 1 && Distance(part, n) == 1))
                    return n;
        }
        return null;
    }

    private static bool IsTransposition(string a, string b)
    {
        if (a.Length != b.Length || a == b) return false;
        var diff = Enumerable.Range(0, a.Length).Where(i => a[i] != b[i]).ToList();
        return diff.Count == 2 && diff[1] == diff[0] + 1 && a[diff[0]] == b[diff[1]] && a[diff[1]] == b[diff[0]];
    }

    /// <summary>Optimal string alignment distance (insert, delete, substitute, swap two neighbours).</summary>
    public static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }

    /// <summary>One login's address as the e-mail check reads it.</summary>
    public sealed record Login(string Key, string Name, string? Email);

    /// <summary>A problem of one login's address: the problem, and what it probably should be (a domain, a name part, the other logins).</summary>
    public sealed record EmailFinding(string Key, string Problem, string? Hint);

    /// <summary>Every problem of every address in the list (missing, bad format, a typo'd domain or name, the same address on several logins).</summary>
    public static IReadOnlyList<EmailFinding> CheckEmails(IReadOnlyList<Login> logins)
    {
        var found = new List<EmailFinding>();
        var wellFormed = logins.Where(l => IsWellFormed(l.Email)).ToList();
        var uses = wellFormed.GroupBy(l => DomainOf(l.Email)!).ToDictionary(g => g.Key, g => g.Count());
        var byAddress = wellFormed.GroupBy(l => Normal(l.Email)).Where(g => g.Count() > 1).ToDictionary(g => g.Key, g => g.Select(l => l.Key).ToList());
        foreach (var l in logins)
        {
            if (string.IsNullOrWhiteSpace(l.Email)) { found.Add(new(l.Key, EmailMissing, null)); continue; }
            if (!IsWellFormed(l.Email)) { found.Add(new(l.Key, EmailFormat, null)); continue; }
            if (LikelyDomain(DomainOf(l.Email)!, uses) is { } domain) found.Add(new(l.Key, EmailDomain, domain));
            if (NameSlip(l.Email, l.Name) is { } part) found.Add(new(l.Key, EmailName, part));
            if (byAddress.TryGetValue(Normal(l.Email), out var others))
                found.Add(new(l.Key, EmailDuplicate, string.Join(", ", others.Where(o => o != l.Key))));
        }
        return found;
    }

    // ------------------------------------------------------------------ names that look like test data

    public const string TestWord = "testWord";
    public const string KeyboardString = "keyboard";
    public const string NoVowels = "noVowels";
    public const string Repeated = "repeated";
    public const string RoleName = "roleName";

    // "test", "test1", "Test Agency", "sample", "dummy", "demo"; not "Testing" or "Contest" (whole words, digits allowed after).
    [GeneratedRegex(@"(?<![a-z])(test|tests|testing123|sample|dummy|demo|asdf|qwerty|xyz)(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex TestWords();

    [GeneratedRegex(@"([a-z])\1{3,}")]
    private static partial Regex RepeatedLetters();

    private static readonly string[] KeyboardRows = ["qwertyuiop", "asdfghjkl", "zxcvbnm"];

    /// <summary>Key runs that are inside ordinary words ("property", "liberty").</summary>
    private static readonly string[] WordRuns = ["erty"];

    /// <summary>Role names that are not a person's or an organisation's name ("MASTER ADMIN" as an assessor's name).</summary>
    public static readonly IReadOnlyDictionary<string, int> RoleNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["admin"] = 1, ["administrator"] = 1, ["agency"] = 2, ["assessor"] = 3, ["master admin"] = 7, ["masteradmin"] = 7,
        ["ministry"] = 8, ["super admin"] = 10, ["superadmin"] = 10, ["user"] = 0, ["qc"] = 17,
    };

    /// <summary>
    /// Why a name (a login's name or ID, a PO number, a document's name) looks like test data; null when it does not.
    /// <paramref name="roleId"/>: the login's role, to flag a role's name used as another role's person ("MASTER ADMIN" assessor).
    /// </summary>
    public static string? TestReason(string? text, int? roleId = null)
    {
        var s = (text ?? "").Trim();
        if (s.Length == 0) return null;
        if (TestWords().IsMatch(s)) return TestWord;
        var collapsed = Regex.Replace(s.ToLowerInvariant(), @"\s+", " ");
        if (roleId is not null && RoleNames.TryGetValue(collapsed, out var role) && role != roleId) return RoleName;
        var lower = s.ToLowerInvariant();
        foreach (var token in Letters().Matches(lower).Select(m => m.Value))
        {
            if (token.Length >= 4 && KeyboardRows.Any(r => ContainsRun(r, token, 4))) return KeyboardString;
            // "fsdvsdg": six or more letters without a vowel (acronyms are shorter, and agency names have vowels).
            if (token.Length >= 6 && token.IndexOfAny(['a', 'e', 'i', 'o', 'u', 'y']) < 0) return NoVowels;
        }
        if (RepeatedLetters().IsMatch(lower)) return Repeated;
        return null;
    }

    /// <summary>Whether <paramref name="token"/> holds <paramref name="length"/> or more neighbouring keys of <paramref name="row"/>.</summary>
    private static bool ContainsRun(string row, string token, int length)
    {
        for (var i = 0; i + length <= token.Length; i++)
        {
            var run = token.Substring(i, length);
            if (row.Contains(run, StringComparison.Ordinal) && !WordRuns.Contains(run)) return true;
        }
        return false;
    }
}
