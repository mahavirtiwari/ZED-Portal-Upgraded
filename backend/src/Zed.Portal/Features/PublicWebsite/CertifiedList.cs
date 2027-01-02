using System.Globalization;
using System.Text;
using Dapper;
using Microsoft.Extensions.Caching.Memory;
using Zed.Core.Data;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Staff.Masters;
using S = Zed.Portal.Features.PublicWebsite.CertifiedListSettings;

namespace Zed.Portal.Features.PublicWebsite;

/// <summary>What a visitor searches for; a filter on a detail the Admin hides is ignored.</summary>
/// <param name="State">LGD code of the state.</param>
/// <param name="Sector">NIC code, 2 digits.</param>
public sealed record CertifiedListSearch(string? Q = null, string? Level = null, string? State = null, string? District = null, string? Size = null,
    string? Status = null, string? Sector = null, int Page = 1, int Per = 10);

/// <summary>
/// 2027-01-02 (rule 107): the public list of certified units. It is read from the columns migration 0322 keeps ready on dbo.Msme, one page
/// at a time, so that it opens at once with more than 10 lakh units; the numbers and the choices of the filters are kept for some minutes.
/// </summary>
public sealed class CertifiedList(ISqlExecutor db, IMemoryCache cache)
{
    public static readonly IReadOnlyList<int> PageSizes = [10, 25, 50];
    public const int MaxWords = 5;
    public const int MaxSearch = 50;

    /// <summary>The numbers without a filter and the choices are counted again by <see cref="CertifiedListService"/> before they end.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan KeptSearch = TimeSpan.FromMinutes(1);

    /// <summary>
    /// A search by words reads every line of the list (about a second for 12 lakh units). A few run at a time and each on one processor, the
    /// others wait their turn, so that visitors never slow down the people who work in the portal.
    /// </summary>
    private static readonly SemaphoreSlim WordSearches = new(4, 4);

    public sealed record Choice(string Code, string Name);

    public sealed record StateChoice(string Code, string Name, IReadOnlyList<string> Districts);

    /// <param name="Show">The details the Admin shows.</param>
    public sealed record PageInfo(bool Open, IReadOnlyList<string>? Show = null, IReadOnlyList<Choice>? Levels = null, IReadOnlyList<StateChoice>? States = null,
        IReadOnlyList<Choice>? Sectors = null, IReadOnlyList<string>? Sizes = null, IReadOnlyList<string>? Statuses = null);

    public sealed record LevelNumber(string Code, string Name, long Units);

    /// <param name="Reason">completed: surveillance not completed; cleared: surveillance not cleared.</param>
    public sealed record Unit(int Id, string Name, string? Address, string? Pin, string? Sector, string? Size, string Level, string Status, string? Reason);

    /// <param name="Total">Units of the chosen level.</param>
    /// <param name="All">Units of every level.</param>
    public sealed record Result(long Total, long All, IReadOnlyList<LevelNumber> Levels, int Page, int Per, IReadOnlyList<Unit> Units);

    public sealed class PlaceRow
    {
        public string? State { get; init; }
        public string? District { get; init; }
    }

    public sealed class SectorRow
    {
        public string? Code { get; init; }
        public string? Name { get; init; }
    }

    public sealed class NumberRow
    {
        public string? Level { get; init; }
        public long Units { get; init; }
    }

    public sealed class KeyRow
    {
        public string ZedId { get; init; } = "";
        public string Level { get; init; } = "";
    }

    public sealed class UnitRow
    {
        /// <summary>Only where a unit is read by its key (<see cref="KeyUnitsSql"/>); never sent.</summary>
        public string? ZedId { get; init; }
        public int Id { get; init; }
        public string? Name { get; init; }
        public string? Address { get; init; }
        public string? Pin { get; init; }
        public string? State { get; init; }
        public string? District { get; init; }
        public string? Sector { get; init; }
        public string? Size { get; init; }
        public string? Level { get; init; }
        public string? Status { get; init; }
        public string? Reason { get; init; }
    }

    internal const string PlacesSql = "SELECT PublicState AS State, PublicDistrict AS District FROM dbo.Msme WITH (NOLOCK) WHERE PublicLevel IS NOT NULL GROUP BY PublicState, PublicDistrict;";

    internal const string SectorsSql =
        "SELECT X.Code, (SELECT TOP (1) LTRIM(RTRIM(S.SectorName)) FROM dbo.Sectors S WHERE LTRIM(RTRIM(S.SectorCode)) = X.Code ORDER BY S.Id) AS Name FROM " +
        "(SELECT DISTINCT PublicSector AS Code FROM dbo.Msme WITH (NOLOCK) WHERE PublicLevel IS NOT NULL AND PublicSector IS NOT NULL) X ORDER BY X.Code;";

