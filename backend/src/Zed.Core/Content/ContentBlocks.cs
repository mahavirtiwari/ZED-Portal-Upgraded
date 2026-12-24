using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;

namespace Zed.Core.Content;

/// <summary>Where a text is shown.</summary>
public enum ContentChannel { Web, App }

/// <summary>
/// A disclaimer, instruction, undertaking or pledge the Admin can edit (Admin → Texts). <paramref name="DefaultHtml"/>
/// is the standard text; <paramref name="Placeholders"/> are the {{Fields}} the page or the app fills in (HTML-encoded).
/// </summary>
public sealed record ContentBlock(string Key, string Name, string Group, ContentChannel Channel, PortalSystem[] Systems,
    string DefaultHtml, string[] Placeholders);

/// <summary>The Admin's version of a text (dbo.V4ContentBlocks, migration 0016): shown or not, and optionally its own HTML.</summary>
public sealed record ContentBlockOverride(string BlockKey, bool Enabled, string? BodyHtml, string? UpdatedBy, DateTime? UpdatedOn);

/// <summary>A text as the page or the app shows it: the Admin's text, or the standard one; not shown when switched off.</summary>
public sealed record ContentText(string Key, bool Enabled, string Html);

public interface IContentBlockStore
{
    Task<IReadOnlyDictionary<string, ContentBlockOverride>> AllAsync(CancellationToken ct = default);

    Task SaveAsync(string key, bool enabled, string? bodyHtml, string userId, CancellationToken ct = default);

    /// <summary>Back to the standard text (the row is removed).</summary>
    Task ResetAsync(string key, CancellationToken ct = default);
}

/// <remarks>
/// 2026-12-18 (settings review: "Main edits stay on main"): on the Consultancy and Surveillance portals a text the portal has not
/// changed itself shows main's version (the Admin edits every portal's wording on the main portal; production's were saved on
/// main only). The portal's own row wins; Reset removes only the portal's own row (it then shows main's again).
/// </remarks>
public sealed class SqlContentBlockStore(ISqlExecutor db, PortalHost host, IConfiguration config,
    ILogger<SqlContentBlockStore> log) : IContentBlockStore
{
    internal const string SelectSql = "SELECT BlockKey, Enabled, BodyHtml, UpdatedBy, UpdatedOn FROM dbo.V4ContentBlocks;";
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    private sealed record Cached(IReadOnlyDictionary<string, ContentBlockOverride> Rows, DateTime Until);
    private volatile Cached? cached;

    public async Task<IReadOnlyDictionary<string, ContentBlockOverride>> AllAsync(CancellationToken ct = default)
    {
        if (cached is { } c && c.Until > DateTime.UtcNow) return c.Rows;
        Dictionary<string, ContentBlockOverride> rows;
        try
        {
            rows = (await db.QuerySqlAsync<ContentBlockOverride>(SelectSql, null, ct)).ToDictionary(r => r.BlockKey, StringComparer.OrdinalIgnoreCase);
        }
        catch (SqlException ex)
        {
            log.LogWarning(ex, "Could not read dbo.V4ContentBlocks (is migration 0016 applied?); the standard texts are shown.");
            rows = new Dictionary<string, ContentBlockOverride>(StringComparer.OrdinalIgnoreCase);
        }
        foreach (var m in await MainRowsAsync(ct)) rows.TryAdd(m.BlockKey, m);
        cached = new Cached(rows, DateTime.UtcNow + Lifetime);
        return rows;
    }

    /// <summary>Main's saved texts on the Consultancy and Surveillance portals (none on main, or when main is not reachable).</summary>
    private async Task<IReadOnlyList<ContentBlockOverride>> MainRowsAsync(CancellationToken ct)
    {
        if (host.System == PortalSystem.Main || config.GetConnectionString(ZedDatabases.Main) is not { Length: > 0 } cs) return [];
        try
        {
            return await new SqlExecutor(cs).QuerySqlAsync<ContentBlockOverride>(SelectSql, null, ct);
        }
        catch (SqlException ex)
        {
            log.LogWarning(ex, "Could not read the main portal's texts; this portal's own and the standard texts are shown.");
            return [];
        }
    }

    public async Task SaveAsync(string key, bool enabled, string? bodyHtml, string userId, CancellationToken ct = default)
    {
        await db.ExecuteSqlAsync(
            "MERGE dbo.V4ContentBlocks AS t USING (SELECT @BlockKey AS BlockKey) AS s ON t.BlockKey = s.BlockKey " +
            "WHEN MATCHED THEN UPDATE SET Enabled = @Enabled, BodyHtml = @BodyHtml, UpdatedBy = @UpdatedBy, UpdatedOn = SYSUTCDATETIME() " +
            "WHEN NOT MATCHED THEN INSERT (BlockKey, Enabled, BodyHtml, UpdatedBy) VALUES (@BlockKey, @Enabled, @BodyHtml, @UpdatedBy);",
            new { BlockKey = key, Enabled = enabled, BodyHtml = string.IsNullOrWhiteSpace(bodyHtml) ? null : bodyHtml.Trim(), UpdatedBy = userId.Length <= 50 ? userId : userId[..50] }, ct);
        cached = null;
    }

    public async Task ResetAsync(string key, CancellationToken ct = default)
    {
        await db.ExecuteSqlAsync("DELETE FROM dbo.V4ContentBlocks WHERE BlockKey = @BlockKey;", new { BlockKey = key }, ct);
        cached = null;
    }
}

