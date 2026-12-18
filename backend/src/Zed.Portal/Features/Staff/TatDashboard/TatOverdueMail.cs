using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-05 (daily overdue mail, the product owner's "go ahead with suggestions"): once a day, at the Admin's time, each owner who
/// holds open cases past the TAT gets one digest of them: ZED ID, unit, level, current status, days late and a link to the case. The
/// owners are those of the TAT dashboard's "Who is holding the case" that are a person or an organisation
/// (<see cref="TatDashboardOwners.IsNamed"/>: agencies, desktop and site assessors, consulting organisations and consultants, incentive
/// agencies and verification officers); a case waiting on the MSME, the operation team or the DFO is never mailed, and an MSME login
/// never gets one. The cases and their delay are the dashboard's (<see cref="TatDashboardData.ModuleCasesAsync"/>, <see cref="Tat.TatEvaluator"/>).
/// <para>
/// Each portal mails its own module from its own database, settings and Email Templates: the main portal Assessment (and, apart, the
/// incentive applications, template in the Incentives group), Consultancy Handholding, Surveillance Surveillance. Off until the Admin
/// switches it on (Administration → TAT, card "Daily overdue mail"; the incentive one under Incentive TAT). A day with nothing overdue
/// sends nothing. Two portal servers may both run the check: the day is claimed in dbo.V4Settings first, so only one sends.
/// </para>
/// </summary>
public sealed class TatOverdueMail(
    ISqlExecutor db,
    PortalHost host,
    IPortalSettings settings,
    TatDashboardData data,
    IHtmlTemplateRenderer templates,
    IEmailSender email,
    IOptions<PortalOptions> portal,
    ILogger<TatOverdueMail> log)
{
    /// <summary>The certification module of the portal (Assessment, Handholding or Surveillance), or the incentive applications (main only).</summary>
    public enum Scope { Certification, Incentives }

    public const string DefaultAt = "09:00";

    /// <summary>A digest lists at most this many cases (the most late first); the rest are counted.</summary>
    public const int MaxLines = 200;

    public static string OnKey(Scope s) => s == Scope.Incentives ? "Tat.IncentiveOverdueMail.On" : "Tat.OverdueMail.On";
    public static string AtKey(Scope s) => s == Scope.Incentives ? "Tat.IncentiveOverdueMail.At" : "Tat.OverdueMail.At";

    /// <summary>The day (yyyy-MM-dd) the digest last went out (claimed before sending).</summary>
    public static string DayKey(Scope s) => s == Scope.Incentives ? "Tat.IncentiveOverdueMail.Day" : "Tat.OverdueMail.Day";

    public static IReadOnlyList<Scope> ScopesOf(PortalSystem system) =>
        system == PortalSystem.Main ? [Scope.Certification, Scope.Incentives] : [Scope.Certification];

    public static string ModuleOf(PortalSystem system, Scope scope) => scope == Scope.Incentives ? TatDashboardData.Incentives : Tat.TatCatalog.ModuleOf(system);

    /// <summary>"HH:mm" of the Admin; null when not a time.</summary>
    public static TimeSpan? Time(string? text) =>
        TimeOnly.TryParseExact(text?.Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.ToTimeSpan() : null;

    public static bool IsOn(string? value) => value is not null && (value.Trim() == "1" || value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ the digests

    /// <summary>One line of a digest.</summary>
    public sealed record Line(string ZedId, string Unit, string Level, string Status, int DaysLate, string Path);

    /// <summary>The digest of one owner (Users.UserId), its lines the most late first.</summary>
    public sealed record Digest(string OwnerId, string OwnerType, string? OwnerName, IReadOnlyList<Line> Lines);

    /// <summary>The open cases past the TAT held by a named owner, one digest per owner (the most late first; then by owner).</summary>
    public static IReadOnlyList<Digest> Digests(IEnumerable<TatDashboardCase> cases) =>
        cases.Where(c => c.Delayed && TatDashboardOwners.IsNamed(c.OwnerType) && !string.IsNullOrWhiteSpace(c.OwnerId))
            .GroupBy(c => c.OwnerId!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var lines = g.OrderByDescending(c => c.LateDays).ThenBy(c => c.ZedId, StringComparer.OrdinalIgnoreCase)
                    .Select(c => new Line(c.ZedId, c.Unit ?? "", c.LevelName, c.StatusName, (int)Math.Ceiling(c.LateDays!.Value), CasePath(c))).ToList();
                var first = g.First();
                return new Digest(g.Key, first.OwnerType, g.Select(c => c.OwnerName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)), lines);
            })
            .OrderByDescending(d => d.Lines.Count).ThenBy(d => d.OwnerId, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The staff page of a case for its holder (the address after the portal's base).</summary>
    public static string CasePath(TatDashboardCase c)
    {
        static string E(string s) => Uri.EscapeDataString(s.Trim());
        var id = c.Id.ToString(CultureInfo.InvariantCulture);
        return c.Module switch
        {
            TatDashboardData.Handholding => $"/staff/consultancy/milestones/{E(c.ZedId)}/{E(c.Level)}",
            TatDashboardData.Incentives => c.Status switch
            {
                SchemeApplications.WithAgency => $"/staff/schemes-verify/allotment/{id}",
                SchemeApplications.WithAssessor or SchemeApplications.Verifying => $"/staff/schemes-verify/verification/{id}",
                SchemeApplications.Qc => c.SiteStarted ? $"/staff/scheme-onsite/qc/{id}" : $"/staff/schemes-verify/qc/{id}",
                SchemeApplications.OnsiteWithAgency => $"/staff/scheme-onsite/allotment/{id}",
                // The onsite visit is done in the app: the officer's dashboard.
                _ => "/staff",
            },
            // Assessment and Surveillance: the desktop side up to the quality check, the site side from its scheduling.
            _ => int.TryParse(c.Status, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) && s >= 8
                ? $"/staff/assessment/sa-details/{E(c.ZedId)}/{E(c.Level)}"
                : $"/staff/assessment/da-details/{E(c.ZedId)}/{E(c.Level)}",
        };
    }

    // ------------------------------------------------------------------ database

    /// <summary>The owners' e-mails (never an MSME login, never a switched-off account).</summary>
    public const string OwnersSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId, MAX(UserName) AS UserName, MAX(LTRIM(RTRIM(Email))) AS Email FROM dbo.Users WITH (NOLOCK) " +
        "WHERE LTRIM(RTRIM(UserId)) IN @Ids AND ISNULL(RoleId, 0) <> 5 AND ISNULL(CAST(IsActive AS int), 1) = 1 GROUP BY LTRIM(RTRIM(UserId));";

    public sealed record OwnerRow(string UserId, string? UserName, string? Email);

    /// <summary>Claims the day for this portal's digest: 1 row when this server sends it, 0 when it was sent (or claimed) already.</summary>
    public const string ClaimSql =
        "MERGE dbo.V4Settings WITH (HOLDLOCK) AS t USING (SELECT @SettingKey AS SettingKey) AS s ON t.SettingKey = s.SettingKey " +
        "WHEN MATCHED AND t.SettingValue <> @SettingValue THEN UPDATE SET SettingValue = @SettingValue, UpdatedBy = 'Zed.Portal', UpdatedOn = SYSUTCDATETIME() " +
        "WHEN NOT MATCHED THEN INSERT (SettingKey, SettingValue, UpdatedBy) VALUES (@SettingKey, @SettingValue, 'Zed.Portal');";

    public const string DaySql = "SELECT SettingKey, SettingValue FROM dbo.V4Settings WHERE SettingKey = @SettingKey;";

    public async Task<IReadOnlyDictionary<string, OwnerRow>> OwnersAsync(IEnumerable<string> ids, CancellationToken ct)
    {
        var all = new Dictionary<string, OwnerRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in ids.Distinct(StringComparer.OrdinalIgnoreCase).Chunk(500))
            foreach (var r in await db.QuerySqlAsync<OwnerRow>(OwnersSql, new { Ids = chunk }, ct))
                all[r.UserId.Trim()] = r;
        return all;
    }

    /// <summary>The day the digest last went out (yyyy-MM-dd), read past the settings cache.</summary>
    public async Task<string?> LastDayAsync(Scope scope, CancellationToken ct) =>
        (await db.QuerySqlAsync<PortalSettings.SettingRow>(DaySql, new { SettingKey = DayKey(scope) }, ct)).FirstOrDefault()?.SettingValue;

    /// <summary>For the Admin's card: the cases past the TAT now, their owners and those without an e-mail; null when not readable.</summary>
    public async Task<(int Cases, int Owners, int NoEmail)?> PreviewAsync(Scope scope, DateTime now, CancellationToken ct)
    {
        if (await data.ModuleCasesAsync(host.System, ModuleOf(host.System, scope), now, ct) is not { } cases) return null;
        var digests = Digests(cases);
        var owners = digests.Count == 0 ? new Dictionary<string, OwnerRow>() : await OwnersAsync(digests.Select(d => d.OwnerId), ct);
        return (digests.Sum(d => d.Lines.Count), digests.Count, digests.Count(d => !HasEmail(owners.GetValueOrDefault(d.OwnerId))));
    }

    private static bool HasEmail(OwnerRow? o) => o is not null && !string.IsNullOrWhiteSpace(o.Email) && o.Email.Contains('@');

    // ------------------------------------------------------------------ the run

    public sealed record Outcome(Scope Scope, string Result, int Owners, int Mails, int Cases, int NoEmail);

    /// <summary>Not switched on, not yet the time, or sent today: nothing done.</summary>
    public const string NotDue = "not-due";
    public const string Sent = "sent";
    public const string NothingOverdue = "nothing-overdue";
    public const string Unreadable = "unreadable";
    public const string ClaimedElsewhere = "claimed";

    /// <summary>The digests due now on this portal (each scope at most once a day, from its time).</summary>
    public async Task<IReadOnlyList<Outcome>> RunAsync(DateTime now, CancellationToken ct)
    {
        var outcomes = new List<Outcome>();
        foreach (var scope in ScopesOf(host.System))
            outcomes.Add(await RunAsync(scope, now, ct));
        return outcomes;
    }

    public async Task<Outcome> RunAsync(Scope scope, DateTime now, CancellationToken ct)
    {
        if (!IsOn(await settings.GetAsync(OnKey(scope), ct))) return new(scope, NotDue, 0, 0, 0, 0);
        var at = Time(await settings.GetAsync(AtKey(scope), ct)) ?? Time(DefaultAt)!.Value;
        var day = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (now.TimeOfDay < at || await LastDayAsync(scope, ct) == day) return new(scope, NotDue, 0, 0, 0, 0);

        // The cases first: a day whose cases cannot be read is tried again at the next check, not lost.
        var cases = await data.ModuleCasesAsync(host.System, ModuleOf(host.System, scope), now, ct);
        if (cases is null)
        {
            log.LogWarning("Daily overdue mail ({System}, {Scope}): the cases could not be read; tried again at the next check", host.System, scope);
            return new(scope, Unreadable, 0, 0, 0, 0);
        }
        if (await db.ExecuteSqlAsync(ClaimSql, new { SettingKey = DayKey(scope), SettingValue = day }, ct) == 0)
            return new(scope, ClaimedElsewhere, 0, 0, 0, 0);

        var digests = Digests(cases);
        if (digests.Count == 0)
        {
            log.LogInformation("Daily overdue mail ({System}, {Scope}) for {Day}: nothing past the TAT, no mail", host.System, scope, day);
            return new(scope, NothingOverdue, 0, 0, 0, 0);
        }
        var owners = await OwnersAsync(digests.Select(d => d.OwnerId), ct);
        int mails = 0, noEmail = 0;
        foreach (var d in digests)
        {
            if (owners.GetValueOrDefault(d.OwnerId) is not { } o || !HasEmail(o))
            {
                noEmail++;
                continue;
            }
            if (await SendAsync(scope, d, o, now, ct)) mails++;
        }
        var total = digests.Sum(d => d.Lines.Count);
        log.LogInformation("Daily overdue mail ({System}, {Scope}) for {Day}: {Mails} of {Owners} owner(s) mailed, {Cases} case(s), {NoEmail} without an e-mail",
            host.System, scope, day, mails, digests.Count, total, noEmail);
        return new(scope, Sent, digests.Count, mails, total, noEmail);
    }

    /// <summary>The module's words in the mail.</summary>
    public static string ModuleText(string module) => module switch
    {
        TatDashboardData.Handholding => "handholding (consultancy)",
        TatDashboardData.Surveillance => "surveillance",
        TatDashboardData.Incentives => "incentive",
        _ => "ZED certification",
    };

    private async Task<bool> SendAsync(Scope scope, Digest d, OwnerRow owner, DateTime now, CancellationToken ct)
    {
        var baseUrl = portal.Value.PublicBaseUrl.TrimEnd('/');
        var shown = d.Lines.Take(MaxLines).ToList();
        var rows = shown.Select(l => new StaffTatOverdueEmail.Row(l.ZedId, l.Unit, l.Level, l.Status,
            l.DaysLate.ToString(CultureInfo.InvariantCulture), baseUrl + l.Path)).ToList();
        var parameters = new Dictionary<string, object?>
        {
            ["OwnerName"] = string.IsNullOrWhiteSpace(owner.UserName) ? d.OwnerName ?? d.OwnerId : owner.UserName.Trim(),
            ["ModuleName"] = ModuleText(ModuleOf(host.System, scope)),
            ["CaseCount"] = d.Lines.Count.ToString(CultureInfo.InvariantCulture),
            ["DateText"] = now.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
            ["MoreCount"] = d.Lines.Count - shown.Count,
            ["Rows"] = rows,
            ["PublicBaseUrl"] = baseUrl,
        };
        var subject = $"Cases past the TAT: {d.Lines.Count} on {now:dd-MM-yyyy}";
        try
        {
            var html = scope == Scope.Incentives
                ? await RenderAsync<StaffSchemeTatOverdueEmail>(parameters)
                : await RenderAsync<StaffTatOverdueEmail>(parameters);
            await email.SendAsync(new EmailMessage(owner.Email!.Trim(), subject, html, EmailProfiles.Default), ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Daily overdue mail to {Owner} failed", d.OwnerId);
            return false;
        }
    }

    private Task<string> RenderAsync<TComponent>(Dictionary<string, object?> parameters) where TComponent : IComponent =>
        templates.RenderAsync<TComponent>(parameters);
}

/// <summary>
/// Runs <see cref="TatOverdueMail.RunAsync(DateTime, CancellationToken)"/> on every portal: a minute after start, then every
/// TatOverdueMail:CheckMinutes (default 5; 0 = off). In the portal, as the agency acceptance, feedback and ratings sweeps, rather
/// than in Zed.Jobs (which runs stored procedures only): the digest needs the TAT evaluation, the dashboard's owners and the
/// portal's Email Templates.
/// </summary>
public sealed class TatOverdueMailService(IServiceScopeFactory scopes, IConfiguration config, ILogger<TatOverdueMailService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = config.GetValue("TatOverdueMail:CheckMinutes", 5);
        if (minutes <= 0) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (!await Zed.Core.Maintenance.SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Overdue mail check", stoppingToken))
                        await scope.ServiceProvider.GetRequiredService<TatOverdueMail>().RunAsync(DateTime.Now, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Daily overdue mail check failed");
                }
                await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }
}