    internal const string SizesSql = "SELECT DISTINCT PublicSize FROM dbo.Msme WITH (NOLOCK) WHERE PublicLevel IS NOT NULL AND PublicSize IS NOT NULL;";

    /// <summary>{0}: the filters.</summary>
    internal const string NumbersSql = "SELECT PublicLevel AS Level, COUNT_BIG(*) AS Units FROM dbo.Msme WITH (NOLOCK) WHERE PublicLevel IS NOT NULL{0} GROUP BY PublicLevel OPTION (RECOMPILE, MAXDOP 1);";

    private const string UnitColumns =
        "M.PublicCertificationId AS Id, LTRIM(RTRIM(M.EnterpriseName)) AS Name, M.PAddress AS Address, M.PPin AS Pin, M.PublicState AS State, M.PublicDistrict AS District, " +
        "M.PublicSector AS Sector, M.PublicSize AS Size, M.PublicLevel AS Level, M.PublicStatus AS Status, M.PublicReason AS Reason";

    /// <summary>{0}: the filters; {1}: DESC for a page read from the end. The page is found in the index first; only its units are read from the table.</summary>
    internal const string PageSql =
        "SELECT " + UnitColumns + " FROM " +
        "(SELECT PublicName, ZedId FROM dbo.Msme WITH (NOLOCK) WHERE PublicName IS NOT NULL{0} ORDER BY PublicName{1}, ZedId{1} OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY) K " +
        "INNER JOIN dbo.Msme M WITH (NOLOCK) ON M.ZedId = K.ZedId AND M.PublicName = K.PublicName ORDER BY K.PublicName{1}, K.ZedId{1} OPTION (RECOMPILE, MAXDOP 1);";

    /// <summary>Units found by words that are counted from their keys, in one reading of the list instead of two.</summary>
    internal const int MostKeys = 3000;

    /// <summary>{0}: the filters.</summary>
    internal const string KeysSql = "SELECT TOP (@Most) ZedId, PublicLevel AS Level FROM dbo.Msme WITH (NOLOCK) WHERE PublicName IS NOT NULL{0} ORDER BY PublicName, ZedId OPTION (RECOMPILE, MAXDOP 1);";

    /// <summary>{0}: one parameter for each unit.</summary>
    internal const string KeyUnitsSql = "SELECT M.ZedId, " + UnitColumns + " FROM dbo.Msme M WITH (NOLOCK) WHERE M.ZedId IN ({0}) AND M.PublicName IS NOT NULL;";

    /// <summary>The states and districts, sectors and sizes of the units listed.</summary>
    public sealed record Choices(IReadOnlyList<StateChoice> States, IReadOnlyDictionary<string, IReadOnlyList<string>> StateNames, IReadOnlyList<Choice> Sectors, IReadOnlyList<string> Sizes);