/// <summary>The texts of a system and channel as shown, and their version (the ETag of api/content).</summary>
public sealed record ContentSnapshot(IReadOnlyList<ContentText> Texts, string ETag);

/// <summary>The texts of a system and channel as shown (served to the web pages and to the apps).</summary>
public sealed class ContentTexts(IContentBlockStore store, IPortalSettings? settings = null)
{
    private readonly ConcurrentDictionary<(PortalSystem, ContentChannel, bool), (object Saved, ContentSnapshot Snapshot)> built = new();

    public async Task<IReadOnlyList<ContentText>> ForAsync(PortalSystem system, ContentChannel channel, CancellationToken ct = default) =>
        (await SnapshotAsync(system, channel, ct)).Texts;

    /// <summary>
    /// The texts and their version, worked out again only when the saved versions were read again (the store keeps them
    /// for 30 seconds). The web pages also get the Admin's page wording (<see cref="PageTextCatalogue"/>): only the changed
    /// ones, as plain text in Html (a page shows its own wording for the others).
    /// </summary>
    public async Task<ContentSnapshot> SnapshotAsync(PortalSystem system, ContentChannel channel, CancellationToken ct = default)
    {
        var saved = await store.AllAsync(ct);
        // 2026-12-24: the joining reward switched off (Admin → Fees): the texts do not offer it (JoiningRewardTexts).
        var reward = settings is null || await Payments.JoiningRewardSwitch.IsOnAsync(settings, ct);
        if (built.TryGetValue((system, channel, reward), out var b) && ReferenceEquals(b.Saved, saved)) return b.Snapshot;
        var texts = ContentCatalogue.For(system).Where(x => x.Channel == channel).Select(x =>
        {
            var o = saved.GetValueOrDefault(x.Key);
            return new ContentText(x.Key, o?.Enabled ?? true, o is { Enabled: true, BodyHtml: { Length: > 0 } html } ? html : x.DefaultHtml);
        }).ToList();
        if (channel == ContentChannel.Web)
        {
            foreach (var o in saved.Values.Where(o => o is { Enabled: true, BodyHtml.Length: > 0 }).OrderBy(o => o.BlockKey, StringComparer.Ordinal))
            {
                if (PageTextCatalogue.Find(system, o.BlockKey) is { } p) texts.Add(new ContentText(p.Key, true, o.BodyHtml!));
            }
        }
        if (!reward) texts = texts.Select(Payments.JoiningRewardTexts.Without).ToList();
        var snapshot = new ContentSnapshot(texts, ETagOf(texts));
        built[(system, channel, reward)] = (saved, snapshot);
        return snapshot;
    }

    private static string ETagOf(IReadOnlyList<ContentText> texts)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var t in texts) hash.AppendData(Encoding.UTF8.GetBytes($"{t.Key}\u0001{(t.Enabled ? 1 : 0)}\u0001{t.Html}\u0002"));
        return "\"" + Convert.ToHexString(hash.GetHashAndReset(), 0, 16).ToLowerInvariant() + "\"";
    }

    /// <summary>The {{Fields}} a text may use: its own, nothing else (the page fills them in).</summary>
    public static IEnumerable<string> UnknownPlaceholders(ContentBlock block, string? html) =>
        EmailPlaceholders.Used(html).Where(p => !block.Placeholders.Contains(p, StringComparer.OrdinalIgnoreCase));
}