    public Task<Choices> ChoicesAsync(CancellationToken ct, bool again = false) => KeepAsync("certified-list:choices", Kept, again, async () =>
    {
        var places = (await db.QuerySqlAsync<PlaceRow>(PlacesSql, null, ct)).Where(p => !string.IsNullOrWhiteSpace(p.State))
            .Select(p => (State: p.State!.Trim(), District: p.District?.Trim(), Code: CertifiedListNames.StateCode(p.State))).ToList();
        var states = places.GroupBy(p => p.Code, StringComparer.Ordinal).Select(g => new StateChoice(g.Key, CertifiedListNames.State(g.First().State),
            [.. g.Where(p => !string.IsNullOrEmpty(p.District)).Select(p => CertifiedListNames.Proper(p.District!)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)]));
        var sectors = (await db.QuerySqlAsync<SectorRow>(SectorsSql, null, ct)).Select(r => new Choice(r.Code!, CertifiedListNames.Sector(r.Code!, r.Name)));
        var sizes = await db.QuerySqlAsync<string>(SizesSql, null, ct);
        return new Choices([.. states.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)],
            places.GroupBy(p => p.Code, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(p => p.State).Distinct(StringComparer.OrdinalIgnoreCase)]),
            [.. sectors], [.. sizes.Select(s => CertifiedListNames.Proper(s.Trim())).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => Array.IndexOf(["Micro", "Small", "Medium"], s) is >= 0 and var i ? i : 9)]);
    });

    public async Task<PageInfo> PageInfoAsync(S s, CancellationToken ct)
    {
        var c = await ChoicesAsync(ct);
        return new PageInfo(true, [.. S.Details.Where(d => s.Shows(d.Key)).Select(d => d.Key)], Levels([]).Select(l => new Choice(l.Code, l.Name)).ToList(),
            !s.Shows(S.State) ? [] : s.Shows(S.District) ? c.States : [.. c.States.Select(x => x with { Districts = [] })],
            s.Shows(S.Sector) ? c.Sectors : [], s.Shows(S.Size) ? c.Sizes : [], s.Statuses);
    }

    public async Task<Result> SearchAsync(S s, CertifiedListSearch f, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(f.Q)) return await FindAsync(s, f, ct);
        await WordSearches.WaitAsync(ct);
        try { return await FindAsync(s, f, ct); }
        finally { WordSearches.Release(); }
    }

    private async Task<Result> FindAsync(S s, CertifiedListSearch f, CancellationToken ct)
    {
        var choices = await ChoicesAsync(ct);
        var (where, args) = Filters(s, f, choices);
        var key = $"certified-list:numbers:{where}:{string.Join('|', args.Select(a => a.Value))}";
        var level = LevelRegistry.Canonical(f.Level);
        var per = PageSizes.Contains(f.Per) ? f.Per : PageSizes[0];
        if (f.Page <= 1 && !string.IsNullOrWhiteSpace(f.Q) && !cache.TryGetValue(key, out _))
        {
            var keys = await KeysAsync(where, args, ct);
            if (keys.Count < MostKeys)
            {
                IReadOnlyList<NumberRow> counted = [.. keys.GroupBy(k => k.Level).Select(g => new NumberRow { Level = g.Key, Units = g.LongCount() })];
                cache.Set(key, counted, KeptSearch);
                var found = keys.Where(k => level is null || LevelRegistry.Canonical(k.Level) == level).ToList();
                return Answer(found.Count, Levels(counted), 1, await UnitsAsync([.. found.Take(per).Select(k => k.ZedId)], ct));
            }
        }
        var numbersTask = NumbersAsync(where, args, key, args.Count == 0 ? Kept : KeptSearch, ct);
        // A search starts at its first page: counted and read at the same time, so a visitor waits for the longer of the two only.
        var firstTask = f.Page <= 1 ? PageAsync(where, args, level, 1, per, null, ct) : null;
        if (firstTask is not null) await Task.WhenAll(numbersTask, firstTask);
        var levels = Levels(await numbersTask);
        var total = level is null ? levels.Sum(l => l.Units) : levels.Where(l => l.Code == level).Sum(l => l.Units);
        var page = (int)Math.Clamp(f.Page, 1, Math.Max(1, (total + per - 1) / per));
        return total == 0 ? Answer(0, levels, 1, []) : Answer(total, levels, page, await (firstTask ?? PageAsync(where, args, level, page, per, total, ct)));

        Result Answer(long units, IReadOnlyList<LevelNumber> numbers, int at, IReadOnlyList<UnitRow> rows)
        {
            var sectors = choices.Sectors.ToDictionary(x => x.Code, x => x.Name);
            return new Result(units, numbers.Sum(l => l.Units), numbers, at, per, [.. rows.Select(r => new Unit(r.Id, r.Name ?? "",
                CertifiedListNames.Address(s, r.Address, r.District, r.State), s.Shows(S.Address) ? CertifiedListNames.Blank(r.Pin) : null,
                s.Shows(S.Sector) && r.Sector is not null ? sectors.GetValueOrDefault(r.Sector, r.Sector) : null,
                s.Shows(S.Size) && !string.IsNullOrWhiteSpace(r.Size) ? CertifiedListNames.Proper(r.Size.Trim()) : null,
                LevelRegistry.NameOf(r.Level), r.Status ?? "Active", s.Shows(S.Reason) ? r.Reason : null))]);
        }
    }

    private Task<IReadOnlyList<KeyRow>> KeysAsync(string where, IReadOnlyList<KeyValuePair<string, string>> args, CancellationToken ct)
    {
        var p = Parameters(args);
        p.Add("Most", MostKeys);
        return db.QuerySqlAsync<KeyRow>(string.Format(CultureInfo.InvariantCulture, KeysSql, where), p, ct);
    }

    private async Task<IReadOnlyList<UnitRow>> UnitsAsync(IReadOnlyList<string> zedIds, CancellationToken ct)
    {
        if (zedIds.Count == 0) return [];
        var p = Parameters(zedIds.Select((z, i) => new KeyValuePair<string, string>($"K{i}", z)));
        var sql = string.Format(CultureInfo.InvariantCulture, KeyUnitsSql, string.Join(", ", zedIds.Select((_, i) => $"@K{i}")));
        var rows = (await db.QuerySqlAsync<UnitRow>(sql, p, ct)).ToLookup(r => r.ZedId, StringComparer.OrdinalIgnoreCase);
        return [.. zedIds.SelectMany(z => rows[z].Take(1))];
    }

    /// <param name="total">The number of units when known: a page of the second half is read from the end, so that the last page opens at once.</param>
    private async Task<IReadOnlyList<UnitRow>> PageAsync(string where, IReadOnlyList<KeyValuePair<string, string>> args, string? level, int page, int per, long? total, CancellationToken ct)
    {
        var p = Parameters(args);
        if (level is not null)
        {
            where += " AND PublicLevel = @Level";
            p.Add("Level", new DbString { Value = level, IsAnsi = true, Length = 50 });
        }
        var skip = (long)(page - 1) * per;
        var fromEnd = total is { } t && skip > t / 2;
        p.Add("Skip", fromEnd ? Math.Max(0, total!.Value - skip - per) : skip);
        p.Add("Take", fromEnd ? (int)Math.Min(per, total!.Value - skip) : per);
        var rows = await db.QuerySqlAsync<UnitRow>(string.Format(CultureInfo.InvariantCulture, PageSql, where, fromEnd ? " DESC" : ""), p, ct);
        return fromEnd ? [.. rows.Reverse()] : rows;
    }

    /// <summary>Counts the numbers and the choices that are kept again, so that no visitor waits for them.</summary>
    public async Task WarmAsync(S s, CancellationToken ct)
    {
        var (where, args) = Filters(s, new CertifiedListSearch(), await ChoicesAsync(ct, again: true));
        await NumbersAsync(where, args, $"certified-list:numbers:{where}:", Kept, ct, again: true);
    }

    private Task<IReadOnlyList<NumberRow>> NumbersAsync(string where, IReadOnlyList<KeyValuePair<string, string>> args, string key, TimeSpan kept, CancellationToken ct, bool again = false) =>
        KeepAsync(key, kept, again, () => db.QuerySqlAsync<NumberRow>(string.Format(CultureInfo.InvariantCulture, NumbersSql, where), Parameters(args), ct));

    private async Task<T> KeepAsync<T>(string key, TimeSpan kept, bool again, Func<Task<T>> read) where T : class
    {
        if (!again && cache.TryGetValue(key, out T? have) && have is not null) return have;
        var value = await read();
        cache.Set(key, value, kept);
        return value;
    }

    private static DynamicParameters Parameters(IEnumerable<KeyValuePair<string, string>> args)
    {
        var p = new DynamicParameters();
        foreach (var (name, value) in args) p.Add(name, new DbString { Value = value, IsAnsi = true, Length = 110 });
        return p;
    }

    /// <summary>
    /// The filters as SQL with parameters; the only texts written into it are the fixed names of the statuses. Every word searched for must
    /// be in the unit's name or its products (products the Admin hides are not searched).
    /// </summary>
    internal static (string Where, List<KeyValuePair<string, string>> Args) Filters(S s, CertifiedListSearch f, Choices choices)
    {
        var sql = new StringBuilder();
        var args = new List<KeyValuePair<string, string>>();
        void Is(string detail, string column, string name, string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || !s.Shows(detail)) return;
            sql.Append(CultureInfo.InvariantCulture, $" AND {column} = @{name}");
            args.Add(new(name, value.Trim()));
        }
        var status = s.Statuses.FirstOrDefault(x => string.Equals(x, f.Status?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is not null || s.Statuses.Count < 4)
            sql.Append(" AND PublicStatus IN (").AppendJoin(", ", (status is null ? s.Statuses : [status]).Select(x => $"'{x}'")).Append(')');
        if (!string.IsNullOrWhiteSpace(f.State) && s.Shows(S.State))
        {
            // A state's units may have an older spelling of its name on record.
            var names = choices.StateNames.GetValueOrDefault(f.State.Trim()) ?? [""];
            sql.Append(" AND PublicState IN (").AppendJoin(", ", names.Select((_, i) => $"@State{i}")).Append(')');
            args.AddRange(names.Select((n, i) => new KeyValuePair<string, string>($"State{i}", n)));
            Is(S.District, "PublicDistrict", "District", f.District);
        }
        Is(S.Sector, "PublicSector", "Sector", f.Sector);
        Is(S.Size, "PublicSize", "Size", f.Size);
        var words = (f.Q ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(MaxWords).ToList();
        for (var i = 0; i < words.Count; i++)
        {
            // PublicWords holds the name and the products: hidden products cannot be searched for either.
            sql.Append(CultureInfo.InvariantCulture, $" AND {(s.Shows(S.Products) ? "PublicWords" : "PublicName")} LIKE @Q{i}");
            if (s.Shows(S.Products) && !s.Shows(S.Own)) sql.Append(CultureInfo.InvariantCulture, $" AND (PublicOwnProducts = 0 OR PublicName LIKE @Q{i})");
            args.Add(new($"Q{i}", $"%{words[i].ToUpperInvariant().Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]")}%"));
        }
        return (sql.ToString(), args);
    }

    /// <summary>The certification levels, the highest first, with their units; a level of no unit that is switched off is left out.</summary>
    private static IReadOnlyList<LevelNumber> Levels(IReadOnlyList<NumberRow> numbers) =>
        [.. LevelRegistry.All.OrderByDescending(l => l.OrderNo)
            .Select(l => (l.IsEnabled, Number: new LevelNumber(l.Code, l.Name, numbers.Where(n => LevelRegistry.Canonical(n.Level) == l.Code).Sum(n => n.Units))))
            .Where(x => x.IsEnabled || x.Number.Units > 0).Select(x => x.Number)];
}

/// <summary>Names as the page shows them: the masters and Udyam have states and districts in capitals.</summary>
public static class CertifiedListNames
{
    public static string? Blank(string? v) => v?.Trim() is { Length: > 0 } s && s != "-" ? s : null;

    /// <summary>"24 - Manufacture of basic metals", also where the name on record starts with the code already.</summary>
    public static string Sector(string code, string? name) =>
        Blank(name) is not { } text ? code : text.StartsWith(code, StringComparison.Ordinal) && !char.IsDigit(text.ElementAtOrDefault(code.Length))
            ? Sector(code, text[code.Length..].TrimStart(' ', '-', '.', ':')) : $"{code} - {text}";

    /// <summary>"JAMMU AND KASHMIR" → "Jammu and Kashmir"; a text with small letters stays as it is.</summary>
    public static string Proper(string text)
    {
        if (text.Any(char.IsLower)) return text;
        var words = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant()).Split(' ');
        for (var i = 1; i < words.Length; i++)
            if (words[i] is "And" or "Of" or "The") words[i] = words[i].ToLowerInvariant();
        return string.Join(' ', words);
    }

    /// <summary>Older spellings of a state on record; the merged territory's former names are in <see cref="StateMaster"/>.</summary>
    private static readonly IReadOnlyDictionary<string, string> OldSpellings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["ORISSA"] = "21", ["UTTARANCHAL"] = "5", ["PONDICHERRY"] = "34", ["NEW DELHI"] = "7", ["NCT OF DELHI"] = "7",
    };

    /// <summary>The state of a name on record as the masters have it today: its LGD code and name; the name itself when it is not known.</summary>
    private static (string Code, string Name) Today(string name)
    {
        var today = StateMaster.Canonical(name.Trim())!.Replace("&", "AND");
        if (OldSpellings.TryGetValue(today, out var code) && StateMaster.ByCode.TryGetValue(code, out var master)) return (code, master);
        return StateMaster.All.FirstOrDefault(s => string.Equals(s.Name, today, StringComparison.OrdinalIgnoreCase)) is { } s ? (s.Code, s.Name) : (today.ToUpperInvariant(), today);
    }

    public static string StateCode(string name) => Today(name).Code;

    public static string State(string name) => Proper(Today(name).Name);

    /// <summary>The address as far as the Admin shows it: the full one, the district and state, the state, or none. The pin code is apart.</summary>
    public static string? Address(CertifiedListSettings s, string? address, string? district, string? state)
    {
        var full = s.Shows(CertifiedListSettings.Address) ? Blank(address)?.TrimEnd(',', ' ') : null;
        var inFull = (full ?? "").Split(',').Select(p => p.Trim()).ToList();
        var parts = new[] { s.Shows(CertifiedListSettings.District) ? Blank(district) : null, s.Shows(CertifiedListSettings.State) ? Blank(state) is { } n ? State(n) : null : null }
            .OfType<string>().Select(Proper).Where(p => !inFull.Contains(p, StringComparer.OrdinalIgnoreCase));
        return Blank(string.Join(", ", new[] { full }.OfType<string>().Concat(parts)));
    }
}
